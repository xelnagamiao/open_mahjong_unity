from itertools import combinations
import pytest
from . import rules as r

NORMAL = [11,12,13,14,15,16,22,23,24,31,32,33,41,41]


@pytest.mark.parametrize("before,melds,indicator,win,shape,fans", [
    ([39,39,39,31,31,14,17,41,42,43,45,47,46], [], 39, 11, "standard", {"精吊": 1}),
    ([47,47,16,16,16,21,23], ["k43","k34"], 47, 23, "standard", {"精吊": 1}),
    ([47,47,16,16,16,21,23], ["k43","k34"], 47, 22, "standard", {"精吊": 1, "德国": 1}),
    ([41,41,42,31,31,33,12,12,12,23,23,47,47], [], 41, 31, "seven_pairs", {"精吊": 1, "小七对": 1}),
])
def test_video_declared_jingdiao_examples(before,melds,indicator,win,shape,fans):
    # The four hands on the slide in BV1D6Wu6gEWZ, 24:23–30:10.
    score = r.score_hand(before+[win], melds, indicator=indicator, declared_jingdiao=True)
    assert score["shape"] == shape
    assert score["fan_values"] == fans


def test_declared_jingdiao_cannot_rearrange_into_thirteen_lan():
    # Constructed regression fixture, not a transcription of the video.
    before = [11]*4 + [12]*3 + list(range(41,47))
    assert "thirteen_lan" in r.shapes(before+[47], indicator=11)
    score = r.score_hand(before+[47], indicator=11, declared_jingdiao=True)
    assert score["shape"] == "seven_pairs"
    assert score["points"] == 47
    assert r.score_hand(before+[47], indicator=11)["shape"] == "thirteen_lan"


def test_declared_jingdiao_cannot_switch_to_all_triplets_on_draw():
    before = [11,11,11,13,13,22,23,31,31,45,47,47,47]
    assert "all_triplets" in r.shapes(before+[13], indicator=45)
    assert r.jingdiao_shapes(before, indicator=45) == {"standard", "seven_pairs"}
    score = r.score_hand(before+[13], indicator=45, declared_jingdiao=True)
    assert score["shape"] == "seven_pairs"
    assert score["points"] == 47


@pytest.mark.parametrize("win", [22,45,47])
def test_jingdiao_keeps_genuine_all_triplets(win):
    before = [11]*3+[21]*3+[31]*3+[41]*3+[45]
    score = r.score_hand(before+[win], indicator=45, declared_jingdiao=True)
    assert score["shape"] == "all_triplets"
    assert score["jingdiao"]
    assert score["german"] == (5 if win == 45 else 0)


@pytest.mark.parametrize("other,extra", [(True,10),(False,15)])
def test_jingdiao_natural_pairs_and_extra_payments(other,extra):
    before = [11,11,12,12,21,21,22,22,31,31,32,32,45]
    score = r.score_hand(before+[45], indicator=45, declared_jingdiao=True, other_has_jing=other)
    assert score["shape"] == "seven_pairs"
    assert score["jingdiao"]
    assert all(p["extra"] == extra for p in score["payments"])


@pytest.mark.parametrize("win,german", [(47, 5), (45, 0)])
def test_drawing_a_jing_still_requires_a_natural_hand(win,german):
    before = [11,12,13,21,22,23,31,32,33,45,45,45,47]
    score = r.score_hand(before+[win], indicator=45, declared_jingdiao=True)
    assert score["german"] == german
    assert score["jingdiao"]


