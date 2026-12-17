import pytest

from ...game_calculation.nanchang import rules as book
from ...database.statistics_catalog import resolve_statistics_identity
from ...database.subrule_fans import collect_subrule_fans
from ...database.shared_record_metrics import analyze_shared_record_for_player
from ...room.nanchang_room import NanchangRoomValidator
from .NanchangGameState import NanchangGameState
from .actions import claim_actions, declaration_actions
from .bot import choose_action
from .state_machine import Phase
from .test_state import NORMAL


def standard_state():
    room = NanchangGameState._default_room_data()
    room.update(sub_rule=book.STANDARD_SUB_RULE, game_round=4)
    state = NanchangGameState(room_data=room, calculation_service=object())
    state.initialize_round()
    state.machine.transition(Phase.TURN)
    state.domain_events = [{"action": "test"}]
    return state


@pytest.mark.parametrize("winner,payer,hand,indicator,options,expected", [
    (1, None, NORMAL[:11]+[47,41,41], 47, {}, [-4,8,-2,-2]),
    (0, 1, NORMAL[:11]+[47,41,41], 47, {}, [8,-4,-2,-2]),
    (0, None, [34,34,11,12,13,18,18,24,25,26,45,47,46,18], 33,
     {"declared_jingdiao":True,"other_has_jing":False}, [111,-37,-37,-37]),
    (1, None, [11,11,12,12,21,21,22,22,31,31,32,32,45,45], 45,
     {"declared_jingdiao":True}, [-69,143,-37,-37]),
    (0, None, [11,11,11,21,21,21,31,31,31,41,41,41,45,45], 45,
     {"declared_jingdiao":True,"other_has_jing":False,"after_kong":True}, [783,-261,-261,-261]),
])
def test_book_payments(winner,payer,hand,indicator,options,expected):
    q = book.score_hand(hand, indicator=indicator, winner=winner, payer=payer,
                        self_draw=payer is None, standard=True, discarded=[indicator],
                        **options)
    assert q["changes"] == expected
    assert "正精" not in q["fan_names"] and "副精" not in q["fan_names"]
    if q["fan"] == 0:
        assert q["fan_values"] == {"平和": 0}


@pytest.mark.parametrize("hand,standard,fan,points", [
    ([11,12,13,21,22,23,31,32,33,41,42,43,45,47], True, "天和精吊", 40),
    ([16,23,24,25,31,32,33,35,35,35,42,43,44,45], True, "天和", 20),
    ([11,14,17,21,24,27,31,34,37,41,42,43,45,47], True, "天和", 20),
    ([16,23,24,25,31,32,33,35,35,35,42,43,44,45], False, "天和精吊", 40),
])
def test_heavenly_jingdiao_opening_settlement(hand, standard, fan, points):
    room = NanchangGameState._default_room_data()
    room.update(sub_rule=book.STANDARD_SUB_RULE if standard else book.SUB_RULE, game_round=4)
    state = NanchangGameState(room_data=room, calculation_service=object())
    state.initialize_round()
    state.indicator = 45
    dealer = state.player_list[0]
    dealer.hand_tiles = list(hand)
    window = state.open_action_window(state.opening_window())
    assert "hu_self" in window["actions"][0]
    state.apply_action_results(window, {0: {"action_type": "hu_self"}})
    panel = state.build_final_settlement_payload(0)["show_result_info"]
    assert panel["hu_fan"] == [f"NC|{points}|分|{fan}"]
    assert state.round_settlement["win_changes"] == [3*points, -points, -points, -points]


def test_single_declaration_takes_higher_of_two_eligible_shapes():
    s = standard_state()
    p = s.player_list[1]
    p.hand_tiles = [11,11,12,12,13,13,24,24,25,25,26,26,45]
    s.indicator = 45
    assert book.jingdiao_shapes(p.hand_tiles, indicator=45) == {"standard", "seven_pairs"}
    assert declaration_actions(s,p) == ["nc_jingdiao"]
    s.declare_jingdiao(1)
    p.hand_tiles.append(41)
    result = s.score_win(1,"self_draw",41)
    assert (result["shape"], result["points"]) == ("seven_pairs", 47)
    assert s.nanchang_info()["declared_jingdiao"][1]


@pytest.mark.parametrize("winner,shift,ends", [(None,0,False),(0,0,False),(1,1,True),(3,1,True)])
def test_last_dealer(winner,shift,ends):
    s=standard_state()
    s.current_round=16
    s.finish_round(winner)
    assert s.next_dealer==shift and s.match_finishing==ends


