from . import four_seas as rules


def test_standard_rule_has_100_scoring_patterns_and_one_zero_point_recording_entry():
    assert len(rules.FANS) == 101
    assert sum(name != "柳暗花明" for name in rules.FANS) == 100
    assert rules.FANS["柳暗花明"] == 0


def test_reference_standard_hand_scores_all_sequences_and_half_straight():
    hand = [11, 12, 24, 25, 26, 32, 33, 34, 35, 36, 37, 15, 15, 13]

    result = rules.score(hand, seat_wind=41)

    assert result.points == 10
    assert result.raw_points == 10
    assert set(result.fans) == {"平和", "连六"}


def test_yakuman_patterns_keep_their_declared_value():
    thirteen_orphans = [11, 19, 21, 29, 31, 39, 41, 42, 43, 44, 45, 46, 47, 11]
    seven_stars = [tile for honor in range(41, 48) for tile in (honor, honor)]
    all_honor_triplets = [41, 42, 42, 42, 43, 43, 43, 44, 44, 44, 45, 45, 45, 41]

    orphan_result = rules.score(thirteen_orphans, seat_wind=41)
    seven_star_result = rules.score(seven_stars, seat_wind=41)
    triplet_result = rules.score(all_honor_triplets, seat_wind=41)

    assert orphan_result.points == 180
    assert set(orphan_result.fans) == {"十三幺", "五门齐"}
    assert seven_star_result.points == 480
    assert set(seven_star_result.fans) == {"大七星", "混幺九"}
    assert triplet_result.points == 240
    assert triplet_result.raw_points == 600
    assert set(triplet_result.fans) == {"字一色", "小四喜", "混幺九", "对对和", "番牌"}


def test_wang_dragon_and_great_china_patterns_are_detected():
    wang_dragon = [11, 12, 13, 14, 14, 14, 15, 15, 16, 16, 16, 17, 18, 19]
    great_china = [12, 12, 12, 13, 13, 14, 14, 14, 15, 15, 16, 16, 16, 14]

    wang_result = rules.score(wang_dragon, seat_wind=41)
    china_result = rules.score(great_china, seat_wind=41)

    assert wang_result.points == 240
    assert "王龙" in wang_result.fans
    assert china_result.points == 480
    assert "大中华" in china_result.fans


def test_special_hand_values_and_open_four_seas_values_have_correct_qihe_lines():
    quote = rules.score([11, 12, 24, 25, 26, 32, 33, 34, 35, 36, 37, 15, 15, 13], seat_wind=41)

    assert rules.points_for_claim(quote, self_draw=True) == 10
    assert rules.points_for_claim(quote, self_draw=False) is None
    assert rules.points_for_claim(rules.Score(19, 19, ("清一色",)), self_draw=True, high=True) is None
    assert rules.points_for_claim(rules.Score(20, 20, ("清一色",)), self_draw=True, high=True) == 20
    assert rules.points_for_claim(rules.Score(40, 40, ("清一色",)), self_draw=False, high=True) == 40


def test_high_qihe_keeps_the_four_exempt_occasional_fans():
    for fan in rules.OCCASIONAL_EXCEPTIONS:
        assert rules.points_for_claim(rules.Score(1, 1, (fan,)), self_draw=False, high=True) == 1
    assert rules.points_for_claim(rules.Score(1, 1, ("人和",)), self_draw=False, high=True) is None


def test_buried_discard_rounds_half_up_before_applying_qihe():
    assert rules.points_for_claim(rules.Score(39, 39, ("清一色",)), buried=True) == 20
    assert rules.points_for_claim(rules.Score(38, 38, ("清一色",)), buried=True) is None
    assert rules.points_for_claim(rules.Score(79, 79, ("清一色",)), buried=True, high=True) == 40


def test_supplement_and_multi_ron_payments_match_the_standard_formula():
    assert rules.self_draw_payments(0, 10) == [60, -20, -20, -20]

    one = rules.ron_payments(0, {1: 25})[1]
    assert one == [-50, 100, -25, -25]

    multi = rules.ron_payments(0, {1: 40, 2: 60})
    combined = [sum(portion[seat] for portion in multi.values()) for seat in range(4)]
    assert combined == [-190, 160, 80, -50]


def test_nonoverlapping_special_waiting_shapes_are_recognized():
    hand = [11, 14, 17, 22, 25, 28, 33, 36, 39, 41, 42, 43, 44]

    assert set(rules.waiting_tiles(hand)) == {45, 46, 47}
