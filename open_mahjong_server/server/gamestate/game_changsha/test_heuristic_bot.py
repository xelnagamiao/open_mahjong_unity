from dataclasses import replace
from unittest import IsolatedAsyncioTestCase
from unittest.mock import patch

from .heuristic_bot import Search, TILES, evaluate_action, exchange_selection, observe
from .test_exchange_six import make_state
from ..public.ai.guobiao_heuristic_gate import guobiao_heuristic_bot_reject_reason


class ChangshaHeuristicTests(IsolatedAsyncioTestCase):
    def setUp(self):
        self.state = make_state(bot_seats=(0, 1, 2, 3))
        self.state.player_list[0].user_id = 3
        self.flow = self.state.exchange_six

    def test_one_draw_must_allow_a_real_live_wait_after_cut(self):
        hand = (11, 11, 12, 13, 14, 21, 22, 23, 24, 25, 31, 32, 34)
        for flow in (None, self.flow):
            view = observe(self.state, 0, flow)
            search = Search(replace(view, hand=hand, unseen=(3,) * 27, forbidden=False))
            self.assertEqual(search.progress(hand, (), 23), 0)
            # 摸16组成567万，切39后31、32等33，二万作将。
            live_hand = (12, 12, 15, 17, 21, 22, 23, 24, 25, 26, 31, 32, 39)
            self.assertGreater(search.progress(live_hand, (), 16), 0)

    def test_exchange_memory_and_hidden_information(self):
        self.state.player_list[0].hand_tiles = [21, 21, 22, 23, 24, 25, 26, 27, 28, 29, 31, 32, 33, 34]
        self.flow.bot_exchange_memory = {0: (2, (11, 11, 11, 11, 12, 13))}
        view = observe(self.state, 0, self.flow)
        self.assertEqual(view.unseen[TILES.index(11)], 0)
        self.assertEqual(view.opponents[1].known.count(11), 4)
        self.state.player_list[1].hand_tiles.reverse()
        self.state.player_list[2].hand_tiles = [39] * 13
        self.state.tiles_list.reverse()
        self.assertEqual(view, observe(self.state, 0, self.flow))
        self.state.player_list[2].discard_tiles.append(11)
        self.assertEqual(observe(self.state, 0, self.flow).opponents[1].known.count(11), 3)

    def test_avoids_certain_deal_in_against_open_hand(self):
        player = self.state.player_list[0]
        player.hand_tiles = [12, 12, 12, 13, 14, 21, 22, 23, 24, 25, 26, 31, 26, 39]
        self.state.player_list[1].hand_tiles = [11, 12, 13, 14, 15, 16, 17, 18, 19, 22, 22, 27, 28]
        self.flow.open_hands.add(1)
        view = observe(self.state, 0, self.flow)
        self.assertGreater(Search(view).risk(26), Search(view).risk(39))
        result = evaluate_action(view, "hand", ("cut",), (26, 39), {})
        self.assertEqual(result["TileId"], 39)

    def test_small_self_draw_only_and_sea_bonus_follow_room_rules(self):
        view = replace(observe(self.state, 0), self_draw_small=True, no_dealer=True, small_score=2, big_score=8)
        search = Search(view)
        self.assertEqual(search.payments(("小胡",)), (6, 0))
        self.assertEqual(search.payments(("海底",)), (24, 8))
        capped = Search(replace(view, cap_type="score", cap=5))
        self.assertEqual(capped.payments(("海底",)), (15, 5))

    def test_locked_known_tiles_cannot_be_counted_as_future_draws_or_discards(self):
        self.flow.bot_exchange_memory = {0: (2, (33, 33, 33, 33, 12, 13))}
        self.state.player_list[0].hand_tiles = [12, 12, 13, 14, 15, 21, 22, 23, 24, 25, 26, 31, 32]
        view = observe(self.state, 0, self.flow)
        hand = tuple(sorted(view.hand))
        self.assertGreater(Search(replace(view, forbidden=False)).live_wait(hand, ()), 0)
        self.flow.reported_ready.add(2)
        locked = replace(observe(self.state, 0, self.flow), forbidden=False)
        self.assertEqual(Search(locked).live_wait(hand, ()), 0)

    def test_exchange_is_reproducible_and_uses_only_own_tiles(self):
        from collections import Counter
        view = observe(self.state, 0, self.flow)
        tiles = exchange_selection(view)
        self.assertEqual(len(tiles), 6)
        self.assertTrue(Counter(tiles) <= Counter(view.hand))
        self.assertLessEqual(len({t // 10 for t in tiles}), 2)
        self.assertEqual(tiles, exchange_selection(replace(view, hand=view.hand[::-1])))

    async def test_real_exchange_router_uses_legal_fallback(self):
        state = self.state
        state.action_dict[0] = ["cut"]
        self.flow.phase = "hand"
        tile = state.player_list[0].hand_tiles[-1]
        default = lambda _: {"action_type": "cut", "TileId": tile}
        with patch("server.gamestate.public.ai.bot_executor.run_room_bot_cpu", side_effect=TimeoutError):
            self.assertEqual(await self.flow.bot_action(0, default), default(0))
        for rule in ("classic_double_bird", "exchange_six"):
            self.assertIsNone(guobiao_heuristic_bot_reject_reason(
                {"room_rule": "changsha", "sub_rule": f"changsha/{rule}"}))

    async def test_second_exchange_replaces_the_first_known_recipient(self):
        async def compute(state, fn, *args):
            return fn(*args)
        with patch("server.gamestate.public.ai.bot_executor.run_room_bot_cpu", compute):
            for dice in ((1, 2), (1, 1)):
                await self.flow.exchange(dice=dice)
                recipient = -self.flow.source_offset % 4
                sent = tuple(self.flow.submissions[0])
                self.assertEqual(self.flow.bot_exchange_memory[0], (recipient, sent))
                self.assertLessEqual(len({t // 10 for t in sent}), 2)
        self.assertEqual(self.flow.completed_exchange_rounds, 2)
        self.flow.reset()
        self.assertFalse(self.flow.bot_exchange_memory)

    async def test_timely_human_answer_survives_another_seats_computation(self):
        state = make_state(bot_seats=(0,))
        state.player_list[0].user_id = 3
        flow = state.exchange_six
        elapsed = [0.1, 0.1, 0.1, 0.1]
        async def calculating(seat, default):
            accepted = await flow.submit(1, "changsha_open_hand", action_tick=state.server_action_tick)
            self.assertTrue(accepted)
            elapsed[1] = 1000
            return default(seat)
        with patch.object(flow, "bot_action", calculating), patch(
                "server.gamestate.game_changsha.exchange_six.get_ask_elapsed",
                side_effect=lambda game, seat: elapsed[seat]):
            answers = await flow.run_stage("declarations", {0: ["pass"], 1: ["changsha_open_hand", "pass"]},
                                           lambda _: {"action_type": "pass"})
        self.assertEqual(answers[1]["action_type"], "changsha_open_hand")
        self.assertIn(1, flow.open_hands)
