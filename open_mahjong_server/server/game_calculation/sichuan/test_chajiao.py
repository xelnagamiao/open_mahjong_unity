from .sichuan_hepai_check import Sichuan_Hepai_Check, sichuan_base_from_fan


def test_chajiao_preserves_root_when_waiting_on_own_pung():
    checker = Sichuan_Hepai_Check()
    hand = [39, 39, 39, 33]
    melds = ['k33', 'k35', 'g29']
    fan, names = checker.max_hepai_fan(hand, melds, dingque_suit=1)
    assert (fan, sorted(names)) == (3, sorted(['杠', '根', '大对子']))
    assert sichuan_base_from_fan(fan, names) == 8
    assert checker.hepai_check(hand + [33], melds, [], 33) == (2, ['杠', '大对子'])


def test_chajiao_counts_new_root_but_not_kong_as_root():
    checker = Sichuan_Hepai_Check()
    assert checker.max_hepai_fan([12, 13, 22, 22, 22, 25, 25], ['g19', 'k11']) == (2, ['杠', '根'])
    assert checker.max_hepai_fan([39, 39, 39, 29], ['k33', 'k35', 'g29']) == (2, ['杠', '大对子'])
