"""A delayed spectator cannot keep a match alive or outlive its final record."""
import asyncio
import json
from types import SimpleNamespace as NS
from unittest.mock import AsyncMock

import pytest

from .spectator_manager import SpectatorManager


def manager():
    game = NS(gamestate_id="old-game", room_id="1", player_list=[NS(user_id=101)])
    result = SpectatorManager(game, delay=0)
    result.game_title = {"rule": "guobiao"}
    result.round_headers = {1: {"timestamp": 0, "data": {"round_index": 1}}}
    result.round_ticks = {1: []}
    result.current_round_index = 1
    return result


@pytest.mark.parametrize("leave", [None, "exit", "match"])
def test_timed_stream_drains_after_game_cleanup_without_early_final(monkeypatch, leave):
    async def run():
        now = [200.0]
        monkeypatch.setattr("server.gamestate.public.spectator_manager.time", NS(time=lambda: now[0]))
        monkeypatch.setattr("server.gamestate.public.spectator_manager.PUBLISH_INTERVAL", .005)
        viewer = NS(user_id=201, websocket=NS(send_json=AsyncMock()))
        source = manager()
        owner = NS(spectator_tails={}, gamestate_id_to_game_state={})
        source.gamestate.game_server = NS(gamestate_manager=owner, players={"conn": viewer})
        source.spectator_delay = 180
        source.record_tick(["d", 22], timestamp=19.75)
        await source.add_spectator(201, viewer)
        def packets(kind):
            return [json.loads(c.args[0]["message_info"]["content"])
                    for c in viewer.websocket.send_json.await_args_list
                    if c.args[0]["type"] == "spectator/" + kind]
        initial, = packets("record_init")
        assert initial["released_at_ms"] == 20000 and initial["round_starts_ms"] == {"1": 0}
        assert initial["game_round"]["round_index_1"]["action_times_ms"] == [19750]
        source.record_tick(["ask_hand", 1, ""], timestamp=20.125)
        source.record_tick(["c", 22, "F"], timestamp=20.25)
        source.record_tick(["end"], timestamp=20.25)
        source.round_headers[2] = {"timestamp": 24.5, "data": {"round_index": 2}}
        source.round_ticks[2] = [{"timestamp": 25, "tick": ["end"]}]
        await source.send_final_record_and_close()
        assert not source.spectator_connections and not packets("record_complete")
        tail = owner.spectator_tails["old-game"]
        task = tail.spectator_send_tasks[201]
        now[0] = 200.25
        await asyncio.sleep(.025)
        batch, = packets("record_update")
        assert len(batch) == 2 and batch[0]["action_times_ms"] == [20125, 20250, 20250]
        assert batch[1] == {"type": "round_timing", "round_index": 1, "next_round_start_ms": 24500}
        assert batch[0]["released_at_ms"] == 20250
        now[0] = 204.5
        await asyncio.sleep(.025)
        assert packets("record_update")[-1][0]["round_start_ms"] == 24500
        assert not packets("record_complete")
        if leave == "exit":
            from ..gamestate_router import handle_remove_spectator
            await handle_remove_spectator(source.gamestate.game_server, "conn",
                                          {"gamestate_id": "old-game"}, viewer.websocket)
            assert viewer.websocket.send_json.call_args.args[0]["success"]
        elif leave == "match":
            from ..gamestate_manager import GameStateManager
            await GameStateManager.remove_spectator_from_all_games(owner, 201)
        now[0] = 205
        await asyncio.wait_for(task, .5)
        assert not owner.spectator_tails
        assert not tail.spectator_connections
        if leave:
            assert not packets("record_complete")
        else:
            assert packets("record_update")[-1][0]["action_times_ms"] == [25000]
            assert packets("record_complete")[0]["final_at_ms"] == 25000
    asyncio.run(run())


