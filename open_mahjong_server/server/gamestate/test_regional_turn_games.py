import asyncio
from collections import Counter
from types import SimpleNamespace
from unittest.mock import AsyncMock, patch

import pytest

from .game_four_seas import FourSeasGameState
from .game_kawuxing import KawuxingGameState
from .game_xiangshan import XiangshanGameState
from .regional_turn_game import handle_action, play_bot
from ..game_calculation.nanque.tiles import ALL_TILES


@pytest.mark.parametrize("engine", [XiangshanGameState, FourSeasGameState, KawuxingGameState])
def test_result_confirmation_uses_ready_tick_and_does_not_wait_for_bots(engine):
    async def run():
        room = dict(engine._default_room_data(), player_list=[101, 1, 2, 3])
        game = engine(room_data=room, calculation_service=object())
        game.game_status = "END"
        game.flush_outbound_payloads = AsyncMock()
        index = next(i for i, p in enumerate(game.player_list) if p.user_id == 101)
        server = SimpleNamespace(players={"human": SimpleNamespace(user_id=101)},
                                 gamestate_manager=SimpleNamespace(get_game_state_by_gamestate_id=lambda _: game))
        socket = AsyncMock()
        previous = game.server_action_tick
        phase = asyncio.create_task(game.run_round_ready_phase(timeout=8))
        await asyncio.sleep(0)
        assert game.waiting_players_list == [index]
        status = next(p["ready_status_info"] for p in game.outbound_payloads if p["player_index"] == index)
        message = dict(action="ready", action_tick=previous, gamestate_id=game.gamestate_id)
        await handle_action(server, "human", message, socket, game.room_rule)
        assert game.action_queues[index].empty()
        message["action_tick"] = status["action_tick"]
        await handle_action(server, "human", message, socket, game.room_rule)
        results = await asyncio.wait_for(phase, timeout=1)
        assert results[index]["action_type"] == "ready"

    asyncio.run(run())


def ready_game(engine):
    state = engine(calculation_service=object())
    state.start_game_recording()
    state.initialize_round()
    state.start_round_recording()
    return state


@pytest.mark.parametrize("engine", [XiangshanGameState, FourSeasGameState])
def test_regional_wall_has_four_copies_of_each_basic_tile(engine):
    game = ready_game(engine)
    tiles = Counter(game.tiles_list)
    for player in game.player_list:
        tiles.update(player.hand_tiles)
    assert all(tiles[tile] == 4 for tile in ALL_TILES)
    assert len(game.tiles_list) == (91 if engine is XiangshanGameState else 83)
    assert set(tiles) - set(ALL_TILES) == (set(range(51, 59)) if engine is XiangshanGameState else set())
    assert all(tiles[tile] == 1 for tile in set(tiles) - set(ALL_TILES))


def test_four_seas_transfer_asks_each_seat_and_only_participants_exchange():
    game = ready_game(FourSeasGameState)
    opening = [p.hand_tiles.copy() for p in game.player_list]
    window = game.open_action_window(game.begin_round_play())
    payloads = [p for p in game.outbound_payloads if p.get("ask_hand_action_info")]
    assert all(p["player_index"] == p["ask_hand_action_info"]["player_index"] for p in payloads)
    assert len(payloads) == 4
    game.apply_action_results(window, {
        1: dict(action_type="four_seas_transfer", target_tile=opening[1][0]),
        3: dict(action_type="four_seas_transfer", target_tile=opening[3][0]),
        0: dict(action_type="four_seas_pass"), 2: dict(action_type="four_seas_pass"),
    })
    duration = game.extra_game_info(0)["regional_turn"]["transfer_seconds"]
    assert duration == 2.75
    assert [p["_pause"] for p in game.outbound_payloads if "_pause" in p] == [duration]
    assert game.player_list[0].hand_tiles == opening[0]
    assert game.player_list[2].hand_tiles == opening[2]
    assert game.player_list[1].hand_tiles == [*opening[1][1:], opening[3][0]]
    assert game.player_list[3].hand_tiles == [*opening[3][1:], opening[1][0]]
    pending = game.game_record["game_round"]["round_index_1"]["action_ticks"]
    assert ["four_seas", "transfer", [0, opening[1][0], 0, opening[3][0]]] in pending


