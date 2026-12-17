"""四海麻将 3.3 标准版。番种检测与同类别面子分配。"""
from collections import Counter, defaultdict
from dataclasses import dataclass
from functools import lru_cache
from itertools import combinations, product

from .nanque.decompose import Meld, find_standard_decompositions, is_seven_pairs, is_thirteen_orphans, parse_melds
from .nanque.tiles import ALL_TILES, DRAGONS, WINDS, is_honor, is_simple, is_suited, is_terminal
from .standard_solver import standard_waiting_tiles

SUB_RULE = "new_chinese/four_seas"
FANS = {
    "五门齐": 20, "混一色": 30, "清一色": 60, "九莲明灯": 160, "字一色": 240, "九莲宝灯": 480,
    "平和": 5, "对对和": 30, "七对": 60, "连七对": 320, "大七星": 480, "杠七对": 80,
    "双杠七对": 160, "三杠七对": 320, "全不靠": 30, "七星不靠": 40, "组龙不靠": 60,
    "十三幺": 160, "筋不靠": 30,
    "断幺": 5, "混带幺": 30, "清带幺": 40, "混幺九": 80, "清幺九": 320,
    "混全带": 20, "清全带": 60, "全称": 120, "混全单": 20, "混全双": 30,
    "全单": 60, "全双": 80, "全筋": 120, "混全连": 20, "全连": 40,
    "一杠": 10, "双杠": 30, "三杠": 120, "四杠": 480,
    "番牌": 10, "小三元": 80, "大三元": 160, "三元对": 40,
    "小三风": 30, "大三风": 80, "三风对": 20, "四喜对": 80, "小四喜": 240, "大四喜": 320,
    "一般高": 10, "双般高": 80, "三同顺": 120, "四同顺": 480,
    "一般低": 5, "双般低": 60, "三步高": 60, "四步高": 160, "银梯": 240,
    "老少副": 5, "一条龙": 40, "连环龙": 120, "双龙会": 320, "连六": 5, "双连六": 40, "镜连六": 60,
    "连刻": 10, "小三连刻": 30, "三连刻": 80, "双连刻": 120, "四连刻": 240, "金梯": 320,
    "四归一": 10, "双四归": 80, "八归": 120, "十二归": 480,
    "连丁": 5, "双飞燕": 40, "双连丁": 40, "双边高": 60, "四连丁": 120,
    "玉琮": 160, "玉璧": 240, "王龙": 240, "大中华": 480,
    "喜相逢": 5, "三色同顺": 30, "双同刻": 10, "小三同刻": 30, "三同刻": 80,
    "镜同": 40, "镜同顺刻": 60, "镜同刻": 120, "花龙": 20, "三色连刻": 40,
    "海底捞月": 20, "河底摸鱼": 20, "人和": 60, "地和": 120, "天和": 160,
    "金鸡夺食": 20, "岭上开花": 20, "柳暗花明": 0,
}
INCLUDES = {
    "连七对": {"清一色", "全连"}, "大七星": {"字一色", "三元对", "四喜对", "三风对"},
    "混幺九": {"混全单"}, "清幺九": {"全单"}, "全双": {"断幺"},
    "四杠": {"对对和"}, "大四喜": {"对对和", "番牌"},
    "双般高": {"平和"}, "四同顺": {"平和"}, "双般低": {"平和"},
    "四步高": {"平和", "连六"}, "银梯": {"清一色", "平和", "连六"},
    "连环龙": {"平和"}, "双龙会": {"清一色", "平和", "双般高"},
    "双连六": {"平和"}, "镜连六": {"平和", "喜相逢", "镜同"},
    "双连刻": {"对对和"}, "四连刻": {"对对和"}, "金梯": {"清一色", "对对和", "全连"},
    "十二归": {"三连刻"}, "四连丁": {"连六", "连刻"}, "玉琮": {"一般高"},
    "玉璧": {"双四归", "连刻", "一般低", "连六"}, "王龙": {"清一色", "全连", "老少副"},
    "大中华": {"清一色", "一般高"}, "镜同": {"平和"}, "镜同刻": {"对对和"},
}
FAN_SERIES = {
    "A": {"五门齐", "混一色", "清一色", "九莲明灯", "字一色", "九莲宝灯"},
    "Ba": {"平和", "对对和"},
    "Bb": {"七对", "连七对", "大七星", "杠七对", "双杠七对", "三杠七对"},
    "Bc": {"全不靠", "七星不靠", "组龙不靠", "十三幺", "筋不靠"},
    "C1": {"断幺", "混带幺", "清带幺", "混幺九", "清幺九"},
    "C2": {"混全带", "清全带", "全称"},
    "C3": {"混全单", "混全双", "全单", "全双", "全筋"},
    "C4": {"混全连", "全连"},
    "D": {"一杠", "双杠", "三杠", "四杠"},
    "E1": {"番牌", "小三元", "大三元", "三元对"},
    "E2": {"小三风", "大三风", "三风对", "四喜对", "小四喜", "大四喜"},
    "F1": {"一般高", "双般高", "三同顺", "四同顺"},
    "F2": {"一般低", "双般低", "三步高", "四步高", "银梯"},
    "F3": {"老少副", "一条龙", "连环龙", "双龙会", "连六", "双连六", "镜连六"},
    "F4": {"连刻", "小三连刻", "三连刻", "双连刻", "四连刻", "金梯"},
    "F5": {"四归一", "双四归", "八归", "十二归"},
    "F6": {"连丁", "双飞燕", "双连丁", "双边高", "四连丁", "玉琮", "玉璧", "王龙", "大中华"},
    "G1": {"喜相逢", "三色同顺", "双同刻", "小三同刻", "三同刻", "镜同", "镜同顺刻", "镜同刻"},
    "G2": {"花龙", "三色连刻"},
    "H1": {"海底捞月", "河底摸鱼", "人和", "地和", "天和"},
    "H2": {"金鸡夺食", "岭上开花"},
}
SERIES_BY_FAN = {name: series for series, names in FAN_SERIES.items() for name in names}
OCCASIONAL_EXCEPTIONS = frozenset(("海底捞月", "河底摸鱼", "金鸡夺食", "岭上开花"))


