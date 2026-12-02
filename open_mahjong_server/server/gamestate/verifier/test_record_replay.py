"""Unity GameRecordManager 跳转推演的无头复刻：每条规则都要能逐步跑完牌谱。"""
from __future__ import annotations

import asyncio
import os
import sys
from pathlib import Path
from types import SimpleNamespace

import pytest

_SERVER_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
if _SERVER_ROOT not in sys.path:
    sys.path.insert(0, _SERVER_ROOT)

from server.gamestate.public.game_record_manager import jsonable_game_record
from server.gamestate.public.tail_wall import PREVIOUSLY_LAST_TILE
from server.gamestate.verifier.record_sim import (
    RecordSim,
    load_jsonc,
    parse_kan_mo_gang_flag,
    resolve_record_flags,
    stringify_tick,
)
from server.gamestate.verifier.record_sim.hu_hand import try_parse_hepai_tile
from server.gamestate.verifier.record_sim.meld_codec import build_angang_mask_from_removed

_PUBLIC = Path(__file__).resolve().parents[1] / "public"
_STATE_FILES = {
    "guobiao": "game_guobiao/GuobiaoGameState.py",
    "qingque": "game_mmcr/QingqueGameState.py",
    "classical": "game_classical/ClassicalGameState.py",
    "riichi": "game_riichi/RiichiGameState.py",
    "changsha": "game_changsha/ChangshaGameState.py",
    "taiwan": "game_taiwan/TaiwanGameState.py",
    "sichuan": "game_sichuan/SichuanGameState.py",
    "hongque": "game_hongque/record.py",
    "zhongyong": "game_zhongyong/ZhongyongGameState.py",
}


@pytest.mark.parametrize("sub_rule", PREVIOUSLY_LAST_TILE)
def test_regional_replay_uses_each_tail_stack_before_the_next(sub_rule):
    rule = sub_rule.split("/")[0]
    tiles = [11, 12, 13, 14, 15]
    ticks = [["gd", 14], ["d", 11], ["gd", 15], ["gd", 12], ["gd", 13]]
    if rule in {"taiwan", "shanghai", "singapore", "malaysia", "nanjing", "filipino", "vietnamese", "yixing"}:
        ticks[2] = ["bd", 15, 0]
    sim = RecordSim({"game_title": {"rule": rule, "sub_rule": sub_rule, "player_count": 3 if rule == "malaysia" else 4},
                     "game_round": {"round_index_1": {"tiles_list": tiles, "action_ticks": ticks}}})
    for node, remaining in [(3, [12, 13]), (1, [11, 12, 13, 15]), (5, []),
                            (2, [12, 13, 15]), (0, tiles), (4, [13]), (5, [])]:
        sim.goto_action("round_index_1", node)
        assert sim.current_tiles_list == remaining


def test_duplicate_kong_and_flower_share_each_original_seats_tail():
    walls = [[11, 12, 13], [21, 22, 23], [31], [41]]
    ticks = [["gd", 22], ["bd", 12, 1], ["gd", 13], ["bd", 23, 0], ["gd", 21]]
    sim = RecordSim({"game_title": {"rule": "guobiao", "duplicate_rules_version": 2},
                     "game_round": {"round_index_1": {"seats": [1, 0, 2, 3], "duplicate_walls": walls,
                         "tiles_list": sum(walls, []), "action_ticks": ticks}}})
    for node, expected in [(5, [11, 31, 41]), (2, [11, 13, 21, 23, 31, 41]), (0, sum(walls, []))]:
        sim.goto_action("round_index_1", node)
        assert sim.current_tiles_list == expected


def _replay(record: dict) -> list[dict]:
    sim = RecordSim(record)
    rounds = record.get("game_round") or {}
    assert rounds, "牌谱没有局"
    last_frames = []
    for round_key, round_data in rounds.items():
        sequential = sim.apply_all(round_key)
        jumped = RecordSim(record).goto_action(round_key, len(round_data.get("action_ticks") or []))
        assert jumped["players"] == sequential[-1]["players"], f"{round_key} 跳转与逐步推演不一致"
        last_frames.append(sequential[-1])
    return last_frames


