"""首轮不换窗口的设置、真实截止、零秒直达及建房链路。"""
import asyncio
from types import SimpleNamespace
import unittest
from unittest.mock import AsyncMock, patch

from .exchange_six import NO_EXCHANGE_ACTION
from .exchange_six_config import SUB_RULE, normalize_config
from .test_exchange_choice import live_state
from . import test_exchange_choice as choice_cases
from .ChangshaGameState import ChangshaGameState
from ...room.room_manager import RoomManager
from ...room.room_validators import ChangshaRoomValidator


class FirstExchangeWaitTests(unittest.IsolatedAsyncioTestCase):
    def test_seconds_are_strictly_bounded_and_default_to_two(self):
        options = dict(room_name="首轮不换", game_round=1, round_timer=10, step_timer=2)
        self.assertEqual(ChangshaRoomValidator(**options).first_exchange_wait_seconds, 2)
        self.assertEqual(normalize_config({}, SUB_RULE)["first_exchange_wait_seconds"], 2)
        for seconds in (0, 1, 2):
            self.assertEqual(ChangshaRoomValidator(**options, first_exchange_wait_seconds=seconds).first_exchange_wait_seconds, seconds)
            self.assertEqual(normalize_config({"first_exchange_wait_seconds": seconds}, SUB_RULE)["first_exchange_wait_seconds"], seconds)
        for invalid in (-1, 3, True, 1.5, "1", None):
            with self.subTest(value=invalid), self.assertRaises(ValueError):
                ChangshaRoomValidator(**options, first_exchange_wait_seconds=invalid)

    async def test_zero_skips_choice_window_and_enters_selection_after_deal_dice(self):
        state = live_state()
        state.first_exchange_wait_seconds = 0
        flow = state.exchange_six
        before = [player.remaining_time for player in state.player_list]
        helper = choice_cases.ExchangeChoiceTests()
        task = asyncio.create_task(flow.opening())
        try:
            await helper.wait_phase(state, "exchange", round_number=1)
            for seat in range(4):
                packets = state.game_server.user_id_to_connection[100 + seat].websocket.messages
                self.assertEqual(len(packets), 2)
                self.assertEqual(packets[0]["type"], "gamestate/changsha/exchange_six_event")
                self.assertEqual(packets[0]["exchange_six_event"]["event"], "deal_dice")
                self.assertEqual(packets[1]["type"], "gamestate/changsha/ask_other_action")
                self.assertEqual(packets[1]["ask_other_action_info"]["exchange_six_info"]["phase"], "exchange")
            self.assertEqual(state.server_action_tick, 1)
            self.assertFalse(await flow.submit(0, NO_EXCHANGE_ACTION, action_tick=state.server_action_tick))
            self.assertEqual(before, [player.remaining_time for player in state.player_list])
            ticks = state.game_record["game_round"]["round_index_1"]["action_ticks"]
            self.assertIn(["changsha_exchange_choice_start", 0, 0], ticks)
            self.assertIn(["changsha_exchange_decision", 0, -1, "changsha_begin_exchange"], ticks)
        finally:
            task.cancel()
            await asyncio.gather(task, return_exceptions=True)

    async def test_first_window_uses_selected_budget_and_reconnect_keeps_deadline(self):
        helper = choice_cases.ExchangeChoiceTests()
        for seconds in (1, 2):
            state = live_state()
            state.first_exchange_wait_seconds = seconds
            flow = state.exchange_six
            task = asyncio.create_task(flow.choose_exchange())
            try:
                await helper.wait_phase(state, "exchange_start_choice")
                tick = state.server_action_tick
                with patch("server.gamestate.game_changsha.exchange_six.get_ask_elapsed", return_value=seconds - .25):
                    await flow.send_pending_ask(100, 0)
                    packet = state.game_server.user_id_to_connection[100].websocket.messages[-1]
                    self.assertEqual(packet["type"], "gamestate/changsha/ask_other_action")
                    self.assertEqual(packet["ask_other_action_info"]["remaining_time"], 1)
                    self.assertEqual(packet["ask_other_action_info"]["exchange_six_info"]["exchange_choice_seconds"], seconds)
                with patch("server.gamestate.game_changsha.exchange_six.get_ask_elapsed", return_value=seconds):
                    self.assertFalse(await flow.submit(0, NO_EXCHANGE_ACTION, action_tick=tick))
                with patch("server.gamestate.game_changsha.exchange_six.get_ask_elapsed", return_value=seconds - .1):
                    await helper.action(state, 2, NO_EXCHANGE_ACTION)
                self.assertFalse(await asyncio.wait_for(task, 1))
                self.assertEqual(flow.exchange_choice["seat"], 2)
            finally:
                task.cancel()
                await asyncio.gather(task, return_exceptions=True)

    async def test_repeat_window_stays_two_seconds_even_when_first_is_zero(self):
        state = live_state()
        state.first_exchange_wait_seconds = 0
        helper = choice_cases.ExchangeChoiceTests()
        await helper.finish_first_exchange(state)
        flow = state.exchange_six
        task = asyncio.create_task(flow.choose_exchange(after_first=True))
        try:
            await helper.wait_phase(state, "exchange_repeat_choice")
            pkt = flow.stage_packet(0)
            self.assertEqual(pkt.type, "gamestate/changsha/ask_other_action")
            self.assertEqual(pkt.ask_other_action_info.remaining_time, 2)
            self.assertEqual(pkt.ask_other_action_info.exchange_six_info["exchange_choice_seconds"], 2)
            with patch("server.gamestate.game_changsha.exchange_six.get_ask_elapsed", return_value=1.8):
                await helper.action(state, 1, NO_EXCHANGE_ACTION)
            self.assertFalse(await asyncio.wait_for(task, 1))
        finally:
            task.cancel()
            await asyncio.gather(task, return_exceptions=True)

    async def test_created_room_and_game_state_keep_zero_one_two(self):
        for seconds in (0, 1, 2):
            server = SimpleNamespace(players={"conn": SimpleNamespace(user_id=100001, username="host", current_room_id=None)},
                match_manager=None, db_manager=SimpleNamespace(get_user_settings=lambda uid: {"username": "host"}),
                gamestate_manager=SimpleNamespace(is_user_in_active_game=lambda uid: False))
            manager = RoomManager(server)
            manager._broadcast_room_info = AsyncMock()
            result = await manager.create_Changsha_room("conn", "首轮不换", 1, "", 20, 5, False,
                sub_rule=SUB_RULE, first_exchange_wait_seconds=seconds,
                early_birds_enabled=seconds == 1, big_hu_points_enabled=seconds == 2)
            self.assertTrue(result.success, result.message)
            self.assertEqual(result.room_info["first_exchange_wait_seconds"], seconds)
            room = {**result.room_info, "player_list": [100, 101, 102, 103]}
            state = ChangshaGameState(server, room, None, None, "wait-room")
            self.assertEqual(state.first_exchange_wait_seconds, seconds)
            self.assertEqual(state.early_birds_enabled, seconds == 1)
            self.assertEqual(state.big_hu_points_enabled, seconds == 2)

    async def test_admin_room_keeps_zero_and_rejects_out_of_range(self):
        for seconds in (0, 1, 2, 3):
            manager = RoomManager(SimpleNamespace(match_manager=None))
            result = await manager.create_empty_event_room("", "changsha", dict(room_name="首轮不换",
                sub_rule=SUB_RULE, game_round=1, first_exchange_wait_seconds=seconds), broadcast=False)
            self.assertEqual(result.success, seconds != 3)
            if result.success:
                self.assertEqual(next(iter(manager.rooms.values()))["first_exchange_wait_seconds"], seconds)

    async def test_room_router_passes_zero_and_missing_value_defaults_to_two(self):
        from ...room.room_router import handle_create_Changsha_room
        from ...response import Response
        for value in (None, 0, 1, 2):
            server = SimpleNamespace(players={}, create_Changsha_room=AsyncMock(return_value=Response(
                type="room/create_room_done", success=True, message="created")))
            socket = SimpleNamespace(send_json=AsyncMock())
            message = dict(roomname="首轮不换", gameround=1, password="", roundTimerValue=20, stepTimerValue=5, tips=False)
            if value is not None:
                message["first_exchange_wait_seconds"] = value
                message["early_birds_enabled"] = value == 1
                message["big_hu_points_enabled"] = value == 2
            await handle_create_Changsha_room(server, "conn", message, socket)
            self.assertEqual(server.create_Changsha_room.call_args.kwargs["early_birds_enabled"], value == 1)
            self.assertEqual(server.create_Changsha_room.call_args.kwargs["big_hu_points_enabled"], value == 2)
            self.assertEqual(server.create_Changsha_room.call_args.kwargs["first_exchange_wait_seconds"],
                             2 if value is None else value)
