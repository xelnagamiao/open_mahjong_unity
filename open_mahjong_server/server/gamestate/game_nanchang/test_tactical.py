"""Run the Nanchang declaration and upgrade rules through the live action window."""
import asyncio
from types import SimpleNamespace

import pytest

from ...database.shared_record_metrics import analyze_shared_record_for_player
from ...database.subrule_fans import collect_subrule_fans
from ..public.lifecycle import cancel_auxiliary_tasks
from .get_action import handle_action
from .state_machine import Phase
from .test_network import Socket
from .test_standard import standard_state
from .test_state import cut, state


PROFILES = (state, standard_state)
DISCARD = 13
DEALER = [14, 15, 16, 17, 18, 21, 22, 23, 27, 28, 36, 37, 38, DISCARD]
CHOW_OR_WIN = [11, 12, 21, 22, 23, 24, 25, 26, 31, 32, 33, 41, 41]
PONG = [13, 13, 12, 15, 18, 22, 25, 28, 32, 35, 38, 43, 47]
KONG = [13, 13, 13, *PONG[3:]]
JINGDIAO = [11, 11, 11, 21, 21, 21, 31, 32, 33, 42, 42, 42, 45]
UNRELATED = [16, 16, 19, 19, 24, 24, 27, 29, 31, 34, 36, 38, 42]


def discard_window(make_state, hands, *, tactical=True, record=False, grace=0.75, prior_misses=()):
    game = make_state()
    game.indicator = 45
    game.tactical_call = tactical
    if grace is not None:
        game.tactical_grace_seconds = grace
    game.step_time = 20
    game.discard_log = [(3, 19)]  # The target discard cannot qualify as earth win.
    for seat, hand in enumerate((DEALER, *hands)):
        player = game.player_list[seat]
        player.hand_tiles = hand.copy()
        player.has_draw_slot = seat == 0
        player.remaining_time = 20
    for seat in prior_misses:
        game.player_list[seat].missed_fan = 99
    if record:
        game.start_game_recording()
        game.start_round_recording()
    cut(game, 0, DISCARD)
    return game


async def recheck(game, resolving, after_tick, seat, action):
    async def poll():
        while True:
            if resolving.done():
                await resolving
                pytest.fail(f"Resolved before seat {seat} could answer {action}")
            if game.server_action_tick > after_tick and action in game.action_dict[seat]:
                ask = game.build_pending_action_payload(seat)["ask_other_action_info"]
                assert ask["is_tactical_recheck"]
                assert ask["cut_tile"] == DISCARD
                return ask
            await asyncio.sleep(0)
    return await asyncio.wait_for(poll(), 2)


async def socket_action(game, seat, action, tick):
    socket = Socket()
    connection = SimpleNamespace(user_id=game.player_list[seat].user_id)
    server = SimpleNamespace(players={"test": connection}, gamestate_manager=SimpleNamespace(
        get_game_state_by_gamestate_id=lambda game_id: game if game_id == game.gamestate_id else None))
    await handle_action(server, "test", {"type": "gamestate/nanchang/action",
                        "gamestate_id": game.gamestate_id, "action": action, "action_tick": tick}, socket)
    return socket.sent


def assert_single_ron(game, seat):
    assert game.machine.phase == Phase.END
    assert len(game.deferred_hu_settlements) == 1
    settlement = game.deferred_hu_settlements[0]
    assert (settlement["winner"], settlement["discarder"], settlement["tile"]) == (seat, 0, DISCARD)
    assert game.player_list[seat].won_tiles == [DISCARD]
    assert not game.player_list[0].discard_tiles
    assert not any(p.combination_tiles for p in game.player_list)
    assert not game.kong_ledger


