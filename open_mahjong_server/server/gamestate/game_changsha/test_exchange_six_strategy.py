import asyncio
from collections import Counter
from dataclasses import replace
from itertools import combinations, product
import unittest
from unittest.mock import patch

from .benchmark_exchange_six_bot import play_round
from .exchange_six import EXCHANGE_ACTION
from .exchange_six_config import SUB_RULE
from .exchange_six_strategy import (
    Decision, Observation, Opponent, TILES, _early_route_bonus, _exchange_options, _reachable_pairs_distance,
    _suited_win_fits, _unknown, _wait_values, choose_exchange,
)
from .test_exchange_six import make_state
from ..public.ai.get_action import get_action
from ..public.ai.guobiao_heuristic_gate import guobiao_heuristic_bot_reject_reason


BOTTING = "server.gamestate.public.ai.bot_executor.run_room_bot_cpu"
READY = (11, 12, 13, 14, 15, 16, 17, 18, 19, 22, 22, 27, 28)
EARLY_HAND = (11, 12, 12, 14, 21, 22, 24, 28, 31, 32, 32, 34, 36, 39)


async def inline_cpu(_state, fn, *args, **kwargs):
    return fn(*args, **kwargs)


def high_bot_state(seat=0):
    state = make_state(bot_seats=(0, 1, 2, 3))
    state.player_list[seat].user_id = 3
    return state