def test_room_bot_and_record():
    room=NanchangRoomValidator(room_name="南昌标准测试",sub_rule=book.STANDARD_SUB_RULE)
    assert room.detailed_config=={"rule_version":book.STANDARD_VERSION}
    with pytest.raises(ValueError):
        NanchangRoomValidator(room_name="南昌标准测试",sub_rule=book.STANDARD_SUB_RULE,game_round=1)
    s=standard_state()
    p=s.player_list[1]
    p.user_id=0
    assert choose_action(s,1,["peng","gang","nc_jingdiao","pass"])=={"action_type":"pass"}
    p.has_draw_slot=True
    assert choose_action(s,1,["cut"])["cutIndex"]==len(p.hand_tiles)-1
    s.indicator=45
    s.start_game_recording()
    s.start_round_recording()
    p.hand_tiles=NORMAL.copy()
    s.current_player_index=1
    s.settle_win(1,"self_draw",41)
    s.finalize_round_recording()
    rec=s.game_record
    assert resolve_statistics_identity("nanchang")[1]==book.SUB_RULE
    assert rec["game_title"]["sub_rule"]==book.STANDARD_SUB_RULE
    fans=collect_subrule_fans(rec,p.original_player_index,book.STANDARD_SUB_RULE)
    assert fans in ({"德国":1},{"德中德":1})
    metrics=analyze_shared_record_for_player(rec,p.original_player_index)
    assert metrics["total_fan_score"]==s.round_settlement["score"]["fan"]
    assert metrics["self_draw_count"]==1


@pytest.mark.parametrize("before,melds,indicator,win,shape,fan", [
    ([39,39,39,31,31,14,17,41,42,43,45,47,46], [], 39, 11, "standard", 1),
    ([47,47,16,16,16,21,23], ["k43","k34"], 47, 23, "standard", 1),
    ([47,47,16,16,16,21,23], ["k43","k34"], 47, 22, "standard", 2),
    ([41,41,42,31,31,33,12,12,12,23,23,47,47], [], 41, 31, "seven_pairs", 2),
])
def test_four_illustrated_declarations(before,melds,indicator,win,shape,fan):
    q=book.score_hand(before+[win],melds,indicator=indicator,standard=True,
                      declared_jingdiao=True)
    assert (q["shape"],q["fan"])==(shape,fan)
    assert all(pay["extra"]==5 for pay in q["payments"])


def test_missed_zero_fan_and_declared_ron_restriction():
    s=standard_state()
    p=s.player_list[1]
    s.indicator=47
    p.hand_tiles=NORMAL[:11]+[47,41]
    assert s.win_status(1,"discard",41,payer=2)[0]=="allowed"
    p.missed_fan=0
    assert s.win_status(1,"discard",41,payer=2)[0]=="self_draw_only"
    s.indicator=45
    p.hand_tiles=[11,11,12,12,21,21,22,22,31,31,32,32,45]
    s.declare_jingdiao(1)
    assert s.win_status(1,"discard",45,payer=0)[0]=="self_draw_only"
    assert s.win_status(1,"self_draw",45,hand=p.hand_tiles+[45])[0]=="allowed"


def test_turn_order_across_four_winds_with_extra_hands():
    s=standard_state()
    original=[p.user_id for p in s.player_list]
    for number in range(1,17):
        assert s.current_round==number
        assert s.player_list[0].user_id==original[(number-1)%4]
        for winner in [0,None,3]:
            s.finish_round(winner)
            if number==16 and winner==3:
                assert s.match_finishing
                return
            assert not s.match_finishing
            s.machine.transition(Phase.READY)
            s.advance_round_after_ready()
            s.initialize_round()
            s.machine.transition(Phase.TURN)


def test_kong_must_preserve_jingdiao_and_flat_pays_only_the_discarder_bonus():
    s=standard_state()
    s.indicator=45
    p=s.player_list[1]
    p.hand_tiles=[11]*4+[21]*3+[31]*3+[41]*3+[45]
    p.declared_jingdiao=True
    assert s.jingdiao_after_kong(1,11,"angang")
    p.hand_tiles[-1]=42
    assert not s.jingdiao_after_kong(1,11,"angang")
    q=book.score_hand(NORMAL,indicator=45,winner=1,payer=2,self_draw=False,
                      standard=True,other_has_jing=False)
    assert [row["extra"] for row in q["payments"]]==[0,5,0]