@pytest.mark.parametrize("make_state", PROFILES)
@pytest.mark.parametrize("revision", ["hu", "pass"])
def test_chow_applicant_can_revise_to_win_after_another_players_pong(make_state, revision):
    async def run():
        game = discard_window(make_state, (CHOW_OR_WIN, PONG, UNRELATED), record=True)
        opening_tick = game.server_action_tick
        assert {"chi_left", "hu"} <= set(game.action_dict[1])
        await game.submit_action(1, "chi_left")
        resolving = asyncio.create_task(game.resolve_action_window())
        pong_ask = await recheck(game, resolving, opening_tick, 2, "peng")
        await game.submit_action(2, "peng")
        win_ask = await recheck(game, resolving, pong_ask["action_tick"], 1, "hu")
        assert set(win_ask["action_list"]) == {"hu", "pass", "force_pass"}
        assert game.player_list[0].discard_tiles == [DISCARD]
        assert not any(p.combination_tiles for p in game.player_list)
        assert game.player_list[1].missed_fan == -1

        # A packet from the old ask and an illegal same-tick request cannot apply the meld.
        stale = await socket_action(game, 1, "hu", opening_tick)
        assert stale[-1]["action_tick"] == win_ask["action_tick"]
        invalid = await socket_action(game, 1, "chi_left", win_ask["action_tick"])
        assert invalid[-1]["type"] == "tips"
        restored_packets = game.restore_payloads(1)
        pending_claim = restored_packets[-2]["do_action_info"]
        assert pending_claim["is_claim"] and pending_claim["action_player"] == 2
        assert pending_claim["action_list"] == ["peng"] and pending_claim["cut_tile"] == DISCARD
        restored = restored_packets[-1]["ask_other_action_info"]
        assert restored["action_tick"] == win_ask["action_tick"] and restored["is_tactical_recheck"]
        assert not await socket_action(game, 1, revision, win_ask["action_tick"])
        await asyncio.wait_for(resolving, 2)
        if revision == "hu":
            assert_single_ron(game, 1)
            game.finalize_round_recording()
            assert all(p.record_counter.fulu_times == 0 for p in game.player_list)
            ticks = game.game_record["game_round"][f"round_index_{game.round_index}"]["action_ticks"]
            assert [t for t in ticks if t[0] == "ca"] == [["ca", 1, "cl", DISCARD], ["ca", 2, "p", DISCARD]]
            assert not any(t[0] in {"cl", "p"} for t in ticks)
            estimates = [analyze_shared_record_for_player(game.game_record, p.original_player_index)
                         for p in game.player_list]
            assert [m["win_count"] for m in estimates] == [0, 1, 0, 0]
            assert [m["deal_in_count"] for m in estimates] == [1, 0, 0, 0]
            assert not collect_subrule_fans(game.game_record, game.player_list[2].original_player_index, game.sub_rule)
            assert game.game_record["game_title"]["sub_rule"] == game.sub_rule
            assert game.game_record["game_title"]["tactical_call"] is True
        else:
            assert game.machine.phase == Phase.DISCARD_ONLY and game.current_player_index == 2
            assert game.player_list[2].combination_tiles == ["k13"]
            assert not game.player_list[1].combination_tiles
            assert game.player_list[1].missed_fan >= 0
        assert all(p.remaining_time == 20 for p in game.player_list)
    asyncio.run(run())


@pytest.mark.parametrize("initial, tactical, may_upgrade", [
    ("pass", True, True), ("force_pass", True, False), ("pass", False, False),
])
def test_only_a_normal_pass_may_claim_the_same_discard_after_farther_win(initial, tactical, may_upgrade):
    async def run():
        game = discard_window(state, (CHOW_OR_WIN, UNRELATED, CHOW_OR_WIN), tactical=tactical)
        tick = game.server_action_tick
        assert ("force_pass" in game.action_dict[1]) == tactical
        await game.submit_action(1, initial)
        await game.submit_action(3, "hu")
        resolving = asyncio.create_task(game.resolve_action_window())
        if may_upgrade:
            await recheck(game, resolving, tick, 1, "hu")
            await game.submit_action(1, "hu")
        await asyncio.wait_for(resolving, 2)
        assert_single_ron(game, 1 if may_upgrade else 3)
    asyncio.run(run())


