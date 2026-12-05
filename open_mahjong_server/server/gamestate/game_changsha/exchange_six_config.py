"""换六张固定配置：建房和加载对局时共用，覆盖客户端传来的旧玩法设置。"""
SUB_RULE = "changsha/exchange_six"
RULE_VERSION = 2
MIN_EXCHANGE_ROUND_COUNT = 1
MAX_EXCHANGE_ROUND_COUNT = 99
FIXED_OPTIONS = {
    "tactical_call": True,
    "open_kong_replacement_count": 4,
    "bird_count": 2,
    "dealer_bird": False,
    "base_score_no_dealer": True,
    "small_hu_score": 2,
    "big_hu_score": 8,
    "small_hu_self_draw_only": False,
    "score_cap_type": "none",
    "score_cap_value": 0,
    "initial_hu_si_xi": True,
    "initial_hu_ban_ban_hu": False,
    "initial_hu_que_yi_se": False,
    "initial_hu_liu_liu_shun": False,
    "initial_hu_san_tong": False,
}


def circle_for_hand_count(hand_count: int) -> int:
    """将标准 4/8/16 局映射回兼容风圈数，其余自定义局数统一归为 4。"""
    return {4: 1, 8: 2, 16: 4}.get(hand_count, 4)


def resolve_total_hands(sub_rule, game_round, exchange_round_count=None):
    """返回本场目标总局数；换六张配置了自定义局数时直接按局数执行。"""
    if (
        sub_rule == SUB_RULE
        and type(exchange_round_count) is int
        and MIN_EXCHANGE_ROUND_COUNT <= exchange_round_count <= MAX_EXCHANGE_ROUND_COUNT
    ):
        return exchange_round_count
    return game_round * 4


def state_total_hands(state):
    """从游戏状态或轻量测试桩读取本场目标总局数。"""
    return resolve_total_hands(
        getattr(state, "sub_rule", "changsha/classic_double_bird"),
        state.max_round,
        getattr(state, "exchange_round_count", None),
    )


def match_type_for_changsha(sub_rule, max_round, exchange_round_count=None) -> str:
    """保持 4/8/16 局统计口径不变，非标准换六张局数记为 '{n}h/4'。"""
    if (
        sub_rule == SUB_RULE
        and type(exchange_round_count) is int
        and MIN_EXCHANGE_ROUND_COUNT <= exchange_round_count <= MAX_EXCHANGE_ROUND_COUNT
    ):
        if exchange_round_count in (4, 8, 16):
            return f"{exchange_round_count // 4}/4"
        return f"{exchange_round_count}h/4"
    return f"{max_round}/4"


def normalize_config(config, sub_rule):
    if sub_rule == SUB_RULE:
        merged = {"exchange_selection_seconds": 30, "first_exchange_wait_seconds": 2, **config, **FIXED_OPTIONS}
        custom_rounds = merged.get("exchange_round_count")
        if type(custom_rounds) is int and MIN_EXCHANGE_ROUND_COUNT <= custom_rounds <= MAX_EXCHANGE_ROUND_COUNT:
            merged["game_round"] = circle_for_hand_count(custom_rounds)
        return merged
    return config