@pytest.mark.parametrize("win,other,bonus,points", [
    (18, True, {"德国": 1}, 78),
    (18, False, {"德中德": 2}, 141),
    (17, True, {}, 39),
])
def test_dealer_jing_pair_and_drawn_triplet(win,other,bonus,points):
    before = [34,34,11,12,13,18,18,24,25,26,45,47,46]
    score = r.score_hand(before+[win], indicator=33, winner=0, declared_jingdiao=True, other_has_jing=other)
    assert score["shape"] == "standard"
    assert score["fan_values"] == {"精吊": 1, **bonus}
    assert score["changes"] == [points] + [-(points // 3)] * 3


@pytest.mark.parametrize("tile,next_tile", [(19,11),(29,21),(39,31),(41,42),(42,43),(43,44),(44,41),(45,47),(47,46),(46,45),(11,12)])
def test_jing_cycles(tile,next_tile):
    assert r.secondary_jing(tile) == next_tile


@pytest.mark.parametrize("group",list(combinations(range(41,45),3))+[(45,46,47)])
def test_all_honor_chows(group):
    hand = NORMAL[:9]+list(group)+[41,41]
    assert r.is_complete(hand,indicator=39)


def test_jing_can_represent_fifth_logical_copy_and_ron_jing_is_literal():
    hand = [11,11,11,11,45,12,13,21,22,23,31,32,33,45]
    assert r.is_complete(hand,indicator=45)
    hand = NORMAL.copy()
    hand[11] = 47
    assert r.is_complete(hand,indicator=47)
    assert not r.is_complete(hand,indicator=47,self_draw=False,winning_tile=47)


def test_pdf_thirteen_lan_impossible_wildcard_example():
    hand = list(r.HONORS)+[11,13,33,37,23,27,17]
    assert not r.is_complete(hand,indicator=11)


def test_thirteen_lan_and_seven_stars():
    hand = list(r.HONORS)+[11,14,17,21,24,27,31]
    score = r.score_hand(hand,indicator=39,winning_tile=31)
    assert "七星十三烂" in score["fan_names"]
    assert "十三烂" not in score["fan_names"]
    assert not r.is_complete([41]*7+[11,14,17,21,24,27,31],indicator=39)


def test_seven_pairs_four_identical_count_as_two_pairs():
    hand = [11]*4+[12]*2+[21]*2+[22]*2+[31]*2+[32]*2
    score = r.score_hand(hand,indicator=45)
    assert "德国七对" in score["fan_names"]
    assert "小七对" not in score["fan_names"]


def test_jingdiao_standard_and_six_pairs():
    assert r.is_jingdiao(NORMAL[:12]+[45],indicator=45)
    assert r.is_jingdiao([11,11,12,12,21,21,22,22,31,31,32,32,45],indicator=45)
    assert not r.is_jingdiao(NORMAL[:-1],indicator=45)
    assert r.is_jingdiao([45],['k11','k21','k31','k41'],indicator=45)


def test_german_discard_and_zimo_payments():
    zimo = r.score_hand(NORMAL,indicator=45,winner=1,winning_tile=41)
    assert zimo["changes"] == [-13,31,-9,-9]
    ron = r.score_hand(NORMAL,indicator=45,winner=1,payer=2,self_draw=False,winning_tile=41)
    assert ron["changes"] == [-4,15,-9,-2]
    de = r.score_hand(NORMAL,indicator=45,winner=1,other_has_jing=False)
    assert de["changes"] == [-26,62,-18,-18]
    assert "德国" not in de["fan_names"]


def test_minimum_excludes_dealer_discard_and_self_draw():
    hand = NORMAL.copy()
    hand[11] = 47
    score = r.score_hand(hand,indicator=47,winner=0)
    assert score["qualifying_fan"] == 0
    assert r.score_hand(hand,indicator=47,after_kong=True)["qualifying_fan"] == 1
    assert r.score_hand(hand,indicator=47,discarded=[47,46])["qualifying_fan"] == 3


def test_heaven_and_earth_fixed_scores_ignore_all_other_fans():
    for flag in ("heavenly","earthly"):
        score = r.score_hand(NORMAL,indicator=45,discarded=[45]*3,**{flag:True})
        assert score["fixed"] == 20
        assert len(score["fan_names"]) == 1
        assert score["points"] == 60
    hand = NORMAL[:12]+[45,41]
    assert r.score_hand(hand,indicator=45,heavenly=True)["fixed"] == 40
    assert r.score_hand(hand,indicator=45,earthly=True,winning_tile=41)["fixed"] == 40


@pytest.mark.parametrize("fan",[1,2,5,6,10,20])
@pytest.mark.parametrize("winner,payer",[(0,None),(1,None),(1,0),(2,1),(0,1)])
def test_cap_and_zero_sum(fan,winner,payer):
    changes,rows = r.win_payments(winner,fan,payer=payer,german=5,jingdiao=payer is None)
    assert sum(changes) == 0
    assert all(row["fan"] <= 6 and row["points"] <= 74 for row in rows)


def test_pdf_chongguan_liability_examples():
    first = r.jing_payments([[11,11,12],[],[12],[]],indicator=11,
                            transfers=[dict(payer=1,receiver=0,tile=12)])
    assert first["charges"][0] == [0,20,5,5]
    second = r.jing_payments([[11,11,11,12],[],[12],[]],indicator=11,
                             transfers=[dict(payer=1,receiver=0,tile=11)])
    assert second["charges"][0] == [0,60,12,12]
    assert sum(first["changes"]) == sum(second["changes"]) == 0


def test_bawang_jing_and_disabled_do_not_create_false_bawang():
    assert r.jing_payments([[11],[],[],[]],indicator=11)["charges"][0] == [0,4,4,4]
    result = r.jing_payments([[11],[12],[],[]],indicator=11,disabled=[1])
    assert result["sole"] is None
    assert result["charges"][0] == [0,2,2,2]
    assert result["charges"][1] == [0]*4


def test_optional_jing_settlements_are_separate_and_same_song_is_upper_only():
    assert r.jing_value_with_options(36, 16, lower_indicator=15, same_song=True) == 2
    assert r.jing_value_with_options(37, 16, lower_indicator=15, same_song=True) == 1
    assert r.jing_value_with_options(25, 16, lower_indicator=15, same_song=True) == 0
    result = r.jing_payments([[16], [26], [37], [45]], indicator=16,
                             lower_indicator=45, same_song=True)
    assert [group["name"] for group in result["groups"]] == ["上精·万门", "上精·筒门", "上精·条门", "下精"]
    assert [group["bases"] for group in result["groups"]] == [[2,0,0,0], [0,2,0,0], [0,0,1,0], [0,0,0,2]]
    assert result["changes"] == [2, 2, -6, 2]
    assert sum(result["changes"]) == 0


def test_same_song_uses_mil_payments_for_the_supplement_example_tiles():
    # Keep only the tiles relevant to the upper six-character indicator.
    owned = [[36,37,26,27], [16,16,36], [36,27], [36,27]]
    result = r.jing_payments(owned, indicator=16, same_song=True)
    assert result["changes"] == [2,18,-10,-10]


@pytest.mark.parametrize("source,payer,after_kong,expected", [
    ("discard", 2, False, [-8, 16, -4, -4]),
    ("discard", 0, False, [-8, 16, -4, -4]),
    ("self_draw", None, True, [-16, 48, -16, -16]),
])
def test_new_rule_base_multipliers_and_plain_shape_cap(source,payer,after_kong,expected):
    score = r.score_new_hand(NORMAL, winning_tile=41, source=source,
                             after_kong=after_kong, winner=1, dealer=0, payer=payer)
    assert score["shape"] == "standard"
    assert score["score_unit"] == "子"
    assert score["changes"] == expected


def test_new_rule_does_not_apply_plain_shape_cap_to_seven_pairs():
    hand = [11,11,12,12,14,14,22,22,24,24,31,31,41,41]
    score = r.score_new_hand(hand, winning_tile=41, source="discard",
                             winner=1, dealer=0, payer=2)
    assert score["shape"] == "seven_pairs"
    assert score["changes"] == [-32, 64, -16, -16]


@pytest.mark.parametrize("hand,fan,base", [
    ([11]*3+[21]*3+[31]*3+[41]*3+[45]*2, "大七对", 16),
    ([11,14,17,21,24,27,31,34,37,41,42,43,45,47], "十三烂", 8),
    ([11,14,17,21,24,31,34,*range(41,48)], "七星烂", 32),
])
def test_new_rule_rob_kong_scores_other_natural_patterns(hand, fan, base):
    quote = r.score_new_hand(hand, winning_tile=hand[-1], source="rob_kong", winner=0, payer=1)
    assert quote["fan_values"] == {fan: base, "庄家": 2, "抢杠": 2}
    assert quote["changes"] == [12 * base, -4 * base, -4 * base, -4 * base]


def test_new_rule_fixed_heavenly_and_earthly_are_twenty_each():
    heavenly = r.score_new_hand(NORMAL, winning_tile=41, source="self_draw", heavenly=True)
    earthly = r.score_new_hand(NORMAL, winning_tile=41, source="discard", earthly=True, payer=0)
    assert heavenly["fixed"] == earthly["fixed"] == 20
    assert heavenly["changes"] == earthly["changes"] == [-20, 60, -20, -20]


@pytest.mark.parametrize("kind,unit",[("angang",2),("jiagang",1),("gang",1)])
def test_kongs_and_jing_kongs(kind,unit):
    assert r.kong_payments(1,kind,21,indicator=11) == [-unit,unit*3,-unit,-unit]
    assert r.kong_payments(1,kind,12,indicator=11) == [-10,30,-10,-10]


def test_structural_supply_and_extended_meld_codec():
    assert r.meld_tiles('s414244') == (41,42,44)
    assert r.valid_hand(NORMAL[:9]+[41,41],['s424344'])
    assert not r.valid_hand([11]*5+NORMAL[5:])
    assert not r.valid_hand(NORMAL+[51])
    assert r.normalize_config(None) == r.CONFIG
    with pytest.raises(ValueError):
        r.normalize_config({'double':True})
