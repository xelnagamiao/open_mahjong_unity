"""Retired Nanque records cannot silently use the new blood-battle replay flow."""
import pytest

from . import NanqueGameState
from ..verifier.record_sim import RecordSim, resolve_record_flags


def test_nanque_entry_points_only_emit_current_records_and_draw_from_tail():
    cls = NanqueGameState
    room = cls._default_room_data()
    state = cls(room_data=room)
    state.initialize_round()
    state.start_game_recording()
    title = state.game_record["game_title"]
    assert (title["rule"], title["sub_rule"]) == ("zhongyong", "zhongyong/nanque")
    assert title["blood_battle"] and title["rule_version"] == "nanque-blood-v1"
    assert state.winner_limit == 3
    state.tiles_list = [11, 12, 13, 19]
    assert state._draw_supplement_tile(0) == 13
    assert state.tiles_list == [11, 12, 19]
    sim = RecordSim(state.game_record)
    assert sim.is_concealed_blood() and not sim.flags.replacement_from_tail_end


@pytest.mark.parametrize("sub_rule", ["zhongyong/standard", "zhongyong/nanque"])
def test_current_zhongyong_family_stays_supported(sub_rule):
    flags = resolve_record_flags({"rule": "zhongyong", "sub_rule": sub_rule})
    assert flags.rule_id == "zhongyong"
    assert not flags.replacement_from_tail_end
    assert not flags.kong_replacement_from_front


def test_standard_kong_shares_tail_position_across_seats_and_respects_the_dead_wall():
    from .ZhongyongGameState import ZhongyongGameState

    state = ZhongyongGameState()
    state.initialize_round()
    state.tiles_list = [11] * 14 + [12, 13, 14, 15, 16]
    assert state._draw_supplement_tile(0) == 15
    state.player_list[1].get_tile(state.tiles_list)
    assert state._draw_supplement_tile(1) == 16
    assert state._draw_supplement_tile(2) == 13
    assert state._draw_supplement_tile(3) == 14
    with pytest.raises(ValueError):
        state._draw_supplement_tile(0)
    state.initialize_round()
    state.tiles_list = [11] * 14 + [12, 13]
    assert state._draw_supplement_tile(0) == 12
