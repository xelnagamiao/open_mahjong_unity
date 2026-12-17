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


def test_java_channel_orders_public_claims_without_redisclosing_committed_calls():
    async def run():
        display, _, _, _, game = fixture()
        from_client, to_client = asyncio.Queue(), asyncio.Queue()
        websocket = NS(receive_json=from_client.get, send_json=to_client.put)

        async with asyncio.timeout(2):
            task = asyncio.create_task(display.stream(websocket))
            try:
                assert await to_client.get() == {"type": "ready"}
                assert await to_client.get() == {"type": "view", "projection": None}
                chi = dict(action_player=0, action_list=["chi_mid"], action_tick=7,
                           is_claim=True, combination_mask=[1, 12, 0, 13, 0, 14])
                peng = dict(action_player=1, action_list=["peng"], action_tick=7, is_claim=True)
                for action in (chi, chi, peng, {**peng, "action_tick": 8, "silent": True}):
                    display.offer_calls(game, dict(do_action_info=action))
                assert await to_client.get() == {"type": "call", "actor": 1, "action": "chi_mid"}
                assert await to_client.get() == {"type": "call", "actor": 2, "action": "peng"}
                assert to_client.empty()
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


def test_status_is_opt_in_and_contains_no_hand_or_identity():
    async def run():
        display, host, _, first, _ = fixture()
        incoming, outgoing = asyncio.Queue(), asyncio.Queue()
        ws = NS(receive_json=incoming.get, send_json=outgoing.put)
        async with asyncio.timeout(4):
            task = asyncio.create_task(display.stream(ws, with_status=True))
            try:
                assert await outgoing.get() == {"type": "ready"}
                initial = await outgoing.get()
                assert initial == dict(type="table_status", phase="playing", mode="custom", room_rule="guobiao",
                                       sub_rule="", occupied=3, capacity=4, hands=["none","ask","ask","none"],
                                       bots=[-1,-1,-1,0])
                assert await outgoing.get() == {"type": "view", "projection": None}
                await incoming.put({"type": "request", "seat": 1})
                assert (await outgoing.get())["hands"][1] == "pending"
                nonce = host.websocket.send_json.await_args.args[0]["request_id"]
                assert display.respond(host, nonce, True)
                assert (await outgoing.get())["hands"][1] == "shown"
                assert (await outgoing.get())["projection"]["players_info"][0]["hand_tiles"] == first.hand_tiles
                first.hand_tiles.append(14)
                assert (await outgoing.get())["hands"][1] == "ask"
                assert await outgoing.get() == {"type": "view", "projection": None}
            finally:
                task.cancel()
                await asyncio.gather(task, return_exceptions=True)
    asyncio.run(run())


def personal_fixture():
    from .minecraft_display import SeatDisplay
    display, actor, _, first, game = fixture()
    server = display.server
    server.match_manager = NS(user_to_queues={}, committed_users=set(), winning_queues={})
    server.gamestate_manager.user_id_to_game_state = {}
    seat = SeatDisplay(NS(server=server, bindings={"lease": dict(uid=11, actor=actor)}), "lease")
    game.room_rule, game.room_type = "riichi", "match"
    game.match_queue_type = "riichi_sanma_advanced_banzhuang"
    game.sub_rule = "riichi/sanma"
    game.player_list.append(NS(user_id=13, hand_tiles=[31, 32]))
    return seat, actor, first, game


def test_seat_tracks_lobby_custom_multi_queue_ranked_and_disconnect():
    view, player, _, game = personal_fixture()
    server = view.server
    assert view.status()["phase"] == "lobby"
    player.current_room_id = "123"
    assert view.status()["phase"] == "waiting"
    player.current_room_id = None
    mm = server.match_manager
    mm.user_to_queues[11] = ["intermediate_dongfeng"]
    assert view.status()["tier"] == "intermediate"
    mm.user_to_queues[11].append(game.match_queue_type)
    assert view.status()["phase"] == "queue" and "tier" not in view.status()
    mm.committed_users.add(11)
    mm.winning_queues[11] = game.match_queue_type
    assert view.status()["capacity"] == 3
    server.gamestate_manager.user_id_to_game_state[11] = game
    assert view.status() == dict(type="table_status", mode="match", phase="playing", room_rule="riichi",
                                 sub_rule="riichi/sanma", tier="advanced", occupied=3, capacity=3, hands=["ask"])
    game.abandoned_users = {11}
    assert view.state() is None
    server.user_id_to_connection[11] = NS()
    assert not view.alive()


def test_personal_consent_only_bound_player_can_be_revealed():
    async def run():
        seat, actor, first, game = personal_fixture()
        seat.server.gamestate_manager.user_id_to_game_state[11] = game
        game.room_rule = "hongque"
        del game.server_action_tick
        game.action_tick = 1
        with pytest.raises(ValueError):
            await seat.request(1)
        await seat.request(0)
        nonce = actor.websocket.send_json.await_args.args[0]["request_id"]
        assert seat.respond(actor, nonce, True)
        assert seat.snapshot()["players_info"] == [dict(player_index=0, hand_tiles=first.hand_tiles)]
        game.action_tick += 1
        assert seat.snapshot() is None
    asyncio.run(run())


def test_every_ranked_queue_has_correct_rule_and_tier():
    from ..match.rating_rules import QUEUES
    seat, _, _, _ = personal_fixture()
    for key, spec in QUEUES.items():
        seat.server.match_manager.user_to_queues[11] = [key]
        status = seat.status()
        assert status["room_rule"] == spec.rule
        assert status["tier"] == spec.tier
        assert status["capacity"] == spec.player_count
        if spec.player_count == 3:
            assert status["sub_rule"] == "riichi/sanma"


def test_new_seat_retires_old_stream_even_after_lease_expiry():
    from .minecraft_table import TableRegistry
    seat, actor, _, _ = personal_fixture()
    actor.username, actor.user_id, actor.is_tourist = "tester", 11, False
    server = seat.server
    server.players = {"p": actor}
    registry = TableRegistry(server)
    body = dict(table="a" * 32, challenge="b" * 32)
    ticket = registry.issue("p", body)["ticket"]
    first = registry.bind(dict(body, ticket=ticket, seat_display=True))
    key = first["seat_display"]["table"]
    stream = registry.displays[key]
    stream.open = True
    registry.bindings[first["lease"]]["end"] = 0
    ticket = registry.issue("p", body)["ticket"]
    assert stream.alive()
    legacy = registry.bind(dict(body, ticket=ticket))
    assert "seat_display" not in legacy
    assert key not in registry.displays and not stream.alive()
