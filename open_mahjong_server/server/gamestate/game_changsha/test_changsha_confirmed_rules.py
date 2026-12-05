"""已确认的长沙麻将重构规则回归测试（流局定庄、固定座次、全求人含暗杠、锁手加直杠、起手胡叠加与拆分、开杠多赢家定庄）。"""
import asyncio
from types import SimpleNamespace
import unittest
from unittest.mock import AsyncMock, patch

from server.game_calculation.changsha.changsha_hepai_check import (
    Changsha_Hepai_Check,
    changsha_base_from_fans,
    changsha_initial_hu_reveal_tiles,
    evaluate_changsha_initial_hu,
)
from server.game_calculation.changsha.changsha_tingpai_check import Changsha_Tingpai_Check
from server.game_calculation.changsha.exchange_six import evaluate as exchange_six_evaluate
from server.game_calculation.changsha.exchange_six import waiting_tiles as exchange_six_waits
from server.gamestate.game_changsha import ChangshaGameState as changsha_state_module
from server.gamestate.game_changsha import wait_action as changsha_wait_module
from server.gamestate.game_changsha.ChangshaGameState import ChangshaGameState
from server.gamestate.game_changsha.action_check import (
    DISCARD_BUZHANG,
    check_action_after_batch_gang_meld,
    check_action_after_cut,
    check_action_hand_action,
)
from server.gamestate.game_changsha.bot import _choose_hand_action
from server.gamestate.game_changsha.test_changsha_dice_kong import make_batch_state
from server.gamestate.game_changsha.test_exchange_six import make_state as make_exchange_state
from server.gamestate.public.ai.get_action import get_action as real_get_action


def _real_calc_service():
    hepai = Changsha_Hepai_Check()
    tingpai = Changsha_Tingpai_Check()
    return SimpleNamespace(
        Changsha_hepai_check=hepai.hepai_check,
        Changsha_tingpai_check=tingpai.tingpai_check,
        Changsha_base_from_fans=changsha_base_from_fans,
    )


