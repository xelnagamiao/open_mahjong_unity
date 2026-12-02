import asyncio
from types import SimpleNamespace as NS
from unittest.mock import AsyncMock

from .seat_stream import SeatSocket


def packet(kind, gid="g", **fields):
    return dict(type="gamestate/test/" + kind, gamestate_id=gid, **fields)


def setup():
    sent = []
    async def send(data):
        sent.append(data)
    stream = SeatSocket(NS(send_json=send))
    stream.enabled = True
    state = NS(gamestate_id="g")
    player = NS(user_id=42)
    async def restore(uid, *, connection, expected_game_id):
        assert uid == player.user_id and connection is player and expected_game_id == "g"
        await stream.send_json(packet("game_start"))
        await stream.send_json(packet("ask_hand_action"))
        return True
    manager = NS(get_game_state_by_user_id=lambda uid: state, player_reconnect=AsyncMock(side_effect=restore),
                 game_server=NS(user_id_to_connection={player.user_id: player}))
    return stream, sent, manager, player


def test_missing_range_is_private_immutable_and_contiguous():
    async def run():
        stream, sent, manager, player = setup()
        await stream.send_json(packet("game_start"))
        action = packet("do_action", values=[1])
        await stream.send_json(action)
        action["values"].append(2)
        await stream.send_json(dict(type="gamestate/get_spectator_list",gamestate_id="g"))
        await stream.send_json(packet("ask_hand_action"))
        await stream.recover(manager, player, dict(gamestate_id="g", table_seq=1,
                                                  table_epoch=stream.epoch, table_sync_id="r"))
        delta = sent[-1]
        assert delta["type"] == "table/sync_delta" and delta["table_seq"] == 3
        assert [p["table_seq"] for p in delta["table_events"]] == [2,3]
        assert delta["table_events"][0]["values"] == [1] and "table_seq" not in action
        assert "table_seq" not in sent[2]
        manager.player_reconnect.assert_not_awaited()
    asyncio.run(run())


def test_eviction_restores_baseline_then_question_and_matching_completion():
    async def run():
        stream, sent, manager, player = setup()
        await stream.send_json(packet("game_start"))
        for i in range(68):
            await stream.send_json(packet("do_action"))
        await stream.recover(manager, player, dict(gamestate_id="g",table_epoch=stream.epoch,
                                                  table_seq=1,table_sync_id="new"))
        snapshot, ask, done = sent[-3:]
        assert snapshot["table_sync_id"] == done["table_sync_id"] == "new"
        assert ask["table_seq"] == snapshot["table_seq"] + 1 == done["table_seq"]
        assert done["success"]
    asyncio.run(run())


def test_wrong_table_and_old_clients():
    async def run():
        stream, sent, manager, player = setup()
        await stream.recover(manager, player, dict(gamestate_id="old",table_sync_id="r"))
        assert sent[-1]["type"] == "gamestate/closed" and sent[-1]["gamestate_id"] == "old"
        manager.player_reconnect.assert_not_awaited()
        stream.enabled = False
        await stream.recover(manager, player, dict(gamestate_id="g"))
        assert sent[-2:] == [packet("game_start"),packet("ask_hand_action")]
        await stream.recover(manager, player, {})
        assert manager.player_reconnect.await_count == 2
    asyncio.run(run())


def test_failed_transport_keeps_gap_and_missing_snapshot_is_not_success():
    async def run():
        stream, sent, manager, player = setup()
        await stream.send_json(packet("game_start"))
        good_send = stream.socket.send_json
        stream.socket.send_json = AsyncMock(side_effect=TimeoutError)
        try:
            await stream.send_json(packet("do_action"))
        except TimeoutError:
            pass
        stream.socket.send_json = good_send
        await stream.send_json(dict(type="pong",client_ts=123))
        assert sent[-1]["table_seq"] == 2
        await stream.recover(manager, player, dict(gamestate_id="g",table_epoch=stream.epoch,
                                                  table_seq=1,table_sync_id="delta"))
        assert sent[-1]["table_events"][0]["table_seq"] == 2
        manager.player_reconnect = AsyncMock(return_value=True)
        await stream.recover(manager, player, dict(gamestate_id="g",table_sync_id="full"))
        assert sent[-1]["type"] == "table/sync_done" and not sent[-1]["success"]
    asyncio.run(run())

