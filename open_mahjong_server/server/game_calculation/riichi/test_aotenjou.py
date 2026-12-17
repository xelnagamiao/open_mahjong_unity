"""青天井立直（riichi/aotenjou）完整分支测试：算分、役满模式、国士符数、配置校验、机器人、状态机与统计。"""
import asyncio
from types import SimpleNamespace
from unittest.mock import AsyncMock

import pytest

from .aotenjou import (
    DEFAULT_STARTING_SCORE,
    MAX_CHILD_RON_SCORE,
    MAX_DEALER_RON_SCORE,
    MAX_TSUMO_CHILD_PAY,
    MAX_TSUMO_DEALER_PAY,
    SUB_RULE,
)
from .riichi_hepai_check import Riichi_Hepai_Check
from .rule_config import normalize_riichi_config, preset_room_config
from ...database.riichi.record_stats import analyze_riichi_record
from ...database.statistics_catalog import BY_SUB_RULE
from ...database.statistics_fans import fan_names
from ...gamestate.game_riichi.RiichiGameState import RiichiGameState
from ...gamestate.public.ai.auto_cut_ai import auto_cut_action
from ...gamestate.public.ai.riichi_smart_bot_ai import riichi_smart_bot_action
from ...room.room_validators import RiichiRoomValidator


def calc(hand, win, melds=None, **extra):
    ctx = dict(
        sub_rule=SUB_RULE,
        is_tsumo=False,
        is_riichi=False,
        is_dealer=False,
        player_wind=1,
        round_wind=0,
        has_open_tanyao=True,
        red_dora=True,
        dora_indicators=[],
        ura_dora_indicators=[],
        aotenjou_yakuman_mode="compound",
        aotenjou_kokushi_fu="standard",
    )
    ctx.update(extra)
    return Riichi_Hepai_Check().hepai_check(hand, melds or [], [], win, ctx)


def test_aotenjou_uncapped_mangan_and_above():
    # 门清断幺平和一杯口 + 宝牌1 = 5番30符（闲家荣和：30 * 2^7 * 4 = 15,360 -> 15,400）
    hand = [12, 13, 14, 12, 13, 14, 22, 23, 24, 34, 35, 36, 28, 28]
    res = calc(hand, 36, is_riichi=True, dora_indicators=[27])
    assert res["is_valid"] and res["han"] == 6 and res["fu"] == 30
    # 30 * 2^8 * 4 = 30,720 -> 30,800
    assert res["score"] == 30800

    # 庄家荣和：30 * 2^8 * 6 = 46,080 -> 46,100
    dealer_res = calc(hand, 36, is_riichi=True, is_dealer=True, player_wind=0, dora_indicators=[27])
    assert dealer_res["score"] == 46100

    # 闲家自摸：门清自摸+立直+断幺+平和+一杯口+宝牌2 = 7番20符 -> base=10240 -> 庄20500 闲10300*2 = 41100
    tsumo_res = calc(hand, 36, is_tsumo=True, is_riichi=True, dora_indicators=[27])
    assert tsumo_res["han"] == 7 and tsumo_res["fu"] == 20
    assert tsumo_res["cost"]["main"] == 20500
    assert tsumo_res["cost"]["additional"] == 10300
    assert tsumo_res["score"] == 41100