class ChangshaConfirmedRulesTests(unittest.IsolatedAsyncioTestCase):
    def test_exchange_six_quanqiuren_counts_concealed_kong_and_allows_self_draw(self):
        # 暗杠 G11 与三副明副露共同组成四组副露，单吊非二五八将（14）成立全求人。
        melds = ["G11", "k22", "s33", "g19"]
        score, fans = exchange_six_evaluate([14, 14], melds)
        self.assertIn("全求人", fans)
        self.assertEqual(score, 8)
        self.assertIn(14, exchange_six_waits([14], melds))

        # 四暗杠单吊同时成立全求人 + 碰碰胡。
        all_concealed = ["G11", "G22", "G33", "G19"]
        score_all, fans_all = exchange_six_evaluate([14, 14], all_concealed)
        self.assertIn("全求人", fans_all)
        self.assertIn("碰碰胡", fans_all)
        self.assertEqual(score_all, 16)

    def test_initial_hu_stacking_and_reveal_rules(self):
        # 两组四张 + 两组刻子 = 2 个四喜 + 2 个六六顺（四张同牌兼当刻子，刻子不复用）。
        hand_quads_and_triplets = [11, 11, 11, 11, 22, 22, 22, 22, 33, 33, 33, 36, 36, 36]
        types = evaluate_changsha_initial_hu(hand_quads_and_triplets)
        self.assertEqual(types.count("四喜"), 2)
        self.assertEqual(types.count("六六顺"), 2)
        self.assertEqual(
            changsha_initial_hu_reveal_tiles(hand_quads_and_triplets, ["四喜", "四喜"]),
            [11, 11, 11, 11, 22, 22, 22, 22],
        )
        self.assertEqual(
            changsha_initial_hu_reveal_tiles(hand_quads_and_triplets, ["六六顺", "六六顺"]),
            [11, 11, 11, 22, 22, 22, 33, 33, 33, 36, 36, 36],
        )

        # 三组刻子（含一组四张）仅计 1 个六六顺（刻子不重复使用）。
        hand_three_triplets = [11, 11, 11, 11, 22, 22, 22, 33, 33, 33, 14, 16, 17, 19]
        types_three = evaluate_changsha_initial_hu(hand_three_triplets)
        self.assertEqual(types_three.count("四喜"), 1)
        self.assertEqual(types_three.count("六六顺"), 1)

        # 不同点数两组三同计 2 个三同，亮 12 张。
        hand_two_san_tong = [12, 12, 22, 22, 32, 32, 15, 15, 25, 25, 35, 35, 19]
        self.assertEqual(evaluate_changsha_initial_hu(hand_two_san_tong).count("三同"), 2)
        self.assertEqual(
            len(changsha_initial_hu_reveal_tiles(hand_two_san_tong, ["三同", "三同"])),
            12,
        )

        # 同点数三门各四张只计 1 个三同，但计 3 个四喜与 1 个六六顺。
        hand_same_rank_quads = [12, 12, 12, 12, 22, 22, 22, 22, 32, 32, 32, 32, 19]
        types_same_rank = evaluate_changsha_initial_hu(hand_same_rank_quads)
        self.assertEqual(types_same_rank.count("三同"), 1)
        self.assertEqual(types_same_rank.count("四喜"), 3)
        self.assertEqual(types_same_rank.count("六六顺"), 1)

        # 缺两门（纯万字）计 2 个缺一色。
        hand_one_suit = [11, 12, 13, 14, 15, 16, 17, 18, 19, 12, 13, 14, 15]
        self.assertEqual(evaluate_changsha_initial_hu(hand_one_suit).count("缺一色"), 2)

    async def test_initial_hu_split_selection_and_one_round_table_reveal(self):
        state = make_batch_state(hand=[11, 11, 11, 11, 13, 14, 16, 17, 19, 13, 14, 16, 17, 19])
        state.initial_hu_enabled = {}
        state.bird_count = 4  # 起手胡固定掷 2 颗骰子，不受房间鸟数影响
        state.score_cap_type = "score"
        state.score_cap_value = 2  # 起手胡不受封顶限制
        state.dealer_bird = True
        state._roll_initial_hu_dice = lambda winner: [1, 5]  # 两颗均中庄家（座位 0）
        state._detect_initial_hu_types()
        self.assertEqual(state.initial_hu_types[0].count("四喜"), 1)
        self.assertEqual(state.initial_hu_types[0].count("板板胡"), 1)
        self.assertEqual(state.initial_hu_types[0].count("缺一色"), 2)

        payloads = []

        async def capture_result(_state, **kwargs):
            payloads.append(kwargs)

        # 通过真实 public/ai/get_action 入口验证：无效/空拆分被拒绝，合法拆分进入队列并结算。
        state.current_player_index = 0
        state.game_status = "waiting_initial_hu"
        state.action_dict = {0: ["initial_hu", "pass"], 1: [], 2: [], 3: []}
        state.waiting_players_list = [0]
        state.player_list[0].user_id = 100
        state.game_server = SimpleNamespace(players={"conn-0": SimpleNamespace(user_id=100)})

        await real_get_action(
            state, "conn-0", "initial_hu", None, None, None, None, selected_types=["三同"]
        )
        self.assertTrue(state.action_queues[0].empty())

        await real_get_action(
            state, "conn-0", "initial_hu", None, None, None, None, selected_types=["板板胡", "缺一色"]
        )
        self.assertFalse(state.action_queues[0].empty())
        with patch.object(changsha_state_module, "broadcast_result", capture_result):
            await state.wait_action()

        self.assertEqual(len(payloads), 1)
        self.assertEqual(payloads[0]["initial_hu_dice"], [1, 5])
        # 庄家底分 2 * 2 份 = 4，两颗骰子均中庄家 * 4 = 每家付 16，合计收 48（不受 2 分封顶限制）。
        self.assertEqual(payloads[0]["hu_score"], 48)
        self.assertEqual(state.player_list[0].score, 48)
        self.assertEqual(state.unclaimed_initial_hu_types[0], ["四喜", "缺一色"])
        # 桌面展示保持一圈（4 次出牌），包含开杠强制弃牌路径。
        self.assertEqual(state.initial_hu_active_reveals[0]["remaining_turns"], 4)
        state.forced_cut_tiles = [19]
        state.player_list[0].hand_tiles.append(19)
        state.calculation_service = _real_calc_service()
        state.broadcast_do_action = AsyncMock()
        await state.force_cut_gang_replacement_tiles()
        self.assertEqual(state.initial_hu_active_reveals[0]["remaining_turns"], 3)
        for _ in range(2):
            state._tick_initial_hu_reveals()
            self.assertIn(0, state.initial_hu_active_reveals)
        state._tick_initial_hu_reveals()
        self.assertNotIn(0, state.initial_hu_active_reveals)

    async def test_classic_locked_player_jiagang_and_wait_preserving_direct_kong(self):
        calc = _real_calc_service()
        # 1) 锁手后摸到已碰刻子的第四张：允许加杠，且禁止普通补张；若摸到无关牌则不给加杠。
        state = make_batch_state(hand=[11, 12, 13, 31, 32, 33, 15, 15, 25, 25, 17])
        state.calculation_service = calc
        p0 = state.player_list[0]
        p0.combination_tiles = ["k17"]
        p0.combination_mask = [[1, 17, 0, 17, 0, 17]]
        p0.has_draw_slot = True
        p0.open_kong_locked = True
        p0.waiting_tiles = {15, 25}

        hand_actions = check_action_hand_action(state, 0)
        self.assertIn("jiagang", hand_actions[0])
        self.assertNotIn("buzhang", hand_actions[0])

        # 通过真实 get_action 与 wait_action 路径验证锁手双碰加杠：拒绝原手 11，接受刚摸到的 17。
        p0.combination_tiles = ["k11", "k17"]
        p0.combination_mask = [[1, 11, 0, 11, 0, 11], [1, 17, 0, 17, 0, 17]]
        p0.hand_tiles = [11, 31, 32, 33, 15, 15, 25, 17]
        p0.has_draw_slot = True
        p0.open_kong_locked = True
        p0.user_id = 100
        state.game_server = SimpleNamespace(players={"conn-0": SimpleNamespace(user_id=100)})
        state.current_player_index = 0
        state.game_status = "waiting_hand_action"
        state.action_dict = {0: ["jiagang", "cut"], 1: [], 2: [], 3: []}
        state.waiting_players_list = [0]
        state.tiles_list = [21, 22, 23, 24, 26, 27, 28, 29]

        # 机器人锁手选牌也只能选刚摸到的 17，不会错选原手里的 11。
        bot_action, bot_tile, _ = _choose_hand_action(
            p0.hand_tiles, p0.combination_tiles, [0] * 34, ["jiagang", "cut"], locked=True
        )
        self.assertNotEqual((bot_action, bot_tile), ("jiagang", 11))

        # 真实 get_action 拒绝旧碰目标 11，且不入队不触发误超时；缺省或传 17 则正常加杠 17。
        await real_get_action(state, "conn-0", "jiagang", None, None, None, 11)
        self.assertTrue(state.action_queues[0].empty())
        await real_get_action(state, "conn-0", "jiagang", None, None, None, None)
        self.assertFalse(state.action_queues[0].empty())
        with patch.object(changsha_wait_module, "broadcast_do_action", AsyncMock()):
            await state.wait_action()
        self.assertEqual(p0.combination_tiles, ["k11", "g17"])
        self.assertEqual(state.game_status, "deal_card_after_gang")

        # 摸到的不是第四张（手里藏着 17 但摸的是 29）或无摸牌区：锁手禁止加杠。
        p0.combination_tiles = ["k17"]
        p0.hand_tiles = [11, 12, 13, 31, 32, 33, 15, 15, 25, 17, 29]
        p0.has_draw_slot = True
        self.assertNotIn("jiagang", check_action_hand_action(state, 0)[0])
        p0.hand_tiles = [11, 12, 13, 31, 32, 33, 15, 15, 25, 25, 17]
        p0.has_draw_slot = False
        self.assertNotIn("jiagang", check_action_hand_action(state, 0)[0])

        # 2) 锁手后接弃牌直杠（含开杠补牌批次鸣牌）：不改原听牌时允许直杠（仍禁止碰、吃、接弃牌补张）。
        same_wait_hand = [11, 12, 13, 21, 21, 21, 31, 32, 33, 15, 15, 25, 25]
        state.player_list[1].hand_tiles = list(same_wait_hand)
        state.player_list[1].combination_tiles = []
        state.player_list[1].open_kong_locked = True
        state.current_player_index = 0
        state.tiles_list = [39, 38, 37]
        cut_actions = check_action_after_cut(state, 21)
        self.assertIn("gang", cut_actions[1])
        self.assertNotIn("peng", cut_actions[1])
        self.assertNotIn(DISCARD_BUZHANG, cut_actions[1])
        batch_meld = check_action_after_batch_gang_meld(state, [21, 39])
        self.assertEqual(batch_meld[1], ["gang", "pass"])
        self.assertEqual(state.current_claim_cut_tile, 21)

        # 3) 锁手直杠若会改变原听牌（{12, 15} -> {15}）：默认禁止，开启 kong_keep_going 后允许。
        change_wait_hand = [12, 12, 12, 13, 14, 15, 15, 21, 22, 23, 31, 32, 33]
        state.player_list[1].hand_tiles = list(change_wait_hand)
        state.player_list[1].combination_tiles = []
        state.player_list[1].open_kong_locked = True
        state.kong_keep_going = False
        cut_actions_default = check_action_after_cut(state, 12)
        self.assertNotIn("gang", cut_actions_default[1])

        state.kong_keep_going = True
        cut_actions_keep_going = check_action_after_cut(state, 12)
        self.assertIn("gang", cut_actions_keep_going[1])

    async def test_locked_jiagang_is_available_after_open_kong_replacements(self):
        state = make_batch_state(hand=[11, 12, 13, 31, 32, 33, 15, 15, 25, 25, 17])
        state.calculation_service = _real_calc_service()
        player = state.player_list[0]
        player.combination_tiles = ["k17"]
        player.combination_mask = [[1, 17, 0, 17, 0, 17]]
        player.has_draw_slot = True
        player.open_kong_locked = True
        player.user_id = 100
        state.game_server = SimpleNamespace(players={"conn-0": SimpleNamespace(user_id=100)})
        state.current_player_index = 0
        state.forced_cut_tiles = [17]
        state.waiting_players_list = [0]

        await ChangshaGameState.continue_after_gang_replacement_ron(state)

        self.assertEqual(state.game_status, "waiting_hand_action")
        self.assertIn("jiagang", state.action_dict[0])
        self.assertIn("cut", state.action_dict[0])

        await real_get_action(state, "conn-0", "jiagang", None, None, None, None)
        with patch.object(changsha_wait_module, "broadcast_do_action", AsyncMock()):
            await state.wait_action()

        self.assertEqual(player.combination_tiles, ["g17"])
        self.assertEqual(state.game_status, "deal_card_after_gang")

    async def test_classic_and_exchange_six_liuju_dealer_and_fixed_seats_across_winds(self):
        # 经典双鸟：甲(0)打出倒数第二张，原定乙(1)摸海底；乙未听，丙(2)与丁(3)听牌但都选过 -> 丙(2)坐下一庄。
        state = make_batch_state(hand=[11, 12, 13])
        state.calculation_service = _real_calc_service()
        state.tiles_list = [39]
        state.current_player_index = 0
        state.player_list[1].hand_tiles = [11, 13, 15, 17, 19, 21, 23, 25, 27, 29, 31, 33, 35]  # 未听
        tenpai_hand = [11, 12, 13, 21, 22, 23, 31, 32, 33, 15, 15, 25, 25]
        state.player_list[2].hand_tiles = list(tenpai_hand)
        state.player_list[3].hand_tiles = list(tenpai_hand)

        state.sea_bottom_default_player_index = (state.current_player_index + 1) % 4
        state.sea_bottom_first_pass_player_index = None
        state.sea_bottom_candidates = state._sea_bottom_waiting_candidates()
        self.assertEqual(state.sea_bottom_candidates, [2, 3])
        self.assertTrue(state._prepare_next_sea_bottom_choice())
        await state.action_queues[2].put({"action_type": "pass"})
        state.action_events[2].set()
        await state.wait_action()
        await state.action_queues[3].put({"action_type": "pass"})
        state.action_events[3].set()
        await state.wait_action()

        self.assertEqual(state.game_status, "END")
        self.assertEqual(state._resolve_liuju_next_dealer(), 2)

        # 四家全未听 -> 原定摸海底的甲下家乙(1)坐庄。
        state.sea_bottom_player_index = None
        state.sea_bottom_first_pass_player_index = None
        state.sea_bottom_default_player_index = 1
        self.assertEqual(state._resolve_liuju_next_dealer(), 1)

        # 第 4 局进第 5 局（换圈）绝不随机重排座位，相对座次严格保持。
        state.current_round = 4
        state.round_index = 4
        state.master_seed = 99999
        state.round_time = 60
        original_order = [p.original_player_index for p in state.player_list]
        next_dealer = state._resolve_liuju_next_dealer()
        state._make_player_next_dealer(next_dealer)
        changsha_state_module.next_game_round_changsha_switchseat(state, keep_dealer_seat=True)
        self.assertEqual(state.current_round, 5)
        self.assertEqual([p.original_player_index for p in state.player_list], original_order[1:] + original_order[:1])

        # 即使走默认过庄（不传 keep_dealer_seat）进第 5/9/13 局也永不洗座。
        for target_round in (4, 8, 12):
            state.current_round = target_round
            before = [p.original_player_index for p in state.player_list]
            changsha_state_module.next_game_round_changsha_switchseat(state)
            self.assertEqual([p.original_player_index for p in state.player_list], before[1:] + before[:1])

        # 换六张：同样验证首位听牌选过者(丙=2)与全未听原定摸海底者(乙=1)。
        ex_state = make_exchange_state()
        flow = ex_state.exchange_six
        ex_state.tiles_list = [39]
        ex_state.player_list[1].hand_tiles = [11, 13, 15, 17, 19, 21, 23, 25, 27, 29, 31, 33, 35]
        ex_state.player_list[2].hand_tiles = list(tenpai_hand)
        ex_state.player_list[3].hand_tiles = list(tenpai_hand)
        ex_state.player_list[0].hand_tiles = [11, 13, 15, 17, 19, 21, 23, 25, 27, 29, 31, 33, 35]
        for seat in range(4):
            ex_state.player_list[seat].combination_tiles = []
        flow.run_stage = AsyncMock(return_value={2: {"action_type": "pass"}, 3: {"action_type": "pass"}})
        await flow.sea_bottom(start=1)
        self.assertEqual(ex_state._resolve_liuju_next_dealer(), 2)

        # 换六张四家全未听 -> 原定摸海底者(1)。
        ex_state.tiles_list = [39]
        for seat in range(4):
            ex_state.player_list[seat].hand_tiles = [11, 13, 15, 17, 19, 21, 23, 25, 27, 29, 31, 33, 35]
        ex_state.sea_bottom_player_index = None
        await flow.sea_bottom(start=1)
        self.assertEqual(ex_state._resolve_liuju_next_dealer(), 1)

    async def test_classic_open_kong_multi_ron_dealer_matches_distinct_winner_count(self):
        # 同一位赢家(座位 2)胡两张补牌 -> 仍由座位 2 坐下一庄。
        state = make_batch_state(hand=[11, 12, 13])
        state.current_player_index = 0
        state.bird_count = 0
        state.player_list[2].hand_tiles = [11, 12, 13, 21, 22, 23, 31, 32, 33, 15, 15, 25, 25]
        events_one_winner = [
            {"tile": 15, "tile_order": 0, "winner": 2, "hu_class": "hu_second", "result": (6, ["杠上炮"])},
            {"tile": 25, "tile_order": 1, "winner": 2, "hu_class": "hu_second", "result": (6, ["杠上炮"])},
        ]
        scores_before = {p.original_player_index: p.score for p in state.player_list}
        with patch.object(changsha_state_module, "broadcast_result", AsyncMock()), patch.object(
            changsha_state_module, "hu_result_ready_wait_seconds", return_value=0
        ):
            settlement_one = await state._settle_changsha_ron_events(events_one_winner, scores_before, from_open_kong=True)
        self.assertEqual(settlement_one["distinct_winners"], [2])
        self.assertEqual(settlement_one["single_winner"], 2)

        selected = []
        state._make_player_next_dealer = lambda idx: selected.append(idx)
        with patch.object(changsha_state_module, "next_game_round_changsha_switchseat"):
            state._advance_after_gang_replacement_ron(settlement_one)
        self.assertEqual(selected, [2])

        # 两位不同赢家(座位 1 和座位 2) -> 由开杠者(座位 0)坐下一庄。
        events_two_winners = [
            {"tile": 15, "tile_order": 0, "winner": 1, "hu_class": "hu_first", "result": (6, ["杠上炮"])},
            {"tile": 25, "tile_order": 1, "winner": 2, "hu_class": "hu_second", "result": (6, ["杠上炮"])},
        ]
        with patch.object(changsha_state_module, "broadcast_result", AsyncMock()), patch.object(
            changsha_state_module, "hu_result_ready_wait_seconds", return_value=0
        ):
            settlement_two = await state._settle_changsha_ron_events(events_two_winners, scores_before, from_open_kong=True)
        self.assertEqual(settlement_two["distinct_winners"], [1, 2])
        self.assertIsNone(settlement_two["single_winner"])

        selected.clear()
        with patch.object(changsha_state_module, "next_game_round_changsha_switchseat"):
            state._advance_after_gang_replacement_ron(settlement_two)
        self.assertEqual(selected, [0])


if __name__ == "__main__":
    unittest.main()
