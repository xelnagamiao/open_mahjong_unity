"""青天井立直麻将（riichi/aotenjou）规则常量与无封顶计分器。

默认按 KONAMI 青天井标准：
- 取消满贯至役满封顶，按 base = fu * 2^(han + 2) 计算（百位进位）
- 默认起始点 120,000、开启击飞
- 役满按 13 番计（双倍役满 26 番），支持通过配置切换：
  - compound：役满可与非下位普通役、宝牌/赤宝/里宝复合（KONAMI / 东方幻想麻雀）
  - yakuman_only：役满独立 13 番按符数走公式，不复合普通役与宝牌
  - fixed_limit：役满固定大额点数（闲 10,000,000 / 庄 15,000,000 × 倍数）
- 国士无双符数可配置：standard（自摸 30 符 / 荣和 40 符）、fixed_30（一律 30 符）、fixed_25（25 符）
- 单次和牌支付按 32 位安全上限钳位，防止全平台 int 协议与数据库列溢出。
"""
from mahjong.hand_calculating.scores import Aotenjou

SUB_RULE = "riichi/aotenjou"
DEFAULT_STARTING_SCORE = 120000
MAX_STARTING_SCORE = 500000000

# 32 位安全上限：单家自摸支付最高 2 亿，闲家荣和最高 4 亿，庄家荣和最高 6 亿
MAX_TSUMO_CHILD_PAY = 100000000
MAX_TSUMO_DEALER_PAY = 200000000
MAX_CHILD_RON_SCORE = 400000000
MAX_DEALER_RON_SCORE = 600000000
PLAYER_SCORE_CLAMP = 2000000000

FIXED_YAKUMAN_BASE = 2500000  # 闲荣 10,000,000 / 庄荣 15,000,000


def is_aotenjou_sub_rule(sub_rule) -> bool:
    return sub_rule == SUB_RULE


def limit_win_payments(scores: dict[int, int], changes: dict[int, int], winner: int, sticks: int) -> int:
    """按百点限制实付额，原地更新收支。优先收取整根供托，放不下的留在场上。"""
    room = max(0, PLAYER_SCORE_CLAMP - scores[winner])
    collected = min(sticks, room // 1000)
    capacity = (room - collected * 1000) // 100
    payments = {
        seat: min(-delta, max(0, scores[seat] + PLAYER_SCORE_CLAMP)) // 100
        for seat, delta in changes.items() if delta < 0
    }
    total = sum(payments.values())
    if total > capacity:
        # 自摸或包付有多家付款时按比例分摊，余数相同按座位顺序。
        shares = {seat: divmod(amount * capacity, total) for seat, amount in payments.items()}
        payments = {seat: share for seat, (share, _) in shares.items()}
        remaining = capacity - sum(payments.values())
        for seat in sorted(shares, key=lambda i: (-shares[i][1], i))[:remaining]:
            payments[seat] += 1
    for seat, amount in payments.items():
        changes[seat] = -amount * 100
    changes[winner] = sum(payments.values()) * 100
    return collected


def ceil_to_100(value: int) -> int:
    if value <= 0:
        return 0
    rem = value % 100
    return value if rem == 0 else value + (100 - rem)


def kokushi_fu(mode: str, is_tsumo: bool) -> int:
    if mode == "fixed_30":
        return 30
    if mode == "fixed_25":
        return 25
    return 30 if is_tsumo else 40


def compute_base_points(han: int, fu: int, yakuman_mode: str = "compound", is_yakuman: bool = False) -> int:
    if han <= 0:
        return 0
    if is_yakuman and yakuman_mode == "fixed_limit":
        mult = max(1, han // 13)
        return min(MAX_TSUMO_CHILD_PAY, FIXED_YAKUMAN_BASE * mult)
    if fu <= 0:
        return 0
    if han >= 28:
        return MAX_TSUMO_CHILD_PAY
    return min(MAX_TSUMO_CHILD_PAY, fu * (1 << (han + 2)))


def calculate_aotenjou_scores(han: int, fu: int, config, is_yakuman: bool = False, yakuman_mode: str = "compound") -> dict:
    base = compute_base_points(han, fu, yakuman_mode=yakuman_mode, is_yakuman=is_yakuman)
    tsumi = int(getattr(config, "tsumi_number", 0) or 0)
    kyoutaku = int(getattr(config, "kyoutaku_number", 0) or 0)
    is_dealer = bool(getattr(config, "is_dealer", False))
    is_tsumo = bool(getattr(config, "is_tsumo", False))

    if is_tsumo:
        if is_dealer:
            main = min(MAX_TSUMO_DEALER_PAY, ceil_to_100(base * 2))
            additional = 0
            main_bonus = tsumi * 100
            additional_bonus = 0
            total = main * 3 + main_bonus * 3 + kyoutaku * 1000
        else:
            main = min(MAX_TSUMO_DEALER_PAY, ceil_to_100(base * 2))
            additional = min(MAX_TSUMO_CHILD_PAY, ceil_to_100(base))
            main_bonus = tsumi * 100
            additional_bonus = tsumi * 100
            total = main + additional * 2 + main_bonus + additional_bonus * 2 + kyoutaku * 1000
    else:
        if is_dealer:
            main = min(MAX_DEALER_RON_SCORE, ceil_to_100(base * 6))
        else:
            main = min(MAX_CHILD_RON_SCORE, ceil_to_100(base * 4))
        additional = 0
        main_bonus = tsumi * 300
        additional_bonus = 0
        total = main + main_bonus + kyoutaku * 1000

    return {
        "main": int(main),
        "main_bonus": int(main_bonus),
        "additional": int(additional),
        "additional_bonus": int(additional_bonus),
        "kyoutaku_bonus": int(kyoutaku * 1000),
        "total": int(total),
        "yaku_level": "",
    }


def make_scores_calculator_factory(yakuman_mode: str = "compound", kokushi_fu_mode: str = "standard"):
    """返回传给 HandCalculator.estimate_hand_value 的 Aotenjou 子类工厂。"""
    class ConfiguredAotenjouCalculator(Aotenjou):
        aotenjou_yakuman_mode = yakuman_mode
        aotenjou_kokushi_fu = kokushi_fu_mode

        def calculate_scores(self, han, fu, config, is_yakuman=False):
            return calculate_aotenjou_scores(han, fu, config, is_yakuman=is_yakuman, yakuman_mode=self.aotenjou_yakuman_mode)

    return ConfiguredAotenjouCalculator
