"""川麻血战复式「不区分手摸切」：所有出牌按手切广播、记录与重连。"""
import pytest

from .test_real_time import make_state, SUBRULES
from .broadcast import _build_do_action_payload, _base_game_info
from ...room.room_validators import SichuanRoomValidator


BASE = dict(room_name="t", game_round=1, round_timer=20, step_timer=5)


def test_validator_only_enables_for_sbr_duplicate():
    on = SichuanRoomValidator(**BASE, sub_rule="sichuan/doubles_duplicate", hide_moqie=True, show_moqie_hint=True)
    assert on.hide_moqie is True and on.show_moqie_hint is False
    for sub in ("sichuan/xueliu_doubles_duplicate", "sichuan/doubles", "sichuan/standard"):
        assert SichuanRoomValidator(**BASE, sub_rule=sub, hide_moqie=True).hide_moqie is False
    assert SichuanRoomValidator(**BASE, sub_rule="sichuan/doubles_duplicate").hide_moqie is False
    with pytest.raises(ValueError):
        SichuanRoomValidator(**BASE, sub_rule="sichuan/doubles_duplicate", hide_moqie="yes")


def _state(enabled):
    state, _ = make_state(SUBRULES[0], enabled=False)
    state.hide_moqie = enabled
    return state


def test_payload_hides_moqie_and_index_from_others():
    state = _state(True)
    for viewer in range(4):
        payload = _build_do_action_payload(state, ["cut"], 0, viewer, cut_tile=15, cut_class=True, cut_tile_index=13)
        assert payload["cut_class"] is False
        assert payload["cut_tile_index"] == (13 if viewer == 0 else None)
    plain = _state(False)
    payload = _build_do_action_payload(plain, ["cut"], 0, 1, cut_tile=15, cut_class=True, cut_tile_index=13)
    assert payload["cut_class"] is True and payload["cut_tile_index"] == 13


def test_game_info_and_record_expose_setting():
    state = _state(True)
    assert _base_game_info(state)["hide_moqie"] is True
    state._record_rule_profile()
    assert state.game_record["game_title"]["hide_moqie"] is True
    xueliu, _ = make_state(SUBRULES[1], enabled=False)
    assert "hide_moqie" not in _base_game_info(xueliu)


def test_room_data_flag_drives_state():
    state, _ = make_state(SUBRULES[0], enabled=False)
    assert state.hide_moqie is False