def test_aotenjou_yakuman_modes_and_precursor_filtering():
    # 四暗刻（荣和双碰不算四暗刻，用自摸）：111m 222m 333m 444p 55s 自摸 5s -> 四暗刻单骑 + 门清自摸 + 立直 + 宝牌
    hand = [11, 11, 11, 12, 12, 12, 13, 13, 13, 24, 24, 24, 35, 35]
    # 1) compound（KONAMI / 东方幻想麻雀默认）：保留役满 + 非下位普通役（立直、门清自摸和）+ 宝牌，但吸收对对和/三暗刻
    comp = calc(hand, 35, is_tsumo=True, is_riichi=True, double_yakuman=False, dora_indicators=[34])
    assert comp["is_valid"]
    assert "四暗刻单骑" in comp["yaku"]
    assert "立直" in comp["yaku"] and "门前清自摸和" in comp["yaku"]
    assert "对对和" not in comp["yaku"] and "三暗刻" not in comp["yaku"]
    assert any(y.startswith("宝牌*") for y in comp["yaku"])
    # 符数不被写死为 25
    assert comp["fu"] >= 40
    assert comp["han"] == 13 + 1 + 1 + 2  # 四暗刻单骑(13) + 立直(1) + 自摸(1) + 宝牌*2(2) = 17

    # 2) yakuman_only：仅役满 13 番按真实符数走公式，不加普通役和宝牌
    only = calc(hand, 35, is_tsumo=True, is_riichi=True, double_yakuman=False,
                dora_indicators=[34], aotenjou_yakuman_mode="yakuman_only")
    assert only["han"] == 13 and only["fu"] == comp["fu"]
    assert only["yaku"] == ["四暗刻单骑"]
    assert only["score"] < comp["score"]

    # 3) fixed_limit：役满固定大额点数（闲 10,000,000 / 庄 15,000,000）
    fixed_child = calc(hand, 35, is_tsumo=True, is_riichi=True, double_yakuman=False,
                       dora_indicators=[34], aotenjou_yakuman_mode="fixed_limit")
    assert fixed_child["han"] == 13 and fixed_child["score"] == 10000000
    fixed_dealer = calc(hand, 35, is_tsumo=True, is_riichi=True, is_dealer=True, player_wind=0,
                        double_yakuman=True, dora_indicators=[34], aotenjou_yakuman_mode="fixed_limit")
    assert fixed_dealer["han"] == 26 and fixed_dealer["score"] == 30000000


@pytest.mark.parametrize(
    "fu_mode,tsumo,expected_fu",
    [
        ("standard", False, 40),
        ("standard", True, 30),
        ("fixed_30", False, 30),
        ("fixed_30", True, 30),
        ("fixed_25", False, 25),
        ("fixed_25", True, 25),
    ],
)
def test_aotenjou_kokushi_fu_options(fu_mode, tsumo, expected_fu):
    hand = [11, 19, 21, 29, 31, 39, 41, 42, 43, 44, 45, 46, 47, 11]
    res = calc(hand, 19, is_tsumo=tsumo, aotenjou_kokushi_fu=fu_mode, aotenjou_yakuman_mode="yakuman_only")
    assert res["is_valid"] and res["han"] == 13 and res["fu"] == expected_fu


def test_aotenjou_score_clamping_stays_within_int32_safe_bounds():
    # 双倍役满（26番）+ 宝牌，确保不溢出 32 位安全上限
    hand = [11, 19, 21, 29, 31, 39, 41, 42, 43, 44, 45, 46, 47, 11]
    child_ron = calc(hand, 11, is_tsumo=False, double_yakuman=True, dora_indicators=[47, 47, 47, 47])
    dealer_ron = calc(hand, 11, is_tsumo=False, is_dealer=True, player_wind=0, double_yakuman=True, dora_indicators=[47, 47, 47, 47])
    child_tsumo = calc(hand, 11, is_tsumo=True, double_yakuman=True, dora_indicators=[47, 47, 47, 47])
    assert child_ron["score"] == MAX_CHILD_RON_SCORE
    assert dealer_ron["score"] == MAX_DEALER_RON_SCORE
    assert child_tsumo["cost"]["main"] == MAX_TSUMO_DEALER_PAY
    assert child_tsumo["cost"]["additional"] == MAX_TSUMO_CHILD_PAY