def _round(rule: str, sub_rule: str, p0, p1, p2, p3, tiles_list, ticks, **extra_title) -> dict:
    title = {
        "rule": rule,
        "sub_rule": sub_rule,
        "room_type": "custom",
        "commitment_hex": "00" * 32,
        "salt": "11" * 16,
        "max_round": 1,
        "open_cuohe": False,
        "tips": False,
        "is_player_set_random_seed": False,
        "p0_uid": 101,
        "p0_name": "A",
        "p1_uid": 102,
        "p1_name": "B",
        "p2_uid": 103,
        "p2_name": "C",
        "p3_uid": 104,
        "p3_name": "D",
    }
    title.update(extra_title)
    return {
        "game_title": title,
        "game_round": {
            "round_index_1": {
                "round_index": 1,
                "current_round": 1,
                "seats": [0, 1, 2, 3],
                "dealer_index": 0,
                "start_player_index": 0,
                "p0_tiles": list(p0),
                "p1_tiles": list(p1),
                "p2_tiles": list(p2),
                "p3_tiles": list(p3),
                "tiles_list": list(tiles_list),
                "action_ticks": ticks,
            }
        },
    }


def test_qingque_ron_seek_keeps_the_source_discard_and_original_hand():
    hand = [11, 12, 13, 22, 23, 24, 31, 32, 33, 41, 41, 26, 28]
    ticks = [["d", 27], ["c", 27, "T"], ["hu_first", 1, 3, [], [-27, 27, 0, 0], 27]]
    sim = RecordSim(_round("qingque", "qingque/standard", [], hand, [], [], [27], ticks))
    for node in (3, 2, 3):
        sim.goto_action("round_index_1", node)
        assert sim.players[0].discard_tiles == [27]
        assert sim.players[1].tile_list == hand
        assert not sim.players[1].has_ron_winning_tile
        assert sim.players[1].is_hu == (node == 3)


def test_remember_local_present_in_every_rule_gamestate():
    root = Path(__file__).resolve().parents[1]
    missing = []
    for rule, rel in _STATE_FILES.items():
        text = (root / rel).read_text(encoding="utf-8")
        if "remember_local_record_detail" not in text:
            missing.append(rule)
    assert missing == [], f"这些规则终局未挂本地牌谱: {missing}"


def test_unity_script_translations_match_decoder_and_hand_rules():
    assert parse_kan_mo_gang_flag(["ag", "11", "T"]) is True
    assert parse_kan_mo_gang_flag(["jg", "37", "F"]) is False
    try:
        parse_kan_mo_gang_flag(["ag", "11"])
        raise AssertionError("旧两段暗杠应抛错")
    except ValueError:
        pass
    assert build_angang_mask_from_removed([11, 11, 11, 11], "changsha")[0] == 0
    assert build_angang_mask_from_removed([11, 11, 11, 11], "riichi")[0] == 2
    assert build_angang_mask_from_removed([11, 11, 11, 11], "sichuan")[2] == 0
    assert try_parse_hepai_tile(["hu_self", "0", "12", "[]", "[]", "0", "20", "21"], "classical") == 21
    assert try_parse_hepai_tile(["hu_first", "1", "8", "[]", "[]", "22"], "guobiao") == 22
    sichuan = resolve_record_flags({"rule": "sichuan", "sub_rule": "sichuan/standard"})
    assert sichuan.kong_replacement_from_front
    assert sichuan.infers_dingque_from_discards
    assert sichuan.peek_ankan
    hongque = resolve_record_flags({"rule": "hongque", "sub_rule": "hongque/v1.6"})
    assert hongque.record_kong_has_meld_index
    classical = resolve_record_flags(rule="classical")
    assert classical.record_hu_tile_tick_index == 7


