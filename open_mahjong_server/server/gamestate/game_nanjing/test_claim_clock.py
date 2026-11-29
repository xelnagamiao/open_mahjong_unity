"""Online claims use the room clock, including rob-kong and reconnect."""
import asyncio

import pytest

from .actions import claim_actions
from .state_machine import Phase as P
from .test_state import PLAIN, act, turn


@pytest.mark.parametrize(("hu_at", "pung_bank"), [(108, 4), (110, 0)])
def test_late_wakeup_distinguishes_superseded_pung_from_expired_pung(hu_at, pung_bank):
    async def run():
        state = claim_window("hu")
        tile = state.live_pending_window["tile"]
        state.player_list[3].hand_tiles = [22,22,11,14,17,21,24,27,31,34,37,42,43]
        state.player_list[3].remaining_time = 4
        window = state.open_action_window(state._window(P.RESPONSE, 0, tile, claim_actions(state, 0, tile)))
        assert state.action_dict[3] == ["peng", "pass"]
        for clock in state.action_clocks.values():
            clock.start(100)
        assert state.action_clocks[3].deadline == 109
        state._timing_now = lambda: hu_at
        await state.submit_action(1, "hu")
        state._timing_now = lambda: 130
        responses = await state.wait_action()
        assert bool(responses[3].get("is_priority_auto_pass")) == (hu_at < 109)
        assert state.player_list[3].remaining_time == pung_bank
        state.apply_action_results(window, responses)
        assert state.machine.phase == P.END
    asyncio.run(run())


def claim_window(action, bank=20, step=5):
    state = turn(PLAIN[:-1] + [22])
    state.step_time = step
    for player in state.player_list:
        player.remaining_time = bank
    if action == "rob_kong":
        player = state.player_list[0]
        player.hand_tiles = [11, 12, 13, 24, 25, 26, 37, 38, 39, 41, 22]
        player.combination_tiles = ["k22"]
        player.combination_mask = [[1, 22, 0, 22, 0, 22]]
        player.meld_sources = [2]
        player.pung_melds = {0}
        state.player_list[1].hand_tiles = PLAIN[:-1]
    else:
        state.player_list[1].hand_tiles = (
            [22, 22, 22] + PLAIN[:10] if action == "gang" else PLAIN[:-1]
        )
        if action == "peng":
            state.player_list[1].hand_tiles = [22, 22] + PLAIN[:11]
    state.open_action_window(state.begin_turn(0))
    act(state, **(dict(action_type="jiagang", target_tile=22) if action == "rob_kong"
                 else dict(action_type="cut", TileId=22, cutClass=True)))
    assert state.machine.phase == (P.KONG if action == "rob_kong" else P.RESPONSE)
    assert ("hu" if action == "rob_kong" else action) in state.action_dict[1]
    return state


@pytest.mark.parametrize("action", ["peng", "gang", "hu", "rob_kong"])
@pytest.mark.parametrize("bank,step", [(20, 5), (8, 2), (0, 5)])
def test_claim_deadline_and_wire_follow_room_clock(action, bank, step):
    state = claim_window(action, bank, step)
    state._timing_now = lambda: 100
    clock = state.action_clocks[1]
    clock.start(100)
    info = state.build_pending_action_payload(1)["ask_other_action_info"]
    assert clock.deadline == 100 + bank + step
    assert (info["remaining_time"], info["step_remaining"]) == (bank, step)


@pytest.mark.parametrize("action", ["peng", "gang", "hu", "rob_kong"])
@pytest.mark.parametrize("elapsed,remaining", [(4, 20), (7, 18)])
def test_claim_after_three_seconds_uses_arrival_time_and_resolves(action, elapsed, remaining):
    async def run():
        state = claim_window(action)
        for clock in state.action_clocks.values():
            clock.start(100)
        state._timing_now = lambda: 100 + elapsed
        for index in list(state.waiting_players_list):
            await state.submit_action(index, ("hu" if action == "rob_kong" else action) if index == 1 else "pass")
        state._timing_now = lambda: 200  # Collector/network work is not thinking time.
        responses = await state.wait_action()
        assert state.player_list[1].remaining_time == remaining
        assert state.player_list[0].remaining_time == 20
        act(state, responses)
        assert state.machine.phase in (P.END, P.DISCARD_ONLY, P.TURN, P.REPLACEMENT)
    asyncio.run(run())


@pytest.mark.parametrize("action", ["peng", "rob_kong"])
def test_claim_reconnect_does_not_refill_time_and_expiry_passes(action):
    async def run():
        state = claim_window(action)
        for clock in state.action_clocks.values():
            clock.start(100)
        state._timing_now = lambda: 108
        sent = []
        async def send(index, payload):
            sent.append(payload)
        state.send_payload_to_player = send
        await state.player_reconnect(state.player_list[1].user_id)
        info = sent[-1]["ask_other_action_info"]
        assert (info["remaining_time"], info["step_remaining"]) == (17, 0)
        assert state.action_clocks[1].deadline == 125
        state._timing_now = lambda: 125
        with pytest.raises(ValueError, match="耗尽"):
            await state.submit_action(1, "pass")
        responses = await state.wait_action()
        assert all(data["action_type"] == "pass" for data in responses.values())
        assert all(state.player_list[i].remaining_time == 0 for i in responses)
        assert state.player_list[0].remaining_time == 20
    asyncio.run(run())


def test_multi_ron_waits_for_other_winner_and_skips_outprioritized_pung():
    async def run():
        state = turn(PLAIN[:-1] + [22])
        state.step_time = 30
        for i in (1, 2):
            state.player_list[i].hand_tiles = PLAIN[:-1]
        state.player_list[3].hand_tiles = [22, 22, 11, 14, 17, 21, 24, 27, 31, 34, 37, 42, 43]
        act(state, action_type="cut", TileId=22, cutClass=True)
        assert state.action_dict[3] == ["peng", "pass"]
        await state.submit_action(2, "hu")
        task = asyncio.create_task(state.resolve_action_window())
        await asyncio.sleep(0)
        assert not task.done() and 1 in state.waiting_players_list
        await state.submit_action(1, "hu")
        await asyncio.wait_for(task, 1)
        assert [r["winner"] for r in state.deferred_hu_settlements] == [1, 2]
        assert not state.player_list[3].passed_pungs

    asyncio.run(run())