def test_aotenjou_room_validator_and_presets():
    # 默认 KONAMI 起始分 120,000 + 开启击飞
    default_room = RiichiRoomValidator(room_name="aotenjou", sub_rule=SUB_RULE, game_round=2, round_timer=20, step_timer=5)
    assert default_room.starting_score == DEFAULT_STARTING_SCORE == 120000
    assert default_room.open_tobi is True
    assert default_room.detailed_config["aotenjou_yakuman_mode"] == "compound"
    assert default_room.detailed_config["aotenjou_kokushi_fu"] == "standard"

    # 东方幻想麻雀高初始分 + 关闭击飞 + 自定义役满模式
    touhou_room = RiichiRoomValidator(
        room_name="touhou",
        sub_rule=SUB_RULE,
        game_round=2,
        round_timer=20,
        step_timer=5,
        starting_score=5000000,
        open_tobi=False,
        detailed_config={"aotenjou_yakuman_mode": "fixed_limit", "aotenjou_kokushi_fu": "fixed_30"},
    )
    assert touhou_room.starting_score == 5000000
    assert touhou_room.open_tobi is False
    assert touhou_room.detailed_config["aotenjou_yakuman_mode"] == "fixed_limit"
    assert touhou_room.detailed_config["aotenjou_kokushi_fu"] == "fixed_30"

    # 校验预设完整性
    konami = preset_room_config("aotenjou_konami")
    touhou = preset_room_config("aotenjou_touhou")
    assert konami["sub_rule"] == SUB_RULE and konami["starting_score"] == 120000 and konami["open_tobi"] is True
    assert touhou["sub_rule"] == SUB_RULE and touhou["starting_score"] == 5000000 and touhou["open_tobi"] is False
    assert normalize_riichi_config(konami["detailed_config"], SUB_RULE) == konami["detailed_config"]

    # 非法起始分与非法选项被拒绝
    with pytest.raises(ValueError):
        RiichiRoomValidator(room_name="bad", sub_rule=SUB_RULE, game_round=2, round_timer=20, step_timer=5, starting_score=500000100)
    with pytest.raises(ValueError):
        RiichiRoomValidator(room_name="bad", sub_rule=SUB_RULE, game_round=2, round_timer=20, step_timer=5, detailed_config={"aotenjou_yakuman_mode": "invalid"})


def test_aotenjou_auto_cut_bot_only_cuts_and_passes():
    """摸切机器人只允许摸切，不自摸/不立直/不鸣牌/不荣和。"""
    submitted = []

    async def fake_submit(action_fn, game_state, player_index, action_type, is_moqie, tile_id, cut_index, extra):
        submitted.append((player_index, action_type, tile_id, is_moqie))

    async def run():
        from ...gamestate.public.ai import auto_cut_ai
        orig = auto_cut_ai.submit_bot_action
        auto_cut_ai.submit_bot_action = fake_submit
        try:
            player = SimpleNamespace(
                user_id=0,
                username="摸切机器人",
                hand_tiles=[12, 13, 14, 22, 23, 24, 33, 34, 35, 36, 37, 38, 28, 28],
                tag_list=[],
                dingque_suit=0,
                has_draw_slot=True,
            )
            gs = SimpleNamespace(
                sub_rule=SUB_RULE,
                player_list=[player],
                waiting_players_list=[0],
                server_action_tick=1,
                _waiting_action_tick=1,
                bot_speed="instant",
            )
            # 手牌阶段同时给 hu_self / riichi_cut / angang / cut，摸切机器人只能摸切最后一张
            await auto_cut_action(gs, 0, ["hu_self", "riichi_cut", "angang", "cut"], "waiting_hand_action")
            # 他家出牌阶段给 hu_first / peng / chi_left / pass，摸切机器人只能 pass
            await auto_cut_action(gs, 0, ["hu_first", "peng", "chi_left", "pass"], "waiting_action_after_cut")
        finally:
            auto_cut_ai.submit_bot_action = orig

    asyncio.run(run())
    assert submitted[0] == (0, "cut", 28, True)
    assert submitted[1] == (0, "pass", None, None)


def test_aotenjou_smart_bot_accepts_win_and_cuts_by_efficiency():
    """牌效机器人按牌效做牌，可和时接受和牌。"""
    submitted = []

    async def fake_submit(action_fn, game_state, player_index, action_type, is_moqie, tile_id, cut_index, extra):
        submitted.append((player_index, action_type, tile_id))

    async def run():
        from ...gamestate.public.ai import riichi_smart_bot_ai
        orig = riichi_smart_bot_ai.submit_bot_action
        riichi_smart_bot_ai.submit_bot_action = fake_submit
        try:
            player = SimpleNamespace(
                user_id=2,
                username="牌效机器人",
                hand_tiles=[12, 13, 14, 22, 23, 24, 33, 34, 35, 36, 37, 47, 28, 28],
                combination_tiles=[],
                combination_mask=[],
                discard_tiles=[],
                discard_origin_tiles=[],
                waiting_tiles=set(),
                tag_list=[],
                temp_furiten=False,
                riichi_furiten=False,
                kuikae_forbidden_tiles=[],
                riichi_candidate_cuts=[],
            )
            gs = SimpleNamespace(
                sub_rule=SUB_RULE,
                player_list=[player],
                waiting_players_list=[0],
                server_action_tick=1,
                _waiting_action_tick=1,
                bot_speed="instant",
                hepai_limit=1,
                result_dict={"hu_self": {"han": 6, "fu": 30, "no_yaku": False, "yaku": ["立直"]}},
                current_player_index=0,
                allow_kuikae=False,
                tiles_list=[11] * 40,
                dead_wall_count=14,
            )
            # 1) 有孤张字牌 47 时，牌效机器人切孤张 47
            await riichi_smart_bot_action(gs, 0, ["cut"], "waiting_hand_action")
            # 2) 可自摸且达起和番时，牌效机器人选择 hu_self
            await riichi_smart_bot_action(gs, 0, ["hu_self", "cut"], "waiting_hand_action")
        finally:
            riichi_smart_bot_ai.submit_bot_action = orig

    asyncio.run(run())
    assert submitted[0][1] == "cut" and submitted[0][2] == 47
    assert submitted[1][1] == "hu_self"


