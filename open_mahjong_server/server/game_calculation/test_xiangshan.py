from .xiangshan import FLOWERS, payments, score


def dealings_with_business(winner, partner, *, double=False):
    dealings = [[0] * 4 for _ in range(4)]
    dealings[winner][partner] = 3
    if double:
        dealings[partner][winner] = 3
    return dealings


def test_third_party_discard_and_business_partner_pay_same_amount():
    changes = payments(0, 10, dealings_with_business(0, 1), payer=2)

    assert changes == [40, -20, -20, 0]


def test_double_business_only_doubles_the_business_partners_payment():
    changes = payments(0, 10, dealings_with_business(0, 1, double=True), payer=2)

    assert changes == [60, -40, -20, 0]


def test_ron_payer_with_one_business_layer_uses_both_multipliers():
    changes = payments(0, 10, dealings_with_business(0, 2), payer=2)

    assert changes == [40, 0, -40, 0]


def test_robbed_kong_payer_and_single_business_partner_both_pay_five():
    changes = payments(0, 10, dealings_with_business(0, 1), payer=2, rob_kong=True)

    assert changes == [100, -50, -50, 0]


def test_robbed_kong_with_both_single_business_relationships_matches_book():
    dealings = dealings_with_business(0, 2)
    dealings[0][1] = 3
    changes = payments(0, 10, dealings, payer=2, rob_kong=True)

    assert changes == [150, -50, -100, 0]


def test_robbed_kong_payer_with_double_business_pays_twenty():
    changes = payments(0, 10, dealings_with_business(0, 2, double=True), payer=2, rob_kong=True)

    assert changes == [200, 0, -200, 0]


def test_robbed_kong_only_doubles_the_double_business_partners_share():
    changes = payments(0, 10, dealings_with_business(0, 1, double=True), payer=2, rob_kong=True)

    assert changes == [150, -100, -50, 0]


def test_sent_kong_bills_discarder_at_five_and_partner_at_two():
    changes = payments(0, 10, dealings_with_business(0, 1), payer=2, sent_kong=True)

    assert changes == [70, -20, -50, 0]


def test_self_draw_business_base_is_five_and_double_layer_is_ten():
    one_layer = payments(0, 10, dealings_with_business(0, 1))
    double_layer = payments(0, 10, dealings_with_business(0, 1, double=True))

    assert one_layer == [50, -50, 0, 0]
    assert double_layer == [100, -100, 0, 0]


def test_flower_fan_can_supply_the_entire_minimum():
    melds = ["s11", "s24", "k35"]
    hand = [36, 37, 38, 42, 42]
    plain = score(hand, melds, 38, seat_wind=42, round_wind=43)
    with_flower = score(hand, melds, 38, seat_wind=42, round_wind=43, flowers=[51])
    assert plain.fan == 0
    assert with_flower.fan == 1 and with_flower.fans == ("副花",)
    assert score(hand, melds, 38, seat_wind=42, round_wind=43, flowers=FLOWERS).fan == 30


def test_pung_wait_supplies_the_minimum_and_does_not_stack_with_pair_wait():
    melds = ["s11", "s24", "k35"]
    hand = [13, 13, 13, 41, 41]
    pung_wait = score(hand, melds, 13, seat_wind=42, round_wind=43)
    pair_wait = score(hand, melds, 41, seat_wind=42, round_wind=43)
    assert pung_wait.fan == 1 and pung_wait.fans == ("对碰",)
    assert pair_wait.fan == 1 and pair_wait.fans == ("单吊将",)


def test_flat_hand_accepts_guest_wind_but_rejects_scoring_honor_pairs():
    for pair in range(41, 48):
        hand = [14, 15, 16, 23, 24, 25, 36, 37, pair, pair, 38]
        quote = score(hand, ["s11"], 38, seat_wind=41, round_wind=42)
        assert quote.fans == (("平和",) if pair in (43, 44) else ())


def test_robbing_kong_itself_satisfies_minimum_for_a_valid_shape():
    melds = ["s11"]
    hand = [14, 15, 16, 23, 24, 25, 36, 37, 42, 42, 38]
    assert score(hand, melds, 38, seat_wind=41, round_wind=42, rob_kong=True).fans == ("拉杠",)
    assert score(hand[:-2] + [19, 38], melds, 38, seat_wind=41, round_wind=42, rob_kong=True) is None
