"""MIL 南昌2026四人单打：实体精牌、字顺与三项独立结算。"""

from collections import Counter
from functools import lru_cache
from itertools import combinations

RULE_VERSION = "mil-nanchang-2026"
SUB_RULE = "nanchang/mil2026"
STANDARD_SUB_RULE = "nanchang/standard"
STANDARD_VERSION = "nanchang-standard"
NEW_SUB_RULE = "nanchang/new"
NEW_VERSION = "nanchang-new"
VERSIONS = {SUB_RULE: RULE_VERSION, STANDARD_SUB_RULE: STANDARD_VERSION, NEW_SUB_RULE: NEW_VERSION}
NUMBERS = tuple(s * 10 + n for s in (1, 2, 3) for n in range(1, 10))
HONORS = tuple(range(41, 48))
TILES = NUMBERS + HONORS
SEQUENCES = tuple((t, t+1, t+2) for t in NUMBERS if t % 10 <= 7) + tuple(combinations(range(41, 45), 3)) + ((45, 46, 47),)
SEQUENCES_BY_TILE = {t: tuple(s for s in SEQUENCES if t in s) for t in TILES}
CONFIG = {"rule_version": RULE_VERSION}


def normalize_config(config=None, sub_rule=SUB_RULE):
    if sub_rule not in VERSIONS:
        raise ValueError("不支持的南昌麻将子规则")
    version = VERSIONS[sub_rule]
    allowed = {"rule_version", "upper_lower_jing", "buried_mine", "same_song"}
    if config is not None and (not isinstance(config, dict) or set(config) - allowed
                               or config.get("rule_version", version) != version):
        raise ValueError("南昌规则版本与子规则不符或包含未知选项")
    options = {key: config.get(key, False) for key in allowed - {"rule_version"}} if config else {}
    if any(type(value) is not bool for value in options.values()):
        raise ValueError("南昌精牌选项须为布尔值")
    if options.get("buried_mine") and not options.get("upper_lower_jing"):
        raise ValueError("埋地雷须先开启上下翻精")
    if sub_rule == NEW_SUB_RULE and any(options.values()):
        raise ValueError("南昌麻将（新建）不使用精牌选项")
    result = {"rule_version": version}
    result.update({key: True for key, value in options.items() if value})
    return result


def secondary_jing(indicator):
    if indicator in NUMBERS:
        return indicator // 10 * 10 + indicator % 10 % 9 + 1
    order = (41, 42, 43, 44) if indicator in range(41, 45) else (45, 47, 46)
    if indicator not in order:
        raise ValueError("精牌指示牌无效")
    return order[(order.index(indicator) + 1) % len(order)]


def jing_tiles(indicator):
    return indicator, secondary_jing(indicator)


def meld_tiles(code):
    if isinstance(code, dict):
        return tuple(code["physical"])
    if not isinstance(code, str) or len(code) < 2:
        raise ValueError("副露编码无效")
    if code.startswith("s["):
        return tuple(int(t) for t in code[2:-1].split(","))
    if code.startswith("s") and len(code) == 7:
        return tuple(int(code[i:i+2]) for i in (1,3,5))
    tile = int(code[1:])
    return (tile-1, tile, tile+1) if code[0] == "s" else (tile,) * (4 if code[0] in "gG" else 3)


def valid_hand(hand, melds=(), *, complete=True):
    try:
        if len(melds) > 4 or len(hand) != (14 if complete else 13) - 3 * len(melds):
            return False
        physical = list(hand)
        for code in melds:
            group = meld_tiles(code)
            if len(group) not in (3, 4) or not (len(set(group)) == 1 or tuple(sorted(group)) in SEQUENCES):
                return False
            physical.extend(group)
        return all(type(t) is int and t in TILES for t in physical) and max(Counter(physical).values(), default=0) <= 4
    except (ValueError, TypeError, KeyError):
        return False


def _counts(hand, jing, fixed_tile=None):
    natural = list(hand)
    fixed = []
    if fixed_tile is not None:
        natural.remove(fixed_tile)
        fixed = [fixed_tile]
    wild = sum(t in jing for t in natural)
    counts = Counter(t for t in natural if t not in jing)
    counts.update(fixed)
    return tuple(counts[t] for t in TILES), wild