@pytest.mark.parametrize("rule,hand,win_tile", [
    ("guobiao", [], 11),
    ("guobiao", [11] * 13, 11),
    ("hongque", [1001] * 11, 1001),
    ("hongque", [1001] * 12, 1001),
])
def test_ron_tile_is_recorded_once_without_guessing_from_hand_length(rule, hand, win_tile):
    tick = ["hu_first", "0", "8", "[]", "[0,0,0,0]", str(win_tile)]
    record = _round(rule, rule, hand, [], [], [], [], [tick, tick])
    frames = RecordSim(record).apply_all("round_index_1")
    for frame in frames[1:]:
        assert frame["players"]["0"]["tile_list"] == hand + [win_tile]
        assert frame["players"]["0"]["has_ron_winning_tile"]
    assert RecordSim(record).goto_action("round_index_1", 2) == frames[-1]


def test_guangdong_doubles_replays_win_sources_tags_and_next_active_seat():
    ticks = [
        ["c", 22, "F"],
        ["hu_first", 2, 1, ["GD|chicken|鸡和"], [0, 0, 0, 0], 22, 1, 0, 0],
        ["hu_second", 1, 1, ["清一色"], [0, 0, 0, 0], 22, 1, 0, 1],
        ["d", 24],
    ]
    record = _round("guangdong", "guangdong/mil2023-doubles", [22], [13], [14], [15], [24], ticks)
    frames = RecordSim(record).apply_all("round_index_1")
    first, second, draw = frames[2:]
    assert first["players"]["0"]["discard_tiles"] == [22]
    assert first["players"]["2"]["blood_win"] == {"tile": 22, "multi": True, "source": 0, "self_draw": False}
    assert first["players"]["2"]["tag_list"] == ["gd_chicken"]
    assert second["players"]["0"]["discard_tiles"] == []
    assert second["players"]["1"]["tile_list"] == [13]
    assert second["players"]["1"]["tag_list"] == ["gd_non_chicken"]
    assert second["current_player_index"] == 3
    assert draw["players"]["3"]["tile_list"] == [15, 24]
    assert RecordSim(record).goto_action("round_index_1", len(ticks)) == draw


def test_guangdong_robbed_kong_restores_pung_and_preserves_river():
    record = _round("guangdong", "guangdong/mil2023-doubles", [], [14], [], [], [], [])
    sim = RecordSim(record)
    sim.load_round("round_index_1")
    owner = sim.players[0]
    owner.discard_tiles = [22]
    owner.combination_tiles = ["g22"]
    owner.combination_masks = [[0, 22, 3, 22, 1, 22, 0, 22]]
    sim.last_jiagang_player_index = 0
    sim.apply_tick(["hu_first", "1", "1", '["GD|rob_kong|抢杠"]', "[0,0,0,0]", "22"])
    assert sim.players[1].blood_win["source"] == 0
    assert owner.combination_tiles == ["k22"]
    assert owner.combination_masks == [[0, 22, 1, 22, 0, 22]]
    assert owner.discard_tiles == [22]


@pytest.mark.parametrize("tile,river,flags", [
    (22, [22, 23, 24], [False, True, True]),
    (0, [22, 23, 22], [False, True, False]),
    (29, [22, 23, 22], [False, True, False]),
])
def test_historical_ron_removes_last_matching_or_last_available_discard(tile, river, flags):
    record = _round("guangdong", "guangdong/mil2023-doubles", [], [], [], [], [], [])
    sim = RecordSim(record)
    sim.load_round("round_index_1")
    discarder = sim.players[0]
    discarder.discard_tiles = [22, 23, 22, 24]
    discarder.discard_is_moqie = [False, True, False, True]
    discarder.discard_riichi_flags = [False, True, False, True]
    sim.apply_tick(["hu_first", "1", "1", "[]", "[0,0,0,0]", str(tile), "0", "0"])
    assert discarder.discard_tiles == river
    assert discarder.discard_is_moqie == discarder.discard_riichi_flags == flags
    assert not discarder.pending_riichi_horizontal


def test_example_jsonc_replays_without_throwing():
    paths = sorted(_PUBLIC.glob("game_record_example_*.jsonc"))
    assert paths, "缺少本地示例牌谱"
    names = {path.stem.replace("game_record_example_", "") for path in paths}
    expected = {
        "guobiao",
        "qingque",
        "classical",
        "riichi",
        "changsha",
        "taiwan",
        "sichuan",
        "hongque",
        "zhongyong",
        "nanque",
    }
    assert expected <= names, f"示例牌谱缺规则: {sorted(expected - names)}"
    for path in paths:
        record = load_jsonc(path)
        _replay(record)


