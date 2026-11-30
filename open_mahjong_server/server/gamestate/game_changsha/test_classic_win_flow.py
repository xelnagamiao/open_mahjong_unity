import asyncio
from types import SimpleNamespace
import unittest
from unittest.mock import AsyncMock, patch

from server.game_calculation.game_calculation_service import GameCalculationService
from server.gamestate.public.ai.get_action import get_action, get_ai_action
from server.gamestate.public.ai.pacing import configure_bot_pacing
from server.gamestate.public.outbound_pipe import drain_viewer

from .action_check import check_action_hand_action
from .ChangshaGameState import ChangshaGameState
from .test_exchange_six import FakeSocket


WAIT_HANDS = {
    0: [18, 18, 11, 12, 13, 22, 23, 24, 36, 37, 38, 31, 32],
    2: [12, 12, 12, 13, 14, 21, 22, 23, 24, 25, 26, 31, 32],
    3: [15, 15, 16, 17, 18, 24, 25, 26, 27, 28, 29, 31, 32],
}


class ClassicWinFlowTests(unittest.IsolatedAsyncioTestCase):
    def make_state(self, *, bot_seats=()):
        ids = [2 if seat in bot_seats else 100 + seat for seat in range(4)]
        connections = {uid: SimpleNamespace(user_id=uid, websocket=FakeSocket()) for uid in ids if uid >= 10}
        server = SimpleNamespace(user_id_to_connection=connections,
                                 players={f"conn-{seat}": connections[uid] for seat, uid in enumerate(ids) if uid >= 10})
        config = {"player_list": ids, "round_timer": 10, "step_timer": 2, "room_id": 1,
                  "tips": False, "game_round": 1, "room_rule": "changsha", "room_type": "custom",
                  "sub_rule": "changsha/classic_double_bird", "allow_spectator": False,
                  "claim_protection": False, "bot_speed": "instant"}
        state = ChangshaGameState(server, config, GameCalculationService(), None, "test-game")
        configure_bot_pacing(state, config)
        state.game_record = {"game_round": {"round_index_1": {"action_ticks": []}}}
        state.tactical_pre_grace_delay = 0
        state._reset_changsha_round_state()
        state.current_player_index = 1
        state.tiles_list = [11, 12, 13, 14]
        for seat, player in enumerate(state.player_list):
            player.original_player_index = player.player_index = seat
            player.hand_tiles = []
        for seat in (2, 3):
            state.player_list[seat].hand_tiles = list(WAIT_HANDS[seat])
        return state

    async def submit(self, state, seat, action, *, tile=None):
        await get_action(state, f"conn-{seat}", action, tile is not None, tile, 13, None,
                         action_tick=state.server_action_tick)

    async def cut(self, state):
        player = state.player_list[1]
        player.hand_tiles = WAIT_HANDS[0] + [33]
        player.has_draw_slot = True
        state.game_status = "waiting_hand_action"
        state.action_dict = check_action_hand_action(state, 1)
        await state.broadcast_ask_hand_action()
        await self.submit(state, 1, "cut", tile=33)
        await state.wait_action()
        await state.broadcast_ask_other_action()
        self.assertIn("hu_first", state.action_dict[2])
        self.assertIn("hu_second", state.action_dict[3])

    async def take_sea_bottom(self, state, *, taker=2):
        state.current_player_index = (taker - 1) % 4
        state.tiles_list = [33]
        state.sea_bottom_candidates = state._sea_bottom_waiting_candidates()
        self.assertTrue(state._prepare_next_sea_bottom_choice())
        self.assertEqual(state.current_player_index, taker)
        await state.broadcast_ask_hand_action()
        if state.player_list[taker].user_id >= 10:
            await self.submit(state, taker, "sea_bottom")
        await asyncio.wait_for(state.wait_action(), 2)
        self.assertEqual(state.action_dict[taker], ["hu_self", "pass"])
        await state.broadcast_ask_hand_action()

    async def settle(self, state):
        with patch("server.gamestate.game_changsha.ChangshaGameState.asyncio.sleep", new=AsyncMock()):
            await state._settle_discard_multi_ron({seat: 0 for seat in range(4)})
        await drain_viewer(state, 1)
        messages = state.game_server.user_id_to_connection[101].websocket.messages
        return [m["show_result_info"] for m in messages if m["type"] == "gamestate/changsha/show_result"]

    async def test_discard_keeps_both_ron_requests_in_either_order(self):
        for order in ((2, 3), (3, 2)):
            with self.subTest(order=order):
                state = self.make_state()
                state.base_score_no_dealer = True
                state.small_hu_score = 2
                state.bird_count = 2
                state.dealer_bird = False
                for seat, player in enumerate(state.player_list):
                    player.original_player_index = (seat + 2) % 4
                await self.cut(state)
                task = asyncio.create_task(state.wait_action())
                actions = {2: "hu_first", 3: "hu_second"}
                await self.submit(state, order[0], actions[order[0]])
                for _ in range(30):
                    if not any(state.action_dict[order[0]]) or task.done():
                        break
                    await asyncio.sleep(0)
                await self.submit(state, order[1], actions[order[1]])
                await asyncio.wait_for(task, 2)
                self.assertEqual(state.hu_class, "discard_multi_ron")
                packets = await self.settle(state)
                self.assertEqual([p["hepai_player_index"] for p in packets], [2, 3])
                self.assertEqual([p["bird_tiles"] for p in packets], [[11, 12], [11, 12]])
                self.assertEqual([p["hu_score"] for p in packets], [4, 4])
                self.assertEqual([p["score_changes"][3] for p in packets], [-4, -4])
                self.assertEqual([p["next_status"] for p in packets], ["round_continue", "round_end_by_ready"])
                self.assertEqual([p["recycle_discard"] for p in packets], [False, True])
                self.assertTrue(all(p["multi_ron"] and p["ron_discarder_index"] == 1 for p in packets))
                self.assertEqual([p.score for p in state.player_list], [0, -8, 4, 4])
                ticks = state.game_record["game_round"]["round_index_1"]["action_ticks"]
                hu_ticks = [t for t in ticks if t[0] in actions.values()]
                self.assertEqual([t[1] for t in hu_ticks], [2, 3])
                self.assertEqual([t[4] for t in hu_ticks], [[0, -4, 4, 0], [0, -4, 0, 4]])
                state._advance_after_discard_multi_ron()
                self.assertEqual(state.player_list[0].original_player_index, 3)

    async def test_live_discard_timeout_records_pass_and_keeps_the_other_winner(self):
        state = self.make_state()
        await self.cut(state)
        await drain_viewer(state, 3)
        state._ask_delivered_at[3] -= 60
        await self.submit(state, 2, "hu_first")
        await asyncio.wait_for(state.wait_action(), 2)
        self.assertEqual(state.hu_class, "hu_first")
        self.assertEqual(state.player_passed_hu_base[3], 1)
        self.assertEqual(state.player_list[3].remaining_time, 0)
        self.assertEqual(state.player_list[3].hand_tiles, WAIT_HANDS[3])

    async def test_discard_uses_receipt_time_for_timely_and_late_requests(self):
        state = self.make_state()
        await self.cut(state)
        await drain_viewer(state, 2)
        await drain_viewer(state, 3)
        await self.submit(state, 2, "hu_first")
        # 两家的预算都在处理前用完；只有先到达的胡牌有效。
        state._ask_delivered_at[2] -= 60
        state._ask_delivered_at[3] -= 60
        await self.submit(state, 3, "hu_second")
        await asyncio.wait_for(state.wait_action(), 2)
        self.assertEqual(state.hu_class, "hu_first")
        self.assertEqual(state.player_passed_hu_base, {3: 1})

    async def test_tactical_recheck_keeps_first_ron_when_the_other_seat_joins(self):
        state = self.make_state()
        state.tactical_call = True
        await self.cut(state)
        await self.submit(state, 3, "pass")
        await self.submit(state, 2, "hu_first")
        original_tick = state.server_action_tick
        task = asyncio.create_task(state.wait_action())
        try:
            for _ in range(200):
                recheck = getattr(state, "_discard_tactical_recheck", None)
                if recheck is not None and recheck[1] is not None:
                    break
                await asyncio.sleep(0.001)
            self.assertEqual(state.action_dict[2], [])
            self.assertIn("hu_second", state.action_dict[3])
            recheck_tick, deadline = state._discard_tactical_recheck
            self.assertGreater(recheck_tick, original_tick)
            state._discard_tactical_recheck = (recheck_tick, deadline - 2)
            await state.player_reconnect(103)
            ask = state.game_server.user_id_to_connection[103].websocket.messages[-1]["ask_other_action_info"]
            self.assertTrue(ask["is_tactical_recheck"])
            self.assertEqual(ask["action_tick"], recheck_tick)
            self.assertEqual(ask["step_remaining"], 0)
            self.assertGreater(ask["remaining_time"], 0)
            self.assertLessEqual(ask["remaining_time"], state.tactical_grace_seconds - 2)
            self.assertEqual(ask["cut_tile"], 33)
            await self.submit(state, 3, "hu_second")
            await asyncio.wait_for(task, 2)
        finally:
            if not task.done():
                task.cancel()
                await asyncio.gather(task, return_exceptions=True)
        self.assertEqual(state.hu_class, "discard_multi_ron")
        self.assertEqual({event["winner"] for event in state.accepted_discard_ron_results}, {2, 3})

    async def test_tactical_late_force_pass_cannot_retract_recheck_ron(self):
        state = self.make_state()
        state.tactical_call = True
        state.player_list[0].hand_tiles = list(WAIT_HANDS[0])
        await self.cut(state)
        await self.submit(state, 0, "pass")
        await self.submit(state, 3, "pass")
        await self.submit(state, 2, "hu_first")
        task = asyncio.create_task(state.wait_action())
        try:
            for _ in range(200):
                if "hu_second" in state.action_dict[3] and "hu_first" not in state.action_dict[2]:
                    break
                await asyncio.sleep(0.001)
            await self.submit(state, 3, "hu_second")
            # 两条请求在等待循环消费胡牌之前先后到达。
            await self.submit(state, 3, "force_pass")
            await self.submit(state, 0, "force_pass")
            await asyncio.wait_for(task, 2)
        finally:
            if not task.done():
                task.cancel()
                await asyncio.gather(task, return_exceptions=True)
        self.assertEqual({event["winner"] for event in state.accepted_discard_ron_results}, {2, 3})

    async def test_tactical_duplicate_pass_cannot_retract_either_ron_after_a_meld(self):
        for via_ai in (False, True):
            with self.subTest(duplicate_via_ai=via_ai):
                await self.check_duplicate_pass(via_ai)

    async def check_duplicate_pass(self, via_ai):
        state = self.make_state()
        state.tactical_call = True
        state.tactical_grace_seconds = 0.15
        state.player_list[0].hand_tiles = [33, 33]
        await self.cut(state)
        await self.submit(state, 0, "peng")
        await self.submit(state, 2, "pass")
        await self.submit(state, 3, "pass")
        task = asyncio.create_task(state.wait_action())
        try:
            for _ in range(200):
                if getattr(state, "_discard_tactical_recheck", None) is not None:
                    break
                await asyncio.sleep(0.001)
            self.assertIn("hu_first", state.action_dict[2])
            self.assertIn("hu_second", state.action_dict[3])
            for seat, action in ((2, "hu_first"), (3, "hu_second")):
                await self.submit(state, seat, action)
                if via_ai:
                    await get_ai_action(state, seat, "pass", False, None, None, None)
                else:
                    await self.submit(state, seat, "pass")
            await asyncio.wait_for(task, 2)
        finally:
            if not task.done():
                task.cancel()
                await asyncio.gather(task, return_exceptions=True)
        self.assertEqual({event["winner"] for event in state.accepted_discard_ron_results}, {2, 3})

    async def test_tactical_recheck_rejects_a_bot_win_received_after_deadline(self):
        state = self.make_state()
        state.tactical_call = True
        state.tactical_grace_seconds = 0.2
        await self.cut(state)
        await self.submit(state, 3, "pass")
        await self.submit(state, 2, "hu_first")
        task = asyncio.create_task(state.wait_action())
        try:
            for _ in range(200):
                recheck = getattr(state, "_discard_tactical_recheck", None)
                if recheck is not None and recheck[1] is not None:
                    break
                await asyncio.sleep(0.001)
            self.assertIn("hu_second", state.action_dict[3])
            tick, deadline = state._discard_tactical_recheck
            state._discard_tactical_recheck = (tick, deadline - 1)
            await get_ai_action(state, 3, "hu_second", False, None, None, None)
            await asyncio.wait_for(task, 2)
        finally:
            if not task.done():
                task.cancel()
                await asyncio.gather(task, return_exceptions=True)
        self.assertEqual(state.hu_class, "hu_first")
        self.assertEqual(state.player_passed_hu_base[3], 1)

    async def test_sea_bottom_offers_self_win_and_restores_the_same_choice(self):
        state = self.make_state()
        await self.take_sea_bottom(state)
        self.assertEqual(state.player_list[2].hand_tiles, WAIT_HANDS[2])
        self.assertEqual(state.player_list[2].discard_tiles, [33])
        state._ask_delivered_at[2] -= 1
        await state.player_reconnect(102)
        socket = state.game_server.user_id_to_connection[102].websocket
        ask = socket.messages[-1]["ask_hand_action_info"]
        self.assertEqual(ask["action_list"], ["hu_self", "pass"])
        self.assertEqual(ask["action_tick"], state.server_action_tick)
        self.assertLess(ask["step_remaining"], state.step_time)
        await self.submit(state, 2, "hu_self")
        await state.wait_action()
        self.assertEqual(state.game_status, "END")
        self.assertEqual(state.hu_class, "hu_self")
        self.assertEqual(state.player_list[2].hand_tiles, WAIT_HANDS[2] + [33])
        self.assertEqual(state.game_record["game_round"]["round_index_1"]["action_ticks"],
                         [["reset", 2], ["d", 33]])

    async def test_passing_or_timing_out_on_sea_bottom_allows_both_other_winners(self):
        for timeout in (False, True):
            with self.subTest(timeout=timeout):
                state = self.make_state(bot_seats=(3,))
                state.player_list[0].hand_tiles = list(WAIT_HANDS[0])
                await self.take_sea_bottom(state)
                if timeout:
                    state._ask_delivered_at[2] -= 60
                    await self.submit(state, 2, "hu_self")
                else:
                    await self.submit(state, 2, "pass")
                await state.wait_action()
                self.assertEqual(state.game_status, "waiting_action_after_cut")
                self.assertEqual(state.current_claim_cut_tile, 33)
                self.assertEqual(state.player_list[2].hand_tiles, WAIT_HANDS[2])
                ticks = state.game_record["game_round"]["round_index_1"]["action_ticks"]
                self.assertEqual([tick[0] for tick in ticks], ["reset", "d", "c"])
                self.assertEqual(state.action_dict, {0: ["hu_second", "pass"], 1: [], 2: [], 3: ["hu_first", "pass"]})
                await state.broadcast_ask_other_action()
                await state.player_reconnect(100)
                ask = state.game_server.user_id_to_connection[100].websocket.messages[-1]["ask_other_action_info"]
                self.assertEqual(ask["cut_tile"], 33)
                await self.submit(state, 0, "hu_second")
                await asyncio.wait_for(state.wait_action(), 2)
                self.assertEqual(state.hu_class, "discard_multi_ron")
                self.assertEqual(state.player_list[0].hand_tiles, WAIT_HANDS[0] + [33])
                self.assertEqual(state.player_list[3].hand_tiles, WAIT_HANDS[3] + [33])
                state.bird_count = 1
                packets = await self.settle(state)
                self.assertEqual([p["hepai_player_index"] for p in packets], [3, 0])
                self.assertEqual([p["bird_tiles"] for p in packets], [[33], [33]])
                self.assertTrue(all("海底" in p["hu_fan"] for p in packets))

    async def test_smart_bot_accepts_sea_bottom_self_win(self):
        state = self.make_state(bot_seats=(2,))
        await self.take_sea_bottom(state)
        await asyncio.wait_for(state.wait_action(), 2)
        self.assertEqual(state.hu_class, "hu_self")
