import asyncio
from types import SimpleNamespace
from unittest.mock import AsyncMock, patch

from .standard import GuangdongStandardGameState
from . import standard_bot
from .test_state import hand, ticks
from ..game_taiwan.wait_action import close_superseded_claims
from ..public.ai import auto_cut_ai
from ..public.game_record_manager import init_game_record, init_game_round
from ...game_calculation.guangdong.standard import SUB_RULE
from ...game_calculation.guangdong.tests.test_standard import CHICKEN_WAIT, CHICKEN_MELDS


def make_state(**options):
    server = SimpleNamespace(user_id_to_connection={}, gamestate_manager=SimpleNamespace(),
                             room_manager=SimpleNamespace())
    room = dict(room_id="123456", player_list=[101, 102, 103, 104], room_rule="guangdong", sub_rule=SUB_RULE,
        round_timer=20, step_timer=5, game_round=1, tips=False, room_type="custom", allow_spectator=False,
        detailed_config=options)
    state = GuangdongStandardGameState(server, room, None, None, "unit-guangdong-standard")
    for i, p in enumerate(state.player_list):
        p.player_index = p.original_player_index = i
    state.tiles_list = [19] * 30
    init_game_record(state)
    init_game_round(state)
    return state


def test_disable_discard_win_overrides_chicken_and_last_discard_but_keeps_rob_and_draw():
    state = make_state(disable_discard_win=True, allow_chicken_discard=True)
    player = hand(state, 3, CHICKEN_WAIT, CHICKEN_MELDS)
    for tile in (36, 39):
        assert "hu_third" not in state.check_discard_actions(tile)[3]
        assert not state.score_candidate(3, "discard", tile, ignore_pass=True)
    assert state.score_candidate(3, "robbing_kong", 36)
    state.tiles_list = [41, 42]
    assert not state.score_candidate(3, "discard", 36)
    player.hand_tiles.append(36)
    assert state.score_candidate(3, "self_draw")


def test_deal_dice_wall_and_reserve_are_stable():
    state = make_state()
    state.master_seed = 17
    state._reset_hand_runtime()
    state.init_tiles()
    assert [len(p.hand_tiles) for p in state.player_list] == [14, 13, 13, 13]
    assert len(state.tiles_list) == 83 and state.playable_wall_count() == 81
    assert len(state.opening_dice) == 2 and all(1 <= n <= 6 for n in state.opening_dice)


def test_pass_only_applies_to_legal_win_until_own_next_discard():
    async def run():
        state = make_state()
        player = hand(state, 3, CHICKEN_WAIT, CHICKEN_MELDS)
        hand(state, 0, []).discard_tiles = [36]
        assert not state.check_discard_actions(36)[3]
        assert not player.passed_win
        state.player_list[0].discard_tiles[-1] = 39
        offered = state.check_discard_actions(39)
        assert "hu_third" in offered[3]
        await state.resolve_discard_responses({3: {"action_type": "pass"}}, offered)
        assert player.passed_win
        assert not state.score_candidate(3, "robbing_kong", 36)
        assert state.score_candidate(3, "robbing_kong", 36, ignore_pass=True)["base_score"] == 8
        hand(state, 1, [37, 38, 22])
        assert "chi_left" in state.check_discard_actions(39)[1]
        await state.execute_claim(1, "chi_left")
        assert state.player_list[1].combination_tiles == ["s38"]
        assert player.passed_win
        state._finalize_ready_after_discard(1, False)
        player.hand_tiles.append(36)
        await state._process_drawn_flowers(3, "normal")
        assert player.passed_win and state.score_candidate(3, "self_draw")
        player.hand_tiles.pop()
        state._finalize_ready_after_discard(3, False)
        assert not player.passed_win
        assert state.score_candidate(3, "robbing_kong", 36)

    asyncio.run(run())


def test_last_draw_blocks_melds_and_awards_haidi_to_discard_winner():
    async def run():
        state = make_state()
        state.tiles_list = [36, 41, 42]
        hand(state, 1, [11]*4 + [13, 15, 18, 21, 24, 27, 31, 33, 44])
        await state._deal_normal()
        assert state.last_wall_drawer == 1 and state.next_dealer() == 1
        assert state.tiles_list == [41, 42]
        assert not state.kong_allowed(1, 11, "concealed")
        hand(state, 2, CHICKEN_WAIT, CHICKEN_MELDS)
        hand(state, 3, [36, 36, 36])
        legal = state.check_discard_actions(36)
        assert legal[2] == ["hu_first", "pass"] and not legal[3]
        assert state.score_candidate(2, "discard", 36)["fan_names"] == ["GD|last_discard|8|海底炮"]

    asyncio.run(run())


def test_multiple_ron_settles_once_with_shared_horses_and_payer_next_dealer():
    async def run():
        state = make_state(horse_count=2, discard_multiplier=2)
        state.current_round = 4
        state.tiles_list = [41, 42, 11, 22]
        hand(state, 0, []).discard_tiles = [39]
        hand(state, 1, CHICKEN_WAIT, CHICKEN_MELDS)
        hand(state, 2, CHICKEN_WAIT, CHICKEN_MELDS)
        allowed = state.check_discard_actions(39)
        await state.resolve_discard_responses({2: {"action_type": "hu_second"},
                                              1: {"action_type": "hu_first"}}, allowed)
        assert [item["index"] for item in state.pending_winners] == [1, 2]
        assert state.next_dealer() == 0
        with patch.object(state, "run_hu_result_ready_phase", new=AsyncMock()):
            assert await state._settle_hand(dict.fromkeys(range(4), 0))
            assert await state._settle_hand(dict.fromkeys(range(4), 0))
        assert [p.score for p in state.player_list] == [-80, 48, 32, 0]
        assert [p.record_counter.dianhe_times for p in state.player_list] == [0, 1, 1, 0]
        assert [tick[0] for tick in ticks(state) if tick[0].startswith("hu_")] == ["hu_first", "hu_second"]
        assert state.tiles_list == [11, 22]

    asyncio.run(run())