def test_delayed_force_pass_is_accepted_only_for_an_offer_on_this_discard():
    async def run():
        game = discard_window(state, (CHOW_OR_WIN, PONG, UNRELATED))
        opening_tick = game.server_action_tick
        await game.submit_action(2, "peng")
        resolving = asyncio.create_task(game.resolve_action_window())
        ask = await recheck(game, resolving, opening_tick, 1, "hu")
        for action, tick in (("hu", opening_tick), ("force_pass", opening_tick - 1)):
            restored = await socket_action(game, 1, action, tick)
            assert restored[-1]["action_tick"] == ask["action_tick"]
            assert game.action_queues[1].empty()
        assert not await socket_action(game, 1, "force_pass", opening_tick)
        await asyncio.wait_for(resolving, 2)
        assert game.player_list[2].combination_tiles == ["k13"]
        assert not game.deferred_hu_settlements
    asyncio.run(run())


def test_jingdiao_responders_get_the_full_deadline_after_actual_delayed_delivery():
    async def run():
        grace = .4
        game = discard_window(state, (JINGDIAO, PONG, UNRELATED), grace=grace)
        blocked, release, delivered_ask = asyncio.Event(), asyncio.Event(), asyncio.Event()
        packets = []

        async def delayed_socket(packet):
            if (packet.get("do_action_info") or {}).get("action_list") == ["nc_jingdiao"]:
                blocked.set()
                await release.wait()
            ask = packet.get("ask_other_action_info") or {}
            if ask.get("is_tactical_recheck"):
                packets.append(ask)
                delivered_ask.set()

        game.game_server = SimpleNamespace(user_id_to_connection={
            game.player_list[2].user_id: SimpleNamespace(websocket=SimpleNamespace(send_json=delayed_socket))})
        await game.submit_action(2, "pass")
        await game.submit_action(1, "nc_jingdiao")
        resolving = asyncio.create_task(game.resolve_action_window())
        try:
            await asyncio.wait_for(blocked.wait(), 2)
            await asyncio.sleep(grace + .05)
            assert not resolving.done() and not game.player_list[1].has_draw_slot
            release.set()
            await asyncio.wait_for(delivered_ask.wait(), 2)
            assert packets[0]["remaining_time_ms"] >= 0.75 * grace * 1000
            await asyncio.sleep(grace / 2)
            assert not await socket_action(game, 2, "peng", packets[0]["action_tick"])
            await asyncio.wait_for(resolving, 2)
            assert game.player_list[2].combination_tiles == ["k13"]
            assert not game.player_list[1].has_draw_slot
        finally:
            release.set()
            await cancel_auxiliary_tasks(game)
    asyncio.run(run())


@pytest.mark.parametrize("make_state", PROFILES)
@pytest.mark.parametrize("first", [1, 2])
def test_already_submitted_chow_and_pong_still_let_chow_applicant_upgrade(make_state, first):
    async def run():
        game = discard_window(make_state, (CHOW_OR_WIN, PONG, UNRELATED))
        opening_tick = game.server_action_tick
        responses = {1: "chi_left", 2: "peng"}
        for seat in (first, 3 - first):
            await game.submit_action(seat, responses[seat])
        resolving = asyncio.create_task(game.resolve_action_window())
        await recheck(game, resolving, opening_tick, 1, "hu")
        await game.submit_action(1, "hu")
        await asyncio.wait_for(resolving, 2)
        assert_single_ron(game, 1)
    asyncio.run(run())


def test_nearer_pong_applicant_can_revise_to_win_after_farther_win():
    async def run():
        pong_or_win = [13, 13, 21, 22, 23, 24, 25, 26, 31, 32, 33, 41, 41]
        game = discard_window(state, (pong_or_win, UNRELATED, CHOW_OR_WIN))
        tick = game.server_action_tick
        assert {"peng", "hu"} <= set(game.action_dict[1])
        await game.submit_action(1, "peng")
        resolving = asyncio.create_task(game.resolve_action_window())
        farther_ask = await recheck(game, resolving, tick, 3, "hu")
        await game.submit_action(3, "hu")
        nearer_ask = await recheck(game, resolving, farther_ask["action_tick"], 1, "hu")
        assert set(nearer_ask["action_list"]) == {"hu", "pass", "force_pass"}
        await game.submit_action(1, "hu")
        await asyncio.wait_for(resolving, 2)
        assert_single_ron(game, 1)
    asyncio.run(run())


