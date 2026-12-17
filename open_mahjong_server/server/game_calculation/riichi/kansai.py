"""关西三人麻将。牌形只用牌种，计宝牌和祝仪始终用实牌。"""
from collections import Counter
from functools import lru_cache

from .washizu_tiles import normalize as face

RULE = 'riichi/kansai'
ROOM = dict(game_round=2, starting_score=35000, red_dora=True, allow_kuikae=False,
            open_xiru=True, open_tobi=True, hepai_way='multi_ron', hepai_limit=1, open_cuohe=False)
FACES = (11, 19, *range(21, 30), *range(31, 40), *range(41, 48))
ORPHANS = frozenset(t for t in FACES if t >= 41 or t % 10 in (1, 9))
GREEN = {32, 33, 34, 36, 38, 46}
COLORS = {'blue': 7000, 'gold': 8000}


def fixed_config(raw, options, presets):
    extra = set(raw) - options.keys() - {'kansai_color', 'kansai_tile'}
    if extra:
        raise ValueError('未知关西三人麻将配置：' + ', '.join(sorted(extra)))
    color = raw.get('kansai_color', 'blue')
    tile = raw.get('kansai_tile', 33)
    if not isinstance(color, str) or color not in COLORS or type(tile) is not int or tile not in FACES:
        raise ValueError('彩牌必须为蓝牌或金牌，且为关西三人麻将使用的牌种')
    config = next(p['values'] for p in presets if p['id'] == 'sanma_majsoul')
    return dict(config, kansai_color=color, kansai_tile=tile, double_yakuman=False,
                kan_dora_timing='immediate', riichi_min_live_tiles=1, furiten_clear='discard',
                kyuushu_abort=False, agari_yame=False, tenpai_yame=False,
                tie_break='shared', end_deposits='shared', return_score=40000, rank_points='none',
                pao_suukantsu=True, pao_daiminkan_rinshan=True)


def make_tiles(config):
    tiles = [t for t in FACES for _ in range(4)]
    for t in (25, 25, 35, 35):
        tiles[tiles.index(t)] = t // 10 * 100 + 5
    t = config.get('kansai_tile', 33)
    tiles[tiles.index(t)] = COLORS[config.get('kansai_color', 'blue')] + t
    return tiles


def successor(t):
    t = face(t)
    return {11: 19, 19: 11, 29: 21, 39: 31, 44: 41, 47: 45}.get(t, t + 1)


@lru_cache(maxsize=32768)
def _groups(sorted_hand):
    if not sorted_hand:
        return ((),)
    t = sorted_hand[0]
    result = []
    if sorted_hand[2] == t:
        result.extend((('p', t),) + rest for rest in _groups(sorted_hand[3:]))
    if t < 40 and t % 10 <= 7 and t + 1 in sorted_hand and t + 2 in sorted_hand:
        tail = list(sorted_hand[1:])
        tail.remove(t + 1)
        tail.remove(t + 2)
        result.extend((('s', t),) + rest for rest in _groups(tuple(tail)))
    return tuple(result)


def shapes(hand):
    counts = Counter(hand)
    if len(hand) == 14:
        if set(counts) == ORPHANS:
            yield 'orphans', 0, ()
        if all(n % 2 == 0 for n in counts.values()):
            yield 'pairs', 0, ()
    for pair, n in counts.items():
        if n < 2:
            continue
        tail = list(hand)
        tail.remove(pair)
        tail.remove(pair)
        for groups in _groups(tuple(sorted(tail))):
            yield 'normal', pair, groups


