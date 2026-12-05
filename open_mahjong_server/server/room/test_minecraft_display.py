import asyncio
from types import SimpleNamespace as NS
from unittest.mock import AsyncMock

import pytest

from .minecraft_display import TableDisplay


def fixture():
    host = NS(websocket=NS(send_json=AsyncMock()))
    guest = NS(websocket=NS(send_json=AsyncMock()))
    room = dict(room_id="123", instance_id="instance", room_rule="guobiao",
                is_game_running=True, active_gamestate_id="game", seat_list=[-1, 11, 12, 0])
    first = NS(user_id=11, hand_tiles=[11, 12, 13])
    second = NS(user_id=12, hand_tiles=[41, 42, 43])
    game = NS(gamestate_id="game", origin_room_instance_id="instance", current_round=1,
              server_action_tick=7, game_status="waiting_hand_action", player_list=[first, second])
    server = NS(user_id_to_connection={11: host, 12: guest}, room_manager=NS(rooms={"123": room}),
                gamestate_manager=NS(gamestate_id_to_game_state={"game": game}))
    return TableDisplay(server, room), host, guest, first, game


def test_only_the_consented_hand_is_sent_and_later_draws_do_not_leak():
    async def run():
        display, host, guest, first, _ = fixture()
        assert display.snapshot() is None
        await display.request(1)
        prompt = host.websocket.send_json.await_args.args[0]
        nonce = prompt["request_id"]
        assert set(prompt) == {"type", "success", "request_id"}
        assert not display.respond(guest, nonce, True)
        assert display.snapshot() is None
        assert display.respond(host, nonce, True)
        assert not display.respond(host, nonce, True)
        assert display.snapshot() == dict(gamestate_id="game", room_rule="guobiao", hand_only=True,
                                          players_info=[dict(player_index=1, hand_tiles=[11, 12, 13])])
        first.hand_tiles.append(14)
        assert display.snapshot() is None
        assert not display.revealed
    asyncio.run(run())


def test_java_channel_receives_only_the_reveal_and_a_clear():
    async def run():
        display, host, _, first, _ = fixture()
        from_client, to_client = asyncio.Queue(), asyncio.Queue()
        websocket = NS(receive_json=from_client.get, send_json=to_client.put)

        async with asyncio.timeout(3):
            task = asyncio.create_task(display.stream(websocket))
            try:
                assert await to_client.get() == {"type": "ready"}
                assert await to_client.get() == {"type": "view", "projection": None}
                await from_client.put(dict(type="request", seat=1))
                while not host.websocket.send_json.await_args:
                    await asyncio.sleep(0)
                nonce = host.websocket.send_json.await_args.args[0]["request_id"]
                assert display.respond(host, nonce, True)
                packet = await to_client.get()
                assert packet["projection"]["players_info"] == [dict(player_index=1, hand_tiles=[11, 12, 13])]
                first.hand_tiles.append(14)
                assert await to_client.get() == {"type": "view", "projection": None}
                display.room.pop("active_gamestate_id")
                await task
                assert not display.alive()
            finally:
                task.cancel()
                await asyncio.gather(task, return_exceptions=True)
    asyncio.run(run())


@pytest.mark.parametrize("invalidate", ["deny", "seat", "reconnect", "replace_room", "round", "timeout"])
def test_deny_and_stale_requests_never_open_a_hand(invalidate):
    async def run():
        display, host, guest, _, game = fixture()
        await display.request(1)
        nonce = host.websocket.send_json.await_args.args[0]["request_id"]
        if invalidate == "deny":
            assert display.respond(host, nonce, False)
        if invalidate == "seat":
            display.room["seat_list"][1] = 12
        if invalidate == "reconnect":
            display.server.user_id_to_connection[11] = guest
        if invalidate == "replace_room":
            display.server.room_manager.rooms["123"] = {**display.room}
        if invalidate == "round":
            game.current_round += 1
        if invalidate == "timeout":
            display.pending[nonce].deadline = 0
        assert not display.respond(host, nonce, True)
        assert display.snapshot() is None
    asyncio.run(run())
