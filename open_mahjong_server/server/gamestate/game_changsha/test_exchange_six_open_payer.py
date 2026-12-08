import asyncio
import time
import unittest
from unittest.mock import patch

from server.gamestate.game_changsha.test_exchange_six import make_state
from server.gamestate.public.ai.get_action import get_action


SMALL_WAIT = [12, 12, 12, 13, 14, 21, 22, 23, 24, 25, 26, 31, 32]


class ExchangeSixOpenPayerTests(unittest.IsolatedAsyncioTestCase):
    async def wait_phase(self, state, phase):
        for _ in range(200):
            if state.exchange_six.phase == phase and state.waiting_players_list:
                return
            await asyncio.sleep(.001)
        self.fail(f"未进入阶段 {phase}")


    async def choose(self, state, seat, action, target=0, tick=None):
        await get_action(state, f"conn-{seat}", action, action == "cut", target if action == "cut" else 0, 0, target,
                         action_tick=state.server_action_tick if tick is None else tick)


    def state(self):
        state = make_state()
        state.exchange_six.actual_draw_counts = {seat: 2 for seat in range(4)}
        return state


    async def test_open_discarder_lifts_small_hu_ban_and_pays_big_hu(self):
        state = self.state()
        flow = state.exchange_six
        state.player_list[1].hand_tiles = list(SMALL_WAIT)
        for seat in (2, 3):
            state.player_list[seat].tag_list.append("peida")
        flow.small_hu_forbidden_seat = 1
        self.assertEqual(flow.result(1, 33), (0, []))
        flow.open_hands.add(0)
        task = asyncio.create_task(flow.claims([33], allow_meld=False))
        await self.wait_phase(state, "claims")
        self.assertIn("hu_first", state.action_dict[1])
        await self.choose(state, 1, "hu_first")
        await asyncio.wait_for(task, 1)
        with patch.object(state, "_draw_changsha_birds", return_value=[]):
            await flow.settle()
        self.assertEqual([player.score for player in state.player_list], [-8, 8, 0, 0])

    async def test_forbidden_self_draw_with_open_payer_keeps_payment_specific_scores(self):
        for open_seats, expected in (({0}, [-8, 12, -2, -2]), ({0, 2}, [-8, 18, -8, -2])):
            with self.subTest(open_seats=open_seats):
                state = self.state()
                flow = state.exchange_six
                state.current_player_index = 1
                state.player_list[1].hand_tiles = SMALL_WAIT + [33]
                state.player_list[1].has_draw_slot = True
                flow.small_hu_forbidden_seat = 1
                flow.open_hands.update(open_seats)
                task = asyncio.create_task(flow.hand_action())
                try:
                    await self.wait_phase(state, "hand")
                    self.assertIn("hu_self", state.action_dict[1])
                    packet = flow.stage_packet(1)
                    self.assertEqual(packet.type, "gamestate/changsha/broadcast_hand_action")
                    self.assertIn("hu_self", packet.ask_hand_action_info.action_list)
                    await self.choose(state, 1, "hu_self")
                    await asyncio.wait_for(task, 1)
                    self.assertEqual(flow.wins[1][0]["fans"], ["小胡"])
                    with patch.object(state, "_draw_changsha_birds", return_value=[]):
                        await flow.settle()
                    self.assertEqual([player.score for player in state.player_list], expected)
                finally:
                    task.cancel()
                    await asyncio.gather(task, return_exceptions=True)

    async def test_other_open_player_does_not_lift_ban_for_undeclared_discarder(self):
        state = self.state()
        flow = state.exchange_six
        flow.small_hu_forbidden_seat = 1
        flow.open_hands.add(2)
        state.player_list[1].hand_tiles = list(SMALL_WAIT)
        for seat in (2, 3):
            state.player_list[seat].tag_list.append("peida")
        self.assertFalse(await flow.claims([33], allow_meld=False))
        self.assertFalse(flow.wins)

    async def test_forbidden_self_draw_without_declared_payer_stays_blocked(self):
        state = self.state()
        flow = state.exchange_six
        state.current_player_index = 1
        state.player_list[1].hand_tiles = SMALL_WAIT + [33]
        state.player_list[1].has_draw_slot = True
        flow.small_hu_forbidden_seat = 1
        task = asyncio.create_task(flow.hand_action())
        try:
            await self.wait_phase(state, "hand")
            self.assertNotIn("hu_self", state.action_dict[1])
            await self.choose(state, 1, "cut", target=33)
            await asyncio.wait_for(task, 1)
        finally:
            task.cancel()
            await asyncio.gather(task, return_exceptions=True)

    async def test_bot_uses_same_forbidden_self_draw_eligibility(self):
        state = make_state(bot_seats=(1,))
        flow = state.exchange_six
        flow.actual_draw_counts = {seat: 2 for seat in range(4)}
        state.current_player_index = 1
        state.player_list[1].hand_tiles = SMALL_WAIT + [33]
        state.player_list[1].has_draw_slot = True
        flow.small_hu_forbidden_seat = 1
        flow.open_hands.add(0)
        await asyncio.wait_for(flow.hand_action(), 2)
        self.assertIn(1, flow.wins)
        self.assertIsNone(flow.payer)

    async def test_open_payer_does_not_relax_shape_or_grant_a_draw_slot(self):
        for invalid in ("non_jiang", "disqualified", "no_draw"):
            with self.subTest(invalid=invalid):
                state = self.state()
                flow = state.exchange_six
                state.current_player_index = 1
                hand = (SMALL_WAIT + [33] if invalid != "non_jiang" else
                        [11,11,12,13,14,21,22,23,24,25,26,31,32,33])
                state.player_list[1].hand_tiles = hand
                state.player_list[1].has_draw_slot = invalid != "no_draw"
                flow.small_hu_forbidden_seat = 1
                flow.open_hands.add(0)
                if invalid == "disqualified":
                    flow.disqualified.add(1)
                task = asyncio.create_task(flow.hand_action())
                try:
                    await self.wait_phase(state, "hand")
                    self.assertNotIn("hu_self", state.action_dict[1])
                finally:
                    task.cancel()
                    await asyncio.gather(task, return_exceptions=True)
