"""卡五星麻将平台标准规则。"""
from collections import Counter
from dataclasses import dataclass
from .nanque.decompose import find_standard_decompositions, parse_melds
from .nanque.tiles import DRAGONS, is_honor, is_suited
from .standard_solver import standard_waiting_tiles

SUB_RULE = "kawuxing/standard"
THREE_PLAYER_SUB_RULE = "kawuxing/three_player"
TILES_3 = tuple(range(21, 30)) + tuple(range(31, 40)) + tuple(DRAGONS)
TILES_4 = tuple(range(11, 20)) + TILES_3
TILE_SET_3 = frozenset(TILES_3)
TILE_SET_4 = frozenset(TILES_4)
TILES = TILES_4

FANS = {"屁和": 1, "碰碰和": 2, "明四归一": 2, "暗四归一": 4, "七对": 4,
        "龙七对": 8, "双龙七对": 16, "大三元": 8, "小三元": 4,
        "杠上开花": 2, "杠上炮": 2, "抢杠和": 2, "清一色": 4,
        "手抓一": 4, "亮倒": 2, "卡五星": 2}

@dataclass(frozen=True)
class Score:
    points: int
    fans: tuple[str, ...]


def _physical(hand, melds):
    out = Counter(hand)
    for meld in melds:
        out.update(meld.tiles)
    return out


def waiting_tiles(hand, meld_codes=(), *, player_count=4):
    melds = parse_melds(meld_codes)
    tile_set = TILE_SET_3 if player_count == 3 else TILE_SET_4
    owned = _physical(hand, melds)
    if any(t not in tile_set or n > 4 for t, n in owned.items()) or any(m.kind == "sequence" for m in melds):
        return set()
    if len(hand) != 13 - 3 * len(melds):
        return set()
    waits = standard_waiting_tiles(tuple(hand), allow_honors=True)
    if not melds:
        odd = [tile for tile, count in owned.items() if count % 2]
        if len(odd) == 1:
            waits.add(odd[0])
    return {t for t in waits if t in tile_set and owned[t] < 4}


def _seven_pair_fan(counts):
    if sum(counts.values()) != 14 or sum(n // 2 for n in counts.values()) != 7:
        return None
    quads = sum(n == 4 for n in counts.values())
    return "双龙七对" if quads >= 2 else "龙七对" if quads == 1 else "七对"


def score(hand, meld_codes=(), *, winning_tile=None, self_draw=False, after_kong=False,
          robbed_kong=False, declared_ready=False, player_count=4):
    tile_set = TILE_SET_3 if player_count == 3 else TILE_SET_4
    melds = parse_melds(meld_codes)
    physical = _physical(hand, melds)
    if (len(hand) != 14 - 3 * len(melds) or any(t not in tile_set or n > 4 for t, n in physical.items())
            or any(m.kind == "sequence" for m in melds)):
        return None
    concealed = Counter(hand)
    common = []
    if len({t // 10 for t in physical if is_suited(t)}) == 1 and not any(is_honor(t) for t in physical):
        common.append("清一色")
    if after_kong:
        common.append("杠上开花" if self_draw else "杠上炮")
    if robbed_kong:
        common.append("抢杠和")
    if declared_ready:
        common.append("亮倒")

    candidates = []
    seven = _seven_pair_fan(concealed) if not melds else None
    if seven:
        candidates.append([seven, *common])
    four_of_a_kind = {tile for tile, count in physical.items() if count == 4}
    four_of_a_kind.difference_update(m.head for m in melds if m.kind == "kong")
    if "清一色" not in common:
        four_of_a_kind.intersection_update({winning_tile})
    open_triplets = {m.head for m in melds if m.kind == "triplet"}
    for decomposition in find_standard_decompositions(hand, melds, allow_quad_split=True):
        units = decomposition.all_units
        names = list(common)
        if all(u.is_triplet_like or u.kind == "pair" for u in units):
            names.append("碰碰和")
        dragons = {u.head for u in units if u.is_triplet_like}.intersection(DRAGONS)
        if len(dragons) == 3:
            names.append("大三元")
        elif len(dragons) == 2 and decomposition.pair.head in DRAGONS:
            names.append("小三元")
        if four_of_a_kind - open_triplets:
            names.append("暗四归一")
        if four_of_a_kind & open_triplets:
            names.append("明四归一")
        if len(melds) == 4 and all(m.kind != "kong" or not m.concealed for m in melds):
            names.append("手抓一")
        if winning_tile is not None and winning_tile in (15, 25, 35) and any(
                u.kind == "sequence" and not u.declared and u.head == winning_tile - 1 for u in units):
            names.append("卡五星")
        candidates.append(names or ["屁和"])

    best, best_key = None, (0, 0)
    for names in candidates:
        raw = 1
        for name in names:
            raw *= FANS[name]
        points = min(raw, 16 if "双龙七对" in names else 8)
        if (points, raw) > best_key:
            best_key = (points, raw)
            best = Score(points, tuple(names))
    return best


def kong_points(kind, *, kong_index=0):
    base = {"angang": 2, "jiagang": 1, "gang": 2}[kind]
    return base * (2 ** kong_index)


def self_draw_payments(winner, points, player_count=4):
    return [points * (player_count - 1) if i == winner else -points for i in range(player_count)]


def ron_payments(winner, payer, points, player_count=4):
    changes = [0] * player_count
    changes[winner] = points * (player_count - 1)
    changes[payer] = -changes[winner]
    return changes





