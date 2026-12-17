"""Hand evaluation and payments for the Guangdong Standard rulebook."""

from collections import Counter
from dataclasses import dataclass
from functools import lru_cache

from ..jokers import JokerPolicy, iter_winning_shapes, structural_waits as core_waits
from .config import DRAGONS, HONORS, ORPHANS, TILES, WINDS
from .settlement import HORSE_HONORS, HORSE_RANKS

SUB_RULE = "guangdong/standard"
EDITION = "guangdong-standard"
POLICY = JokerPolicy(shapes=("standard", "seven_pairs", "thirteen_orphans"))
WALL_RESERVE = 2
BASE_UNIT = 1
DEFAULT_CONFIG = {
    "edition": EDITION,
    "horse_count": 0,
    "discard_multiplier": 1,
    "allow_chicken_discard": False,
    "disable_discard_win": False,
    "allow_chow": True,
}
FANS = {
    "big_four_winds": ("大四喜", 128),
    "pure_terminals": ("清幺九", 128),
    "nine_gates": ("九莲宝灯", 128),
    "four_kongs": ("四杠", 128),
    "triple_luxury_pairs": ("三豪华七对", 128),
    "thirteen_orphans": ("十三幺", 64),
    "big_three_dragons": ("大三元", 64),
    "little_four_winds": ("小四喜", 64),
    "all_honors": ("字一色", 64),
    "four_concealed": ("四暗刻", 64),
    "double_luxury_pairs": ("双豪华七对", 64),
    "heavenly": ("天和", 64),
    "earthly": ("地和", 64),
    "mixed_terminals": ("混幺九", 32),
    "three_kongs": ("三杠", 32),
    "luxury_pairs": ("豪华七对", 32),
    "full_flush": ("清一色", 24),
    "little_three_dragons": ("小三元", 24),
    "three_concealed": ("三暗刻", 16),
    "seven_pairs": ("七对", 16),
    "all_pungs": ("碰碰和", 8),
    "half_flush": ("混一色", 8),
    "pure_straight": ("一条龙", 8),
    "single_wait": ("金钩钓", 8),
    "kong_flower": ("杠上开花", 8),
    "rob_kong": ("抢杠", 8),
    "last_tile": ("海底捞月", 8),
    "last_discard": ("海底炮", 8),
    "concealed": ("门清", 4),
    "chicken": ("鸡和", 2),
}


@dataclass(frozen=True)
class Context:
    source: str = "discard"
    last_tile: bool = False
    kong_flower: bool = False
    heavenly: bool = False
    earthly: bool = False
    allow_chicken_discard: bool = False
    disable_discard_win: bool = False

    @property
    def self_draw(self):
        return self.source == "self_draw"


def normalize_config(raw=None):
    if raw is None:
        return dict(DEFAULT_CONFIG)
    if not isinstance(raw, dict) or set(raw) - DEFAULT_CONFIG.keys():
        raise ValueError("广东麻将（标准）配置含未知项目")
    for key, value in raw.items():
        if type(value) is not type(DEFAULT_CONFIG[key]):
            raise ValueError(f"广东麻将（标准）配置 {key} 类型不正确")
    result = {**DEFAULT_CONFIG, **raw}
    if result["edition"] != EDITION or result["horse_count"] not in (0, 1, 2) or result["discard_multiplier"] not in (1, 2):
        raise ValueError("广东麻将（标准）版本、买马数或点炮倍率不正确")
    return result


def wall_tiles():
    return list(TILES) * 4


