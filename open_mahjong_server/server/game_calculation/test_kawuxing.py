from server.game_calculation.kawuxing import *

def test_tile_sets():
    assert len(TILES_3)==21 and len(TILES_4)==30
    assert len(set(TILES_3))==21
    assert len(set(TILES_4))==30

def test_standard_waits_and_card_five():
    hand=[11,12,13,17,18,19,21,22,23,14,16,22,22]
    assert 15 in waiting_tiles(hand, player_count=4)
    result=score(hand+[15], winning_tile=15, self_draw=True, player_count=4)
    assert result and "卡五星" in result.fans

def test_seven_pairs_caps_and_three_player_tiles():
    hand=[31,31,32,32,33,33,34,34,21,21,22,22,23,23]
    result=score(hand, player_count=3)
    assert result.points==4 and result.fans==("七对",)
    assert score([11] + hand[1:], winning_tile=11, player_count=3) is None

def test_payments_use_active_player_count():
    assert self_draw_payments(0, 2, 3)==[4,-2,-2]
    assert ron_payments(1, 2, 2, 4)==[0, 6, -6, 0]


def test_seven_pair_wait_and_ready_bonus():
    hand = [21,21,23,23,25,25,27,27,29,29,45,45,46]
    assert waiting_tiles(hand, player_count=3) == {46}
    win = score(hand + [46], winning_tile=46, player_count=3, declared_ready=True)
    assert win.points == 8
    assert win.fans == ("七对", "亮倒")


def test_open_and_concealed_four_returns_are_distinct():
    win = score([24,25,26,27,28,29,45,45,31,32,33], ["k25"], winning_tile=25)
    assert "明四归一" in win.fans and "暗四归一" not in win.fans
    win = score([24,25,25,25,25,26,27,28,29,45,45,31,32,33], winning_tile=25)
    assert "暗四归一" in win.fans and "明四归一" not in win.fans


def test_kong_fans_and_double_dragon_cap():
    hand = [21,21,21,21,23,23,23,23,25,25,45,45,46,46]
    win = score(hand, winning_tile=46, after_kong=True, self_draw=True, declared_ready=True)
    assert win.points == 16 and set(win.fans) == {"双龙七对", "杠上开花", "亮倒"}


