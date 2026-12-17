import pytest

from ..standard import Context, FANS, evaluate, score, structural_waits, win_payments


def evaluate_tiles(hand, melds=(), **context):
    return evaluate(tuple(sorted(hand)), tuple(melds), hand[-1], Context(**context))


CHICKEN_WAIT = [41, 41, 14, 14, 14, 37, 38]
CHICKEN_MELDS = ["s32", "s35"]


def test_book_missed_win_example_and_chicken_exceptions():
    assert structural_waits(CHICKEN_WAIT, CHICKEN_MELDS) == {36, 39}
    assert evaluate_tiles(CHICKEN_WAIT + [36], CHICKEN_MELDS) == (2, ("chicken",), "standard", False)
    assert evaluate_tiles(CHICKEN_WAIT + [39], CHICKEN_MELDS) == (8, ("pure_straight",), "standard", True)
    contexts = [
        (dict(source="self_draw"), 2, "chicken"),
        (dict(allow_chicken_discard=True), 2, "chicken"),
        (dict(source="self_draw", kong_flower=True), 8, "kong_flower"),
        (dict(source="robbing_kong"), 8, "rob_kong"),
        (dict(last_tile=True), 8, "last_discard"),
        (dict(source="self_draw", last_tile=True), 8, "last_tile"),
    ]
    for context, points, key in contexts:
        assert evaluate_tiles(CHICKEN_WAIT + [36], CHICKEN_MELDS, **context) == (points, (key,), "standard", True)


@pytest.mark.parametrize(("hand", "melds", "source", "keys"), [
    ([11, 11], ["k41", "k42", "k43", "k44"], "discard", {"big_four_winds", "mixed_terminals", "single_wait"}),
    ([11, 11], ["k19", "k21", "k29", "k31"], "discard", {"pure_terminals", "single_wait"}),
    ([11, 11, 11, 12, 13, 14, 15, 16, 17, 18, 19, 19, 19, 12], [], "discard", {"nine_gates"}),
    ([43, 43], ["g11", "g12", "g15", "g41"], "discard", {"four_kongs", "half_flush", "single_wait", "all_pungs"}),
    ([11]*4 + [12]*4 + [35]*4 + [23]*2, [], "discard", {"triple_luxury_pairs"}),
    ([11, 19, 21, 29, 31, 39, 41, 42, 43, 44, 45, 46, 47, 11], [], "discard", {"thirteen_orphans"}),
    ([34, 35, 36, 11, 11], ["k45", "k46", "k47"], "discard", {"big_three_dragons"}),
    ([34, 35, 36, 44, 44], ["k41", "k42", "k43"], "discard", {"little_four_winds"}),
    ([46, 46], ["k41", "k42", "k43", "k45"], "discard", {"all_honors", "single_wait"}),
    ([12]*3 + [35]*3 + [23]*3 + [26]*3 + [44]*2, [], "discard", {"four_concealed"}),
    ([11]*4 + [12]*4 + [15]*2 + [33]*2 + [38]*2, [], "discard", {"double_luxury_pairs"}),
    ([43, 43], ["k11", "k19", "k31", "k41"], "discard", {"mixed_terminals", "single_wait"}),
    ([15, 16, 17, 42, 42], ["g12", "g13", "g14"], "discard", {"three_kongs", "half_flush"}),
    ([11]*4 + [12]*2 + [13]*2 + [21]*2 + [22]*2 + [31]*2, [], "discard", {"luxury_pairs"}),
    ([11, 12, 13, 14, 14, 14, 15, 15, 15, 16, 16, 16, 17, 17], [], "self_draw",
     {"full_flush", "three_concealed", "concealed"}),
    ([11, 11, 11, 34, 35, 36, 46, 46], ["k45", "k47"], "discard", {"little_three_dragons"}),
    ([12]*3 + [35]*3 + [23]*3 + [25, 26, 27, 44, 44], [], "discard", {"three_concealed", "concealed"}),
    ([11, 12, 13, 21, 22, 31, 32]*2, [], "discard", {"seven_pairs"}),
    ([31, 31], ["k11", "k12", "k21", "k22"], "discard", {"all_pungs", "single_wait"}),
    ([41]*2 + [12, 13, 14, 15, 16, 17], ["s12", "k42"], "discard", {"half_flush"}),
    ([21, 21, 21, 22, 22], ["s12", "s15", "s18"], "discard", {"pure_straight"}),
    ([35, 35], ["k11", "k12", "k21", "s33"], "discard", {"single_wait"}),
])
def test_fans(hand, melds, source, keys):
    points, found, _, legal = evaluate_tiles(hand, melds, source=source)
    assert legal and set(found) == keys
    assert points == sum(FANS[fan][1] for fan in keys)


def test_contextual_and_concealed_triplet_boundaries():
    closed = [12, 12, 12, 12, 13, 14, 35, 36, 37, 22, 23, 24, 25, 25]
    for extra, key in [({"heavenly": True}, "heavenly"), ({"earthly": True}, "earthly")]:
        assert evaluate_tiles(closed, source="self_draw", **extra)[:2] == (68, (key, "concealed"))
    assert evaluate_tiles(closed, source="self_draw", kong_flower=True)[:2] == (12, ("kong_flower", "concealed"))
    completed = [22, 22, 35, 35, 35, 23, 23, 23, 26, 26, 26, 44, 44, 22]
    assert evaluate_tiles(completed)[:2] == (28, ("three_concealed", "all_pungs", "concealed"))
    assert evaluate_tiles(completed, source="self_draw")[:2] == (64, ("four_concealed",))
    assert score([41, 41], ["G41", "g14", "g23", "g35"], winning_tile=41) is None
    assert score([55, 55], ["g11", "g14", "g23", "g35"], winning_tile=55) is None


def winner(index, payer, points):
    return dict(index=index, payer=payer, detail={"base_score": points})


@pytest.mark.parametrize(("winners", "buyer", "rows"), [
    ([winner(2, 0, 16)], 2, [[-32, 0, 32, 0]]),
    ([winner(1, 0, 8), winner(2, 0, 16)], 0, [[-24, 24, 0, 0], [-32, 0, 32, 0]]),
    ([winner(0, None, 8)], 0, [[56, -24, -16, -16]]),
])
def test_rulebook_horse_payment_examples(winners, buyer, rows):
    actual_buyer, horses, payments = win_payments(winners, [41, 42], discard_multiplier=1, base_unit=1)
    assert actual_buyer == buyer
    assert horses[buyer] == horses[(buyer + 1) % 4] == 1
    assert [changes for changes, _ in payments] == rows
    assert all(sum(changes) == 0 for changes, _ in payments)