def _shape_fans(shape, hand, context):
    melds = shape.melds
    tiles = set(shape.logical_tiles)
    suits = {tile // 10 for tile in tiles - HONORS}
    closed = all(g.concealed for g in melds)
    found = {"concealed"} if closed else set()
    if not suits:
        found.add("all_honors")
    elif len(suits) == 1:
        found.add("half_flush" if tiles & HONORS else "full_flush")

    if shape.kind == "thirteen_orphans":
        return {"thirteen_orphans"}

    if shape.kind == "seven_pairs":
        quads = sum(count == 4 for count in Counter(hand).values())
        found.add(("seven_pairs", "luxury_pairs", "double_luxury_pairs", "triple_luxury_pairs")[quads])
        found.discard("concealed")
    else:
        pungs = {g.tile for g in melds if g.kind in ("triplet", "kong")}
        if len(pungs) == 4:
            found.add("all_pungs")
        sequences = {g.logical[0] for g in melds if g.kind == "sequence"}
        if any({s + 1, s + 4, s + 7} <= sequences for s in (10, 20, 30)):
            found.add("pure_straight")
        if all(g.external for g in melds):
            found.add("single_wait")
        kongs = sum(g.kind == "kong" for g in melds)
        if kongs >= 3:
            found.add("four_kongs" if kongs == 4 else "three_kongs")
        concealed = len(shape.concealed_pungs(context.self_draw))
        if concealed >= 3:
            found.add("four_concealed" if concealed == 4 else "three_concealed")
        for group, big, little in (
            (WINDS, "big_four_winds", "little_four_winds"),
            (DRAGONS, "big_three_dragons", "little_three_dragons"),
        ):
            present = pungs & group
            if present == group:
                found.add(big)
            elif len(present) == len(group) - 1 and shape.pair in group - present:
                found.add(little)

    if tiles <= ORPHANS and suits:
        found.add("mixed_terminals" if tiles & HONORS else "pure_terminals")

    if "full_flush" in found and not any(g.external for g in melds):
        ranks = Counter(tile % 10 for tile in hand)
        if all(ranks[rank] >= (3 if rank in (1, 9) else 1) for rank in range(1, 10)):
            found.add("nine_gates")

    if found & {"big_four_winds", "little_four_winds", "big_three_dragons",
                "all_honors", "pure_terminals", "mixed_terminals", "four_concealed"}:
        found.discard("all_pungs")
    if found & {"big_four_winds", "little_four_winds", "big_three_dragons"}:
        found.discard("half_flush")
    if "four_concealed" in found:
        found.discard("concealed")
    if "nine_gates" in found:
        found.difference_update(("full_flush", "concealed", "pure_straight"))
    return found


@lru_cache(maxsize=8192)
def evaluate(hand, melds, winning_tile, context):
    """Return (points, fan keys, shape, legal), or None for an incomplete hand."""
    if context.source == "discard" and context.disable_discard_win:
        return None
    best = None
    for shape in iter_winning_shapes(hand, melds, POLICY, winning_tile=winning_tile):
        found = _shape_fans(shape, hand, context)
        if context.heavenly:
            found.add("heavenly")
        if context.earthly:
            found.add("earthly")
        legal = bool(found or context.self_draw or context.source == "robbing_kong"
                     or context.last_tile or context.allow_chicken_discard)
        if context.kong_flower:
            found.add("kong_flower")
        if context.source == "robbing_kong":
            found.add("rob_kong")
        elif context.last_tile:
            found.add("last_tile" if context.self_draw else "last_discard")
        if not found:
            found.add("chicken")
        keys = tuple(key for key in FANS if key in found)
        points = sum(FANS[key][1] for key in keys)
        candidate = (points, keys, shape.kind, legal)
        if best is None or (legal, points) > (best[3], best[0]):
            best = candidate
    return best


def score(hand, melds=(), *, winning_tile, context=Context()):
    if winning_tile not in hand:
        return None
    result = evaluate(tuple(sorted(hand)), tuple(melds), winning_tile, context)
    if result is None or not result[3]:
        return None
    points, keys, shape, _ = result
    return {"is_win": True, "fan": points, "base_score": points, "shape": shape,
            "fan_names": [f"GD|{key}|{FANS[key][1]}|{FANS[key][0]}" for key in keys]}


def structural_waits(hand, melds=()):
    return core_waits(hand, melds, POLICY)


def evaluate_score_batch(requests):
    return [score(hand, melds, winning_tile=tile, context=context)
            for hand, melds, tile, context in requests]


def horse_seat(tile, buyer):
    relative = next(i for i in range(4) if tile in HORSE_HONORS[i]
                    or tile < 40 and tile % 10 in HORSE_RANKS[i])
    return (buyer + relative) % 4


def win_payments(winners, horses, *, discard_multiplier, base_unit):
    """One buyer for the hand; each payment counts horses against its counterpart."""
    buyer = winners[0]["index"] if len(winners) == 1 else winners[0]["payer"]
    hits = Counter(horse_seat(tile, buyer) for tile in horses)
    payments = []
    for item in winners:
        winner, payer = item["index"], item["payer"]
        points = item["detail"]["base_score"] * base_unit
        changes = [0] * 4
        horse_changes = [0] * 4
        for other in (range(4) if payer is None else (payer,)):
            if other == winner:
                continue
            amount = points * (1 if payer is None else discard_multiplier)
            counterpart = winner if len(winners) > 1 else other
            bonus = amount * (hits[buyer] + hits[counterpart])
            changes[other] -= amount + bonus
            changes[winner] += amount + bonus
            horse_changes[other] -= bonus
            horse_changes[winner] += bonus
        payments.append((changes, horse_changes))
    return buyer, [hits[i] for i in range(4)], payments