def test_robbed_added_kong_rolls_back_and_pays_no_kong_points():
    async def run():
        state = make_state()
        player = hand(state, 0, [36, 13, 14, 15, 17, 19, 21, 22, 23, 44, 45], ["k36"])
        player.last_drawn_tile = 36
        player.has_draw_slot = True
        hand(state, 1, CHICKEN_WAIT, CHICKEN_MELDS)
        await state.execute_jiagang(0, 36)
        assert state.game_status == "waiting_action_qianggang"
        await state.resolve_rob_kong_responses({1: {"action_type": "hu_first"}}, state.action_dict)
        assert not state.kong_ledger and player.combination_tiles == ["k36"] and 36 not in player.hand_tiles
        assert state.pending_winners[0]["detail"]["base_score"] == 8
        assert state.next_dealer() == 1

    asyncio.run(run())


def test_high_priority_ron_waits_for_other_ron_but_beats_pung_and_chow():
    async def run():
        state = make_state()
        state.game_status = "waiting_action_after_cut"
        hand(state, 0, []).discard_tiles = [39]
        hand(state, 1, [37, 38, 39, 39, 21])
        hand(state, 2, CHICKEN_WAIT, CHICKEN_MELDS)
        hand(state, 3, CHICKEN_WAIT, CHICKEN_MELDS)
        allowed = state.check_discard_actions(39)
        assert set(allowed[1]) == {"chi_left", "peng", "pass"}
        responses = {1: {"action_type": "peng"}, 3: {"action_type": "hu_third"}}
        assert not close_superseded_claims(state, responses, {2}, allowed)
        responses[2] = {"action_type": "hu_second"}
        await state.resolve_discard_responses(responses, allowed)
        assert [winner["index"] for winner in state.pending_winners] == [2, 3]
        assert not state.player_list[1].combination_tiles

    asyncio.run(run())


def test_concealed_kong_clears_passes_and_refunds_on_draw_once():
    async def run():
        state = make_state()
        state.current_round = 4
        player = hand(state, 0, [14]*4 + [11, 13, 15, 18, 21, 24, 27, 31, 33, 44])
        player.last_drawn_tile = 44
        player.has_draw_slot = True
        for p in state.player_list:
            p.passed_win = True
        await state.execute_angang(0, 14)
        await state.execute_angang(0, 14)
        assert player.combination_mask == [[2, 14]*4] and not state.concealed_kongs_public
        assert state.public_guangdong_state()["kong_ledger"][0]["tile"] is None
        assert all(p.passed_win for p in state.player_list)
        assert [p.score for p in state.player_list] == [6, -2, -2, -2]
        with patch("server.gamestate.game_guangdong.standard.liuju_ready_wait_seconds", return_value=0):
            await state._settle_hand(dict.fromkeys(range(4), 0))
            await state._settle_hand(dict.fromkeys(range(4), 0))
        assert [p.score for p in state.player_list] == [0, 0, 0, 0]
        assert sum(tick[:2] == ["guangdong", "refund_kongs"] for tick in ticks(state)) == 1

    asyncio.run(run())


def test_standard_bots_use_real_action_queue_and_valid_submissions():
    async def run():
        state = make_state()
        player = hand(state, 0, [13]*2 + [11, 12, 21, 22, 23, 27, 28, 31, 32, 39, 41, 13])
        player.last_drawn_tile = 13
        player.has_draw_slot = True
        player.user_id = 0
        state.game_status = "waiting_hand_action"
        state.action_dict = {0: ["cut"], 1: [], 2: [], 3: []}
        state.waiting_players_list = [0]
        await auto_cut_ai.auto_cut_action.__wrapped__(state, 0, ["cut"], state.game_status)
        action = state.action_queues[0].get_nowait()
        assert (action["action_type"], action["TileId"], action["cutIndex"], action["cutClass"]) == ("cut", 13, 13, True)
        await state.execute_cut(0, action)
        assert player.hand_tiles.count(13) == 2 and player.discard_tiles == [13]

        player = hand(state, 1, [11, 12, 21, 22, 23, 24, 25, 26, 31, 32, 41, 41, 47])
        player.user_id = 2
        state.game_status = "waiting_action_after_cut"
        state.action_dict = state.check_discard_actions(13)
        state.waiting_players_list = [1]
        assert state.action_dict[1] == ["chi_left", "pass"]
        with patch.object(standard_bot, "run_room_bot_cpu", new=AsyncMock(side_effect=lambda _, f, *a: f(*a))):
            await standard_bot.standard_bot_action.__wrapped__(state, 1, state.action_dict[1], state.game_status)
        assert state.action_queues[1].get_nowait()["action_type"] == "chi_left"
        await state.execute_claim(1, "chi_left")
        assert player.combination_tiles == ["s12"]

        player = hand(state, 1, CHICKEN_WAIT + [36], CHICKEN_MELDS)
        player.last_drawn_tile = 36
        player.has_draw_slot = True
        state.game_status = "waiting_hand_action"
        state.action_dict = state.check_hand_actions(1)
        state.waiting_players_list = [1]
        await standard_bot.standard_bot_action.__wrapped__(state, 1, state.action_dict[1], state.game_status)
        assert state.action_queues[1].get_nowait()["action_type"] == "hu_self"
        state.accept_self_draw(1)
        assert state.pending_winners[0]["detail"]["base_score"] == 2

    asyncio.run(run())