def test_mid_settlement_snapshot_includes_only_a_clock_for_the_next_hand(monkeypatch):
    async def run():
        source = manager()
        source.spectator_delay = 180
        source.record_tick(["hu_self"], timestamp=19)
        source.record_tick(["end"], timestamp=20)
        source.round_headers[2] = {"timestamp": 31.75, "data": {"round_index": 2, "tiles_list": [42]}}
        source.round_headers[3] = {"timestamp": 99, "data": {"round_index": 3}}
        source.round_ticks[2] = [{"timestamp": 32, "tick": ["d", 42]}]
        now = [199.99]
        monkeypatch.setattr("server.gamestate.public.spectator_manager.time", NS(time=lambda: now[0]))
        for uid in (201, 202):
            viewer = NS(websocket=NS(send_json=AsyncMock()))
            await source.add_spectator(uid, viewer)
            init = json.loads(viewer.websocket.send_json.call_args.args[0]["message_info"]["content"])
            assert list(init["game_round"]) == ["round_index_1"]
            assert init["round_starts_ms"] == {"1": 0}
            if uid == 201:
                assert "round_timing" not in init
                now[0] = 200
            else:
                assert init["round_timing"] == {
                    "type": "round_timing", "round_index": 1, "next_round_start_ms": 31750}
                assert source._get_new_updates(uid, 31.749) is None
                new_hand, = source._get_new_updates(uid, 31.75)
                assert new_hand["round_data"] == {"round_index": 2, "tiles_list": [42], "action_ticks": []}
                assert source._get_new_updates(uid, 32)[0]["new_ticks"] == [["d", 42]]
            await source.remove_spectator(uid)
    asyncio.run(run())


@pytest.mark.parametrize("settlement", [
    [["hu_riichi"], ["hu_riichi"]], [["ryuukyoku"]], [["blood", "settle_hu"]],
    [["shuhewei"], ["hu_self"]], [["liuju"]],
])
def test_late_round_start_announced_once_without_an_action_or_header(settlement):
    source = manager()
    source.spectator_progress[201] = {"round_index": 1, "tick_index": 0}
    for tick in settlement:
        source.record_tick(tick, timestamp=10)
    source.record_tick(["end"], timestamp=11)
    assert len(source._get_new_updates(201, 11)) == 1
    assert source._get_new_updates(201, 12) is None
    source.round_headers[2] = {"timestamp": 25.5, "data": {"round_index": 2, "p0_tiles": [33]}}
    assert source._get_new_updates(201, 13) == [
        {"type": "round_timing", "round_index": 1, "next_round_start_ms": 25500}]
    assert source._get_new_updates(201, 25.499) is None
    assert source.spectator_progress[201]["round_index"] == 1
    assert source._get_new_updates(201, 25.5)[0]["type"] == "new_round"


def test_stalled_final_recipient_does_not_block_other_viewers_or_close(monkeypatch):
    async def run():
        spectator = manager()
        monkeypatch.setattr(spectator, "send_timeout", .02, raising=False)
        async def stall(_):
            await asyncio.Event().wait()
        spectator.spectator_connections = {
            201: NS(websocket=NS(send_json=stall)),
            202: NS(websocket=NS(send_json=AsyncMock())),
        }
        fast = spectator.spectator_connections[202].websocket.send_json
        await asyncio.wait_for(spectator.send_final_record_and_close(), .5)
        fast.assert_awaited_once()
        assert fast.call_args.args[0]["type"] == "spectator/record_complete"
        assert not spectator.spectator_connections
        assert not spectator.spectator_send_tasks
    asyncio.run(run())


def test_inflight_update_stops_before_final_record():
    async def run():
        spectator = manager()
        started, stopped = asyncio.Event(), asyncio.Event()
        final_after_stop = []
        async def send(packet):
            if packet["type"] == "spectator/record_update":
                started.set()
                try:
                    await asyncio.Event().wait()
                finally:
                    stopped.set()
            elif packet["type"] == "spectator/record_complete":
                final_after_stop.append(stopped.is_set())
        socket = NS(send_json=AsyncMock(side_effect=send))
        await spectator.add_spectator(201, NS(websocket=socket))
        spectator.record_tick(["c", 21, "F"])
        await asyncio.wait_for(started.wait(), 1.5)
        await spectator.send_final_record_and_close()
        final = [c.args[0] for c in socket.send_json.call_args_list
                 if c.args[0]["type"] == "spectator/record_complete"]
        assert len(final) == 1 and stopped.is_set()
        assert final_after_stop == [True], "final record raced a live incremental writer"
        # Exceptions from websocket.send_json are normally isolated from the game.
        assert socket.send_json.await_args_list[-1].args[0]["type"] == "spectator/record_complete"
    asyncio.run(run())