def test_rob_added_kong_recheck_keeps_the_original_pong_until_nearer_ron_is_settled():
    async def run():
        game = state()
        game.step_time = 20
        game.tactical_call = True
        game.tactical_grace_seconds = 1
        for seat, hand in enumerate(([14, 15, 16, 17, 18, 22, 23, 27, 28, 36, DISCARD],
                                     CHOW_OR_WIN, UNRELATED, CHOW_OR_WIN)):
            game.player_list[seat].hand_tiles = hand.copy()
            game.player_list[seat].has_draw_slot = seat == 0
        declarer = game.player_list[0]
        declarer.combination_tiles = ["k13"]
        declarer.combination_mask = [[1, 13, 0, 13, 0, 13]]
        game.open_action_window(game.begin_turn(0))
        await game.submit_action(0, "jiagang", target_tile=DISCARD)
        await game.resolve_action_window()
        assert game.machine.phase == Phase.ROB_KONG
        opening_tick = game.server_action_tick
        await game.submit_action(1, "pass")
        await game.submit_action(3, "hu")
        resolving = asyncio.create_task(game.resolve_action_window())
        await recheck(game, resolving, opening_tick, 1, "hu")
        assert declarer.combination_tiles == ["k13"] and DISCARD in declarer.hand_tiles
        await game.submit_action(1, "hu")
        await asyncio.wait_for(resolving, 2)
        assert declarer.combination_tiles == ["k13"] and DISCARD not in declarer.hand_tiles
        assert not game.kong_ledger
        assert [(s["winner"], s["discarder"], s["source"]) for s in game.deferred_hu_settlements
                ] == [(1, 0, "rob_kong")]
    asyncio.run(run())


def test_pre_kong_draw_declaration_waits_without_reopening_a_settled_discard():
    async def run():
        game = state()
        game.tactical_call = True
        game.step_time = 20
        game.tactical_grace_seconds = .3
        p = game.player_list[2]
        p.combination_tiles = ["g13"]
        p.combination_mask = [[0, 13, 1, 13, 0, 13, 0, 13]]
        p.hand_tiles = [21, 21, 21, 31, 32, 33, 42, 42, 42, 45]
        p.has_draw_slot = False
        game.player_list[0].discard_tiles = [19]
        game.player_list[3].hand_tiles = CHOW_OR_WIN.copy()
        game.discard_log = [(0, 19), (0, DISCARD)]
        game.open_action_window(game.before_kong_draw(2))
        await game.submit_action(2, "nc_jingdiao")
        resolving = asyncio.create_task(game.resolve_action_window())
        await asyncio.sleep(0.05)
        assert p.declared_jingdiao and not p.has_draw_slot and not resolving.done()
        assert "hu" not in game.action_dict[3]
        with pytest.raises(ValueError):
            await game.submit_action(3, "hu")
        await asyncio.wait_for(resolving, 2)
        assert p.has_draw_slot and p.after_kong and game.current_player_index == 2
        assert game.player_list[0].discard_tiles == [19]
    asyncio.run(run())


