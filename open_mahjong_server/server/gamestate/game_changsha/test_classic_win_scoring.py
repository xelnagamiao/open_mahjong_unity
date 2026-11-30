import unittest
from unittest.mock import patch

from server.game_calculation.game_calculation_service import GameCalculationService
from server.gamestate.public.ai.get_action import get_action
from server.gamestate.public.outbound_pipe import drain_viewer

from .action_check import check_action_after_cut, check_action_hand_action
from .broadcast import reconnected_send_pending_ask
from .test_changsha_dice_kong import make_batch_state


MIXED_WAIT = [13, 14, 15, 17, 17, 17, 18, 23, 24, 25, 25, 26, 27]


class ClassicWinScoringTests(unittest.IsolatedAsyncioTestCase):
    def make_state(self, hand):
        state = make_batch_state(hand=hand)
        state.calculation_service = GameCalculationService()
        state.small_hu_self_draw_only = False
        return state

    async def submit(self, state, seat, action, *, target=None):
        await get_action(state, f"conn-{seat}", action, False, None, None, target,
                         action_tick=state.server_action_tick)
        await state.wait_action()

    def test_only_hand_patterns_can_relax_the_jiang_pair(self):
        calculation = GameCalculationService()
        non_jiang = [11, 11, 12, 13, 14, 21, 22, 23, 24, 25, 26, 31, 32, 33]
        valid_jiang = [12, 12, 12, 13, 14, 21, 22, 23, 24, 25, 26, 31, 32, 33]
        flush = [11, 11, 12, 13, 14, 12, 13, 14, 15, 16, 17, 17, 18, 19]
        for way in ("天胡", "地胡", "海底", "杠上开花", "杠上炮", "抢杠胡"):
            with self.subTest(way=way):
                self.assertEqual(calculation.Changsha_hepai_check(non_jiang, [], [way], 33), (0, []))
                self.assertEqual(calculation.Changsha_hepai_check(valid_jiang, [], [way], 33), (6, [way]))
                self.assertEqual(calculation.Changsha_hepai_check(flush, [], [way], 19), (12, ["清一色", way]))
        self.assertNotIn(33, calculation.Changsha_tingpai_check(non_jiang[:-1], []))
        self.assertIn(33, calculation.Changsha_tingpai_check(valid_jiang[:-1], []))
        self.assertIn(19, calculation.Changsha_tingpai_check(flush[:-1], []))

    async def test_sea_bottom_does_not_supply_a_missing_jiang_pair(self):
        state = self.make_state(MIXED_WAIT)
        state.player_list[0].hand_tiles = []
        state.player_list[1].hand_tiles = list(MIXED_WAIT)
        state.tiles_list = [19]
        state.sea_bottom_candidates = state._sea_bottom_waiting_candidates()
        self.assertTrue(state._prepare_next_sea_bottom_choice())
        self.assertEqual(state.current_player_index, 1)
        self.assertEqual(state.player_list[1].waiting_tiles, {18})
        await state.broadcast_ask_hand_action()
        await self.submit(state, 1, "sea_bottom")
        self.assertNotIn("hu_self", state.result_dict)
        self.assertEqual(state.game_status, "END")
        self.assertEqual(state.player_list[1].discard_tiles, [19])

    async def test_open_kong_checks_jiang_pair_for_both_self_draw_and_ron(self):
        hand = [39] * 4 + [14, 15, 16, 23, 24, 25, 32, 33, 33, 33]
        cases = (
            ([31, 19], "waiting_action_after_cut", None, None),
            ([32, 19], "waiting_gang_replacement_self_hu", ["杠上开花"], None),
            ([31, 18], "waiting_gang_replacement_ron", None, ["杠上炮"]),
        )
        for tiles, phase, self_fans, claim_fans in cases:
            with self.subTest(tiles=tiles):
                state = self.make_state(hand)
                state.tiles_list[8:10] = tiles
                state.player_list[1].hand_tiles = list(MIXED_WAIT)
                state.action_dict = check_action_hand_action(state, 0)
                await state.broadcast_ask_hand_action()
                with patch("server.gamestate.game_changsha.ChangshaGameState.roll_open_kong_dice",
                           return_value=[5, 6]):
                    await self.submit(state, 0, "angang", target=39)
                await state.deal_gang_replacements()
                self.assertEqual(state.game_status, phase)
                self.assertEqual(state.result_dict.get("hu_self", (0, None))[1], self_fans)
                claims = state.pending_gang_replacement_ron_results.get(1, [])
                self.assertEqual([result["result"][1] for result in claims], [claim_fans] if claim_fans else [])

    async def test_concealed_buzhang_keeps_small_self_draw_and_plain_discard(self):
        hand = [17] * 4 + [12, 12, 21, 22, 23, 24, 25, 26, 31, 32]
        state = self.make_state(hand)
        state.tiles_list = [29, 33, 39]
        state.action_dict = check_action_hand_action(state, 0)
        await state.broadcast_ask_hand_action()
        await self.submit(state, 0, "buzhang", target=17)
        await state.deal_gang_replacements()

        self.assertIn("hu_self", state.action_dict[0])
        self.assertEqual(state.result_dict["hu_self"], (1, ["小胡"]))
        state.player_list[1].hand_tiles = [12, 12, 12, 13, 14, 21, 22, 23, 24, 25, 26, 31, 32]
        self.assertIn("hu_first", check_action_after_cut(state, 33)[1])
        self.assertEqual(state.result_dict["hu_first"], (1, ["小胡"]))

    async def test_robbing_buzhang_and_formal_kong_preserves_eligibility_and_actual_fans(self):
        hand = [12, 12, 21, 22, 23, 24, 25, 26, 35, 36, 33]
        for action, fans in (("buzhang", ["小胡"]), ("jiagang", ["抢杠胡"])):
            with self.subTest(action=action):
                state = self.make_state(hand)
                state.tiles_list = [11, 14, 18, 19, 29, 39]
                player = state.player_list[0]
                player.combination_tiles = ["k33"]
                player.combination_mask = [[1, 33, 0, 33, 0, 33]]
                player.has_draw_slot = True
                state.player_list[1].hand_tiles = [12, 12, 12, 13, 14, 21, 22, 23, 24, 25, 26, 31, 32]
                state.refresh_waiting_tiles(1)
                state.action_dict = check_action_hand_action(state, 0)
                self.assertIn(action, state.action_dict[0])
                await state.broadcast_ask_hand_action()
                await self.submit(state, 0, action, target=33)
                self.assertEqual(state.game_status, "waiting_action_qianggang")
                self.assertIn("hu_first", state.action_dict[1])
                self.assertEqual(state.result_dict["hu_first"][1], fans)
                await state.broadcast_ask_other_action()
                await drain_viewer(state, 1)
                asks = state.sockets[1].messages
                self.assertEqual(asks[-1]["ask_other_action_info"]["cut_tile"], 33)
                await reconnected_send_pending_ask(state, 101)
                self.assertEqual(asks[-1]["ask_other_action_info"]["cut_tile"], 33)
                await self.submit(state, 1, "hu_first")
                self.assertEqual(state.hu_class, "hu_first")
                self.assertEqual(state.player_list[1].hand_tiles[-1], 33)
