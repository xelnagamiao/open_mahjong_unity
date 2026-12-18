import asyncio
import unittest
from types import SimpleNamespace
from unittest.mock import AsyncMock, patch

from .test_exchange_six import make_state
from .exchange_six import RedealApproved
from ..public.vote_manager import get_or_create_vote_manager


class VoteTests(unittest.IsolatedAsyncioTestCase):
    async def test_options_default_off(self):
        state = make_state()
        flow = state.exchange_six
        del flow.offer_early_birds
        flow.blind_kong = True
        self.assertFalse(state.early_birds_enabled)
        await asyncio.wait_for(flow.offer_early_birds(0), .5)
        self.assertNotIn("big_hu_points", flow.restore_payload(0))

    async def test_points_ignore_birds_and_count_each_payer(self):
        for fans, payer, expected in [(["小胡"], None, 2), (["清一色"], None, 5),
                                      (["清一色"], 1, 1), (["清一色"], 3, 3),
                                      (["清一色", "碰碰胡"], None, 8)]:
            with self.subTest(fans=fans, payer=payer):
                state = make_state()
                state.big_hu_points_enabled = True
                flow = state.exchange_six
                flow.open_hands.add(3)
                flow.reported_ready.add(3)
                flow.early_birds = [11, 11, 11]
                flow.payer = payer
                state.hu_class = "hu_self" if payer is None else "hu_first"
                flow.wins = {0: [{"fans": fans, "tiles": [11], "hand": [11]}]}
                await flow.settle()
                self.assertEqual(flow.restore_payload(0)["big_hu_points"], [expected, 0, 0, 0])
                self.assertEqual(flow.settlements[0]["big_hu_gain"], expected)
                messages = state.game_server.user_id_to_connection[100].websocket.messages
                info = next(m["show_result_info"] for m in messages if "show_result_info" in m)
                self.assertEqual(info["big_hu_points"], [expected, 0, 0, 0])
                self.assertIn(f"玩家1 大胡积分 +{expected}", info["hu_fan"])
                flow.reset()
                self.assertEqual(state.player_list[0].big_hu_points, expected)
                state._make_player_next_dealer(1)
                state.room_id = 123
                await state.player_reconnect(100)
                restored = next(m["game_info"] for m in messages if m.get("game_info"))
                self.assertEqual(restored["exchange_six_info"]["big_hu_points"], [0, 0, 0, expected])

    async def wait_until(self, predicate):
        for _ in range(200):
            if predicate():
                return
            await asyncio.sleep(.005)
        self.fail("stage did not start")

    async def test_redeal_rolls_back_and_keeps_seats(self):
        state = make_state((2, 3))
        flow = state.exchange_six
        manager = get_or_create_vote_manager(state)
        flow.redeal_open = True
        state.player_list[0].score += 6
        for p in state.player_list[1:]:
            p.score -= 2
        task = asyncio.create_task(flow.run_stage("hand", {0: ["cut"]}, lambda _: {}))
        await self.wait_until(flow.can_redeal)
        self.assertTrue((await manager.initiate_vote(100, "redeal"))[0])
        self.assertEqual(manager._build_payload()["vote_info"]["agree"], 3)
        self.assertFalse((await manager.cast_vote(100, "refuse"))[0])
        self.assertFalse(await flow.submit(0, "cut", action_tick=state.server_action_tick,
                                          tile_id=state.player_list[0].hand_tiles[0]))
        await manager.cast_vote(101, "agree")
        with self.assertRaises(RedealApproved):
            await asyncio.wait_for(task, 2)
        self.assertEqual([p.score for p in state.player_list], [0]*4)
        self.assertFalse(flow.can_redeal())

    async def test_vote_timeout_offline_does_not_auto_agree(self):
        state = make_state()
        state.player_list[3].tag_list.append("offline")
        manager = get_or_create_vote_manager(state)
        with patch("server.gamestate.public.vote_manager.VOTE_TIMEOUT", .08):
            vote = await manager.start_exchange_vote(100, "early_birds")
            for uid in (101, 102):
                await manager.cast_vote(uid, "agree")
            self.assertFalse(vote.done())
            self.assertFalse(await asyncio.wait_for(vote, 1))
        self.assertEqual(manager.phase, "idle")

    async def test_real_bird_choice_approval_and_rejection(self):
        for approve in (True, False):
            state = make_state()
            flow = state.exchange_six
            state.player_list[0].hand_tiles = [11,12,13,14,15,16,21,22,23,31,32,33,25]
            state.early_birds_enabled = True
            del flow.offer_early_birds
            manager = get_or_create_vote_manager(state)
            state.tiles_list = [11, 12]
            await flow.offer_early_birds(0)
            self.assertIsNone(flow.early_birds)
            state.tiles_list = [11, 12, 13]
            task = asyncio.create_task(flow.offer_early_birds(0))
            await self.wait_until(lambda: flow.phase == "early_bird_choice")
            self.assertTrue(await flow.submit(0, "changsha_early_birds", action_tick=state.server_action_tick))
            await self.wait_until(lambda: manager.phase == "voting")
            for uid in (101, 102, 103):
                await manager.cast_vote(uid, "agree" if approve else "refuse")
                if not approve:
                    break
            await asyncio.wait_for(task, 1)
            self.assertEqual(state.tiles_list, [] if approve else [11, 12, 13])
            self.assertEqual(flow.early_birds, [11, 12, 13] if approve else None)
            self.assertFalse(flow.open_hands)

    def ready(self):
        state = make_state()
        flow = state.exchange_six
        state.current_player_index = 0
        player = state.player_list[0]
        player.hand_tiles = [11]*3 + [13]*3 + [14]*3 + [15]
        player.combination_tiles = ["G19"]
        flow.lock_patterns(0)
        flow.early_birds = [11, 12, 13]
        flow.open_hands.add(1)
        return state, flow

    async def test_failure_reverses_per_player_win(self):
        scores = []
        for hit in (True, False):
            state, flow = self.ready()
            await flow.resolve_kong_batch([15] if hit else [31])
            self.assertEqual(bool(flow.early_failure), not hit)
            if not hit:
                self.assertEqual(flow.early_failure[0][0]["tiles"], [15])
                self.assertIn("碰碰胡", flow.early_failure[0][0]["fans"])
            with patch.object(state, "_draw_changsha_birds", side_effect=AssertionError):
                await flow.settle()
            if not hit:
                messages = state.game_server.user_id_to_connection[100].websocket.messages
                info = next(m["show_result_info"] for m in messages if "show_result_info" in m)
                self.assertEqual(info["hu_fan"][0], f"提前看鸟未开，赔付 {-state.player_list[0].score} 分")
                self.assertIn("碰碰胡", info["hu_fan"][1])
                self.assertEqual(info["bird_tiles"], [11, 12, 13])
            self.assertEqual(flow.next_dealer, 0)
            self.assertEqual(flow.birds, [11, 12, 13])
            scores.append([p.score for p in state.player_list])
            self.assertEqual(sum(scores[-1]), 0)
        self.assertEqual(scores[0], [-n for n in scores[1]])
        self.assertEqual(scores[0][1], 2 * scores[0][2])

    async def blind_vote(self, pungs, remaining, hidden, replacement=36, *, continue_tile=None,
                         open_seats=(), ready_seats=()):
        from .test_exchange_six_locked_discard_kong import LowDice
        state = make_state()
        flow = state.exchange_six
        state.early_birds_enabled = True
        del flow.offer_early_birds
        player = state.player_list[0]
        player.combination_tiles = [f"k{tile}" for tile in pungs]
        player.combination_mask = [[1,tile,0,tile,0,tile] for tile in pungs]
        player.hand_tiles = [pungs[0], *remaining]
        flow.open_hands.update(open_seats)
        flow.reported_ready.update(ready_seats)
        for other in state.player_list[1:]:
            other.tag_list.append("peida")
        state.tiles_list = [hidden,32,33,34,23,24,33,34,replacement,37,23,24]
        with patch("server.gamestate.game_changsha.exchange_six.random.Random", return_value=LowDice()):
            task = asyncio.create_task(flow.before_draw("normal"))
            await self.wait_until(lambda: flow.phase == "before_draw")
            self.assertTrue(await flow.submit(0, "changsha_blind_kong", target_tile=pungs[0],
                                              action_tick=state.server_action_tick))
            await self.wait_until(lambda: flow.phase == "early_bird_choice")
            self.assertTrue(await flow.submit(0, "changsha_early_birds", action_tick=state.server_action_tick))
            await self.wait_until(lambda: flow.vote_outcome is not None)
            for uid in (101,102,103):
                await state.vote_manager.cast_vote(uid, "agree")
            if continue_tile is not None:
                await self.wait_until(lambda: flow.phase == "kong_continue")
                self.assertTrue(await flow.submit(0, "angang", target_tile=continue_tile,
                                                  action_tick=state.server_action_tick))
            await asyncio.wait_for(task, 2)
            if continue_tile is not None:
                await asyncio.wait_for(flow.draw_after_kong(), 2)
        self.assertEqual(flow.early_birds, [32,33,34])
        return state, flow

    async def test_blind_four_pungs_pay_same_even_if_hidden_breaks_pair_or_adds_fans(self):
        for pungs, draws in (([11,12,13,14], [15,25,12]), ([12,15,18,22], [25,26,15]),
                             ([11,19,21,29], [39,38])):
            for hidden in draws:
                with self.subTest(pungs=pungs, hidden=hidden):
                    state, flow = await self.blind_vote(pungs, [], hidden)
                    group = flow.early_failure[0][0]
                    self.assertCountEqual(group["fans"], ["碰碰胡","全求人","闷杠","杠上开花"])
                    self.assertEqual(group["tiles"], [])
                    await flow.settle()
                    self.assertEqual([p.score for p in state.player_list], [-384,128,128,128])

    async def test_blind_success_still_counts_actual_hand(self):
        for pungs, hidden, fan in (([11,12,13,14],15,"清一色"), ([12,15,18,22],25,"将将胡")):
            _, flow = await self.blind_vote(pungs, [], hidden, replacement=hidden)
            self.assertCountEqual(flow.wins[0][0]["fans"], [fan,"碰碰胡","全求人","闷杠","杠上开花"])

    async def test_blind_three_pungs_only_count_already_complete_triplets(self):
        for remaining, expected in (([12,12,13], []), ([12,12,12], ["碰碰胡"])):
            _, flow = await self.blind_vote([21,26,27], remaining, 13)
            self.assertCountEqual(flow.early_failure[0][0]["fans"], [*expected,"闷杠","杠上开花"])

    async def test_blind_continuation_cannot_add_all_exposed(self):
        state, flow = await self.blind_vote([21,26,27], [12]*3, 13, replacement=12, continue_tile=12)
        self.assertEqual(len(state.player_list[0].combination_tiles), 4)
        self.assertCountEqual(flow.early_failure[0][0]["fans"], ["碰碰胡","闷杠","杠上开花","杠上开花"])

    async def test_blind_failure_keeps_declarations_and_individual_bird_payments(self):
        state, flow = await self.blind_vote([12,15,18,22], [], 15, open_seats=(1,), ready_seats=(2,))
        state.big_hu_points_enabled = True
        await flow.settle()
        self.assertEqual([p.score for p in state.player_list], [-640,256,256,128])
        self.assertEqual([p.big_hu_points for p in state.player_list], [0]*4)
        loss = next(tick for tick in state.game_record["game_round"]["round_index_1"]["action_ticks"]
                    if tick[0] == "changsha_early_failure")
        self.assertEqual(loss[1][0]["payment"], -640)
        self.assertEqual(loss[2], [32,33,34])
        self.assertCountEqual(loss[1][0]["groups"][0]["fans"], ["碰碰胡","全求人","闷杠","杠上开花"])

    async def test_blind_failure_counts_declarers_own_open_hand(self):
        state, flow = await self.blind_vote([11,12,13,14], [], 15, open_seats=(0,))
        self.assertCountEqual(flow.early_failure[0][0]["fans"], ["碰碰胡","全求人","闷杠","杠上开花","明牌"])
        await flow.settle()
        self.assertEqual([p.score for p in state.player_list], [-768,256,256,256])

    async def test_real_reconnect_receipt(self):
        state = make_state()
        flow = state.exchange_six
        flow.phase = "exchange_repeat_choice"
        flow.source_offset = 2
        flow.submissions = {2: [11,11,12,13,14,15]}
        state.room_id = 123
        await state.player_reconnect(100)
        messages = state.game_server.user_id_to_connection[100].websocket.messages
        info = next(m["game_info"] for m in messages if m.get("game_info"))
        self.assertEqual(info["exchange_six_info"]["received_tiles"], flow.submissions[2])

    async def test_last_round_redeal_after_real_four_joy(self):
        state = make_state((1,2,3), dealt=False)
        state.big_hu_points_enabled = True
        state.exchange_round_count = 3
        state.game_server.gamestate_manager = SimpleNamespace(cleanup_game_state_complete=AsyncMock())
        state.db_manager = SimpleNamespace(store_changsha_game_record=lambda *args: "local")
        flow = state.exchange_six
        deals = []

        async def opening():
            deals.append((state.current_round, state.player_list[0].user_id, state.round_random_seed))
            flow.round_scores_before = {p.original_player_index: p.score for p in state.player_list}
            if len(deals) != 3:
                return
            flow.redeal_open = True
            seat = next(p.player_index for p in state.player_list if p.is_bot)
            state.player_list[seat].hand_tiles = [11]*4 + list(range(21,30))
            await flow.four_joy(seat, [11])
            self.assertEqual([p.big_hu_points for p in state.player_list], [0]*4)
            self.assertGreater(state.player_list[seat].record_counter.win_score, 0)
            vote = get_or_create_vote_manager(state)
            stage = asyncio.create_task(flow.run_stage("declarations", {
                next(p.player_index for p in state.player_list if not p.is_bot): ["pass"]
            }, lambda _: {"action_type": "pass"}))
            await self.wait_until(flow.can_redeal)
            self.assertTrue((await vote.initiate_vote(100, "redeal"))[0])
            await stage

        async def finish(first=False):
            state.game_status = "END"
        flow.opening = opening
        flow.hand_action = finish
        state.broadcast_game_start = AsyncMock()
        state.broadcast_game_end = AsyncMock()
        with patch("server.gamestate.game_changsha.ChangshaGameState.liuju_ready_wait_seconds", return_value=0):
            await asyncio.wait_for(state.game_loop_changsha(), 6)
        self.assertEqual([d[0] for d in deals], [1,2,3,3])
        self.assertEqual(deals[-1][1], deals[-2][1])
        self.assertNotEqual(deals[-1][2], deals[-2][2])
        self.assertTrue(flow.redeal_used)
        for player in state.player_list:
            self.assertEqual(player.score, 0)
            self.assertEqual(player.record_counter.win_score, 0)
            self.assertEqual(player.record_counter.zimo_times, 0)
            self.assertEqual(player.record_counter.recorded_fans, [])

    async def test_early_vote_draw_order_continue_and_pass(self):
        from .test_exchange_six_locked_discard_kong import LowDice
        for choice in ("pass", "timeout", "angang"):
            state = make_state()
            flow = state.exchange_six
            state.early_birds_enabled = True
            del flow.offer_early_birds
            flow.actual_draw_counts = {i: 2 for i in range(4)}
            state.player_list[0].hand_tiles = [11]*4 + [12]*3 + [14]*3 + [15]*2 + [16]*2
            state.player_list[0].has_draw_slot = True
            for player in state.player_list[1:]:
                player.tag_list.append("peida")
            await flow.declare_kong(0, 11, formal=True)
            locked = dict(flow.locked_patterns[0])
            state.tiles_list = [21,22,23,24,31,32,33,34,32,39,12,22,25,26]
            with patch("server.gamestate.game_changsha.exchange_six.random.Random", return_value=LowDice()):
                task = asyncio.create_task(flow.draw_after_kong())
                await self.wait_until(lambda: flow.phase == "early_bird_choice")
                self.assertFalse(flow.restore_payload(0)["kong_tiles"])
                self.assertTrue(await flow.submit(0, "changsha_early_birds", action_tick=state.server_action_tick))
                vm = get_or_create_vote_manager(state)
                await self.wait_until(lambda: vm.phase == "voting")
                for uid in range(101,104):
                    await vm.cast_vote(uid, "agree")
                await self.wait_until(lambda: flow.phase == "kong_continue")
                self.assertEqual(flow.early_birds, [21,22,23])
                self.assertEqual(state.tiles_list, [24,31,32,33,34,25,26])
                self.assertNotIn("buzhang", state.action_dict[0])
                events = [m["exchange_six_event"]["event"] for m in
                          state.game_server.user_id_to_connection[100].websocket.messages if "exchange_six_event" in m]
                self.assertLess(events.index("early_hands"), events.index("early_birds"))
                self.assertLess(events.index("early_birds"), events.index("kong_public"))
                if choice == "timeout":
                    state._ask_delivered_at[0] -= state.player_list[0].remaining_time + state.step_time + 1
                    state.action_events[0].set()
                else:
                    self.assertTrue(await flow.submit(0, choice, target_tile=12, action_tick=state.server_action_tick))
                await asyncio.wait_for(task, 1)
                if choice == "angang":
                    self.assertEqual(flow.locked_patterns[0], locked)
                    await asyncio.wait_for(flow.draw_after_kong(), 1)
                    self.assertEqual(flow.early_continuations, 1)
                    self.assertEqual(flow.early_birds, [21,22,23])
                self.assertEqual(state.game_status, "END")
                self.assertEqual(flow.early_failure[0][0]["fans"].count("杠上开花"), 1 + int(choice == "angang"))

    async def test_first_discard_or_confirmed_kong_closes_redeal(self):
        for action, tile in (("cut", 25), ("angang", 11)):
            state = make_state()
            flow = state.exchange_six
            state.current_player_index = 0
            flow.redeal_open = True
            state.player_list[0].hand_tiles = [11]*4 + [21]*3 + [12,13,14,22,23,24,25]
            state.player_list[0].has_draw_slot = True
            task = asyncio.create_task(flow.hand_action(first=True))
            await self.wait_until(flow.can_redeal)
            self.assertTrue(await flow.submit(0, action, tile_id=tile, target_tile=tile,
                                              action_tick=state.server_action_tick))
            manager = get_or_create_vote_manager(state)
            self.assertFalse((await manager.initiate_vote(101, "redeal"))[0])
            await asyncio.wait_for(task, 2)
            self.assertFalse(flow.redeal_open)
            self.assertFalse((await manager.initiate_vote(102, "redeal"))[0])

    async def test_redeal_router_rejects_stale_ballots_and_resumes_hand(self):
        from ..gamestate_router import handle_vote_start, handle_vote_response
        state = make_state()
        flow = state.exchange_six
        flow.redeal_open = True
        server = state.game_server
        server.gamestate_manager = SimpleNamespace(get_game_state_by_gamestate_id=lambda _: state)
        task = asyncio.create_task(flow.run_stage("hand", {0: ["pass"]}, lambda _: {"action_type": "pass"}))
        await self.wait_until(flow.can_redeal)
        vm = get_or_create_vote_manager(state)
        socket = server.user_id_to_connection[100].websocket
        data = {"gamestate_id": state.gamestate_id, "vote_type": "redeal", "deal_id": 0}
        await handle_vote_start(server, "conn-0", data, socket)
        self.assertFalse(vm.is_busy())
        data["deal_id"] = state.round_index
        await handle_vote_start(server, "conn-0", data, socket)
        self.assertTrue(vm.is_busy())
        data.update(vote="refuse", exchange_vote_id="old")
        await handle_vote_response(server, "conn-1", data, socket)
        self.assertTrue(vm.is_busy())
        data["exchange_vote_id"] = vm.exchange_vote_id
        await handle_vote_response(server, "conn-1", data, socket)
        await self.wait_until(lambda: flow.vote_outcome is None)
        self.assertFalse(vm.is_busy())
        self.assertFalse(flow.can_redeal())
        self.assertTrue(await flow.submit(0, "pass", action_tick=state.server_action_tick))
        await asyncio.wait_for(task, 1)

    async def test_multiple_hits_are_automatic(self):
        state, flow = self.ready()
        await asyncio.wait_for(flow.resolve_kong_batch([15, 15, 39]), 1)
        self.assertEqual(flow.wins[0][0]["tiles"], [15, 15])
        self.assertEqual(flow.wins[0][0]["fans"].count("杠上开花"), 2)
        self.assertFalse(flow.early_failure)

    async def test_blind_kong_conceals_draw_through_ballot_and_bird_reveal(self):
        state = make_state()
        flow = state.exchange_six
        state.early_birds_enabled = True
        del flow.offer_early_birds
        for other in state.player_list[1:]:
            other.tag_list.append("peida")
        state.player_list[0].hand_tiles = [12]*4 + [21,22,23,24,25,26,31,32,33]
        state.tiles_list = [19,11,13,14] + [37,38,39]*10
        snapshots = []
        async def capture(seconds):
            snapshots.append(flow.restore_payload(1))
        flow.present_opening_sleep = capture
        broadcast = state.broadcast_do_action
        during_send = []

        async def capture_deal(**kwargs):
            if kwargs["action_list"] == ["deal_gang_tile"]:
                during_send.append(flow.restore_payload(1))
                during_send.append(flow.restore_payload(2, private_notices=False))
            await broadcast(**kwargs)

        state.broadcast_do_action = capture_deal
        task = asyncio.create_task(flow.before_draw("normal"))
        await self.wait_until(lambda: flow.phase == "before_draw")
        self.assertTrue(await flow.submit(0, "changsha_blind_kong", target_tile=12,
                                          action_tick=state.server_action_tick))
        await self.wait_until(lambda: flow.phase == "early_bird_choice")
        self.assertTrue(await flow.submit(0, "changsha_early_birds", action_tick=state.server_action_tick))
        await self.wait_until(lambda: flow.vote_outcome is not None)
        for uid in (101,102,103):
            await state.vote_manager.cast_vote(uid, "agree")
        await asyncio.wait_for(task, 2)
        self.assertEqual([p["phase"] for p in snapshots], ["early_hands","early_birds","blind_kong_public"])
        self.assertIsNone(snapshots[0]["early_birds"])
        self.assertEqual(snapshots[1]["early_birds"], [11,13,14])
        self.assertEqual(len(during_send), 2)
        for snapshot in snapshots + during_send:
            self.assertTrue(snapshot["hidden_draw_pending"])
            self.assertEqual(len(snapshot["open_hands"]), 4)
            self.assertNotIn(19, snapshot["open_hands"]["0"])
            self.assertEqual(snapshot["open_hand_seats"], [])
        self.assertIn(19, flow.restore_payload(1)["open_hands"]["0"])
        self.assertTrue(flow.early_failure)
        self.assertIn("闷杠", flow.early_failure[0][0]["fans"])

    async def test_rejected_vote_keeps_original_kong_batch_and_wall(self):
        outcomes = []
        for vote in (False, True):
            state, flow = self.ready()
            flow.early_birds = None
            state.pending_gang_forced_discard = True
            state.tiles_list = [31,32,33,34]*8
            for other in state.player_list[1:]:
                other.tag_list.append("peida")
            if vote:
                state.early_birds_enabled = True
                del flow.offer_early_birds
            task = asyncio.create_task(flow.draw_after_kong())
            if vote:
                await self.wait_until(lambda: flow.phase == "early_bird_choice")
                await flow.submit(0, "changsha_early_birds", action_tick=state.server_action_tick)
                await self.wait_until(lambda: flow.vote_outcome is not None)
                await state.vote_manager.cast_vote(101, "refuse")
            await asyncio.wait_for(task, 1)
            outcomes.append((state.tiles_list, state.player_list[0].discard_tiles, state.game_status, flow.kong_dice))
            self.assertIsNone(flow.early_birds)
        self.assertEqual(outcomes[0], outcomes[1])