def test_sichuan_example_infers_dingque_after_cut():
    record = load_jsonc(_PUBLIC / "game_record_example_sichuan.jsonc")
    sim = RecordSim(record)
    sim.load_round("round_index_1")
    assert sim.flags.infers_dingque_from_discards
    sim.apply_tick(stringify_tick(["c", 25, "F"]))
    assert sim.players[0].dingque_suit == 3


def test_hongque_example_bd_consumes_wall_not_from_front():
    record = load_jsonc(_PUBLIC / "game_record_example_hongque.jsonc")
    sim = RecordSim(record)
    sim.load_round("round_index_1")
    wall_before = list(sim.current_tiles_list)
    assert wall_before[0] == 1081
    for raw in record["game_round"]["round_index_1"]["action_ticks"]:
        tick = stringify_tick(raw)
        sim.apply_tick(tick)
        if tick[0] == "bd":
            break
    assert 1082 in sim.players[1].tile_list
    assert 1082 not in sim.current_tiles_list
    assert len(sim.current_tiles_list) == len(wall_before) - 1
    assert sim.current_tiles_list[0] == wall_before[0]


def test_sichuan_gd_draws_from_front():
    standard_13 = [11, 12, 13, 14, 15, 16, 17, 18, 19, 21, 22, 23, 24]
    record = _round(
        "sichuan",
        "sichuan/standard",
        blood_battle="true",
        p0=[11, 11, 11, 11, 12, 13, 14, 15, 16, 17, 18, 19, 21, 25],
        p1=list(standard_13),
        p2=list(standard_13),
        p3=list(standard_13),
        tiles_list=[31, 32, 33],
        ticks=[["ag", 11, "F", 11, 11, 11, 11], ["gd", 31]],
    )
    sim = RecordSim(record)
    sim.apply_all("round_index_1")
    assert sim.current_tiles_list == [32, 33]
    assert 31 in sim.players[0].tile_list