@lru_cache(maxsize=16384)
def _waits(hand):
    if len(hand) not in (1, 4, 7, 10, 13):
        return frozenset()
    # A draw must repair the tile count modulo three in its suit, except for special hands.
    pairs = len(hand) == 13 and sum(n % 2 for n in Counter(hand).values()) == 1
    orphans = len(hand) == 13 and set(hand) <= ORPHANS
    suits = Counter(t // 10 for t in hand)
    return frozenset(t for t in FACES if hand.count(t) < 4
                     and (pairs or orphans or suits[t // 10] % 3)
                     and next(shapes(hand + (t,)), None))


def waits(hand):
    return set(_waits(tuple(sorted(map(face, hand)))))


def base(han, fu, yakuman=0):
    if yakuman:
        return 8000 * yakuman
    if han >= 14:
        return 8000
    if han >= 11:
        return 6000
    if han >= 8:
        return 4000
    if han >= 6:
        return 3000
    return 2000 if han == 5 else min(2000, fu << (han + 2))


def thousand(n):
    return (n + 999) // 1000 * 1000


def _result(ordinary, limits, fu, physical, closed, ctx):
    counts = Counter(map(face, physical))
    riichi = ctx.get('is_riichi') or ctx.get('is_daburu_riichi')
    ura = (list(ctx.get('ura_dora_indicators', [])) + list(ctx.get('ura_kan_dora_indicators', []))) if riichi else []
    bonuses = {
        '宝牌': sum(counts[successor(i)] for i in ctx.get('dora_indicators', [])),
        '北宝牌': counts[44],
        '赤宝牌': sum(t in (205, 305) for t in physical),
        '蓝宝牌': sum(t // 1000 == 7 for t in physical),
        '金宝牌': sum(t // 1000 == 8 for t in physical),
        '里宝牌': sum(counts[successor(i)] for i in ura),
    }
    chips = bonuses['蓝宝牌'] + 2 * bonuses['金宝牌']
    if closed:
        chips += bonuses['赤宝牌'] + bonuses['里宝牌'] + int(bool(riichi and ctx.get('is_ippatsu')))
    limit = len(limits)
    yaku_han = 13 * limit if limit else sum(ordinary.values())
    han = yaku_han if limit else yaku_han + sum(bonuses.values())
    names = limits or list(ordinary) + [f'{name}*{n}' for name, n in bonuses.items() if n]
    b = base(han, fu, limit)
    dealer = ctx.get('player_wind', 0) == 0
    tsumo = ctx.get('is_tsumo')
    main = thousand(2 * b) + 1000 if tsumo else thousand((6 if dealer else 4) * b)
    additional = (main if dealer else thousand(b) + 1000) if tsumo else 0
    return dict(is_valid=True, han=han, fu=0 if limit else fu, yaku=names, yaku_han=yaku_han,
                standard_ron_score=thousand(4 * b), cost=dict(main=main, additional=additional),
                score=main + additional, aka_count=bonuses['赤宝牌'], yakuman=limit, chips=chips,
                bonus_counts=bonuses, error=None)


def score(hand, melds, masks, win, ctx, *, immediate=False):
    """Compare every decomposition and every possible winning group by actual payment."""
    invalid = dict(is_valid=False, han=0, fu=0, yaku=[], score=0, error='不成和或无役')
    tiles = list(hand)
    calls = []
    for i, meld in enumerate(melds):
        kind, t = meld[0], int(meld[1:])
        if kind not in 'kgG':
            return invalid
        calls.append((kind, t))
        tiles.extend(masks[i][1::2] if masks and i < len(masks) else [t] * (3 if kind == 'k' else 4))
    all_faces = list(map(face, tiles))
    if (len(hand) + 3 * len(calls) != (13 if immediate else 14)
            or set(all_faces) - set(FACES) or max(Counter(all_faces).values()) > 4):
        return invalid
    tiles.extend(ctx.get('nuki_tiles', [44] * ctx.get('nuki_count', 0)))
    closed = all(kind == 'G' for kind, _ in calls)
    tsumo = ctx.get('is_tsumo', False)
    concealed = list(map(face, hand))
    if not immediate and win not in hand:
        return invalid
    wait = face(win)
    kinds = set(all_faces)
    suits = {t // 10 for t in kinds if t < 40}
    honors = any(t >= 41 for t in kinds)
    seat, wind = ctx.get('player_wind', 0), ctx.get('round_wind', 0)
    kans = sum(k in 'gG' for k, _ in calls)
    common, limits = {}, []
    if closed:
        if ctx.get('is_daburu_riichi'):
            common['双立直'] = 2
        elif ctx.get('is_riichi'):
            common['立直'] = 1
        if common and ctx.get('is_ippatsu'):
            common['一发'] = 1
        if ctx.get('is_renhou'):
            common['人和'] = 8
        if tsumo:
            common['门前清自摸和'] = 1
    for flag, name in [('is_rinshan', '岭上开花'), ('is_chankan', '枪杠'),
                       ('is_haitei', '海底捞月'), ('is_houtei', '河底捞鱼')]:
        if ctx.get(flag):
            common[name] = 1
    if not kinds & ORPHANS:
        common['断幺九'] = 1
    if kinds <= ORPHANS and honors and suits:
        common['混老头'] = 2
    suffix = '（门清）' if closed else '（食下）'
    if len(suits) == 1:
        common[('混一色' if honors else '清一色') + suffix] = (3 if honors else 6) - int(not closed)
    if ctx.get('is_tenhou'):
        limits.append('天和')
    if ctx.get('is_chiihou'):
        limits.append('地和')
    if not suits:
        limits.append('字一色')
    if kinds <= GREEN:
        limits.append('绿一色')
    if not honors and kinds <= ORPHANS:
        limits.append('清老头')
    if not calls and not honors and len(suits) == 1:
        ranks = Counter(t % 10 for t in concealed)
        if all(ranks[r] >= (3 if r in (1, 9) else 1) for r in range(1, 10)):
            limits.append('九莲宝灯')
    if kans == 4:
        limits.append('四杠子')
    best = invalid
    for mode, pair, groups in ([('instant', 0, ())] if immediate and kans == 4 else shapes(concealed)):
        targets = [i for i, (k, t) in enumerate(groups) if wait == t or k == 's' and t < wait <= t + 2]
        if pair == wait or mode != 'normal':
            targets.append(-1)
        for target in targets:
            y, yak = dict(common), list(limits)
            fu = 30
            if mode == 'orphans':
                yak.append('国士无双')
            elif mode == 'pairs':
                y['七对子'] = 2
                if kinds <= set(range(22, 29)):
                    yak.append('大车轮')
                if kinds <= set(range(32, 39)):
                    yak.append('大竹林')
            else:
                sets = list(groups) + calls
                runs = Counter(t for k, t in sets if k == 's')
                triplets = {t for k, t in sets if k != 's'}
                dragons = triplets & {45, 46, 47}
                winds = triplets & {41, 42, 43, 44}
                if len(dragons) == 3:
                    yak.append('大三元')
                if len(winds) == 4:
                    yak.append('大四喜')
                elif len(winds) == 3 and 41 <= pair <= 44:
                    yak.append('小四喜')
                if len(dragons) == 2 and pair >= 45:
                    y['小三元'] = 2
                for t in sorted(dragons):
                    y['役牌·' + '白发中'[t - 45]] = 1
                for index, prefix in ((seat, '自风·'), (wind, '场风·')):
                    if index < 3 and 41 + index in triplets:
                        y[prefix + '东南西'[index]] = 1
                if not runs:
                    y['对对和'] = 2
                if kans == 3:
                    y['三杠子'] = 2
                if any({10 + i, 20 + i, 30 + i} <= triplets for i in (1, 9)):
                    y['三色同刻'] = 2
                if any({i + 1, i + 4, i + 7} <= runs.keys() for i in (20, 30)):
                    y['一气通贯' + suffix] = 2 if closed else 1
                if runs and pair in ORPHANS and triplets <= ORPHANS and all(t % 10 in (1, 7) for t in runs):
                    y[('混全带幺九' if honors else '纯全带幺九') + suffix] = (2 if honors else 3) - int(not closed)
                repeated = sum(n // 2 for n in runs.values())
                if closed and repeated:
                    y['二杯口' if repeated == 2 else '一杯口'] = 3 if repeated == 2 else 1
                pair_fu = 2 * ((pair >= 45) + (pair == seat + 41) + (pair == wind + 41))
                narrow = target == -1
                if target >= 0 and groups[target][0] == 's':
                    start = groups[target][1]
                    narrow = wait == start + 1 or (start % 10 == 1 and wait == start + 2) or (start % 10 == 7 and wait == start)
                dark = 0
                fu = 20 + (2 if tsumo else 10 if closed else 0) + pair_fu + 2 * narrow
                for i, (k, t) in enumerate(sets):
                    if k == 's':
                        continue
                    hidden = k == 'G' or k == 'p' and (tsumo or target != i)
                    dark += hidden
                    fu += 2 * (2 if hidden else 1) * (2 if t in ORPHANS else 1) * (4 if k in 'gG' else 1)
                if dark == 4 and not immediate:
                    yak.append('四暗刻')
                if dark == 3:
                    y['三暗刻'] = 2
                if closed and not triplets and not pair_fu and not narrow:
                    y['平和'] = 1
                    y.pop('门前清自摸和', None)
                    fu = 30
                fu = max(30, (fu + 9) // 10 * 10)
            if not y and not yak:
                continue
            r = _result(y, yak, fu, tiles, closed, ctx)
            if (r['score'], r['yakuman'], r['han'], r['fu']) > (best['score'], best.get('yakuman', 0), best['han'], best['fu']):
                best = r
    return best