@lru_cache(maxsize=60000)
def _groups(counts, wild, groups, pair, triplets_only=False):
    if wild < 0 or groups < 0 or sum(counts) + wild != groups*3 + pair*2:
        return False
    if not any(counts):
        return True
    i = next(i for i, n in enumerate(counts) if n)
    tile, count = TILES[i], counts[i]
    if pair:
        used = min(2, count)
        remaining = list(counts)
        remaining[i] -= used
        if _groups(tuple(remaining), wild-(2-used), groups, False, triplets_only):
            return True
    if not groups:
        return False
    used = min(3, count)
    remaining = list(counts)
    remaining[i] -= used
    if _groups(tuple(remaining), wild-(3-used), groups-1, pair, triplets_only):
        return True
    if not triplets_only:
        for sequence in SEQUENCES_BY_TILE[tile]:
            remaining, needed = list(counts), 0
            for t in sequence:
                j = TILES.index(t)
                if remaining[j]:
                    remaining[j] -= 1
                else:
                    needed += 1
            if _groups(tuple(remaining), wild-needed, groups-1, pair, False):
                return True
    return False


def _pairs(counts, wild, number=7):
    return sum(counts)+wild == number*2 and sum(n % 2 for n in counts) <= wild


SPACED = tuple(tuple(c) for n in range(4) for c in combinations(range(1, 10), n)
               if all(b-a >= 3 for a, b in zip(c, c[1:])))