def test_consistent_minigames_for_all_rules():
    standard_13 = [11, 12, 13, 14, 15, 16, 17, 18, 19, 21, 22, 23, 24]
    records = {
        "guobiao": _round(
            "guobiao",
            "guobiao/standard",
            p0=standard_13 + [25],
            p1=list(standard_13),
            p2=[32, 32, 11, 12, 13, 14, 15, 16, 17, 18, 19, 21, 22],
            p3=list(standard_13),
            tiles_list=[32, 33, 34],
            ticks=[
                ["c", 25, "F"],
                ["d", 32],
                ["c", 32, "T"],
                ["p", 32, 2, 32, 32],
                ["c", 22, "F"],
                ["hu_first", 3, 8, ["平和"], [-8, -8, -8, 24], 22],
                ["end"],
            ],
        ),
        "changsha": _round(
            "changsha",
            "changsha/classic_double_bird",
            p0=[11, 11, 11, 11, 12, 13, 14, 15, 16, 17, 18, 19, 21, 25],
            p1=list(standard_13),
            p2=list(standard_13),
            p3=list(standard_13),
            tiles_list=[31, 32, 33],
            ticks=[
                ["ag", 11, "F", 11, 11, 11, 11],
                ["gd", 31],
                ["c", 31, "T"],
                ["liuju"],
                ["end"],
            ],
        ),
        "taiwan": _round(
            "taiwan",
            "taiwan/16",
            p0=[11, 12, 13, 14, 15, 16, 17, 18, 19, 21, 22, 23, 51],
            p1=list(standard_13),
            p2=list(standard_13),
            p3=list(standard_13),
            tiles_list=[32, 33, 34] + [0] * 16,
            ticks=[
                ["bh", 51, 0, "F"],
                ["bd", 31, 0],
                ["state", "ready", 0, "earthly", "F"],
                ["c", 31, "T"],
                ["d", 32],
                ["c", 32, "T"],
                ["hu_self", 1, 5, ["平胡"], [-5, 15, -5, -5], 32],
                ["end"],
            ],
        ),
        "sichuan": _round(
            "sichuan",
            "sichuan/standard",
            blood_battle="true",
            p0=standard_13 + [25],
            p1=list(standard_13),
            p2=list(standard_13),
            p3=list(standard_13),
            tiles_list=[31, 32, 33],
            ticks=[
                ["c", 25, "F"],
                ["d", 31],
                ["c", 31, "T"],
                ["gr", "gs", 0, 0, -2, 2],
                ["liuju", "settle_hu", "hu_first", 3, 2, ["平胡"], [2, -2, 0, 0], 1],
                ["liuju", "final", [2, 0, 2, 2]],
                ["end"],
            ],
        ),
        "hongque": _round(
            "hongque",
            "hongque/v1.6",
            p0=[1001, 1002, 1003, 1004, 1005, 1006, 1007, 1008, 1009, 1011, 1012, 1021],
            p1=[1001, 1011, 1031, 1022, 1023, 1024, 1025, 1026, 1027, 1028, 1029],
            p2=[1041, 1042, 1043, 1044, 1045, 1046, 1047, 1048, 1049, 1051, 1052],
            p3=[1061, 1062, 1063, 1064, 1065, 1066, 1067, 1068, 1069, 1071, 1072],
            tiles_list=[1081, 1082, 1083],
            ticks=[
                ["c", 1021, "F"],
                ["p", 1021, 1, 1001, 1011],
                ["jg", 1031, "F", 0],
                ["bd", 1082, 1],
                ["c", 1082, "T"],
                ["hu_first", 2, 8, ["清顺"], [0, 0, 8, 0], 1082],
                ["end"],
            ],
        ),
        "riichi": _round(
            "riichi",
            "riichi/standard",
            starting_score=25000,
            p0=standard_13 + [25],
            p1=list(standard_13),
            p2=list(standard_13),
            p3=list(standard_13),
            tiles_list=[31, 32, 33, 34, 35, 36],
            ticks=[
                ["riichi", 0, 0],
                ["c", 25, "F", "H"],
                ["d", 31],
                ["c", 31, "T"],
                ["hu_riichi", 1, "hu_first", 3, 40, ["立直"], [5200, -5200, 0, 0], [61], [], 0, 0, 0],
                ["end"],
            ],
        ),
        "nanque": _round(
            "zhongyong",
            "zhongyong/nanque",
            p0=standard_13 + [25],
            p1=list(standard_13),
            p2=list(standard_13),
            p3=list(standard_13),
            tiles_list=[31, 32, 33],
            ticks=[["c", 25, "F"], ["d", 31], ["c", 31, "T"], ["liuju"], ["end"]],
        ),
    }
    hongque_last = None
    sichuan_last = None
    taiwan_last = None
    changsha_last = None
    for rule, record in records.items():
        last = _replay(record)[0]
        if rule == "hongque":
            hongque_last = last
        elif rule == "sichuan":
            sichuan_last = last
        elif rule == "taiwan":
            taiwan_last = last
        elif rule == "changsha":
            changsha_last = last

    assert 1021 not in hongque_last["players"]["0"]["tile_list"]
    assert hongque_last["players"]["1"]["combination_masks"][0] == [0, 1001, 0, 1011, 0, 1021, 0, 1031]
    assert 1082 in hongque_last["players"]["2"]["tile_list"]
    assert sichuan_last["players"]["0"]["score"] == 2
    assert sichuan_last["players"]["1"]["score"] == 0
    assert 51 in taiwan_last["players"]["0"]["huapai_list"]
    assert 31 in taiwan_last["players"]["0"]["discard_tiles"]
    assert changsha_last["players"]["0"]["combination_tiles"][0].startswith("G")
    assert changsha_last["players"]["0"]["combination_masks"][0][0] == 0


def test_taiwan_bd_consumes_wall_from_back():
    record = _round(
        "taiwan",
        "taiwan/standard",
        p0=[11, 12, 13, 14, 15, 16, 17, 18, 19, 21, 22, 23, 51],
        p1=[11] * 13,
        p2=[12] * 13,
        p3=[13] * 13,
        tiles_list=[32, 31, 33],
        ticks=[["bh", 51, 0, "F"], ["bd", 31, 0]],
    )
    sim = RecordSim(record)
    sim.apply_all("round_index_1")
    assert sim.current_tiles_list == [32, 33]
    assert 31 in sim.players[0].tile_list


