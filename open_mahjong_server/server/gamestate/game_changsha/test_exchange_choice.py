"""全桌换牌决定通过真实询问阶段和get_action验证。"""
import asyncio
import time
from collections import Counter
import unittest
from unittest.mock import AsyncMock, patch

from .exchange_six import ExchangeSixFlow, EXCHANGE_ACTION, NO_EXCHANGE_ACTION, REPEAT_EXCHANGE_ACTION
from .test_exchange_six import make_state
from ..public.ai.get_action import get_action
from .broadcast import reconnected_send_pending_ask, _build_game_start_payload_for_viewer


def live_state(bot_seats=()):
    state = make_state(bot_seats)
    del state.exchange_six.choose_exchange
    del state.exchange_six.show_deal_dice
    return state


class ExchangeChoiceTests(unittest.IsolatedAsyncioTestCase):
    async def test_real_reconnect_receipt(self):
        state = live_state()
        flow = state.exchange_six
        flow.phase = "exchange_repeat_choice"
        flow.source_offset = 2
        flow.submissions = {2: [11,11,12,13,14,15]}
        state.room_id = 123
        await state.player_reconnect(100)
        messages = state.game_server.user_id_to_connection[100].websocket.messages
        info = next(m["game_info"] for m in messages if m.get("game_info"))
        self.assertEqual(info["exchange_six_info"]["received_tiles"], flow.submissions[2])

    def test_repeat_receipt_restored_only_for_owner_until_decision(self):
        flow = live_state().exchange_six
        flow.phase = "exchange_repeat_choice"
        flow.source_offset = 2
        flow.submissions = {2: [11, 11, 12, 13, 14, 15]}
        self.assertEqual(flow.restore_payload(0)["received_tiles"], flow.submissions[2])
        self.assertNotIn("received_tiles", flow.restore_payload(0, private_notices=False))
        flow.exchange_choice = {"seat": 3, "action": NO_EXCHANGE_ACTION}
        self.assertNotIn("received_tiles", flow.restore_payload(0))

    async def test_incoming_tiles_are_private_in_the_committed_exchange_snapshot(self):
        for dice, offset in (([1, 2], 2), ([2, 2], 3), ([3, 3], 1)):
            state = live_state()
            flow = state.exchange_six
            state.send_to_realtime_spectators = AsyncMock()
            with patch("server.gamestate.game_changsha.exchange_six.get_ask_elapsed", return_value=100):
                await flow.exchange(dice=dice)
            spec_commits = [call.args[1].exchange_six_event for call in state.send_to_realtime_spectators.await_args_list
                            if call.args[1].type == "gamestate/changsha/exchange_six_event"
                            and call.args[1].exchange_six_event["event"] == "exchange_commit"]
            self.assertEqual(len(spec_commits), 4)
            for ev in spec_commits:
                self.assertNotIn("received_tiles", ev)
            for seat in range(4):
                messages = state.game_server.user_id_to_connection[100 + seat].websocket.messages
                events = [m["exchange_six_event"] for m in messages if m.get("type") == "gamestate/changsha/exchange_six_event"]
                roll = next(e for e in events if e["event"] == "exchange_roll")
                received = next(e for e in events if e["event"] == "exchange_commit")
                self.assertNotIn("received_tiles", roll)
                self.assertEqual(received["received_tiles"], flow.submissions[(seat + offset) % 4])
                self.assertEqual(received["hand_tiles"], state.player_list[seat].hand_tiles)
                restored_game = _build_game_start_payload_for_viewer(state, seat)
                self.assertEqual(restored_game["players_info"][seat]["hand_tiles"], received["hand_tiles"])
                self.assertNotIn("received_tiles", restored_game["exchange_six_info"])
                before_count = len(messages)
                await reconnected_send_pending_ask(state, 100 + seat)
                self.assertEqual(len(messages), before_count)

    async def test_deal_result_goes_straight_to_choice_without_any_acknowledgment(self):
        state = live_state()
        flow = state.exchange_six
        banks = [player.remaining_time for player in state.player_list]
        task = asyncio.create_task(flow.opening())
        try:
            await self.wait_phase(state, "exchange_start_choice")
            for seat in range(4):
                messages = state.game_server.user_id_to_connection[100 + seat].websocket.messages
                deal, choice = messages[:2]
                self.assertEqual(deal["type"], "gamestate/changsha/exchange_six_event")
                self.assertEqual(deal["exchange_six_event"]["event"], "deal_dice")
                self.assertEqual(choice["type"], "gamestate/changsha/ask_other_action")
                self.assertEqual(choice["ask_other_action_info"]["exchange_six_info"]["phase"], "exchange_start_choice")
                self.assertEqual(choice["ask_other_action_info"]["remaining_time"], 2)
            with patch("server.gamestate.game_changsha.exchange_six.get_ask_elapsed", return_value=1.8):
                await self.action(state, 0, NO_EXCHANGE_ACTION)
            await self.wait_phase(state, "declarations")
            self.assertEqual(flow.completed_exchange_rounds, 0)
            self.assertEqual([player.remaining_time for player in state.player_list], banks)
        finally:
            task.cancel()
            await asyncio.gather(task, return_exceptions=True)

    async def test_fast_first_response_during_broadcast_still_delivers_all_four_buttons(self):
        state = live_state()
        flow = state.exchange_six
        socket = state.game_server.user_id_to_connection[100].websocket
        original_send = socket.send_json
        async def first_viewer(message):
            await original_send(message)
            if (message.get("type") == "gamestate/changsha/ask_other_action"
                    and message.get("ask_other_action_info", {}).get("exchange_six_info", {}).get("phase") == "exchange_start_choice"):
                await self.action(state, 0, NO_EXCHANGE_ACTION)
        socket.send_json = first_viewer
        self.assertFalse(await asyncio.wait_for(flow.choose_exchange(), 1))
        self.assertEqual(flow.exchange_choice["seat"], 0)
        for seat in range(4):
            message = state.game_server.user_id_to_connection[100 + seat].websocket.messages[0]
            self.assertEqual(message["type"], "gamestate/changsha/ask_other_action")
            self.assertEqual(message["ask_other_action_info"]["action_list"], [NO_EXCHANGE_ACTION])

    async def test_real_initial_choice_timeout_is_two_seconds(self):
        state = live_state()
        started = time.monotonic()
        self.assertTrue(await state.exchange_six.choose_exchange())
        elapsed = time.monotonic() - started
        self.assertGreaterEqual(elapsed, 1.95)
        self.assertLess(elapsed, 3.0)

    async def wait_phase(self, state, phase, *, round_number=None):
        for _ in range(1000):
            flow = state.exchange_six
            if flow.phase == phase and state.waiting_players_list and (round_number is None or flow.exchange_round == round_number):
                return
            await asyncio.sleep(.001)
        self.fail(f"未进入生产阶段{phase}，当前{state.exchange_six.phase}")

    async def action(self, state, seat, action, *, tick=None, selected=None):
        await get_action(state, f"conn-{seat}", action, False, 0, 0, 0,
                         action_tick=state.server_action_tick if tick is None else tick, selected_tiles=selected)

    async def finish_first_exchange(self, state):
        with patch("server.gamestate.game_changsha.exchange_six.get_ask_elapsed", return_value=100):
            await state.exchange_six.exchange()

    async def test_first_effective_request_wins_even_when_seat_order_is_reversed(self):
        for first_action in (NO_EXCHANGE_ACTION, REPEAT_EXCHANGE_ACTION):
            state = live_state()
            flow = state.exchange_six
            await self.finish_first_exchange(state)
            task = asyncio.create_task(flow.choose_exchange(after_first=True))
            await self.wait_phase(state, "exchange_repeat_choice")
            initial_time = [player.remaining_time for player in state.player_list]
            await self.action(state, 3, first_action)
            self.assertEqual(flow.stage_packet(0).ask_other_action_info.action_list, [])
            await self.action(state, 0, REPEAT_EXCHANGE_ACTION if first_action == NO_EXCHANGE_ACTION else NO_EXCHANGE_ACTION)
            # 首次收件已在窗口内通过，之后调度延迟不能让截止判定覆盖它。
            with patch("server.gamestate.game_changsha.exchange_six.get_ask_elapsed", return_value=100):
                result = await asyncio.wait_for(task, 1)
            self.assertEqual(result, first_action == REPEAT_EXCHANGE_ACTION)
            self.assertEqual(flow.exchange_choice, {"seat": 3, "action": first_action, "round": 1})
            self.assertEqual([player.remaining_time for player in state.player_list], initial_time)
            self.assertFalse(state.waiting_players_list)
            self.assertTrue(all(not choices for choices in state.action_dict.values()))

    async def test_reconnect_countdown_expired_and_old_tick_requests_cannot_decide(self):
        state = live_state()
        flow = state.exchange_six
        task = asyncio.create_task(flow.choose_exchange())
        await self.wait_phase(state, "exchange_start_choice")
        tick = state.server_action_tick
        pkt0 = flow.stage_packet(0)
        self.assertEqual(pkt0.type, "gamestate/changsha/ask_other_action")
        self.assertEqual(pkt0.ask_other_action_info.remaining_time, 2)
        self.assertEqual(pkt0.ask_other_action_info.step_remaining, 0)
        await self.action(state, 2, NO_EXCHANGE_ACTION, tick=tick - 1)
        self.assertIsNone(flow.exchange_choice)
        with patch("server.gamestate.game_changsha.exchange_six.get_ask_elapsed", return_value=1.25):
            await reconnected_send_pending_ask(state, 100)
            packet = state.game_server.user_id_to_connection[100].websocket.messages[-1]
            self.assertEqual(packet["type"], "gamestate/changsha/ask_other_action")
            self.assertEqual(packet["ask_other_action_info"]["remaining_time"], 1)
            self.assertEqual(packet["ask_other_action_info"]["action_tick"], tick)
        with patch("server.gamestate.game_changsha.exchange_six.get_ask_elapsed", return_value=2):
            await self.action(state, 3, NO_EXCHANGE_ACTION)
            self.assertTrue(await asyncio.wait_for(task, 1.5))
        self.assertIsNone(flow.exchange_choice["seat"])
        self.assertEqual(flow.exchange_choice["action"], "changsha_begin_exchange")
        await self.action(state, 0, NO_EXCHANGE_ACTION, tick=tick)
        self.assertEqual(flow.exchange_choice["action"], "changsha_begin_exchange")

    async def test_timeout_defaults_initial_yes_repeat_no_without_spending_round_time(self):
        for after_first, expected in ((False, True), (True, False)):
            state = live_state((0, 1, 2, 3))
            flow = state.exchange_six
            if after_first:
                await self.finish_first_exchange(state)
            before = [player.remaining_time for player in state.player_list]
            with patch("server.gamestate.game_changsha.exchange_six.get_ask_elapsed", return_value=100):
                self.assertEqual(await flow.choose_exchange(after_first=after_first), expected)
            self.assertEqual([player.remaining_time for player in state.player_list], before)
            self.assertIsNone(flow.exchange_choice["seat"])

    async def test_bot_and_offline_players_do_not_preempt_human_choice(self):
        state = live_state((0, 2))
        state.player_list[3].tag_list.append("offline")
        flow = state.exchange_six
        task = asyncio.create_task(flow.choose_exchange())
        await self.wait_phase(state, "exchange_start_choice")
        await asyncio.sleep(.02)
        self.assertFalse(task.done())
        self.assertIsNone(flow.exchange_choice)
        await self.action(state, 1, NO_EXCHANGE_ACTION)
        self.assertFalse(await asyncio.wait_for(task, 1))
        self.assertEqual(flow.exchange_choice["seat"], 1)

    async def test_initial_skip_keeps_every_hand_and_enters_four_joy_then_declarations(self):
        state = live_state()
        flow = state.exchange_six
        original = [list(player.hand_tiles) for player in state.player_list]
        observations = []
        async def four_joy(seat, tiles):
            observations.append((seat, flow.completed_exchange_rounds, flow.exchange_closed))
        with patch.object(flow, "four_joy", side_effect=four_joy):
            task = asyncio.create_task(flow.opening())
            await self.wait_phase(state, "exchange_start_choice")
            await self.action(state, 2, NO_EXCHANGE_ACTION)
            await self.wait_phase(state, "declarations")
            for seat in range(4):
                await self.action(state, seat, "pass")
            await asyncio.wait_for(task, 1)
        self.assertEqual([player.hand_tiles for player in state.player_list], original)
        self.assertEqual(flow.completed_exchange_rounds, 0)
        self.assertEqual(observations, [(seat, 0, True) for seat in range(4)])
        self.assertTrue(flow.opening_done)
        ticks = state.game_record["game_round"]["round_index_1"]["action_ticks"]
        self.assertFalse(any(tick[0] == "changsha_exchange_six" for tick in ticks))
        self.assertIn(["changsha_exchange_decision", 0, 2, NO_EXCHANGE_ACTION], ticks)
        self.assertIn(["changsha_exchange_choice_start", 0, 2], ticks)

    async def test_first_hand_must_be_received_before_second_choice_and_two_rounds_are_atomic(self):
        for repeat_action in (REPEAT_EXCHANGE_ACTION, NO_EXCHANGE_ACTION, None):
            state = live_state()
            flow = state.exchange_six
            original_pool = Counter(tile for player in state.player_list for tile in player.hand_tiles)
            captured = []
            async def four_joy(seat, tiles):
                captured.append(flow.completed_exchange_rounds)
            # 只加速自愿窗口的超时，选牌仍由真实get_action推进。
            def elapsed(game, seat):
                return 100 if flow.phase == "exchange_start_choice" or (flow.phase == "exchange_repeat_choice" and repeat_action is None) else 0
            with patch("server.gamestate.game_changsha.exchange_six.get_ask_elapsed", side_effect=elapsed), \
                 patch.object(flow, "four_joy", side_effect=four_joy):
                task = asyncio.create_task(flow.opening())
                await self.wait_phase(state, "exchange", round_number=1)
                first_tick = state.server_action_tick
                for seat in range(4):
                    await self.action(state, seat, EXCHANGE_ACTION, selected=flow.default_selection(seat))
                if repeat_action is not None:
                    await self.wait_phase(state, "exchange_repeat_choice")
                else:
                    await self.wait_phase(state, "declarations")
                first_hands = [list(player.hand_tiles) for player in state.player_list]
                self.assertEqual(flow.completed_exchange_rounds, 1)
                messages = state.game_server.user_id_to_connection[100].websocket.messages
                seq = []
                for m in messages:
                    if m.get("type") == "gamestate/changsha/exchange_six_event":
                        seq.append(m["exchange_six_event"]["event"])
                    elif m.get("type") == "gamestate/changsha/ask_other_action":
                        seq.append(m["ask_other_action_info"]["exchange_six_info"]["phase"])
                self.assertEqual(seq[seq.index("exchange_roll"):][:3],
                                 ["exchange_roll", "exchange_commit", "exchange_repeat_choice"])
                if repeat_action is not None:
                    for seat in range(4):
                        pkt = flow.stage_packet(seat)
                        self.assertEqual(pkt.type, "gamestate/changsha/ask_other_action")
                        self.assertEqual(state.player_list[seat].hand_tiles, first_hands[seat])
                        self.assertEqual(pkt.ask_other_action_info.remaining_time, 2)
                    await self.action(state, 3, repeat_action)
                expected_rounds = 2 if repeat_action == REPEAT_EXCHANGE_ACTION else 1
                if expected_rounds == 2:
                    await self.wait_phase(state, "exchange", round_number=2)
                    pkt0 = flow.stage_packet(0)
                    self.assertEqual(pkt0.type, "gamestate/changsha/ask_other_action")
                    self.assertEqual(pkt0.ask_other_action_info.remaining_time, state.exchange_selection_seconds)
                    self.assertEqual(flow.restore_payload(0)["dice"], [])
                    await self.action(state, 0, EXCHANGE_ACTION, tick=first_tick, selected=flow.default_selection(0))
                    self.assertNotIn(0, flow.submissions)
                    for seat in range(4):
                        await self.action(state, seat, EXCHANGE_ACTION, selected=flow.default_selection(seat))
                await self.wait_phase(state, "declarations")
                for seat in range(4):
                    await self.action(state, seat, "pass")
                await asyncio.wait_for(task, 1)
            self.assertEqual(flow.completed_exchange_rounds, expected_rounds)
            self.assertEqual(captured, [expected_rounds] * 4)
            self.assertEqual(Counter(tile for player in state.player_list for tile in player.hand_tiles), original_pool)
            self.assertEqual([len(player.hand_tiles) for player in state.player_list], [14,13,13,13])
            with self.assertRaises(ValueError):
                await flow.exchange(dice=[1,2])
            ticks = state.game_record["game_round"]["round_index_1"]["action_ticks"]
            self.assertEqual(sum(tick[0] == "changsha_exchange_six" for tick in ticks), expected_rounds)
            self.assertEqual(sum(tick[0] == "changsha_exchange_decision" for tick in ticks), 2)

    async def test_cancel_clears_choice_window_and_reset_forgets_previous_winner(self):
        state = live_state()
        flow = state.exchange_six
        task = asyncio.create_task(flow.choose_exchange())
        await self.wait_phase(state, "exchange_start_choice")
        task.cancel()
        with self.assertRaises(asyncio.CancelledError):
            await task
        self.assertFalse(state.waiting_players_list)
        self.assertTrue(all(not actions for actions in state.action_dict.values()))
        task = asyncio.create_task(flow.choose_exchange())
        await self.wait_phase(state, "exchange_start_choice")
        await self.action(state, 1, NO_EXCHANGE_ACTION)
        self.assertFalse(await task)
        flow.reset()
        self.assertIsNone(flow.exchange_choice)