def _lan(counts, wild):
    if any(n > 1 for n in counts) or sum(counts)+wild != 14:
        return False
    present = {t for t, n in zip(TILES, counts) if n}
    capacity = 7
    for suit in (1, 2, 3):
        ranks = {t % 10 for t in present if t // 10 == suit}
        completions = [len(c) for c in SPACED if ranks <= set(c)]
        if not completions:
            return False
        capacity += max(completions)
    return capacity >= 14


def shapes(hand, melds=(), *, indicator=11, self_draw=True, winning_tile=None, natural=False):
    if not valid_hand(hand, melds):
        return set()
    fixed = winning_tile if not self_draw else None
    if fixed is not None and fixed not in hand:
        return set()
    counts, wild = _counts(hand, () if natural else jing_tiles(indicator), fixed)
    result = set()
    if _groups(counts, wild, 4-len(melds), True):
        result.add("standard")
    if all(len(set(meld_tiles(m))) == 1 for m in melds) and _groups(counts, wild, 4-len(melds), True, True):
        result.add("all_triplets")
    if not melds:
        if _pairs(counts, wild):
            result.add("seven_pairs")
        if _lan(counts, wild):
            result.add("thirteen_lan")
    return result


def is_complete(hand, melds=(), **kwargs):
    return bool(shapes(hand, melds, **kwargs))


def is_jingdiao(hand, melds=(), *, indicator):
    return bool(jingdiao_shapes(hand, melds, indicator=indicator))


def jingdiao_shapes(hand, melds=(), *, indicator):
    """Hand types eligible for declaration with one jing reserved for the draw."""
    if not valid_hand(hand, melds, complete=False):
        return set()
    counts, wild = _counts(hand, jing_tiles(indicator))
    if not wild:
        return set()
    remaining = wild - 1
    groups = 4 - len(melds)
    result = set()
    if _groups(counts, remaining, groups, False):
        result.add("standard")
    if all(len(set(meld_tiles(m))) == 1 for m in melds) and _groups(counts, remaining, groups, False, True):
        result.add("all_triplets")
    if not melds and _pairs(counts, remaining, 6):
        result.add("seven_pairs")
    return result


@lru_cache(maxsize=4096)
def _waits(hand, melds, indicator, natural):
    counts = Counter(hand)
    for m in melds:
        counts.update(meld_tiles(m))
    return tuple(t for t in TILES if counts[t] < 4 and
                 is_complete(hand+(t,), melds, indicator=indicator, natural=natural))


def waiting_tiles(hand, melds=(), *, indicator=None, natural=False):
    if not valid_hand(hand, melds, complete=False):
        return set()
    return set(_waits(tuple(sorted(hand)), tuple(melds), indicator, natural))


def capped_fan(fan, standard):
    return fan if standard else min(6, fan)


def win_payments(winner, fan, *, dealer=0, payer=None, german=0, jingdiao=False, fixed=0, standard=False):
    changes, rows = [0]*4, []
    for index in range(4):
        if index == winner:
            continue
        applied_fan = capped_fan(fan + int(payer is None) + int(winner == dealer or index == dealer) + int(index == payer), standard)
        bonus = 5 * bool(german or jingdiao) if standard else german + 5*int(jingdiao)
        extra = bonus if payer is None or index == payer else 0
        amount = fixed or (2**applied_fan + extra)
        changes[index] -= amount
        changes[winner] += amount
        rows.append(dict(payer=index, receiver=winner, fan=applied_fan, extra=0 if fixed else extra, points=amount))
    return changes, rows


def new_win_payments(winner, base, *, dealer=0, source="discard", after_kong=False, fixed=0, cap=None):
    """新建县牌规则付款。天和／地和按每家固定子数结算。"""
    changes, rows = [0]*4, []
    shared_doublings = int(source in ("self_draw", "rob_kong")) + int(after_kong and source == "self_draw")
    for index in range(4):
        if index == winner:
            continue
        if fixed:
            amount = fixed
        else:
            doublings = shared_doublings + int(winner == dealer or index == dealer)
            amount = base * 2**doublings
            if cap is not None:
                amount = min(cap, amount)
        changes[index] -= amount
        changes[winner] += amount
        rows.append(dict(payer=index, receiver=winner, fan=0 if fixed else doublings, extra=0, points=amount))
    return changes, rows


def score_new_hand(hand, melds=(), *, winning_tile, source, after_kong=False,
                   heavenly=False, earthly=False, winner=1, dealer=0, payer=None):
    """新建县规则牌型及逐家算子。此子规则不含精牌、德国和吃牌。"""
    if not valid_hand(hand, melds) or any(len(set(meld_tiles(meld))) != 1 for meld in melds):
        return None
    natural_shapes = shapes(hand, melds, indicator=None, winning_tile=winning_tile,
                            self_draw=source == "self_draw", natural=True)
    if not natural_shapes:
        return None
    if heavenly or earthly:
        name = "天和" if heavenly else "地和"
        changes, rows = new_win_payments(winner, 0, fixed=20)
        return dict(fan=0, qualifying_fan=0, fan_names=[name], fan_values={name: 20},
                    points=changes[winner], payments=rows, changes=changes, fixed=20,
                    german=0, jingdiao=False, effective_fan=20, shape=name,
                    score_unit="子", multipliers={})

    after_kong = after_kong and source == "self_draw"
    patterns = {
        "standard": ("平和", 1, 2),
        "all_triplets": ("大七对", 2, 4),
        "seven_pairs": ("小七对", 2, 4),
        "thirteen_lan": ("十三烂", 2, 2),
    }
    seven_stars = all(tile in hand for tile in HONORS)
    choices = []
    for shape in natural_shapes:
        name, base, multiplier = patterns[shape]
        if shape == "thirteen_lan" and seven_stars:
            name, base, multiplier = "七星烂", 4, 4
        pattern_base = 2 * base * multiplier
        changes, rows = new_win_payments(winner, pattern_base, dealer=dealer, source=source,
                                         after_kong=after_kong, cap=16 if shape == "standard" else None)
        effective_fan = -changes[payer] if payer is not None else max(row["points"] for row in rows)
        multipliers = {}
        if winner == dealer or payer == dealer:
            multipliers["庄家"] = 2
        if source == "self_draw":
            multipliers["自摸"] = 2
        elif source == "rob_kong":
            multipliers["抢杠"] = 2
        if after_kong:
            multipliers["杠开"] = 2
        values = {name: pattern_base}
        values.update(multipliers)
        choices.append(dict(fan=0, qualifying_fan=0,
                            fan_names=[name, *multipliers], fan_values=values,
                            points=changes[winner], payments=rows, changes=changes, fixed=0,
                            german=0, jingdiao=False, effective_fan=effective_fan, shape=shape,
                            score_unit="子", multipliers=multipliers, pattern_base=pattern_base))
    return max(choices, key=lambda item: (item["points"], item["pattern_base"], item["shape"]))


def score_hand(hand, melds=(), *, indicator, winning_tile=None, self_draw=True,
               discarded=(), other_has_jing=True, declared_jingdiao=False, after_kong=False,
               heavenly=False, earthly=False, winner=1, dealer=0, payer=None, standard=False,
               new_rule=False, source=None):
    winning_tile = hand[-1] if winning_tile is None and hand else winning_tile
    if new_rule:
        return score_new_hand(hand, melds, winning_tile=winning_tile,
                              source=source or ("self_draw" if self_draw else "discard"),
                              after_kong=after_kong, heavenly=heavenly, earthly=earthly,
                              winner=winner, dealer=dealer, payer=payer)
    wild_shapes = shapes(hand, melds, indicator=indicator, self_draw=self_draw, winning_tile=winning_tile)
    if not wild_shapes:
        return None
    jing = jing_tiles(indicator)
    before = list(hand)
    before.remove(winning_tile)
    fixed_name, fixed_points = None, 0
    if heavenly:
        # Standard removes a jing tile. MIL still removes a non-jing tile.
        removable = jing if standard else set(hand).difference(jing)
        special = any(is_jingdiao(hand[:i]+hand[i+1:], melds, indicator=indicator)
                      for i, tile in enumerate(hand) if tile in removable)
        fixed_name, fixed_points = ("天和精吊", 40) if special else ("天和", 20)
    elif earthly:
        special = is_jingdiao(before, melds, indicator=indicator)
        fixed_name, fixed_points = ("地和精吊", 40) if special else ("地和", 20)
    if fixed_points:
        changes, rows = win_payments(winner, 0, dealer=dealer, payer=payer, fixed=fixed_points)
        return dict(fan=0, qualifying_fan=1, fan_names=[fixed_name], fan_values={fixed_name:fixed_points},
                    points=changes[winner], payments=rows, changes=changes, fixed=fixed_points, german=0,
                    jingdiao=False, effective_fan=6, shape=next(iter(sorted(wild_shapes))))
    naturals = shapes(hand, melds, indicator=indicator, self_draw=self_draw, winning_tile=winning_tile, natural=True)
    common = {}
    for name, tile, value in (("正精",jing[0],2), ("副精",jing[1],1)):
        count = list(discarded).count(tile)
        if count and not standard:
            common[name] = count*value
    if after_kong and self_draw:
        common["杠开"] = 1
    declared_shapes = jingdiao_shapes(before, melds, indicator=indicator) if declared_jingdiao and self_draw else set()
    jingdiao = bool(declared_shapes)
    if jingdiao:
        # 精吊限制和牌牌型。德国按该牌型下的完整牌面判定，允许重组将牌和面子。
        common["精吊"] = 1
        wild_shapes = declared_shapes
    candidates = []
    for shape in sorted(wild_shapes):
        fans, german = dict(common), 0
        if shape in naturals:
            fans["德国" if other_has_jing else "德中德"] = 1 if other_has_jing else 2
            german = 5 if standard or other_has_jing else 10
        if shape == "all_triplets":
            fans["大七对"] = 2
        elif shape == "seven_pairs":
            fans["德国七对" if shape in naturals else "小七对"] = 2 if shape in naturals else 1
        elif shape == "thirteen_lan":
            seven = all(t in hand for t in HONORS)
            fans["七星十三烂" if seven else "十三烂"] = 2 if seven else 1
        if standard and not fans:
            fans["平和"] = 0
        fan = sum(fans.values())
        changes, rows = win_payments(winner, fan, dealer=dealer, payer=None if self_draw else payer,
                                     german=german, jingdiao=jingdiao, standard=standard)
        effective = capped_fan(fan + int(winner == dealer) + (0.5 if self_draw or payer == dealer else 0), standard)
        candidates.append(dict(fan=fan, qualifying_fan=fan, fan_names=list(fans), fan_values=fans,
                               points=changes[winner], payments=rows, changes=changes, fixed=0,
                               german=german, jingdiao=jingdiao, effective_fan=effective, shape=shape))
    return max(candidates, key=lambda d:(d["points"], d["fan"], d["shape"]))


def jing_value(tile, indicator):
    return 2 if tile == indicator else 1 if tile == secondary_jing(indicator) else 0


def _jing_scoring_groups(indicator, lower_indicator, same_song):
    if same_song and indicator in NUMBERS:
        for suit, door in ((10, "万门"), (20, "筒门"), (30, "条门")):
            primary = suit + indicator % 10
            yield "上精·" + door, {primary: 2, secondary_jing(primary): 1}
    else:
        yield "上精", {indicator: 2, secondary_jing(indicator): 1}
    if lower_indicator is not None:
        yield "下精", {lower_indicator: 2, secondary_jing(lower_indicator): 1}


def jing_value_with_options(tile, indicator, *, lower_indicator=None, same_song=False):
    return sum(values.get(tile, 0) for _, values in _jing_scoring_groups(indicator, lower_indicator, same_song))


def chongguan(base):
    return base * (base-3) if base >= 5 else base


def _jing_payments_for_values(owned, values, transfers=(), disabled=(), door=None):
    value = lambda tile: values.get(tile, 0)
    bases = [sum(value(t) for t in tiles) for tiles in owned]
    sole = next((i for i,b in enumerate(bases) if b), None) if sum(bool(b) for b in bases) == 1 else None
    charges, ledger = [[0]*4 for _ in range(4)], []
    for receiver, base in enumerate(bases):
        if receiver in disabled:
            continue
        relevant = [x for x in transfers if x["receiver"] == receiver and value(x["tile"])]
        current = base-sum(value(x["tile"]) for x in relevant)
        if current < 0:
            raise ValueError("精牌责任记录与实体归属不一致")
        for payer in range(4):
            if payer != receiver:
                charges[receiver][payer] = chongguan(base)
        for event in relevant:
            donor, transfer_value = event["payer"], value(event["tile"])
            extra = chongguan(current+transfer_value)-chongguan(current)-transfer_value
            current += transfer_value
            for payer in range(4):
                if payer not in (receiver, donor):
                    charges[receiver][payer] -= extra
                    charges[receiver][donor] += extra
            event = dict(kind="冲关承包",receiver=receiver,payer=donor,extra=extra)
            if door is not None:
                event["门"] = door
            ledger.append(event)
        if receiver == sole:
            extra = chongguan(base)
            donor = relevant[-1]["payer"] if relevant else None
            for payer in range(4):
                if payer != receiver:
                    charges[receiver][donor if donor is not None else payer] += extra
            event = dict(kind="霸王精",receiver=receiver,payer=donor,extra=extra)
            if door is not None:
                event["门"] = door
            ledger.append(event)
    changes = [0]*4
    for receiver in range(4):
        for payer, amount in enumerate(charges[receiver]):
            changes[receiver] += amount
            changes[payer] -= amount
    return dict(bases=bases, sole=sole, charges=charges, changes=changes, liability=ledger)


def jing_payments(owned, *, indicator, transfers=(), disabled=(), lower_indicator=None, same_song=False):
    if lower_indicator is None and not same_song:
        return _jing_payments_for_values(owned, {indicator: 2, secondary_jing(indicator): 1}, transfers, disabled)
    groups = [dict(name=name, **_jing_payments_for_values(owned, values, transfers, disabled, door=name))
              for name, values in _jing_scoring_groups(indicator, lower_indicator, same_song)]

    changes, charges, bases, ledger = [0]*4, [[0]*4 for _ in range(4)], [0]*4, []
    for result in groups:
        changes = [a+b for a,b in zip(changes,result["changes"])]
        bases = [a+b for a,b in zip(bases,result["bases"])]
        for receiver in range(4):
            charges[receiver] = [a+b for a,b in zip(charges[receiver],result["charges"][receiver])]
        ledger.extend(result["liability"])
    soles = [group["sole"] for group in groups if group["sole"] is not None]
    sole = soles[0] if soles and len(set(soles)) == 1 else None
    return dict(bases=bases,sole=sole,charges=charges,changes=changes,liability=ledger,groups=groups)


def kong_payments(actor, kind, tile, *, indicator):
    unit = 10 if indicator is not None and tile in jing_tiles(indicator) else 2 if kind == "angang" else 1
    return [unit*3 if i == actor else -unit for i in range(4)]


def match_results(scores):
    result = []
    for score in scores:
        rank = 1+sum(other>score for other in scores)
        tied = sum(other==score for other in scores)
        points = sum(5-place for place in range(rank,rank+tied))/tied
        result.append(dict(rank=rank,competition_points=points,score=score))
    return result