def test_mixed_robots_finish_a_four_wind_match():
    room=NanchangGameState._default_room_data()
    room.update(sub_rule=book.STANDARD_SUB_RULE,game_round=4,player_list=[0,1,2,3],random_seed=42)
    s=NanchangGameState(room_data=room,calculation_service=object())
    for _ in range(100):
        s.initialize_round()
        window=s.open_action_window(s.opening_window())
        for _ in range(400):
            replies={}
            for index,actions in window["actions"].items():
                if actions:
                    answer=choose_action(s,index,actions)
                    if s.player_list[index].user_id==0:
                        assert answer["action_type"] in {"cut","pass","nc_draw"}
                        if answer["action_type"]=="cut":
                            assert answer["cutClass"]
                    replies[index]=answer
            window=s.apply_action_results(window,replies)
            s.outbound_payloads.clear()
            if s.machine.phase==Phase.END:
                break
        else:
            pytest.fail("行动窗口没有结束")
        assert sum(s.round_changes)==0
        if s.match_finishing:
            assert s.current_round==16
            return
        s.machine.transition(Phase.READY)
        s.advance_round_after_ready()
    pytest.fail("四圈对局没有结束")


def test_new_subrule_options_are_rejected_and_buried_indicator_reveals_at_hand_end():
    config = book.normalize_config({"upper_lower_jing": True, "buried_mine": True}, book.SUB_RULE)
    room = NanchangGameState._default_room_data()
    room.update(sub_rule=book.SUB_RULE, detailed_config=config, game_round=1)
    state = NanchangGameState(room_data=room, calculation_service=object())
    state.initialize_round(jing_dice=[1, 1])
    assert state.lower_indicator is not None
    assert state.nanchang_info()["lower_indicator"] is None
    state.machine.transition(Phase.TURN)
    state.end_draw()
    assert state.nanchang_info()["lower_indicator"] == state.lower_indicator
    with pytest.raises(ValueError):
        book.normalize_config({"upper_lower_jing": True}, book.NEW_SUB_RULE)


def test_new_subrule_inherits_mil_round_selection_without_fan_limit():
    room = NanchangRoomValidator(room_name="南昌新建测试", sub_rule=book.NEW_SUB_RULE, game_round=2)
    assert room.game_round == 2
    data = NanchangGameState._default_room_data()
    data.update(sub_rule=book.NEW_SUB_RULE, game_round=2)
    state = NanchangGameState(room_data=data, calculation_service=object())
    assert state.max_round == 2
    assert not state.fixed_four_rounds
    assert state.hepai_limit == 0
    state.initialize_round()
    assert state.indicator is None


def test_new_no_chow_scoring_record_and_statistics():
    data = NanchangGameState._default_room_data()
    data.update(sub_rule=book.NEW_SUB_RULE)
    state = NanchangGameState(room_data=data, calculation_service=object())
    state.initialize_round()
    state.machine.transition(Phase.TURN)
    state.domain_events = [{"action": "test"}]
    p = state.player_list[1]
    p.hand_tiles = NORMAL[:-1]
    assert declaration_actions(state, p) == []
    assert "chi_left" not in claim_actions(state, 0, 13)[1]
    assert "hu" in claim_actions(state, 0, 41)[1]
    p.missed_fan = 8
    assert state.win_status(1, "discard", 41, payer=0, preview=True)[0] == "self_draw_only"
    p.missed_fan = -1
    p.hand_tiles = list(NORMAL)
    p.has_draw_slot = True
    state.current_player_index = 1
    p.user_id = 0
    assert choose_action(state, 1, ["hu_self", "cut"])["action_type"] == "cut"
    p.user_id = 1
    assert choose_action(state, 1, ["hu_self", "cut"])["action_type"] == "hu_self"
    state.start_game_recording()
    state.start_round_recording()
    state.settle_win(1, "self_draw", 41)
    state.finalize_round_recording()
    assert state.round_settlement["win_changes"] == [-16, 32, -8, -8]
    assert state.round_settlement["jing_changes"] == [0] * 4
    assert state.game_record["game_title"]["sub_rule"] == book.NEW_SUB_RULE
    assert collect_subrule_fans(state.game_record, 1, book.NEW_SUB_RULE) == {"平和": 1, "自摸": 1}
    assert analyze_shared_record_for_player(state.game_record, 1)["total_fan_score"] == 32
