"""杠摇锁手后，接他家第四张保听直杠的真实操作回归。"""
import asyncio
import unittest
from unittest.mock import patch

from .test_exchange_six import make_state
from .broadcast import reconnected_send_pending_ask
from ..public.ai.get_action import get_action
from ..public.ai.bot_executor import run_room_bot_cpu


class LowDice:
    def randint(self, lower, upper):
        return 1


class LockedDiscardKongTests(unittest.IsolatedAsyncioTestCase):
    async def wait_phase(self, state, task, phase, seat=1, after_tick=None):
        for _ in range(300):
            if (state.exchange_six.phase == phase and seat in state.waiting_players_list
                    and (after_tick is None or state.server_action_tick > after_tick)):
                return
            if task.done():
                await task
                self.fail(f"未提供{phase}阶段的座位{seat}操作")
            await asyncio.sleep(.001)
        self.fail(f"未进入{phase}")

    async def action(self, state, seat, action, tile=0, tick=None):
        await get_action(state, f"conn-{seat}", action, False, tile if action == "cut" else 0,
                         0, tile, action_tick=state.server_action_tick if tick is None else tick)

    def state(self, *, bot=False):
        state = make_state(bot_seats=(1,) if bot else ())
        flow = state.exchange_six
        flow.actual_draw_counts = {seat: 2 for seat in range(4)}
        for seat in (0, 2, 3):
            state.player_list[seat].tag_list.append("peida")
        return state

    async def test_real_open_kong_then_opponent_discard_offers_locked_straight_kong(self):
        state = self.state()
        flow = state.exchange_six
        player = state.player_list[1]
        player.hand_tiles = [11]*4 + [21]*3 + [12,13,14,22,23,24,25]
        player.has_draw_slot = True
        state.current_player_index = 1
        task = asyncio.create_task(flow.hand_action())
        try:
            await self.wait_phase(state, task, "hand")
            await self.action(state, 1, "angang", 11)
            await asyncio.wait_for(task, 1)
        finally:
            task.cancel()
            await asyncio.gather(task, return_exceptions=True)
        self.assertTrue(player.open_kong_locked)
        original_hand = list(player.hand_tiles)
        state.tiles_list = [15,16,17,18,19,26,27,28,29,35,36,37,38,39,15,16,17,18,19,26,
                            15,16,17,18,33,34,31,32,35,36]
        with patch("server.gamestate.game_changsha.exchange_six.random.Random", return_value=LowDice()):
            await flow.draw_after_kong()
        self.assertFalse(flow.wins)
        self.assertEqual(player.hand_tiles, original_hand)
        self.assertEqual(player.discard_tiles, [31,32,33,34])

        # 第四张来自另一家真实切牌，而非直接塞进锁手玩家原手。
        state.current_player_index = 0
        state.player_list[0].hand_tiles = [21] + [12,13,14,15,16,17,18,19,22,23,24,25,26]
        state.player_list[0].has_draw_slot = True
        task = asyncio.create_task(flow.hand_action())
        try:
            await self.wait_phase(state, task, "hand", 0)
            await self.action(state, 0, "cut", 21)
            await asyncio.wait_for(task, 1)
        finally:
            task.cancel()
            await asyncio.gather(task, return_exceptions=True)

        task = asyncio.create_task(flow.claims([21]))
        try:
            await self.wait_phase(state, task, "claims")
            self.assertEqual(flow.targets[1]["gang"], [21])
            self.assertTrue(set(state.action_dict[1]) <= {"gang", "pass"})
            messages = state.game_server.user_id_to_connection[101].websocket.messages
            initial = next(m["ask_other_action_info"] for m in reversed(messages)
                           if m["type"] == "gamestate/changsha/ask_other_action")
            self.assertIn("gang", initial["action_list"])
            self.assertEqual(initial["exchange_six_info"]["targets"]["gang"], [21])
            await reconnected_send_pending_ask(state, 101)
            packet = state.game_server.user_id_to_connection[101].websocket.messages[-1]
            self.assertEqual(packet["type"], "gamestate/changsha/ask_other_action")
            ask_info = packet["ask_other_action_info"]
            self.assertIn("gang", ask_info["action_list"])
            self.assertEqual(ask_info["exchange_six_info"]["targets"]["gang"], [21])
            self.assertEqual(ask_info["exchange_six_info"]["phase"], "claims")
            await self.action(state, 1, "gang", 21, tick=state.server_action_tick-1)
            self.assertEqual(player.hand_tiles, original_hand)
            from types import SimpleNamespace
            from server.gamestate.gamestate_router import handle_gamestate_message
            state.game_server.gamestate_manager = SimpleNamespace(get_game_state_by_gamestate_id=lambda gid: state)
            await handle_gamestate_message(state.game_server, "conn-1", {
                "type": "gamestate/GB/send_action", "gamestate_id": state.gamestate_id,
                "action": "gang", "targetTile": 21, "action_tick": initial["action_tick"],
            }, state.game_server.user_id_to_connection[101].websocket)
            await asyncio.wait_for(task, 1)
        finally:
            task.cancel()
            await asyncio.gather(task, return_exceptions=True)
        self.assertEqual(player.combination_tiles, ["G11", "g21"])
        self.assertNotIn(21, state.player_list[0].discard_tiles)
        self.assertEqual(state.pending_gang_replacement_count, 4)
        self.assertTrue(player.open_kong_locked)
        self.assertTrue(flow.waits(1))
        self.assertEqual(len(player.hand_tiles), 7)

    async def test_locked_straight_kong_refreshes_hand_patterns(self):
        for reported in (False, True):
            with self.subTest(reported=reported):
                state = self.state()
                flow = state.exchange_six
                player = state.player_list[1]
                player.hand_tiles = [21]*3 + [25]
                player.combination_tiles = ["g12", "g13", "g22"]
                player.combination_mask = [[1,tile,0,tile,0,tile,0,tile] for tile in (12,13,22)]
                player.open_kong_locked = True
                if reported:
                    flow.reported_ready.add(1)
                flow.lock_patterns(1)
                original = dict(flow.locked_patterns[1])
                self.assertNotIn("全求人", original[25])
                state.player_list[0].discard_tiles = [21]
                task = asyncio.create_task(flow.claims([21]))
                try:
                    await self.wait_phase(state, task, "claims")
                    self.assertIn("gang", state.action_dict[1])
                    self.assertNotIn("buzhang", state.action_dict[1])
                    await self.action(state, 1, "gang", 21)
                    await asyncio.wait_for(task, 1)
                finally:
                    task.cancel()
                    await asyncio.gather(task, return_exceptions=True)
                self.assertIn("全求人", flow.locked_patterns[1][25])
                self.assertNotEqual(flow.locked_patterns[1], original)
                self.assertIn("全求人", flow.result(1, 25)[1])
                self.assertEqual(player.waiting_tiles, flow.waits(1))
                ticks = state.game_record["game_round"]["round_index_1"]["action_ticks"]
                locks = [tick for tick in ticks if tick[0] == "changsha_lock_patterns"]
                self.assertEqual(len(locks), 2)
                self.assertIn("全求人", locks[-1][2][25])

                # 后一批杠牌胡到25时，实际结果与结算都应包含新形成的全求人。
                state.tiles_list = [15,16,17,18,19,26,27,28,29,35,36,37,38,39,15,16,17,18,19,26,
                                    15,16,17,18,33,25,31,32,35,36]
                with patch("server.gamestate.game_changsha.exchange_six.random.Random", return_value=LowDice()):
                    task = asyncio.create_task(flow.draw_after_kong())
                    try:
                        await self.wait_phase(state, task, "kong_self_win")
                        await self.action(state, 1, "hu_self", 25)
                        await asyncio.wait_for(task, 1)
                    finally:
                        task.cancel()
                        await asyncio.gather(task, return_exceptions=True)
                self.assertIn("全求人", flow.wins[1][0]["fans"])
                with patch.object(state, "_draw_changsha_birds", return_value=[]):
                    await flow.settle()
                payment = 64 if reported else 32
                self.assertEqual([entry.score for entry in state.player_list],
                                 [-payment, 3*payment, -payment, -payment])

    def locked_state(self, hand=None):
        state = self.state()
        player = state.player_list[1]
        player.hand_tiles = list(hand if hand is not None else [21]*3 + [12,13,14,22,23,24,25])
        player.combination_tiles = ["G11"]
        player.combination_mask = [[0,11]*4]
        player.open_kong_locked = True
        state.exchange_six.lock_patterns(1)
        state.player_list[0].discard_tiles = [21]
        return state

    async def test_kong_that_breaks_ready_hand_does_not_unlock_other_melds(self):
        state = self.locked_state([25]*3 + [21]*4 + [22,23,23])
        flow = state.exchange_six
        self.assertEqual(flow.waits(1), {24})
        state.player_list[0].discard_tiles = [25]
        before = list(state.player_list[1].hand_tiles)
        self.assertFalse(await flow.claims([25]))
        self.assertFalse(flow.targets[1])
        self.assertEqual(state.player_list[1].hand_tiles, before)
        self.assertEqual(state.player_list[1].combination_tiles, ["G11"])

    async def test_timeout_pass_preserves_locked_hand(self):
        state = self.locked_state()
        flow = state.exchange_six
        before = list(state.player_list[1].hand_tiles)
        frozen = dict(flow.locked_patterns[1])
        task = asyncio.create_task(flow.claims([21]))
        try:
            await self.wait_phase(state, task, "claims")
            with patch("server.gamestate.game_changsha.exchange_six.get_ask_elapsed", return_value=100):
                await self.action(state, 1, "gang", 21)
                self.assertFalse(await asyncio.wait_for(task, 1))
        finally:
            task.cancel()
            await asyncio.gather(task, return_exceptions=True)
        self.assertEqual(state.player_list[1].hand_tiles, before)
        self.assertEqual(flow.locked_patterns[1], frozen)
        self.assertEqual(state.player_list[0].discard_tiles, [21])

    async def test_short_wall_does_not_offer_locked_straight_kong(self):
        state = self.locked_state()
        state.tiles_list = [39]
        self.assertFalse(await state.exchange_six.claims([21]))
        self.assertFalse(state.exchange_six.targets[1])

    async def test_reported_ready_without_prior_open_kong_keeps_existing_meld_restriction(self):
        state = self.state()
        state.player_list[1].hand_tiles = [21]*3 + [12,13,14,22,23,24,31,32,33,25]
        state.exchange_six.reported_ready.add(1)
        state.player_list[0].discard_tiles = [21]
        self.assertFalse(await state.exchange_six.claims([21]))
        self.assertFalse(state.exchange_six.targets[1])

    async def test_robbed_locked_straight_kong_keeps_original_hand_and_patterns(self):
        state = self.locked_state()
        flow = state.exchange_six
        other = state.player_list[2]
        other.tag_list.remove("peida")
        other.hand_tiles = [22,23,12,13,14,24,25,26,31,32,33,25,25]
        before = list(state.player_list[1].hand_tiles)
        frozen = dict(flow.locked_patterns[1])
        wall = list(state.tiles_list)
        task = asyncio.create_task(flow.claims([21]))
        try:
            await self.wait_phase(state, task, "claims")
            original_tick = state.server_action_tick
            await self.action(state, 1, "gang", 21)
            # 普通小胡先过，再接升番的抢杠胡，验证实际嵌套响应窗口。
            await self.action(state, 2, "pass")
            await self.wait_phase(state, task, "claims_recheck", 2, after_tick=original_tick)
            recheck_tick = state.server_action_tick
            await self.action(state, 2, "pass")
            await self.wait_phase(state, task, "claims", 2, after_tick=recheck_tick)
            self.assertIn("hu_first", state.action_dict[2])
            await self.action(state, 2, "hu_first", 21)
            await asyncio.wait_for(task, 1)
        finally:
            task.cancel()
            await asyncio.gather(task, return_exceptions=True)
        self.assertEqual(flow.payer, 1)
        self.assertIn(2, flow.wins)
        self.assertEqual(state.player_list[1].hand_tiles, before)
        self.assertEqual(flow.locked_patterns[1], frozen)
        self.assertEqual(state.player_list[1].combination_tiles, ["G11"])
        self.assertEqual(state.tiles_list, wall)

    async def test_real_bot_selector_receives_locked_straight_kong_target(self):
        state = self.state(bot=True)
        flow = state.exchange_six
        player = state.player_list[1]
        player.hand_tiles = [21]*3 + [25]
        player.combination_tiles = ["g12", "g13", "g22"]
        player.combination_mask = [[1,tile,0,tile,0,tile,0,tile] for tile in (12,13,22)]
        player.open_kong_locked = True
        flow.lock_patterns(1)
        state.player_list[0].discard_tiles = [21]
        # 只观察执行器收到的候选，仍由真实进程内的策略选择杠或过。
        with patch("server.gamestate.public.ai.bot_executor.run_room_bot_cpu", wraps=run_room_bot_cpu) as executor:
            await asyncio.wait_for(flow.claims([21]), 3)
        self.assertTrue(executor.called)
        args = executor.call_args.args
        self.assertIn("gang", args[6])
        self.assertEqual(args[7]["gang"], (21,))
        self.assertNotIn("buzhang", args[6])
