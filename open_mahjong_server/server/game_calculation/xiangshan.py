"""象山麻将的和牌番种和独立付款规则。"""
from collections import Counter
from dataclasses import dataclass

from .nanque.decompose import find_standard_decompositions, parse_melds
from .nanque.tiles import ALL_TILES, DRAGONS, is_simple, is_suited
from .standard_solver import standard_waiting_tiles

SUB_RULE = "xiangshan/standard"
RULE_VERSION = "xiangshan-2"
FLOWER_SETS = (frozenset(range(51, 55)), frozenset(range(55, 59)))
FLOWERS = tuple(range(51, 59))
SEAT_FLOWERS = {
    41: (51, 55),  # 东：春、梅
    42: (52, 56),  # 南：夏、兰
    43: (53, 58),  # 西：秋、菊
    44: (54, 57),  # 北：冬、竹
}
FANS = {
    "平和": 1, "单吊将": 1, "嵌张": 1, "边张": 1, "对碰": 1, "断幺": 2, "门清": 1, "自摸": 1,
    "自风刻": 1, "圈风刻": 1, "三元刻": 1, "碰碰和": 6, "混一色": 6, "清一色": 12,
    "字一色": 40, "大三元": 25, "板轿": 6, "双板轿": 15, "踏板轿": 25, "踏踏板轿": 75,
    "大吊车": 7, "拉杠": 1, "岭上开花": 1, "海底捞月": 1, "正花": 2, "副花": 1, "四花": 12, "八花": 30,
}


@dataclass(frozen=True)
class Score:
    fan: int
    fans: tuple[str, ...]


def waiting_tiles(hand, meld_codes=()):
    melds = parse_melds(meld_codes)
    if len(hand) != 13 - 3 * len(melds):
        return set()
    physical = Counter(hand)
    physical.update(tile for meld in melds for tile in meld.tiles)
    return {tile for tile in standard_waiting_tiles(hand) if physical[tile] < 4}


def score(hand, meld_codes, tile, *, seat_wind, round_wind, flowers=(), self_draw=False,
          last_tile=False, after_kong=False, rob_kong=False):
    """Return None for an invalid structure and a zero-fan quote below the minimum."""
    if tile not in ALL_TILES or tile not in hand or any(t not in ALL_TILES for t in hand):
        return None
    melds = parse_melds(meld_codes)
    physical = Counter(hand)
    physical.update(t for meld in melds for t in meld.tiles)
    if any(count > 4 for count in physical.values()):
        return None
    common = []
    suits = {t // 10 for t in physical if is_suited(t)}
    if not suits:
        common.append("字一色")
    elif len(suits) == 1:
        common.append("混一色" if any(t >= 41 for t in physical) else "清一色")
    if all(is_simple(t) for t in physical):
        common.append("断幺")
    if all(meld.concealed for meld in melds):
        common.append("门清")
    if len(melds) == 4 and all(not meld.concealed for meld in melds):
        common.append("大吊车")
    if last_tile:
        common.append("海底捞月")
    if rob_kong:
        common.append("拉杠")
    if after_kong and self_draw:
        common.append("岭上开花")
    flowers = set(flowers).intersection(FLOWERS)
    if len(flowers) == 8:
        common.append("八花")
    else:
        own_flowers = SEAT_FLOWERS.get(seat_wind, ())
        for flower_set in FLOWER_SETS:
            held = flowers & flower_set
            if held == flower_set:
                common.append("四花")
            else:
                common.extend("正花" if flower in own_flowers else "副花" for flower in sorted(held))

    best = None
    for split in find_standard_decompositions(hand, melds, allow_quad_split=True):
        base = common.copy()
        sequences = Counter(meld.head for meld in split.melds if meld.kind == "sequence")
        pungs = {meld.head for meld in split.melds if meld.is_triplet_like}
        if len(pungs) == 4:
            base.append("碰碰和")
        if seat_wind in pungs:
            base.append("自风刻")
        if round_wind in pungs:
            base.append("圈风刻")
        dragons = pungs.intersection(DRAGONS)
        base.extend(["大三元"] if len(dragons) == 3 else ["三元刻"] * len(dragons))
        copies = sorted(sequences.values(), reverse=True)
        if copies and copies[0] >= 2:
            repeat = ("双板轿" if copies == [2, 2] else {2: "板轿", 3: "踏板轿", 4: "踏踏板轿"}[copies[0]])
            base.append(repeat)

        for unit in split.all_units:
            if unit.declared or tile not in unit.tiles:
                continue
            names = base.copy()
            if unit.kind == "pair":
                names.append("单吊将")
            elif unit.kind == "triplet":
                names.append("对碰")
            elif unit.kind == "sequence" and tile == unit.head + 1:
                names.append("嵌张")
            elif unit.kind == "sequence" and (unit.head % 10, tile - unit.head) in ((1, 2), (7, 0)):
                names.append("边张")
            elif sum(sequences.values()) == 4 and split.pair.head not in (*DRAGONS, seat_wind, round_wind):
                names.append("平和")
            if names and self_draw:
                names.append("自摸")
            candidate = Score(sum(FANS[name] for name in names), tuple(names))
            if best is None or candidate.fan > best.fan:
                best = candidate
    return best


def payments(winner, fan, dealings, *, payer=None, rob_kong=False, sent_kong=False):
    """dealings[a][b] counts a's exposed claims from b for this hand."""
    layers = {seat: int(dealings[winner][seat] >= 3) + int(dealings[seat][winner] >= 3)
              for seat in range(4) if seat != winner}
    changes = [0] * 4
    if payer is None:
        partners = [seat for seat, level in layers.items() if level]
        for seat in partners or layers:
            changes[seat] = -fan * (5 * 2 ** (layers[seat] - 1) if partners else 1)
    else:
        base = fan * (5 if rob_kong or sent_kong else 2)
        changes[payer] = -base * 2 ** layers[payer]
        for seat, level in layers.items():
            if seat != payer and level:
                changes[seat] = -fan * (5 if rob_kong else 2) * 2 ** (level - 1)
    changes[winner] = -sum(changes)
    return changes