@dataclass(frozen=True)
class Score:
    points: int
    raw_points: int
    fans: tuple[str, ...]


def _special_shape(tiles):
    if len(tiles) != 14:
        return None
    if is_thirteen_orphans(tiles):
        return "十三幺"
    if len(set(tiles)) != 14:
        return None
    classes = [{(t % 10 - 1) % 3 for t in tiles if t // 10 == suit} for suit in (1, 2, 3)]
    if not all(len(values) == 1 for values in classes):
        return None
    residues = {next(iter(values)) for values in classes}
    if len(residues) == 1:
        return "筋不靠"
    if len(residues) == 3:
        return {5: "组龙不靠", 7: "七星不靠"}.get(sum(map(is_honor, tiles)), "全不靠")
    return None


@lru_cache(maxsize=8192)
def _waits(hand, codes):
    melds = parse_melds(codes)
    if len(hand) != 13 - 3 * len(melds):
        return frozenset()
    owned = Counter(hand)
    owned.update(t for meld in melds for t in meld.tiles)
    waits = standard_waiting_tiles(hand, allow_fifth_copy=False)
    if not melds:
        odds = [tile for tile, count in owned.items() if count % 2]
        if len(odds) == 1:
            waits.add(odds[0])
        waits.update(tile for tile in ALL_TILES if owned[tile] < 4 and _special_shape(hand + (tile,)))
    return frozenset(tile for tile in waits if owned[tile] < 4)


def waiting_tiles(hand, codes=()):
    return _waits(tuple(sorted(hand)), tuple(codes))


def _sequence_patterns(units, add):
    numbered = tuple((i, u, u.head // 10, u.head % 10) for i, u in enumerate(units) if is_suited(u.head))
    tong, steps, sixes, successive, returns, dings, mixed = ([] for _ in range(7))
    for a, b in combinations(numbered, 2):
        i, u, suit, n = a
        j, v, other, m = b
        indexes = (i, j)
        ranks = sorted((n, m))
        if suit != other:
            if n == m and u.kind == v.kind == "sequence":
                add("G1", "喜相逢", indexes)
                mixed.append((indexes, frozenset((suit, other)), "sequence"))
            if n == m and u.is_triplet_like and v.is_triplet_like:
                add("G1", "双同刻", indexes)
                mixed.append((indexes, frozenset((suit, other)), "triplet"))
            continue
        if u.kind == v.kind == "sequence":
            if n == m:
                add("F1", "一般高", indexes)
                tong.append(indexes)
            if ranks[1] - ranks[0] == 1:
                add("F2", "一般低", indexes)
                steps.append(indexes)
            if ranks[1] - ranks[0] == 3:
                add("F3", "连六", indexes)
                sixes.append((indexes, suit, ranks[0]))
            if ranks == [1, 7]:
                add("F3", "老少副", indexes)
        if u.is_triplet_like and v.is_triplet_like and ranks[1] - ranks[0] == 1:
            add("F4", "连刻", indexes)
            successive.append(indexes)
        for seq, pung in ((a, b), (b, a)):
            si, run, _, start = seq
            pi, trip, _, rank = pung
            if run.kind != "sequence" or not trip.is_triplet_like:
                continue
            if trip.kind == "triplet" and start <= rank <= start + 2:
                add("F5", "四归一", indexes)
                returns.append((si, pi))
            if rank == start + 3 or rank == start - 1:
                add("F6", "连丁", indexes)
                dings.append((si, pi, suit, start, rank))

    for group, name, pairs in (("F1", "双般高", tong), ("F2", "双般低", steps),
                                ("F4", "双连刻", successive), ("F5", "双四归", returns)):
        for left, right in combinations(pairs, 2):
            if not set(left).intersection(right):
                add(group, name, left + right)
    for (left, suit, n), (right, other, m) in combinations(sixes, 2):
        if not set(left).intersection(right):
            add("F3", "镜连六" if suit != other and n == m else "双连六", left + right)
    for (left, suits, kind), (right, others, other_kind) in combinations(mixed, 2):
        if suits == others and not set(left).intersection(right):
            name = "镜同顺刻" if kind != other_kind else "镜同" if kind == "sequence" else "镜同刻"
            add("G1", name, left + right)

    for group in (3, 4):
        for parts in combinations(numbered, group):
            idx, melds, suits, ranks = zip(*parts)
            ranks = sorted(ranks)
            first = ranks[0]
            same_suit = len(set(suits)) == 1
            seq = all(m.kind == "sequence" for m in melds)
            pungs = all(m.is_triplet_like for m in melds)
            if same_suit and seq:
                if len(set(ranks)) == 1:
                    add("F1", "三同顺" if group == 3 else "四同顺", idx)
                if ranks == list(range(first, first + group)):
                    add("F2", "三步高" if group == 3 else "四步高", idx)
                    if group == 4:
                        for i, pair, suit, n in numbered:
                            if pair.kind == "pair" and suit == suits[0] and n in (first - 1, first + 6):
                                add("F2", "银梯", idx + (i,))
                if ranks == [1, 4, 7]:
                    add("F3", "一条龙", idx)
                if ranks == [1, 3, 5, 7]:
                    add("F3", "连环龙", idx)
                if ranks == [1, 1, 7, 7]:
                    for i, pair, suit, n in numbered:
                        if pair.kind == "pair" and suit == suits[0] and n == 5:
                            add("F3", "双龙会", idx + (i,))
            if same_suit and pungs and ranks == list(range(first, first + group)):
                add("F4", "三连刻" if group == 3 else "四连刻", idx)
                if group == 4:
                    for i, pair, suit, n in numbered:
                        if pair.kind == "pair" and suit == suits[0] and n in (first - 1, first + 4):
                            add("F4", "金梯", idx + (i,))
            if group == 3:
                if same_suit and sum(m.kind == "pair" for m in melds) == 1 and all(
                        m.kind == "pair" or m.is_triplet_like for m in melds) and ranks == list(range(first, first + 3)):
                    if max(m.head for m in melds if m.is_triplet_like) - min(m.head for m in melds if m.is_triplet_like) == 1:
                        add("F4", "小三连刻", idx)
                if len(set(suits)) == 3:
                    if len(set(ranks)) == 1:
                        if seq or pungs:
                            add("G1", "三色同顺" if seq else "三同刻", idx)
                        if sum(m.is_triplet_like for m in melds) == 2 and any(m.kind == "pair" for m in melds):
                            add("G1", "小三同刻", idx)
                    if seq and ranks == [1, 4, 7]:
                        add("G2", "花龙", idx)
                    if pungs and ranks == list(range(first, first + 3)):
                        add("G2", "三色连刻", idx)

    by_run = defaultdict(list)
    for run, pung in returns:
        by_run[run].append(pung)
    for run, pungs in by_run.items():
        for linked in combinations(pungs, 2):
            add("F5", "八归", (run, *linked))
        if len(pungs) == 3:
            add("F5", "十二归", (run, *pungs))
    for (s1, p1, suit, r1, k1), (s2, p2, other, r2, k2) in combinations(dings, 2):
        indexes = (s1, p1, s2, p2)
        if suit == other and p1 == p2 and s1 != s2 and (r1 - k1) * (r2 - k2) < 0:
            add("F6", "双飞燕", (s1, p1, s2))
        if suit == other and s1 == s2 and p1 != p2:
            add("F6", "双边高", (p1, s1, p2))
        if len(set(indexes)) != 4:
            continue
        add("F6", "双连丁", indexes)
        if suit != other:
            continue
        low = sorted((r1, k1, r2, k2))
        occupied = sorted([*range(r1, r1 + 3), k1, *range(r2, r2 + 3), k2])
        if occupied == list(range(low[0], low[0] + 8)):
            add("F6", "四连丁", indexes)
        if k1 < r1:
            r1, k1, r2, k2 = r2, k2, r1, k1
        if k1 == r1 + 3 and k2 == r2 - 1:
            shift = k2 - r1
            if shift == -1:
                add("F6", "玉琮", indexes)
                for i, pair, ps, rank in numbered:
                    if pair.kind == "pair" and ps == suit and rank == r1 + 1:
                        add("F6", "大中华", indexes + (i,))
            elif shift in (0, 1, 2):
                add("F6", "玉璧", indexes)

    for suit in range(1, 4):
        suited = tuple((i, unit, unit.head % 10) for i, unit in enumerate(units)
                       if is_suited(unit.head) and unit.head // 10 == suit)
        sequences = {rank: [i for i, unit, start in suited if unit.kind == "sequence" and start == rank]
                     for rank in range(1, 10)}
        triplets = {rank: [i for i, unit, start in suited if unit.is_triplet_like and start == rank]
                    for rank in range(1, 10)}
        for pair_index, pair in enumerate(units):
            if pair.kind != "pair" or pair.head // 10 != suit or pair.head % 10 != 5:
                continue
            for first in sequences[1]:
                for left in triplets[4]:
                    for right in triplets[6]:
                        for last in sequences[7]:
                            add("F6", "王龙", (first, left, pair_index, right, last))
            for first in triplets[1]:
                for left in sequences[2]:
                    for right in sequences[6]:
                        for last in triplets[9]:
                            add("F6", "王龙", (first, left, pair_index, right, last))


def _score_form(units, physical, melds, seat_wind, circumstances, shape=None):
    groups = defaultdict(set)
    all_mask = (1 << len(units)) - 1 or 1

    def add(category, name, indexes=None):
        mask = all_mask if indexes is None else sum(1 << i for i in indexes)
        groups[category].add((name, mask))

    suits = {tile // 10 for tile in physical if is_suited(tile)}
    honors = set(physical) & set(WINDS + DRAGONS)
    if not suits:
        add("A", "字一色")
    if len(suits) == 1:
        counts = Counter(tile % 10 for tile in physical)
        straight = sorted(counts.elements())
        gates = len(straight) == 14 and counts[1] >= 3 and counts[9] >= 3 and len(counts) == 9
        if not honors and gates:
            add("A", "九莲宝灯" if all(m.concealed for m in melds) else "九莲明灯")
        else:
            add("A", "混一色" if honors else "清一色")
        if not honors and ''.join(map(str, straight)) in ("12344455666789", "11123455678999"):
            add("F6", "王龙")
    if len(suits) == 3 and honors.intersection(WINDS) and honors.intersection(DRAGONS):
        add("A", "五门齐")
    if all(is_simple(t) for t in physical):
        add("C1", "断幺")
    if shape:
        add("B", shape)
    else:
        pairs = tuple((i, u) for i, u in enumerate(units) if u.kind == "pair")
        pungs = tuple((i, u) for i, u in enumerate(units) if u.is_triplet_like)
        if len(pairs) == 7:
            ranks = sorted(u.head % 10 for _, u in pairs)
            quads = sum(n == 4 for n in Counter(physical).values())
            name = ("大七星" if honors == set(WINDS + DRAGONS) else
                    "连七对" if len(suits) == 1 and not honors and ranks == list(range(ranks[0], ranks[0] + 7)) else
                    ("七对", "杠七对", "双杠七对", "三杠七对")[quads])
            add("B", name)
            winds = honors.intersection(WINDS)
            if len(winds) >= 3:
                add("E2", "四喜对" if len(winds) == 4 else "三风对")
            if honors.issuperset(DRAGONS):
                add("E1", "三元对")
        else:
            pair = pairs[0][1]
            if len(pungs) == 4:
                add("B", "对对和")
            if all(u.kind == "sequence" for u in units if u.kind != "pair"):
                add("B", "平和")
            kongs = sum(u.kind == "kong" for u in melds)
            if kongs:
                add("D", ("一杠", "双杠", "三杠", "四杠")[kongs - 1])
            dragons = tuple(i for i, u in pungs if u.head in DRAGONS)
            winds = tuple(i for i, u in pungs if u.head in WINDS)
            for i, u in pungs:
                if u.head == seat_wind or u.head in DRAGONS:
                    add("E1", "番牌", (i,))
            if len(dragons) == 3:
                add("E1", "大三元", dragons)
            elif len(dragons) == 2 and pair.head in DRAGONS:
                add("E1", "小三元", dragons + (pairs[0][0],))
            if len(winds) >= 3:
                add("E2", "大四喜" if len(winds) == 4 else "小四喜" if pair.head in WINDS else "大三风")
            elif len(winds) == 2 and pair.head in WINDS:
                add("E2", "小三风")
            _sequence_patterns(units, add)

        if all(any(is_terminal(tile) or is_honor(tile) for tile in unit.tiles) for unit in units):
            add("C1", "混带幺" if honors else "清带幺")
        if all(any(is_terminal(tile) for tile in unit.tiles) for unit in units):
            add("C1", "清带幺")
        if all(is_terminal(tile) or is_honor(tile) for tile in physical):
            add("C1", "混幺九" if honors else "清幺九")
        if all(is_terminal(tile) for tile in physical):
            add("C1", "清幺九")

        if suits:
            numbered = [u for u in units if is_suited(u.head)]
            rank_sets = [set(t % 10 for t in u.tiles) for u in numbered]
            if set.intersection(*rank_sets):
                centers = {u.head % 10 + int(u.kind == "sequence") for u in numbered}
                add("C2", "混全带" if honors else "全称" if len(centers) == 1 else "清全带")
            ranks = {t % 10 for t in physical if is_suited(t)}
            if all(n % 2 for n in ranks):
                add("C3", "混全单" if honors else "全单")
            if all(n % 2 == 0 for n in ranks):
                add("C3", "混全双" if honors else "全双")
            if not honors and len({n % 3 for n in ranks}) == 1:
                add("C3", "全筋")
            continuous = sorted(n for unit_ranks in rank_sets for n in unit_ranks)
            if len(numbered) >= 2 and continuous == list(range(continuous[0], continuous[-1] + 1)):
                add("C4", "混全连" if honors else "全连")

    for name in circumstances:
        add("H2" if name in ("金鸡夺食", "岭上开花") else "H1", name)
    return _select_fans(groups)


def _select_fans(groups):
    def options_for_group(group):
        options = [()]
        for name, mask in sorted(group):
            options += [previous + ((name, mask),) for previous in options
                        if all(not (mask & used) for _, used in previous)]
        return {tuple(sorted(name for name, _ in option)) for option in options}

    # Track included fans across categories while composing independent groups.
    # Fixed categories without exclusions need only their maximum.
    relevant = set(INCLUDES).union(*INCLUDES.values())
    choices = []
    fixed = ()
    for group in groups.values():
        by_interaction = {}
        for option in options_for_group(group):
            key = tuple(name for name in option if name in relevant)
            value = sum(FANS[name] for name in option)
            if key not in by_interaction or value > by_interaction[key][0]:
                by_interaction[key] = value, option
        options = tuple(option for _, option in by_interaction.values())
        if len(options) == 1:
            fixed += options[0]
        else:
            choices.append(options)
    best = Score(0, 0, ())
    for selected in product(*choices):
        names = fixed + tuple(name for option in selected for name in option)
        excluded = set().union(*(INCLUDES.get(name, ()) for name in names))
        for included in tuple(excluded):
            series = SERIES_BY_FAN[included]
            excluded.update(name for name in FAN_SERIES[series] if FANS[name] < FANS[included])
        counted = tuple(sorted((name for name in names if name not in excluded), key=lambda n: (-FANS[n], n)))
        raw = sum(FANS[name] for name in counted)
        yakuman = [FANS[name] for name in counted if FANS[name] > 200]
        points = max(yakuman) if yakuman else min(raw, 200)
        if (points, raw) > (best.points, best.raw_points):
            best = Score(points, raw, counted)
    return best


def score(hand, meld_codes=(), *, seat_wind=41, circumstances=()):
    if any(t not in ALL_TILES for t in hand) or any(n > 4 for n in Counter(hand).values()):
        return None
    melds = parse_melds(meld_codes)
    physical = tuple(hand) + tuple(t for m in melds for t in m.tiles)
    if any(n > 4 for n in Counter(physical).values()):
        return None
    forms = [split.all_units for split in find_standard_decompositions(hand, melds, allow_quad_split=True)]
    if not melds and is_seven_pairs(hand):
        forms.append(tuple(Meld("pair", (t, t)) for t, n in Counter(hand).items() for _ in range(n // 2)))
    results = [_score_form(units, physical, melds, seat_wind, circumstances) for units in forms]
    shape = _special_shape(tuple(hand)) if not melds else None
    if shape:
        results.append(_score_form((), physical, melds, seat_wind, circumstances, shape=shape))
    return max(results, key=lambda result: (result.points, result.raw_points), default=None)


def points_for_claim(quote, *, self_draw=False, high=False, buried=False):
    if quote is None:
        return None
    points = (quote.points + 1) // 2 if buried else quote.points
    minimum = (20 if self_draw else 40) if high else (10 if self_draw else 20)
    if points >= minimum or (high and OCCASIONAL_EXCEPTIONS.intersection(quote.fans)):
        return points
    return None


def self_draw_payments(winner, points):
    return [6 * points if seat == winner else -2 * points for seat in range(4)]


def ron_payments(payer, claims):
    """Allocate claim increments in order from the discarder's next seat."""
    if not claims:
        return {}
    top = max(claims.values())
    other_payers = set(range(4)) - set(claims) - {payer}
    portions = {}
    prior = 0
    for winner in sorted(claims, key=lambda seat: (seat - payer) % 4):
        points = max(claims[winner], prior)
        share = min(points, 50) - min(prior, 50)
        deltas = [0] * 4
        for seat in other_payers:
            deltas[seat] = -share
        deltas[winner] = 4 * (points - prior)
        deltas[payer] = -deltas[winner] + len(other_payers) * share
        portions[winner] = deltas
        prior = points
    assert prior == top
    return portions