def test_four_seas_burial_is_hidden_then_revealed_only_for_win():
    game = ready_game(FourSeasGameState)
    seat = game.dealer_index
    hand = game.player_list[seat].hand_tiles
    target = hand[-1]
    game.tiles_list = game.tiles_list[:game.dead_wall_count]
    window = game.open_action_window(game.begin_hand_action(seat))
    game.apply_action_results(window, {seat: dict(action_type="four_seas_bury", target_tile=target)})
    burial = [p for p in game.outbound_payloads if p.get("action") == "four_seas_buried"]
    assert len(burial) == 4
    assert all(p["do_action_info"]["cut_tile"] == (target if p["player_index"] == seat else 0) for p in burial)
    assert all(p["tile"] is None for p in burial if p["player_index"] != seat)
    reveal = [p for p in game.outbound_payloads if p.get("action") == "four_seas_reveal"]
    assert len(reveal) == 4 and all(p["do_action_info"]["cut_tile"] == target for p in reveal)
    assert all(actions in (["hu", "pass"], []) for actions in game.action_dict.values())
    assert game.spectator_record_tick(["four_seas", "bury", seat, target, True])[3] == 0


def test_xiangshan_replaces_flowers_and_rechecks_legal_actions():
    game = ready_game(XiangshanGameState)
    player = game.player_list[game.dealer_index]
    player.hand_tiles = [11, 11, 12, 13, 21, 22, 23, 24, 25, 26, 32, 34, 41, 51]
    game.tiles_list = [31, 52, 33]
    window = game.open_action_window(game.begin_hand_action(player.player_index))
    for expected in (51, 52):
        assert window["actions"][player.player_index] == ["buhua"]
        choice = game._build_timeout_action(player.player_index)
        window = game.apply_action_results(window, {player.player_index: choice})
        assert player.huapai_list[-1] == expected
    assert player.hand_tiles[-1] == 33
    assert "cut" in window["actions"][player.player_index]


def test_four_seas_burial_win_uses_half_points_and_no_ordinary_last_tile_fan():
    game = ready_game(FourSeasGameState)
    payer, winner = 0, 1
    game.player_list[winner].hand_tiles = [11, 12, 13, 11, 12, 13, 21, 22, 23, 31, 32, 33, 45]
    game.buried = [(payer, 45)]
    game.tiles_list = game.tiles_list[:game.dead_wall_count]
    window = game.open_action_window(game.reveal_buried())
    assert window["actions"][winner] == ["hu", "pass"]
    expected = game.rules.score(game.player_list[winner].hand_tiles + [45], seat_wind=42)
    game.apply_action_results(window, {winner: dict(action_type="hu")})
    settlement = game._latest_hu_settlement_for(winner)
    assert settlement["points"] == (expected.points + 1) // 2
    assert "柳暗花明" in settlement["fan_ids"]
    assert "河底摸鱼" not in settlement["fan_ids"]
    assert settlement["score_changes"] == game.rules.ron_payments(payer, {winner: settlement["points"]})[winner]
    assert game.game_status == "END"


def test_four_seas_initial_wait_before_first_draw_settles_as_self_draw():
    game = ready_game(FourSeasGameState)
    payer, winner = 0, 1
    waiting = [11, 12, 13, 11, 12, 13, 21, 22, 23, 31, 32, 33, 45]
    game.player_list[winner].hand_tiles = waiting
    game.initial_waits[winner] = {45}
    game.player_list[payer].discard_tiles.append(45)
    assert game.resolve_discard_win_responses(payer, 45, {winner: "hu"})["winners"] == [winner]
    award = game._latest_hu_settlement_for(winner)
    assert award["source"] == "self_draw" and "人和" in award["fan_ids"]
    assert award["score_changes"] == game.rules.self_draw_payments(winner, award["points"])


def test_four_seas_pass_lockout_clears_on_natural_draw():
    game = ready_game(FourSeasGameState)
    payer, winner = 0, 1
    game.player_list[winner].hand_tiles = [11, 12, 13, 11, 12, 13, 21, 22, 23, 31, 32, 33, 45]
    game.pass_win(winner, "discard", 45, payer)
    assert not game.can_win_by_discard(winner, 45)
    assert game.quote(winner, "discard", 45, payer) is None
    game.draw_after_discard_resolution(payer)
    assert game.can_win_by_discard(winner, 45)


def test_xiangshan_single_robbed_kong_can_pay_multiple_winners_independently():
    game = ready_game(XiangshanGameState)
    payer = 0
    game.player_list[payer].hand_tiles.append(45)
    game.player_list[1].hand_tiles = [11, 12, 13, 14, 15, 16, 21, 22, 23, 31, 32, 33, 45]
    game.player_list[2].hand_tiles = [11, 12, 13, 17, 18, 19, 25, 26, 27, 31, 32, 33, 45]
    game.dealings[2][0] = 3
    for seat in (1, 2):
        game.action_policy.refresh_waiting_tiles(game, seat)
    game.open_action_window(dict(status="waiting_action_qianggang", player=0, tile=45,
                                 actions={1: ["hu", "pass"], 2: ["hu", "pass"]}))
    assert not game._maybe_finish_priority_claim({1: dict(action_type="hu")})
    outcome = game.resolve_added_kong_responses(payer, 45, {1: "hu", 2: "hu"})
    assert outcome["winners"] == [1, 2]
    for seat, multiplier in ((1, 5), (2, 10)):
        result = game._latest_hu_settlement_for(seat)
        assert result["score_changes"][payer] == -multiplier * result["points"]
        assert "拉杠" in result["fan_ids"]
        assert sum(result["score_changes"]) == 0