@pytest.mark.parametrize("make_state", PROFILES)
@pytest.mark.parametrize("tactical", [False, True])
@pytest.mark.parametrize("action", ["peng", "gang", "hu"])
def test_jingdiao_reopens_original_discard_even_after_both_competitors_pass(make_state, tactical, action):
    async def run():
        game = discard_window(make_state, (JINGDIAO, KONG, CHOW_OR_WIN), tactical=tactical)
        tick = game.server_action_tick
        wall = game.tiles_list.copy()
        await game.submit_action(2, "pass")
        await game.submit_action(3, "pass")
        await game.submit_action(1, "nc_jingdiao")
        resolving = asyncio.create_task(game.resolve_action_window())
        offers = await recheck(game, resolving, tick, 2, "gang")
        assert {"peng", "gang"} <= set(offers["action_list"])
        assert "hu" in game.action_dict[3]
        assert game.player_list[0].discard_tiles == [DISCARD] and game.tiles_list == wall
        assert game.player_list[1].declared_jingdiao and not game.player_list[1].has_draw_slot
        assert game.player_list[3].missed_fan == -1
        assert game.restore_payloads(3)[0]["game_info"]["nanchang_info"]["declared_jingdiao"][1]
        # Neither re-opening the same discard nor hearing a pong restores the declarer's right to ron.
        with pytest.raises(ValueError):
            await game.submit_action(1, "hu")
        await game.submit_action(2, action if action != "hu" else "pass")
        await game.submit_action(3, "hu" if action == "hu" else "force_pass" if tactical else "pass")
        await asyncio.wait_for(resolving, 5)
        assert not game.player_list[1].has_draw_slot
        if action == "hu":
            assert_single_ron(game, 3)
            assert game.tiles_list == wall
        else:
            assert game.player_list[2].combination_tiles == ["k13" if action == "peng" else "g13"]
            assert game.current_player_index == 2
            assert len(game.kong_ledger) == int(action == "gang")
            assert game.player_list[3].missed_fan >= 0
    asyncio.run(run())


def test_jingdiao_holds_wall_for_three_seconds_even_without_a_competitor():
    async def run():
        game = discard_window(state, (JINGDIAO, UNRELATED, UNRELATED), tactical=False, grace=None)
        before = len(game.tiles_list)
        assert game.action_dict[2] == game.action_dict[3] == []
        started = asyncio.get_running_loop().time()
        await game.submit_action(1, "nc_jingdiao")
        resolving = asyncio.create_task(game.resolve_action_window())
        await asyncio.sleep(0.05)
        assert game.player_list[1].declared_jingdiao and not resolving.done()
        assert len(game.tiles_list) == before and game.player_list[0].discard_tiles == [DISCARD]
        await asyncio.wait_for(resolving, 5)
        assert asyncio.get_running_loop().time() - started >= 3
        assert len(game.tiles_list) == before - 1 and game.player_list[1].has_draw_slot
        assert set(game.action_dict[1]) <= {"hu_self", "angang", "jiagang"}
        assert [event["action"] for event in game.domain_events].count("nc_jingdiao") == 1
    asyncio.run(run())


def test_jingdiao_recheck_keeps_force_pass_and_previous_discard_ron_restriction():
    async def run():
        game = discard_window(state, (JINGDIAO, KONG, CHOW_OR_WIN), prior_misses=(3,))
        assert not game.action_dict[3]
        await game.submit_action(2, "force_pass")
        await game.submit_action(1, "nc_jingdiao")
        resolving = asyncio.create_task(game.resolve_action_window())
        await asyncio.sleep(0.05)
        assert game.player_list[1].declared_jingdiao
        assert not game.action_dict[2] and not game.action_dict[3]
        with pytest.raises(ValueError):
            await game.submit_action(3, "hu")
        await asyncio.wait_for(resolving, 2)
        assert game.player_list[1].has_draw_slot
        assert game.player_list[3].missed_fan == 99
    asyncio.run(run())


@pytest.mark.parametrize("make_state", PROFILES)
def test_tactical_bot_recheck_uses_the_two_existing_policies(make_state):
    async def run():
        game = discard_window(make_state, (JINGDIAO, KONG, CHOW_OR_WIN))
        game.bot_speed = "instant"
        game.player_list[2].user_id = 0  # 摸切
        game.player_list[3].user_id = 1  # 牌效
        # These two passes belong to the *opening* window; both bots now see the declaration.
        await game.submit_action(2, "pass")
        await game.submit_action(3, "pass")
        await game.submit_action(1, "nc_jingdiao")
        try:
            await asyncio.wait_for(game.resolve_action_window(), 3)
            assert_single_ron(game, 3)
            assert game.player_list[1].declared_jingdiao
        finally:
            await cancel_auxiliary_tasks(game)
    asyncio.run(run())