def test_aotenjou_tobi_toggle_on_gamestate():
    """KONAMI 默认开启击飞；东方幻想麻雀配置关闭击飞时不因负分提前终局。"""
    def make_state(open_tobi, start_score):
        state = object.__new__(RiichiGameState)
        state.sub_rule = SUB_RULE
        state.open_tobi = open_tobi
        state.open_xiru = False
        state.max_round = 2
        state.current_round = 1
        state.starting_score = start_score
        state.hu_class = "hu_self"
        state.detailed_config = normalize_riichi_config({}, SUB_RULE)
        state.player_list = [
            SimpleNamespace(score=start_score + 5000000, player_index=0),
            SimpleNamespace(score=start_score - 5000000, player_index=1),
            SimpleNamespace(score=start_score, player_index=2),
            SimpleNamespace(score=start_score, player_index=3),
        ]
        return state

    konami_state = make_state(open_tobi=True, start_score=120000)
    assert konami_state._riichi_match_should_end(renchan=False, current_round=2) is True

    touhou_state = make_state(open_tobi=False, start_score=120000)
    assert touhou_state._riichi_match_should_end(renchan=False, current_round=2) is False


def test_aotenjou_statistics_catalog_and_fan_stats():
    """青天井子规则已注册统计目录、番种表，并能正确统计大额分数与复合役满番数。"""
    assert SUB_RULE in BY_SUB_RULE
    entry = BY_SUB_RULE[SUB_RULE]
    assert entry["key"] == "riichi_aotenjou"
    assert entry["basic_stats"] is True and entry["fan_stats"] is True
    assert entry["player_count"] == 4

    fans_map = fan_names(SUB_RULE)
    assert "suuankou_tanki" in fans_map and "riichi" in fans_map and "dora" in fans_map

    record = {
        "game_title": {
            "rule": "riichi",
            "sub_rule": SUB_RULE,
            "starting_score": 120000,
            "p0_uid": 101,
            "p1_uid": 102,
            "p2_uid": 103,
            "p3_uid": 104,
        },
        "game_round": {
            "round_index_1": {
                "seats": [0, 1, 2, 3],
                "dealer_index": 0,
                "start_player_index": 0,
                "action_ticks": [
                    ["d", 11, 0],
                    ["c", 19],
                    ["riichi", 0, 19],
                    ["hu_riichi", 0, "hu_self", 17, 50, ["四暗刻单骑", "立直", "门前清自摸和", "宝牌*2"],
                     [100000000, -33333400, -33333300, -33333300]],
                    ["end"],
                ],
            }
        },
    }
    winner_stats = analyze_riichi_record(record, 0, final_score=100119000, rank=1)
    assert winner_stats["win_count"] == 1
    assert winner_stats["self_draw_count"] == 1
    assert winner_stats["total_fan_score"] == 17
    assert winner_stats["riichi_details"]["total_win_points"] == 100000000
    assert winner_stats["fan_stats"]["suuankou_tanki"] == 1
    assert winner_stats["fan_stats"]["riichi"] == 1
    assert winner_stats["fan_stats"]["menzen_tsumo"] == 1
    assert winner_stats["fan_stats"]["dora"] == 2

    loser_stats = analyze_riichi_record(record, 1, final_score=120000 - 33333400, rank=4)
    assert loser_stats["riichi_details"]["busted_count"] == 1
    assert loser_stats["riichi_details"]["tsumo_loss_count"] == 1
