import asyncio

from server.gamestate.game_kawuxing import KawuxingGameState
from server.game_calculation.kawuxing import SUB_RULE
from server.gamestate.game_zhongyong.broadcast import game_info_payload
from server.gamestate.regional_turn_game import play_bot

def ready():
 room={"room_id":"kw-ready","player_list":[1,2,3,4],"room_rule":"kawuxing","sub_rule":SUB_RULE,"game_round":1,"round_timer":0,"step_timer":0,"detailed_config":{"rule_version":"platform-composite-2026","suits":"筒条万"}}
 g=KawuxingGameState(room_data=room,calculation_service=object()); g.initialize_round(); return g

def test_kawuxing_window_never_offers_chi():
 g=ready(); g.player_list[1].hand_tiles=[11,12,14,15,16,21,22,23,24,25,26,27,28]
 g.player_list[1].waiting_tiles=set()
 actions=g.action_policy.check_after_cut(g,13)
 assert all(not any(a.startswith('chi') for a in opts) for opts in actions.values())

def test_kawuxing_ready_action_requires_waiting_after_discard():
 g=ready(); p=g.player_list[g.dealer_index]; p.hand_tiles=[11,12,13,17,18,19,21,22,23,24,25,26,27,28]; p.has_draw_slot=True
 assert g._waits_after_discard(g.dealer_index,28)
 assert not g._waits_after_discard(g.dealer_index,11)


def test_ready_declares_when_the_action_is_consumed_and_pays_on_draw():
    async def scenario():
        g = ready()
        seat = g.dealer_index
        hand = [11, 12, 13, 17, 18, 19, 21, 22, 23, 24, 25, 26, 27, 28]
        g.player_list[seat].hand_tiles = hand.copy()
        g.start_round_recording()
        window = g.open_action_window(g.begin_hand_action(seat))
        assert "kawuxing_liangdao" in g.action_dict[seat]
        await g.submit_action(seat, "kawuxing_liangdao", target_tile=28)
        assert seat not in g.declared_ready
        g.apply_action_results(window, {seat: await g.action_queues[seat].get()})
        assert seat in g.declared_ready
        assert game_info_payload(g, None)["regional_turn"]["ready_hands"][seat] == sorted(hand[:-1])
        g.player_list[seat].hand_tiles.append(45)
        g.player_list[seat].has_draw_slot = True
        assert 45 not in game_info_payload(g, None)["regional_turn"]["ready_hands"][seat]
        g.ended_by = "wall"
        g.finalize_round_recording()
        assert [p.score for p in g.player_list] == [-3 if index == seat else 1 for index in range(4)]
        ticks = g.game_record["game_round"]["round_index_1"]["action_ticks"]
        assert any(tick[:2] == ["kawuxing", "ready_payment"] for tick in ticks)
        assert g.advance_dealer_after_round() == seat

    asyncio.run(scenario())


def test_claim_order_and_higher_fan_after_pass():
    g = ready()
    waiting = [11, 12, 13, 17, 18, 19, 21, 22, 23, 24, 26, 45, 45]
    for seat in (0, 1):
        g.player_list[seat].hand_tiles = waiting.copy()
    payer = 3
    g.player_list[payer].discard_tiles = [25]
    g.pass_win(0, "discard", 25, payer)
    assert g.quote(0, "discard", 25, payer) is None
    g.last_discard_after_kong = True
    assert g.quote(0, "discard", 25, payer)["points"] == 4
    result = g.resolve_discard_win_responses(payer, 25, {1: "hu", 0: "hu"})
    assert result["winners"] == [0, 1]
    assert g.advance_dealer_after_round() == payer


def test_robbed_added_kong_keeps_pung_and_does_not_pay_kong():
    g = ready()
    g.start_round_recording()
    player = g.player_list[0]
    player.combination_tiles = ["k25"]
    player.combination_mask = [[1, 25, 0, 25, 0, 25]]
    player.hand_tiles = [25]
    player.has_draw_slot = True
    g.player_list[1].hand_tiles = [11,12,13,17,18,19,21,22,23,24,26,45,45]
    g.attempt_added_kong(0, 25)
    result = g.resolve_added_kong_responses(0, 25, {1: "hu"})
    assert result["robbed"]
    assert player.combination_tiles == ["k25"]
    assert not player.hand_tiles
    assert g.kong_score_changes == [0] * 4
    settlement = g.deferred_hu_settlements[0]
    assert "抢杠和" in settlement["fan_names"]
    assert settlement["score_changes"] == [-12, 12, 0, 0]
    ticks = g.game_record["game_round"]["round_index_1"]["action_ticks"]
    assert ["kawuxing", "rob_kan", 0, 25] in ticks


def test_kong_chain_and_last_discard_preserve_the_payment_ledger():
    g = ready()
    g.start_round_recording()
    g._apply_kong_payment("gang", 1, payer=0)
    g._apply_kong_payment("angang", 1)
    g._apply_kong_payment("jiagang", 1)
    assert g.kong_score_changes == [-10, 26, -8, -8]
    g.tiles_list.clear()
    g.player_list[0].hand_tiles = [46]
    g.player_list[0].has_draw_slot = True
    g.player_list[1].hand_tiles = [46, 46, 46]
    g.current_player_index = 0
    assert g.begin_hand_action(0)["actions"][0] == ["cut"]
    g.record_discard(0, 46)
    assert all("gang" not in options for options in g.action_policy.check_after_cut(g, 46).values())
    assert g.draw_after_discard_resolution(0) is None
    assert g.ended_by == "wall"
    g.finalize_round_recording()
    assert [p.score for p in g.player_list] == [-10, 26, -8, -8]


def test_draw_discard_and_tile_efficiency_bots_choose_legal_discards():
    async def scenario():
        g = ready()
        g.bot_speed = "instant"
        seat = g.dealer_index
        player = g.player_list[seat]
        hand = [21,22,23,24,26,27,28,29,31,32,33,45,45,47]
        for bot_id, locked in ((0, False), (2, False), (2, True)):
            player.user_id = bot_id
            player.hand_tiles = hand.copy()
            player.has_draw_slot = True
            if locked:
                g.declared_ready[seat] = [25]
            g.open_action_window(g.begin_hand_action(seat))
            await play_bot(g, seat, tuple(g.action_dict[seat]), g.game_status, g.server_action_tick)
            chosen = g.action_queues[seat].get_nowait()
            assert chosen["action_type"] == "cut"
            assert chosen["TileId"] == hand[chosen["cutIndex"]]
            if bot_id == 0 or locked:
                assert chosen["TileId"] == 47 and chosen["cutClass"]
            else:
                assert g._waits_after_discard(seat, chosen["TileId"])
    asyncio.run(scenario())