class ExchangeSixStrategyTests(unittest.TestCase):
    def test_same_observation_same_exchange_and_legal_multiplicity(self):
        hand = (12, 12, 12, 12, 13, 14, 15, 21, 23, 26, 28, 32, 36, 39)
        observation = Observation("exchange", 0, hand, (), (), (EXCHANGE_ACTION,), (), (), 55)
        for round_number in (1, 2):
            with self.subTest(round_number=round_number):
                view = replace(observation, exchange_round=round_number)
                outgoing = choose_exchange(view)
                self.assertEqual(len(outgoing), 6)
                self.assertLessEqual(len({tile // 10 for tile in outgoing}), 2)
                self.assertLessEqual(Counter(outgoing), Counter(hand))
                self.assertEqual(outgoing, choose_exchange(replace(view, hand=hand[::-1])))
                self.assertFalse(set(outgoing) & {12})

    def test_grouped_enumeration_preserves_all_legal_multisets_and_sample_order(self):
        for hand in ((11, 11, 11, 12, 13, 14, 15, 16, 21, 22, 22, 31, 32, 33),
                     (11, 12, 13, 14, 15, 21, 21, 22, 23, 31, 31, 32, 33),
                     (11, 11, 12, 13, 14, 15, 16, 17, 17, 18, 19, 21, 22, 23)):
            expected = list(dict.fromkeys(
                tiles for tiles in combinations(hand, 6) if len({tile // 10 for tile in tiles}) <= 2))
            self.assertEqual(sorted(_exchange_options(hand)), expected)

    def test_first_discards_consider_big_hand_routes_only_in_scope(self):
        view = Observation("hand", 0, EARLY_HAND, (), tuple(sorted(set(EARLY_HAND))),
                           ("cut",), (), (), 49, exchange_round=1)
        self.assertEqual(Decision(view).act(), {"action_type": "cut", "TileId": 24})
        self.assertEqual(Decision(replace(view, exchange_round=0)).act(),
                         {"action_type": "cut", "TileId": 39})
        for changed in (replace(view, forbidden=True), replace(view, wall_size=30),
                        replace(view, own_river=(13, 15, 16, 17, 18, 19))):
            self.assertEqual(Decision(changed).act(), Decision(replace(changed, exchange_round=0)).act())

    def test_pairs_route_does_not_count_a_visible_exhausted_wait_or_split_a_quad(self):
        counts = Counter({11: 4, 12: 2, 21: 2, 22: 2, 31: 2, 32: 1})
        unseen = dict.fromkeys(TILES, 0)
        self.assertEqual(_reachable_pairs_distance(counts, unseen), 16)
        unseen[32] = 1
        self.assertEqual(_reachable_pairs_distance(counts, unseen), 0)
        unseen[32] = 0
        unseen[33] = 2
        self.assertEqual(_reachable_pairs_distance(counts, unseen), 1)

    def test_flush_route_requires_a_shape_that_fits_the_unseen_ranks(self):
        hand = (11, 11, 11, 13, 13, 13, 15, 15, 17, 17, 23, 24, 32)
        unseen = dict.fromkeys(TILES, 0)
        unseen.update({11: 1, 13: 1, 15: 1, 17: 1})
        self.assertEqual(_early_route_bonus(hand, (), unseen), 0)
        self.assertFalse(_suited_win_fits((4, 0, 4, 0, 3, 0, 3, 0, 0), 0))
        self.assertTrue(_suited_win_fits((4, 0, 4, 0, 4, 0, 2, 0, 0), 0))
        self.assertTrue(_suited_win_fits((1, 1, 1, 1, 1, 1, 0, 0, 2), 2))

    def test_known_hand_risk_can_break_equal_progress_tie(self):
        other = Opponent((), (), READY, True, False, False, False, False)
        hand = (12, 12, 12, 13, 14, 21, 22, 23, 24, 25, 26, 31, 26, 39)
        observation = Observation("hand", 0, hand, (), (26, 39), ("cut",), (), (other,), 29)
        decision = Decision(observation)
        self.assertGreater(decision.risk(26), 0)
        self.assertEqual(decision.risk(39), 0)
        self.assertEqual(decision.act()["TileId"], 39)

    def test_legal_waits_keep_jiang_pair_and_special_hand_semantics(self):
        bad_pair = (11, 11, 12, 13, 14, 21, 22, 23, 24, 25, 26, 31, 32)
        self.assertNotIn(33, dict(_wait_values(bad_pair, (), False)))
        self.assertIn(33, dict(_wait_values(bad_pair, (), True)))
        thirteen = (11, 12, 15, 18, 19, 21, 22, 25, 28, 29, 31, 32, 39)
        self.assertEqual(dict(_wait_values(thirteen, (), False))[35], 2)

    def test_exposed_batch_counted_once_before_and_after_river_update(self):
        hand = (11, 12, 13, 16)
        view = Observation("claims", 0, hand, (), (), ("pass",), (), (), 10,
                           public_kong_tiles=(15, 16, 16, 16))
        self.assertEqual(_unknown(view)[16], 0)
        moved = replace(view, own_river=(15, 16, 16, 16), public_kong_in_river=True)
        self.assertEqual(_unknown(view), _unknown(moved))

    def test_formal_kong_dice_count_matches_production_for_short_walls(self):
        for size, single in product(range(1, 16), (False, True)):
            state = make_state()
            flow = state.exchange_six
            expected = flow.bot_kong_draw_counts(size, single)
            observed = []
            for pair in product(range(1, 7), repeat=2):
                state.tiles_list = list(range(size))
                state.backward_tiles_list_type = "single" if single else "double"
                with patch("server.gamestate.game_changsha.exchange_six.random.Random") as rng:
                    rng.return_value.randint.side_effect = pair
                    observed.append(len(flow.take_open_kong_tiles()))
            self.assertEqual(tuple(observed), expected, (size, single))

    def test_gate_is_specific_to_exchange_six(self):
        self.assertIsNone(guobiao_heuristic_bot_reject_reason({"room_rule": "changsha", "sub_rule": SUB_RULE}))
        self.assertIsNotNone(guobiao_heuristic_bot_reject_reason(
            {"room_rule": "changsha", "sub_rule": "changsha/classic_double_bird"}))


class ExchangeSixHighPerformanceFlowTests(unittest.IsolatedAsyncioTestCase):
    async def test_full_one_round_with_two_real_exchanges(self):
        row = await play_round(1256, 0, "new", 2)
        self.assertEqual(row["exchanges"], 2)
        self.assertEqual(row["rejected"], 0)
        self.assertEqual(row["disqualified"], [])
        self.assertEqual(len(row["timing_ms"]["exchange"]), 2)

    async def test_dealer_declaration_leads_to_a_legal_preserving_first_cut(self):
        state = high_bot_state()
        flow = state.exchange_six
        hand = list(READY) + [39]
        state.player_list[0].hand_tiles = hand.copy()
        with patch(BOTTING, side_effect=inline_cpu), patch.object(flow, "choose_exchange", return_value=False):
            await flow.opening()
            self.assertIn(0, flow.reported_ready)
            self.assertTrue(flow.dealer_report_pending)
            self.assertEqual(state.player_list[0].hand_tiles, hand)
            legal = flow.legal_cut_tiles(0)
            await flow.hand_action(first=True)
        self.assertIn(state.player_list[0].discard_tiles[-1], legal)
        self.assertFalse(flow.dealer_report_pending)

    async def test_observation_uses_only_revealed_tiles_and_wall_length(self):
        state = high_bot_state()
        flow = state.exchange_six
        flow.open_hands.add(1)
        flow.private_reveal_pending = 1
        flow.four_joy_revealed[2] = [13] * 4
        state.player_list[1].hand_tiles = list(READY) + [31]
        observations = []
        async def observe(_state, fn, view):
            if view.phase == "hand":
                observations.append((view, fn(view)))
            return fn(view)
        state.player_list[0].hand_tiles = list(READY) + [38]
        original_hand = state.player_list[0].hand_tiles.copy()
        for hidden in (31, 37):
            state.player_list[0].hand_tiles = original_hand.copy()
            state.player_list[0].discard_tiles.clear()
            state.player_list[1].hand_tiles[-1] = hidden
            state.player_list[3].hand_tiles.reverse()
            state.tiles_list.reverse()
            with patch(BOTTING, side_effect=observe):
                await flow.hand_action(first=True)
        self.assertEqual(observations[0], observations[1])
        self.assertEqual(observations[0][0].opponents[0].revealed, READY)
        self.assertEqual(observations[0][0].opponents[1].revealed, (13,) * 4)

    async def test_worker_timeout_and_invalid_cut_use_legal_defaults(self):
        for handler in (TimeoutError, {"action_type": "cut", "TileId": 99}):
            state = high_bot_state()
            state.player_list[0].hand_tiles = list(READY) + [38]
            if handler is TimeoutError:
                mocked = patch(BOTTING, side_effect=TimeoutError)
            else:
                mocked = patch(BOTTING, return_value=handler)
            with mocked:
                await state.exchange_six.hand_action(first=True)
            self.assertEqual(state.player_list[0].discard_tiles, [38])

    async def test_bot_takes_legal_rob_kong_from_real_claim_window(self):
        state = high_bot_state(1)
        flow = state.exchange_six
        state.player_list[1].hand_tiles = list(READY)
        flow.actual_draw_counts = {seat: 2 for seat in range(4)}
        for index in (2, 3):
            state.player_list[index].tag_list.append("peida")
        self.assertTrue(await flow.claims([26], rob=True, allow_meld=False))
        self.assertEqual(list(flow.wins), [1])
        self.assertEqual(flow.payer, 0)

    async def test_bot_uses_legal_formal_kong_without_cutting_locked_hand(self):
        state = high_bot_state()
        flow = state.exchange_six
        state.player_list[0].hand_tiles = [11] * 4 + [12] * 3 + [14] * 3 + [15] * 2 + [16] + [18]
        flow.actual_draw_counts = {seat: 2 for seat in range(4)}
        for other in state.player_list[1:]:
            other.tag_list.append("peida")
        with patch(BOTTING, side_effect=inline_cpu):
            await asyncio.wait_for(flow.hand_action(first=True), 2)
        self.assertEqual(state.player_list[0].combination_tiles, ["G11"])
        self.assertTrue(state.player_list[0].open_kong_locked)
        self.assertFalse(state.player_list[0].discard_tiles)

    async def test_takes_sea_bottom_and_settles_legal_win(self):
        state = high_bot_state()
        flow = state.exchange_six
        state.player_list[0].hand_tiles = list(READY)
        state.tiles_list = [26]
        with patch(BOTTING, side_effect=inline_cpu):
            await flow.sea_bottom(start=0)
        self.assertEqual(flow.sea_tile, 26)
        self.assertEqual(flow.wins[0][0]["tiles"], [26])
        self.assertIn("海底", flow.wins[0][0]["fans"])
        await flow.settle()
        self.assertGreater(state.player_list[0].score, 0)
        self.assertEqual(sum(p.score for p in state.player_list), 0)

    async def test_blind_kong_observation_follows_normal_and_tail_draw(self):
        hand = [11] * 4 + [12] * 3 + [14] * 3 + [15] * 2 + [16]
        for source in ("normal", "buzhang"):
            with self.subTest(source=source):
                state = high_bot_state()
                flow = state.exchange_six
                state.player_list[0].hand_tiles = hand.copy()
                state.backward_tiles_list_type = "double"
                state.tiles_list = [17, 23, 24, 25, 26, 27, 28, 37]
                for other in state.player_list[1:]:
                    other.tag_list.append("peida")
                observations = []

                async def select(_state, function, view):
                    if view.phase == "before_draw":
                        observations.append(view)
                        return {"action_type": "changsha_blind_kong", "target_tile": 11}
                    return function(view)

                with patch(BOTTING, side_effect=select):
                    self.assertTrue(await flow.before_draw(source))
                self.assertEqual(len(observations), 1)
                self.assertEqual(observations[0].kong_draw_counts,
                                 flow.bot_kong_draw_counts(7, source != "normal"))
                self.assertEqual(state.player_list[0].combination_tiles, ["G11"])
                self.assertTrue(state.player_list[0].open_kong_locked)
                ticks = state.game_record["game_round"]["round_index_1"]["action_ticks"]
                self.assertIn(["changsha_hidden_draw", 0, source, 17 if source == "normal" else 28], ticks)

    async def test_human_answer_received_during_bot_compute_survives_clock_expiry(self):
        state = make_state(bot_seats=(0, 2, 3))
        state.player_list[0].user_id = 3
        for player in state.player_list:
            player.hand_tiles = list(READY) + ([39] if player.player_index == 0 else [])
        flow = state.exchange_six
        started = asyncio.Event()
        resume = asyncio.Event()
        clocks = [0, 0, 0, 0]

        async def worker(_state, function, *args, **kwargs):
            if len(args) == 1 and args[0].phase == "declarations":
                started.set()
                await resume.wait()
                return {"action_type": "changsha_open_hand"}
            return function(*args, **kwargs)

        with patch(BOTTING, side_effect=worker), patch.object(flow, "choose_exchange", return_value=False), \
                patch("server.gamestate.game_changsha.exchange_six.get_ask_elapsed",
                      side_effect=lambda _state, seat: clocks[seat]):
            opening = asyncio.create_task(flow.opening())
            try:
                await asyncio.wait_for(started.wait(), 1)
                await get_action(state, "conn-1", "changsha_open_hand", False, 0, 0, 0,
                                 action_tick=state.server_action_tick)
                clocks[:2] = [30, 30]
                resume.set()
                await asyncio.wait_for(opening, 2)
            finally:
                if not opening.done():
                    opening.cancel()
                    await asyncio.gather(opening, return_exceptions=True)
        self.assertNotIn(0, flow.open_hands)
        self.assertIn(1, flow.open_hands)
        self.assertEqual(state.player_list[1].remaining_time, 10)

    async def test_small_hu_bot_accepts_self_draw_if_an_actual_payer_declared(self):
        state = high_bot_state(1)
        flow = state.exchange_six
        state.current_player_index = 1
        flow.small_hu_forbidden_seat = 1
        flow.open_hands.add(2)
        flow.actual_draw_counts = {seat: 2 for seat in range(4)}
        state.player_list[1].hand_tiles = list(READY) + [26]
        state.player_list[1].has_draw_slot = True
        await flow.hand_action()
        self.assertEqual(flow.wins[1][0]["fans"], ["小胡"])
        await flow.settle()
        self.assertEqual([row["base"] for row in flow.settlements[0]["payer_details"]], [2, 8, 2])

    async def test_high_performance_bot_uses_new_patterns_for_locked_straight_kong(self):
        state = high_bot_state(1)
        flow = state.exchange_six
        player = state.player_list[1]
        player.hand_tiles = [21] * 3 + [25]
        player.combination_tiles = ["g12", "g13", "g22"]
        player.combination_mask = [[1, tile, 0, tile, 0, tile, 0, tile] for tile in (12, 13, 22)]
        player.open_kong_locked = True
        flow.actual_draw_counts = {seat: 2 for seat in range(4)}
        for seat in (0, 2, 3):
            state.player_list[seat].tag_list.append("peida")
        flow.lock_patterns(1)
        self.assertNotIn("全求人", flow.locked_patterns[1][25])
        state.player_list[0].discard_tiles = [21]
        with patch(BOTTING, side_effect=inline_cpu):
            await asyncio.wait_for(flow.claims([21]), 2)
        self.assertEqual(player.combination_tiles[-1], "g21")
        self.assertEqual(player.hand_tiles, [25])
        self.assertIn("全求人", flow.locked_patterns[1][25])

    async def test_opening_route_cut_uses_the_real_action_window(self):
        state = high_bot_state()
        flow = state.exchange_six
        flow.exchange_round = flow.completed_exchange_rounds = 1
        state.player_list[0].hand_tiles = list(EARLY_HAND)
        state.tiles_list = state.tiles_list[:49]
        for player in state.player_list[1:]:
            player.tag_list.append("peida")
        with patch(BOTTING, side_effect=inline_cpu):
            await asyncio.wait_for(flow.hand_action(first=True), 2)
        self.assertEqual(state.player_list[0].discard_tiles, [24])
        self.assertIn(39, state.player_list[0].hand_tiles)

    async def test_opening_pairs_route_can_pass_a_reopened_pong(self):
        state = make_state(bot_seats=(2,), dealt=False)
        state.claim_protection = True
        flow = state.exchange_six
        flow.exchange_round = flow.completed_exchange_rounds = 1
        flow.actual_draw_counts = dict.fromkeys(range(4), 2)
        state.player_list[2].user_id = 3
        state.player_list[0].discard_tiles = [23]
        state.player_list[1].hand_tiles = [21, 22, 11, 14, 16, 18, 25, 27, 29, 31, 34, 36, 38]
        state.player_list[2].hand_tiles = [11, 13, 15, 17, 23, 23, 26, 34, 34, 35, 35, 37, 37]
        remaining = [tile for tile in TILES for _ in range(4)]
        for tile in [23] + state.player_list[1].hand_tiles + state.player_list[2].hand_tiles:
            remaining.remove(tile)
        for seat in (0, 3):
            state.player_list[seat].tag_list.append("peida")
            state.player_list[seat].hand_tiles = remaining[:13]
            remaining = remaining[13:]
        state.tiles_list = remaining

        original = flow.bot_action
        observations = []

        async def bot(seat, default):
            if flow.phase == "claims":
                return {"action_type": "pass"}
            return await original(seat, default)

        async def capture(_state, function, view):
            observations.append(view)
            return function(view)

        async def claim_after_window():
            while flow.phase != "claims" or 1 not in state.waiting_players_list:
                await asyncio.sleep(0)
            await get_action(state, "conn-1", "chi_left", False, 0, 0, 23,
                             action_tick=state.server_action_tick)

        with patch.object(flow, "bot_action", side_effect=bot), patch(BOTTING, side_effect=capture):
            await asyncio.wait_for(asyncio.gather(flow.claims([23]), claim_after_window()), 2)
        self.assertEqual(len(observations), 1)
        observed = observations[0]
        self.assertEqual(observed.phase, "claims_recheck")
        self.assertEqual(dict(observed.targets), {"peng": (23,)})
        self.assertEqual(Decision(replace(observed, exchange_round=0)).act()["action_type"], "peng")
        self.assertEqual(state.player_list[2].combination_tiles, [])
        self.assertEqual(state.player_list[1].combination_tiles, ["s22"])