def test_hongque_live_record_replays_and_local_detail():
    asyncio.run(_hongque_live())


def test_hongque_w_kong_extends_the_named_meld_with_every_tile():
    ticks = [["cl", 1001, 0, 1002, 1003], ["p", 1024, 0, 1044, 1064],
             ["jg", 1003, "T", 0, [1003, 1001, 1002]]]
    record = _round("hongque", "hongque/w-v1.0", [1002, 1003, 1044, 1064, 1001, 1002, 1003],
                    [], [], [], [], ticks)
    sim = RecordSim(record)
    frames = sim.apply_all("round_index_1")
    player = frames[-1]["players"]["0"]
    assert player["tile_list"] == []
    assert player["combination_tiles"][0] == "s1001"
    assert player["combination_masks"][0] == [0, 1001, 0, 1001, 0, 1002, 0, 1002, 0, 1003, 0, 1003]
    assert player["combination_masks"][1] == frames[-2]["players"]["0"]["combination_masks"][1]
    assert sim.goto_action("round_index_1", 3) == frames[-1]
    with pytest.raises(ValueError, match="缺少杠牌目标组"):
        sim.apply_tick(["jg", "1001", "F"])


async def _hongque_live() -> None:
    from server.gamestate.game_hongque.HongqueGameState import HongqueGameState
    from server.gamestate.game_hongque.record import persist_and_remember, code_to_id

    room = {
        "room_id": "895001",
        "game_round": 1,
        "random_seed": 7,
        "player_list": [101, 102, 103, 104],
        "player_settings": {uid: {"username": f"P{uid}"} for uid in (101, 102, 103, 104)},
    }
    state = HongqueGameState(None, room, gamestate_id="record-live")
    await state._start_round()
    round_data = state.game_record["game_round"]["round_index_1"]
    assert len(round_data["p0_tiles"]) == 12
    assert len(round_data["p1_tiles"]) == 11
    assert round_data["tiles_list"][0] == code_to_id(state.wall[-1])

    for _ in range(6):
        player = state.players[state.current_player_index]
        tile = player.drawn_tile or player.hand[-1]
        await state.submit_action(player.user_id, "discard", tile=tile, action_tick=state.action_tick)
        if state.phase == "claim":
            for index in list(state.claim_options):
                await state.submit_action(
                    state.players[index].user_id, "pass", action_tick=state.action_tick
                )
        if state.phase == "round_end":
            break

    ticks = state.game_record["game_round"]["round_index_1"]["action_ticks"]
    assert any(tick[0] == "c" for tick in ticks)
    record = jsonable_game_record(state.game_record)
    frames = RecordSim(record).apply_all("round_index_1")
    jumped = RecordSim(record).goto_action("round_index_1", len(ticks))
    assert jumped["players"] == frames[-1]["players"]
    for frame in frames:
        for player in frame["players"].values():
            assert all(tile > 10 for tile in player["tile_list"])

    class FakeDB:
        def store_hongque_game_record(self, *_args, **_kwargs):
            return "AbCdEfGh12"

    state.db_manager = FakeDB()
    persist_and_remember(state)
    detail = state._local_record_detail
    assert detail is not None
    assert detail.game_id == "AbCdEfGh12"
    assert detail.rule == "hongque"


def test_hongque_bots_still_get_local_record_and_skip_store():
    from server.database.hongque.store_hongque import store_hongque_game_record
    from server.gamestate.game_hongque.HongqueGameState import HongqueGameState
    from server.gamestate.game_hongque.record import persist_and_remember

    room = {"room_id": "1", "game_round": 1, "player_list": [2, 3, 4, 5]}
    state = HongqueGameState(None, room, gamestate_id="bots")
    asyncio.run(state._start_round())
    persist_and_remember(state)
    assert state._local_record_detail is not None
    bots = state.player_list
    result = state._local_record_detail.record["tables"]["main"]["payload"]["match_result"]
    assert len(result["players"]) == 4
    assert all(p["rating_pt"] == 0 for p in result["players"])
    assert store_hongque_game_record(None, state.game_record, bots, "custom", "1/4") is None