def test_xiangshan_sent_kong_still_requires_a_fan_and_kong_draw_uses_self_draw():
    game = ready_game(XiangshanGameState)
    winner, payer = 0, 1
    player = game.player_list[winner]
    player.combination_tiles = ["s11"]
    player.hand_tiles = [14, 15, 16, 23, 24, 25, 36, 37, 41, 41]
    game.discard_after_kong = (payer, winner)
    game.current_player_index = payer
    game.action_policy.refresh_waiting_tiles(game, winner)
    assert game.quote(winner, "discard", 38, payer) is None
    assert "hu" not in game.action_policy.check_after_cut(game, 38)[winner]
    assert game.quote(winner, "rob_kong", 38, payer)["fan_ids"] == ["拉杠"]
    assert "hu" in game.action_policy.check_jiagang(game, 38)[winner]
    player.huapai_list = [51]
    sent = game.quote(winner, "discard", 38, payer)
    assert sent["fan_ids"] == ["正花"]
    assert sent["score_changes"] == [10, -10, 0, 0]
    player.hand_tiles.append(38)
    player.huapai_list.clear()
    game.hand_action_is_gang_draw[winner] = True
    draw = game.quote(winner, "self_draw", 38)
    assert draw["fan_ids"] == ["岭上开花", "自摸"]
    assert draw["score_changes"] == [6, -2, -2, -2]


def test_xiangshan_closed_kong_display_choice_and_opening_reveals_existing_kong():
    game = ready_game(XiangshanGameState)
    seat = game.dealer_index
    player = game.player_list[seat]
    player.hand_tiles = [11] * 4 + [12, 13, 14, 21, 22, 23, 31, 32, 33, 41]
    game.tiles_list = [44, 45, 46, 47]
    window = game.open_action_window(game.begin_hand_action(seat))
    assert "xiangshan_visible_kong" in window["actions"][seat]
    game.apply_action_results(window, {seat: dict(action_type="xiangshan_visible_kong", target_tile=11)})
    assert player.combination_mask[0] == [2, 11, 0, 11, 0, 11, 2, 11]
    ticks = game.game_record["game_round"]["round_index_1"]["action_ticks"]
    assert ["ag", 11, "F", 11, 11, 11, 11, "visible"] in ticks
    player.combination_mask[0][:] = [2, 11] * 4
    game.current_player_index = (seat - 1) % 4
    game._apply_discard_claim(player, 12, "chi_right")
    game.emit_visible_action_payloads(dict(action="chi_right", player=seat, tile=12))
    ticks = game.game_record["game_round"]["round_index_1"]["action_ticks"]
    assert ["xiangshan", "reveal_kongs", seat, [(0, 11)]] in ticks
    assert player.combination_mask[0] == [2, 11, 0, 11, 0, 11, 2, 11]


@pytest.mark.parametrize("engine", [XiangshanGameState, FourSeasGameState])
@pytest.mark.parametrize("bot_id", [0, 2])
def test_regional_bot_discards_the_draw_or_selects_by_efficiency(engine, bot_id):
    async def run():
        game = ready_game(engine)
        actor = game.dealer_index
        player = game.player_list[actor]
        player.user_id = bot_id
        player.hand_tiles = [11, 12, 13, 21, 22, 23, 31, 32, 33, 34, 35, 36, 41, 17]
        player.has_draw_slot = True
        game.bot_speed = "instant"
        game.lifecycle_state = "running"
        game.waiting_players_list = [actor]
        game.action_dict = {actor: ["cut"]}
        with patch("server.gamestate.regional_turn_game.get_ai_action", AsyncMock()) as sender, patch(
            "server.gamestate.public.ai.smart_bot_logic.find_best_cut", return_value=(41, 12)
        ) as efficiency:
            await play_bot(game, actor, ["cut"], "waiting_hand_action", game.server_action_tick)
        sender.assert_awaited_once()
        assert efficiency.called == (bot_id == 2)
        fields = sender.await_args.kwargs
        assert fields["TileId"] == (41 if bot_id == 2 else 17)
        assert fields["cutClass"] == (bot_id == 0)
    asyncio.run(run())