def test_only_matching_acknowledgement_releases_history_and_identity_change_resets_it():
    async def run():
        stream, sent, _, player = setup()
        stream.identity = lambda: player.user_id
        await stream.send_json(packet("game_start"))
        await stream.send_json(packet("do_action"))
        stream.acknowledge("old-epoch", 2)
        stream.acknowledge(stream.epoch, 99)
        assert len(stream.history) == 2
        stream.acknowledge(stream.epoch, 1)
        assert [entry[0] for entry in stream.history] == [2]
        epoch = stream.epoch
        player.user_id += 1
        await stream.send_json({"type": "pong"})
        assert not stream.history and stream.epoch != epoch and "table_seq" not in sent[-1]
    asyncio.run(run())


def test_timeout_waiting_for_wire_is_also_visible_as_a_sequence_gap():
    async def run():
        stream, _, manager, player = setup()
        await stream.send_json(packet("game_start"))
        async with stream.sender:
            task = asyncio.create_task(stream.send_json(packet("do_action")))
            await asyncio.sleep(0)
            assert stream.seq == 2
            task.cancel()
            await asyncio.gather(task,return_exceptions=True)
        await stream.recover(manager, player, dict(gamestate_id="g", table_epoch=stream.epoch,
                                                  table_seq=1, table_sync_id="gap"))
        assert [n for n, _, _ in stream.history] == [1,2]
        manager.player_reconnect.assert_not_awaited()
    asyncio.run(run())


def test_superseded_connection_cannot_replay_its_journal():
    async def run():
        stream, sent, manager, player = setup()
        await stream.send_json(packet("game_start"))
        manager.game_server.user_id_to_connection[player.user_id] = NS()
        await stream.recover(manager, player, dict(gamestate_id="g", table_epoch=stream.epoch,
                                                  table_seq=0, table_sync_id="stale"))
        assert len(sent) == 1
        manager.player_reconnect.assert_not_awaited()
    asyncio.run(run())


def test_missing_initial_snapshot_is_advertised_until_a_full_delivery():
    async def run():
        stream, sent, manager, player = setup()
        good_send = stream.socket.send_json
        stream.socket.send_json = AsyncMock(side_effect=TimeoutError)
        try:
            await stream.send_json(packet("game_start"))
        except TimeoutError:
            pass
        stream.socket.send_json = good_send
        await stream.send_json(dict(type="pong"))
        assert sent[-1]["table_needs_baseline"] and sent[-1]["table_seq"] == 1
        await stream.recover(manager, player, dict(gamestate_id="g", table_sync_id="open"))
        assert sent[-1]["type"] == "table/sync_done" and sent[-1]["success"]
        await stream.send_json(dict(type="pong"))
        assert "table_needs_baseline" not in sent[-1]
    asyncio.run(run())


def test_manager_restores_real_hongque_seats_and_settlement_in_order():
    from ..gamestate_manager import GameStateManager
    from ..game_hongque.test_hongque_reconnect import stage_fixture

    async def run():
        for stage in ("turn", "claim", "draw", "self_draw"):
            game, server = await stage_fixture(stage)
            server.room_manager = NS(active_game_room_ids={}, rooms={})
            manager = GameStateManager(server)
            manager.register_game(game, {})
            try:
                for seat in (0, 1, 2, 3):
                    player = game.players[seat]
                    connection = server.user_id_to_connection[player.user_id]
                    wire = connection.websocket
                    wire.packets.clear()
                    stream = SeatSocket(wire)
                    connection.websocket = stream
                    stream.enabled = True
                    await stream.recover(manager, connection, dict(gamestate_id=game.gamestate_id,
                                                                  table_sync_id="restore"))
                    snapshot, *following, done = wire.packets
                    assert snapshot["type"] == "gamestate/hongque/reconnect"
                    assert snapshot["hongque_state"]["you"] == seat
                    assert snapshot["hongque_state"]["hand"] == player.hand
                    assert snapshot["table_sync_id"] == done["table_sync_id"] == "restore"
                    assert done["success"] and done["table_seq"] == len(following) + 1
                    if stage == "self_draw":
                        assert any(p["type"].endswith("/ready_status") for p in following)
                    await stream.recover(manager, connection, dict(gamestate_id=game.gamestate_id,
                        table_sync_id="replay", table_epoch=stream.epoch, table_seq=1))
                    delta = wire.packets[-1]
                    assert delta["type"] == "table/sync_delta"
                    assert [p["type"] for p in delta["table_events"]] == [p["type"] for p in following]
            finally:
                await game.cleanup_game_state()
    asyncio.run(run())
