from .statistics_fans import fan_names
from .statistics_catalog import BY_SUB_RULE
from .subrule_fans import collect_subrule_fans


def test_regional_rules_have_independent_statistics_and_fan_catalogs():
    xiangshan = BY_SUB_RULE["xiangshan/standard"]
    four_seas = BY_SUB_RULE["new_chinese/four_seas"]

    assert xiangshan["rule"] == "xiangshan"
    assert four_seas["rule"] == "new_chinese"
    assert xiangshan["sub_rule"] != four_seas["sub_rule"]
    assert xiangshan["fan_stats"] and four_seas["fan_stats"]
    assert "八花" in fan_names("xiangshan/standard")
    assert fan_names("xiangshan/standard")["拉杠"] == "拉杠"
    assert "柳暗花明" in fan_names("new_chinese/four_seas")


def test_regional_fan_statistics_read_each_rules_own_hu_labels():
    record = {
        "game_title": {"rule": "new_chinese", "sub_rule": "new_chinese/four_seas"},
        "game_round": {
            "round_index_1": {
                "seats": [0, 1, 2, 3],
                "action_ticks": [
                    ["hu_self", 0, 60, ["七对", "柳暗花明"], [60, -20, -20, -20], 27],
                ],
            },
        },
    }

    assert collect_subrule_fans(record, 0, "new_chinese/four_seas") == {"七对": 1, "柳暗花明": 1}
    assert collect_subrule_fans(record, 1, "new_chinese/four_seas") == {}
    assert collect_subrule_fans(record, 0, "xiangshan/standard") == {}