@pytest.mark.parametrize("blocked_type", ["spectator/add_spectator", "spectator/record_init"])
def test_initial_delivery_finishes_before_final_and_never_restarts_a_closed_loop(blocked_type):
    async def run():
        spectator = manager()
        started, release = asyncio.Event(), asyncio.Event()
        messages = []
        async def send(packet):
            if packet["type"] == blocked_type:
                started.set()
                await release.wait()
            messages.append(packet["type"])
        join = asyncio.create_task(spectator.add_spectator(201, NS(websocket=NS(send_json=send))))
        await started.wait()
        finish = asyncio.create_task(spectator.send_final_record_and_close())
        await asyncio.sleep(0)
        release.set()
        try:
            await asyncio.wait_for(asyncio.gather(join, finish), .5)
            assert messages == ["spectator/add_spectator", "spectator/record_init", "spectator/record_complete"]
            assert not spectator.spectator_connections
            assert not spectator.spectator_send_tasks
        finally:
            await spectator.cleanup()
    asyncio.run(run())


def test_join_after_close_cannot_start_another_stream():
    async def run():
        spectator = manager()
        await spectator.send_final_record_and_close()
        socket = NS(send_json=AsyncMock())
        try:
            await spectator.add_spectator(201, NS(websocket=socket))
            assert not spectator.spectator_connections
            assert not spectator.spectator_send_tasks
            assert all(c.args[0].get("success") is False for c in socket.send_json.call_args_list)
        finally:
            await spectator.cleanup()
    asyncio.run(run())


def test_failed_initial_ack_releases_subscription():
    async def run():
        spectator = manager()
        await spectator.add_spectator(201, NS(websocket=NS(send_json=AsyncMock(side_effect=ConnectionError))))
        assert not spectator.spectator_connections
        assert not spectator.spectator_progress
        assert not spectator.spectator_send_tasks
    asyncio.run(run())


@pytest.mark.parametrize("close", ["remove", "cleanup"])
def test_removing_pending_join_keeps_request_handler_alive(close):
    async def run():
        spectator = manager()
        started = asyncio.Event()
        async def stall(_):
            started.set()
            await asyncio.Event().wait()
        join = asyncio.create_task(spectator.add_spectator(201, NS(websocket=NS(send_json=stall))))
        await started.wait()
        if close == "remove":
            await spectator.remove_spectator(201)
        else:
            await spectator.cleanup()
        await asyncio.wait_for(join, .5)
        assert not join.cancelled()
        assert not spectator.spectator_connections and not spectator.spectator_send_tasks
    asyncio.run(run())


def test_update_failure_removes_its_own_stream_without_self_await():
    async def run():
        spectator = manager()
        async def send(packet):
            if packet["type"] == "spectator/record_update":
                raise ConnectionError("closed")
        await spectator.add_spectator(201, NS(websocket=NS(send_json=send)))
        delivery = spectator.spectator_send_tasks[201]
        spectator.record_tick(["c", 21, "F"])
        await asyncio.wait_for(delivery, 1.5)
        assert not spectator.spectator_connections
        assert not spectator.spectator_send_tasks
    asyncio.run(run())


def test_concurrent_rejoins_keep_only_the_latest_subscription():
    async def run():
        spectator = manager()
        writing, stopping, release = asyncio.Event(), asyncio.Event(), asyncio.Event()
        async def send(packet):
            if packet['type'] == 'spectator/record_update':
                writing.set()
                try:
                    await asyncio.Event().wait()
                finally:
                    stopping.set()
                    await release.wait()
        await spectator.add_spectator(201, NS(websocket=NS(send_json=send)))
        spectator.record_tick(['c', 21, 'F'])
        await asyncio.wait_for(writing.wait(), 1.5)
        first_connection = NS(websocket=NS(send_json=AsyncMock()))
        latest_connection = NS(websocket=NS(send_json=AsyncMock()))
        first = asyncio.create_task(spectator.add_spectator(201, first_connection))
        await stopping.wait()
        latest = asyncio.create_task(spectator.add_spectator(201, latest_connection))
        await asyncio.sleep(0)
        await asyncio.sleep(0)
        release.set()
        await asyncio.wait_for(asyncio.gather(first, latest), .5)
        writers = [task for task in asyncio.all_tasks()
                   if task.get_coro().__qualname__ == 'SpectatorManager._delivery_loop']
        try:
            assert spectator.spectator_connections[201] is latest_connection
            assert len(writers) == 1
            assert spectator.spectator_send_tasks[201] is writers[0]
        finally:
            await spectator.cleanup()
            await spectator._stop_tasks(writers)
    asyncio.run(run())