def test_all_rule_stores_skip_bots():
    bots = [
        SimpleNamespace(
            user_id=uid,
            username=f"bot{uid}",
            score=0,
            original_player_index=i,
            record_counter=SimpleNamespace(rank_result=i + 1),
        )
        for i, uid in enumerate((2, 3, 4, 5))
    ]
    dummy = {"game_title": {"rule": "x", "sub_rule": "x"}, "game_round": {}}
    from server.database.guobiao.store_guobiao import store_guobiao_game_record
    from server.database.qingque.store_qingque import store_qingque_game_record
    from server.database.classical.store_classical import store_classical_game_record
    from server.database.riichi.store_riichi import store_riichi_game_record
    from server.database.changsha.store_changsha import store_changsha_game_record
    from server.database.taiwan.store_taiwan import store_taiwan_game_record
    from server.database.sichuan.store_sichuan import store_sichuan_game_record
    from server.database.zhongyong.store_zhongyong import store_zhongyong_game_record
    from server.database.hongque.store_hongque import store_hongque_game_record

    for store in (
        store_guobiao_game_record,
        store_qingque_game_record,
        store_classical_game_record,
        store_riichi_game_record,
        store_changsha_game_record,
        store_taiwan_game_record,
        store_sichuan_game_record,
        store_zhongyong_game_record,
        store_hongque_game_record,
    ):
        assert store(None, dummy, bots, "custom", "1/4") is None


def test_sichuan_score_changes_accumulate_gang_and_settle_hu():
    from server.gamestate.verifier.record_sim.decoder import accumulate_score_changes_from_tick

    seats = [0, 1, 2, 3]
    acc = None
    acc = accumulate_score_changes_from_tick(acc, ["g", 31, 0, "gs", 3, -1, -1, -1], seats)
    acc = accumulate_score_changes_from_tick(
        acc, ["hu_first", 0, 2, ["平胡"], [0, 0, 0, 0], 31], seats
    )
    acc = accumulate_score_changes_from_tick(
        acc, ["liuju", "settle_hu", "hu_first", 0, 2, ["平胡"], [2, -2, 0, 0], 1], seats
    )
    # liuju final 是绝对分，不能当 delta 累加
    acc = accumulate_score_changes_from_tick(acc, ["liuju", "final", [2, 0, 2, 2]], seats)
    assert acc == [5, -3, -1, -1]


def test_changchun_indicator_and_draws_replay_the_same_original_slots_on_seek():
    record = _round("changchun", "changchun/mil2024", [], [], [], [], [11,12,13,14,15], [
        ["gd",14], ["d",11], ["gd",15], ["cc",{"kind":"bao_reveal","slot":1,"tile":12}],
        ["gd",13], ["cc",{"kind":"bao_exhausted"}], ["gd",12]])
    sim = RecordSim(record)
    for node, wall in [(1,[11,12,13,15]), (3,[12,13]), (5,[]), (6,[12]), (7,[]), (1,[11,12,13,15])]:
        sim.goto_action("round_index_1", node)
        assert sim.current_tiles_list == wall


def test_fuzhou_gold_and_flower_draws_use_opposite_ends_on_seek():
    info = {"rule_version":"fuzhou-user-20261015-v2", "reserved_tiles":18}
    wall = [41, 39] + [11] * 18 + [21,22]
    record = _round("fuzhou", "fuzhou/standard", [], [], [], [], wall, [
        ["fuzhou","kaijin_flower",0,41,info], ["fuzhou","kaijin",0,39,info], ["bd",21], ["gd",22]])
    sim = RecordSim(record)
    for node, expected in [(2, wall[2:]), (3, wall[2:-2] + [22]), (4, wall[2:-2]), (0, wall)]:
        frame = sim.goto_action("round_index_1", node)
        assert sim.current_tiles_list == expected
        assert frame["remain_tiles"] == len(expected) - 18
