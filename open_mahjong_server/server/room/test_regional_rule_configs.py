import pytest
from pydantic import ValidationError

from .new_chinese_room import NewChineseRoomValidator
from .xiangshan_room import XiangshanRoomValidator


@pytest.mark.parametrize(("rounds", "high", "limit"), [(2, False, 20), (4, False, 20), (2, True, 40), (4, True, 40)])
def test_four_seas_standard_room_modes_are_normalized(rounds, high, limit):
    room = NewChineseRoomValidator(
        room_name="四海测试桌",
        sub_rule="new_chinese/four_seas",
        game_round=rounds,
        round_timer=20,
        step_timer=5,
        detailed_config={"rule_version": "four-seas-3.3", "high_minimum": high},
    )

    assert room.starting_score == 1000
    assert room.hepai_limit == limit
    assert room.game_round == rounds
    assert room.detailed_config == {"rule_version": "four-seas-3.3", "high_minimum": high}


def test_four_seas_rejects_unsupported_round_and_malformed_high_minimum():
    base = dict(room_name="四海测试桌", sub_rule="new_chinese/four_seas", round_timer=20, step_timer=5)

    with pytest.raises(ValidationError):
        NewChineseRoomValidator(**base, game_round=8)
    with pytest.raises(ValidationError):
        NewChineseRoomValidator(**base, game_round=2, detailed_config={"high_minimum": "true"})
    with pytest.raises(ValidationError, match="四海麻将固定1000起始分"):
        NewChineseRoomValidator(**base, game_round=2, starting_score=0)
    with pytest.raises(ValidationError, match="四海麻将起和由房间模式决定"):
        NewChineseRoomValidator(**base, game_round=2, hepai_limit=0)
    assert NewChineseRoomValidator(**base, game_round=2, starting_score=1000, hepai_limit=20).starting_score == 1000


def test_xiangshan_room_is_fixed_to_four_circles_and_one_fan():
    room = XiangshanRoomValidator(room_name="象山测试桌", game_round=4, round_timer=20, step_timer=5)

    assert room.sub_rule == "xiangshan/standard"
    assert room.use_flowers is True
    assert room.hepai_limit == 1
    assert room.detailed_config == {"rule_version": "xiangshan-2"}
    with pytest.raises(ValidationError):
        XiangshanRoomValidator(room_name="象山测试桌", game_round=2, round_timer=20, step_timer=5)
    with pytest.raises(ValidationError, match="象山麻将规则配置无效"):
        XiangshanRoomValidator(room_name="象山测试桌", game_round=4, round_timer=20, step_timer=5,
                               detailed_config={"rule_version": "unsupported"})
