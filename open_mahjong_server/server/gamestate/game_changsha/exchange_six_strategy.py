"""长沙换六张高性能罗伯特。所有推演均使用本家和公开信息。"""
from collections import Counter
from dataclasses import dataclass, replace
from functools import lru_cache
from itertools import combinations
from math import comb
import random

from ...game_calculation.changsha.changsha_hepai_check import _expand_meld
from ...game_calculation.changsha.exchange_six import (
    JIANG_TILES, TERMINALS, VALID_TILES, base_score, big_weight, evaluate, group_kong_wins, waiting_tiles,
)
from ..public.ai.guobiao_shanten import xiangting_yiban


TILES = tuple(sorted(VALID_TILES))
FAMILIES = tuple(tuple(tile for tile in TILES if tile // 10 == suit) for suit in (1, 2, 3))
TERMINALS = tuple(sorted(TERMINALS))
JIANG = tuple(sorted(JIANG_TILES))
CHOW = {"chi_left": (-2, -1), "chi_mid": (-1, 1), "chi_right": (1, 2)}
KONGS = {"angang", "gang", "jiagang", "buzhang", "changsha_blind_kong"}
DECLARATIONS = {
    "changsha_report_ready": (True, False), "changsha_open_hand": (False, True),
    "changsha_open_hand_ready": (True, True),
}


@dataclass(frozen=True, slots=True)
class Opponent:
    river: tuple
    melds: tuple
    revealed: tuple
    shown_hand: bool
    reported: bool
    blocked: bool
    forbidden: bool
    first_draw: bool

    @property
    def declaration_weight(self):
        return int(self.shown_hand) + int(self.reported)


@dataclass(frozen=True, slots=True)
class Observation:
    phase: str
    seat: int
    hand: tuple
    melds: tuple
    legal_cuts: tuple
    actions: tuple
    targets: tuple
    opponents: tuple
    wall_size: int
    own_river: tuple = ()
    forbidden: bool = False
    blocked: bool = False
    reported: bool = False
    shown: bool = False
    locked: tuple = ()
    lock_active: bool = False
    public_kong_tiles: tuple = ()
    public_kong_in_river: bool = False
    exchange_round: int = 0
    kong_draw_counts: tuple = (4,) * 36


@lru_cache(maxsize=16384)
def _distances(hand, melds):
    """距离只用于候选排序，听牌和胡牌由已有换六张规则确认。"""
    counts = Counter(hand)
    meld_tiles = tuple(t for meld in melds for t in _expand_meld(meld))
    required = 13 - 3 * len(melds)
    general = xiangting_yiban(counts, len(melds))
    special = 16
    for family in FAMILIES:
        suited = {tile: counts[tile] for tile in family if counts[tile]}
        if suited and all(tile in family for tile in meld_tiles):
            distance = xiangting_yiban(suited, len(melds))
            if not melds:
                distance = min(distance, 6 - sum(n // 2 for n in suited.values()))
            special = min(special, distance + 0.15)
    if not melds:
        special = min(special, 6 - sum(n // 2 for n in counts.values()) + 0.1)
        occupied_jiang = sum(counts[tile] > 0 for tile in JIANG)
        duplicate_jiang = any(counts[tile] > 1 for tile in JIANG)
        thirteen = sum(counts[tile] > 0 for tile in TERMINALS) + min(8, occupied_jiang + duplicate_jiang)
        special = min(special, 13 - thirteen + 0.3)
    if all(meld[0] in "kKgG" for meld in melds):
        triples = sorted(counts.values(), reverse=True)
        set_slots = 4 - len(melds)
        overlap = sum(min(3, n) for n in triples[:set_slots])
        overlap += min(2, triples[set_slots]) if len(triples) > set_slots else 0
        # 四副露时裸等任意单钓也属于全求人。
        special = min(special, required - overlap + 0.22)
    if len(melds) == 4 and all(meld[0] in "skg" for meld in melds):
        special = min(special, 0.0)
    for family in (JIANG, TERMINALS):
        if all(tile in family for tile in meld_tiles):
            special = min(special, required - sum(counts[tile] for tile in family) + 0.18)
    return general, special


@lru_cache(maxsize=8192)
def _wait_values(hand, melds, reported):
    # 直接复用核算器，覆盖所有特殊牌型和二五八将。
    return tuple((tile, big_weight(evaluate([*hand, tile], melds, reported_ready=reported)[1]))
                 for tile in sorted(waiting_tiles(list(hand), melds, reported_ready=reported)))


def _distance(hand, melds, forbidden=False):
    general, special = _distances(tuple(sorted(hand)), melds)
    return min(general + (0.55 if forbidden else 0), special)


def _remove(hand, *tiles):
    rest = list(hand)
    for tile in tiles:
        rest.remove(tile)
    return tuple(sorted(rest))


def _unknown(observation):
    seen = Counter(observation.hand + observation.own_river)
    for meld in observation.melds:
        seen.update(_expand_meld(meld))
    for other in observation.opponents:
        seen.update(other.river)
        seen.update(other.revealed)
        for meld in other.melds:
            seen.update(_expand_meld(meld))
    if not observation.public_kong_in_river:
        seen.update(observation.public_kong_tiles)
    return {tile: max(0, 4 - seen[tile]) for tile in TILES}


def _hit_chance(count, population, draws):
    draws = min(draws, population)
    if not count or draws <= 0:
        return 0.0
    return 1 - comb(population - count, draws) / comb(population, draws)


def _exchange_options(hand):
    """按实际花色分配张数，每种合法多重集只生成一次。"""
    groups = [tuple(tile for tile in hand if tile // 10 == suit) for suit in (1, 2, 3)]
    picks = [{amount: set(combinations(group, amount)) for amount in range(1, min(6, len(group)) + 1)}
             for group in groups]
    for family in picks:
        yield from family.get(6, ())
    for left, right in combinations(picks, 2):
        for amount in range(1, 6):
            for first in left.get(amount, ()):
                for second in right.get(6 - amount, ()):
                    yield first + second


def _sample_received(observation, unknown, samples=12):
    population = [tile for tile in TILES for _ in range(unknown[tile])]
    seed = random.Random(f"{observation.exchange_round}:{observation.seat}:{sorted(observation.hand)}")
    for index in range(samples):
        distance = (2, 2, 1, 3)[index % 4]  # 双骰的 18/36、9/36、9/36 边际权重。
        size = 14 if (observation.seat + distance) % 4 == 0 else 13
        source = sorted(seed.sample(population, size))
        counts = Counter(tile // 10 for tile in source)
        retained = max(counts, key=lambda suit: (counts[suit], -suit))
        outgoing = [tile for tile in source if tile // 10 != retained]
        if len(outgoing) < 6:
            allowed = set(sorted(counts, key=lambda suit: (-counts[suit], suit))[:2])
            outgoing = [tile for tile in source if tile // 10 in allowed]
        if index % 3 == 2:
            source_tiles = sorted(_exchange_options(source))
            yield seed.choice(source_tiles)
        else:
            yield tuple(outgoing[:6])


def choose_exchange(observation):
    hand = tuple(sorted(observation.hand))
    def retention(remaining):
        counts = Counter(remaining)
        quads = sum(value == 4 for value in counts.values())
        connection = sum(min(counts[tile], counts[tile + step])
                         for tile in counts for step in (1, 2) if tile % 10 + step <= 9)
        pairs = sum(value // 2 for value in counts.values())
        color = max(sum(counts[tile] for tile in family) for family in FAMILIES)
        return (1.65 * quads + 0.26 * connection + 0.38 * pairs + 0.28 * color
                - 1.4 * _distance(remaining, (), observation.forbidden))
    retained = {tiles: _remove(hand, *tiles) for tiles in _exchange_options(hand)}
    ranks = {tiles: retention(rest) for tiles, rest in retained.items()}
    ranked = sorted(retained, key=lambda tiles: (ranks[tiles], tiles), reverse=True)
    shortlist = ranked[:7]
    for suit in (1, 2, 3):
        choice = next((tiles for tiles in ranked if all(tile // 10 != suit for tile in tiles)), None)
        if choice is not None and choice not in shortlist:
            shortlist.append(choice)
    draws = tuple(_sample_received(observation, _unknown(observation)))

    def exchange_value(outgoing):
        value = 0.0
        for received in draws:
            future = tuple(sorted(retained[outgoing] + received))
            distance = _distance(future, (), observation.forbidden)
            quads = sum(n == 4 for n in Counter(future).values())
            ready_bonus = 0
            if distance < 1:
                if len(future) == 14 and evaluate(future, ())[0]:
                    ready_bonus = 4.5
                else:
                    cuts = (future,) if len(future) == 13 else (
                        _remove(future, tile) for tile in sorted(set(future)))
                    ready_bonus = max((min(2, 0.5 * len(_wait_values(rest, (), True)))
                                       for rest in cuts if _distance(rest, ()) < 1), default=0)
            value += ready_bonus + 1.1 * quads - 1.55 * max(0, distance)
        return value / len(draws) + 0.15 * ranks[outgoing]

    return list(max(shortlist, key=exchange_value))


def _reachable_pairs_distance(counts, unseen):
    missing = 7 - sum(count // 2 for count in counts.values())
    one_tile, two_tiles = 0, 0
    for tile in TILES:
        held = counts[tile]
        first_cost = 2 - held % 2
        for pair_index in range(2 - held // 2):
            if first_cost + 2 * pair_index > unseen[tile]:
                break
            if first_cost == 1 and pair_index == 0:
                one_tile += 1
            else:
                two_tiles += 1
    one = min(missing, one_tile)
    two = min(missing - one, two_tiles)
    return one + 2 * two - 1 if one + two == missing else 16


def _reachable_triplets_distance(counts, unseen, meld_count):
    slots = 4 - meld_count
    triples = sorted((max(0, 3 - counts[tile]), tile) for tile in TILES
                     if counts[tile] + unseen[tile] >= 3)
    if len(triples) < slots:
        return 16
    selected = {tile: cost for cost, tile in triples[:slots]}
    base_cost = sum(selected.values())
    next_cost = triples[slots][0] if len(triples) > slots else 16
    # 将牌与刻子目标不能复用同一牌值，否则需要五张相同的牌。
    return min((max(0, 2 - counts[tile]) + base_cost
                + (next_cost - selected[tile] if tile in selected else 0) - 1
                for tile in TILES if counts[tile] + unseen[tile] >= 2), default=16)


def _reachable_thirteen_distance(counts, unseen):
    if any(not (counts[tile] or unseen[tile]) for tile in TERMINALS):
        return 16
    available = [tile for tile in JIANG if counts[tile] or unseen[tile]]
    terminals_needed = sum(not counts[tile] for tile in TERMINALS)
    distinct_cost = (max(0, 8 - sum(counts[tile] > 0 for tile in available))
                     if len(available) >= 8 else 16)
    pair_cost = min((max(0, 2 - counts[pair]) + max(0, 6 - sum(
        counts[tile] > 0 for tile in available if tile != pair))
        for pair in available if counts[pair] + unseen[pair] >= 2 and len(available) >= 7), default=16)
    return terminals_needed + min(distinct_cost, pair_cost) - 1


@lru_cache(maxsize=4096)
def _suited_sets_fit(supply, slots):
    if not slots:
        return True
    if sum(supply) < 3 * slots:
        return False
    rank = next(index for index, count in enumerate(supply) if count)
    rest = list(supply)
    if supply[rank] >= 3:
        rest[rank] -= 3
        if _suited_sets_fit(tuple(rest), slots - 1):
            return True
        rest[rank] += 3
    if rank + 2 < len(supply) and supply[rank + 1] and supply[rank + 2]:
        sequence = supply[rank:rank + 3]
        reduced = supply[:rank] + tuple(count - 1 for count in sequence) + supply[rank + 3:]
        if _suited_sets_fit(reduced, slots - 1):
            return True
    # 最低一张只能是刻子或顺子的第一张。都不选时可以跳过这个牌值。
    rest[rank] = 0
    return _suited_sets_fit(tuple(rest), slots)


def _suited_win_fits(supply, meld_count):
    if not meld_count and sum(count // 2 for count in supply) >= 7:
        return True
    return any(_suited_sets_fit(supply[:rank] + (count - 2,) + supply[rank + 1:], 4 - meld_count)
               for rank, count in enumerate(supply) if count >= 2)


def _early_route_bonus(hand, melds, unseen):
    """用本家和公开见牌估计大胡路线的可达性，已听牌交给规则算分。"""
    counts = Counter(hand)
    fixed = tuple(tile for meld in melds for tile in _expand_meld(meld))
    meld_count = len(melds)
    required = 14 - 3 * meld_count
    routes = []
    for suit, family in enumerate(FAMILIES, 1):
        if any(tile // 10 != suit for tile in fixed):
            continue
        suited = {tile: counts[tile] for tile in family if counts[tile]}
        held = sum(suited.values())
        if held < max(2, required - 6):
            continue
        supply = tuple(counts[tile] + unseen[tile] for tile in family)
        if sum(supply) < required or not _suited_win_fits(supply, meld_count):
            continue
        distance = xiangting_yiban(suited, meld_count)
        if not melds:
            distance = min(distance, 6 - sum(count // 2 for count in suited.values()))
        routes.append((distance, 1.12))
    if not melds:
        routes.append((_reachable_pairs_distance(counts, unseen), 1.02))
        routes.append((_reachable_thirteen_distance(counts, unseen), 1.08))
    if all(meld[0] in "kKgG" for meld in melds):
        routes.append((_reachable_triplets_distance(counts, unseen, meld_count), 1.0))
    for family, weight in ((TERMINALS, 1.22), (JIANG, 1.02)):
        if all(tile in family for tile in fixed):
            held = sum(counts[tile] for tile in family)
            if held + sum(unseen[tile] for tile in family) >= required:
                routes.append((required - held - 1, weight))
    ordinary = _distances(hand, melds)[0]
    return 2.15 * max((weight * ((5 - max(0, distance)) / 5) ** 2
                       for distance, weight in routes if distance <= 4 and distance <= ordinary + 1), default=0)


class Decision:
    def __init__(self, observation):
        self.view = observation
        self.unknown = _unknown(observation)
        self.population = sum(self.unknown.values())
        self.draws = min(5, max(0, (observation.wall_size + 2) // 4))
        self.shape_cache = {}
        self.risk_cache = {}
        self.route_cache = {}
        self.use_early_routes = (
            observation.exchange_round > 0 and observation.wall_size >= 31 and len(observation.own_river) <= 5
            and not (observation.forbidden or observation.lock_active or observation.reported or observation.blocked)
            and observation.phase in ("hand", "claims", "claims_recheck")
        )

    def win_value(self, weight):
        # 以鸟前分为单位。按各付款人的公开声明分别计算自摸和接炮估值。
        payments = [base_score(weight + other.declaration_weight) for other in self.view.opponents]
        return sum(payments) * 0.58

    def value(self, hand, melds, reported, shown, *, exact=True):
        key = hand, melds, reported, shown, exact
        if key not in self.shape_cache:
            self.shape_cache[key] = self.hand_value(hand, melds, reported, shown, exact)
        return self.shape_cache[key]

    def hand_value(self, hand, melds, reported, shown, exact):
        view = self.view
        forbidden = view.forbidden and not (reported or shown)
        distance = _distance(hand, melds, forbidden)
        if view.blocked:
            return -14.0
        if distance < 1 or reported or view.lock_active:
            waits = _wait_values(hand, melds, reported)
            locked = dict(view.locked)
            if view.lock_active:
                waits = tuple((tile, locked[tile][0]) for tile, _ in waits if tile in locked)
            weighted = []
            declaration = int(reported) + int(shown)
            payer_weights = [other.declaration_weight for other in view.opponents]
            for tile, weight in waits:
                count = self.unknown[tile]
                if not count:
                    continue
                if weight or not forbidden:
                    weighted.append((count, self.win_value(weight + declaration)))
                else:
                    declared_payers = [base_score(payer) for payer in payer_weights if payer]
                    if declared_payers:
                        # 禁小胡自摸可由任一声明付款者放行，接炮仍只看实际放炮者。
                        weighted.append((count, self.win_value(declaration) * 0.62
                                         + sum(declared_payers) * 0.16))
            if weighted:
                live = sum(count for count, _ in weighted)
                chance = _hit_chance(live, self.population, self.draws)
                competing_rons = 0.65 * chance if not shown else 0.27 * chance
                mean_win = sum(count * value for count, value in weighted) / live
                return 7.7 + min(12, mean_win * (chance + competing_rons)) + 0.15 * min(live, 10)
            if view.lock_active:
                return -8.0
            distance = max(1.12, distance)

        quality = 6.3 - 2.65 * distance
        if exact and self.draws:
            improvements = 0
            for tile, count in self.unknown.items():
                if count and _distance(hand + (tile,), melds, forbidden) + 0.4 < distance:
                    improvements += count
            quality += min(2.0, improvements * 10 / max(1, self.population))
        if self.use_early_routes and not reported:
            key = hand, melds
            if key not in self.route_cache:
                self.route_cache[key] = _early_route_bonus(hand, melds, self.unknown)
            quality += self.route_cache[key]
        return quality

    def risk(self, tile, declaration=0, *, way=None, only_thirteen=False, blind=False):
        key = tile, declaration, way, only_thirteen, blind
        if key in self.risk_cache:
            return self.risk_cache[key]
        loss = 0.0
        for other in self.view.opponents:
            if other.blocked:
                continue
            if other.shown_hand and len(other.revealed) == 13 - 3 * len(other.melds):
                ways = [way] if way else []
                if other.first_draw:
                    ways.append("地胡")
                score, fans = evaluate([*other.revealed, tile], other.melds, ways,
                                       reported_ready=other.reported)
                if only_thirteen and not {"十三将", "无对十三将"}.intersection(fans):
                    continue
                if score:
                    weight = big_weight(fans) + other.declaration_weight + declaration + int(blind)
                    loss += base_score(weight) * 1.35
                continue
            # 暗手只用公开副露、牌河和牌墙粗估。长沙没有同张现物的立直规则。
            if only_thirteen and other.melds:
                continue
            meld_tiles = [value for meld in other.melds for value in _expand_meld(meld)]
            if way != "抢杠胡" and self.unknown[tile] == 0:
                # 顺子搭子仍可能在等最后一枚。未知邻张比同牌张数更有意义。
                copy_factor = 0.72
            else:
                copy_factor = 1
            mid_rank = tile % 10
            nearby = sum(self.unknown.get(tile + step, 0) for step in (-2, -1, 1, 2))
            likelihood = 0.006 + 0.002 * len(other.melds) + 0.00015 * max(0, 42 - self.view.wall_size)
            likelihood *= (2.8 if other.reported else 1) * (0.6 + 0.065 * nearby) * copy_factor
            if tile in other.river:
                likelihood *= 0.6
            if other.forbidden and not (declaration or other.reported or way or other.first_draw):
                likelihood *= 0.45
            if only_thirteen:
                likelihood *= 0.18 if tile in TERMINALS or tile in JIANG else 0
            if meld_tiles and len({value // 10 for value in meld_tiles}) == 1:
                likelihood *= 1.5 if tile // 10 == meld_tiles[0] // 10 else 0.85
            initial_weight = int(other.reported) + int(bool(way)) + int(blind)
            loss += likelihood * base_score(initial_weight + declaration) * (1.16 if 3 <= mid_rank <= 7 else 1)
        self.risk_cache[key] = loss
        return loss

    def cut(self, hand, melds, tiles, reported, shown):
        declaration = int(reported) + int(shown)
        rows = [(tile, _remove(hand, tile), self.risk(tile, declaration)) for tile in tiles]
        def estimate(row, exact):
            tile, rest, risk = row
            return (self.value(rest, melds, reported, shown, exact=exact) - risk,
                    tile == self.view.hand[-1], tile)
        rows.sort(key=lambda row: estimate(row, False), reverse=True)
        return max(estimate(row, True) for row in rows[:4])

    def declare(self):
        view = self.view
        def value(action):
            reported, shown = DECLARATIONS.get(action, (False, False))
            if len(view.hand) == 14:
                cuts = view.legal_cuts if reported else tuple(sorted(set(view.hand)))
                if not cuts:
                    return float("-inf")
                gain = self.cut(view.hand, view.melds, cuts, reported, shown)[0]
                if evaluate(view.hand, view.melds, ["天胡"], reported_ready=reported)[0]:
                    return 1000 + 10 * int(reported) + 10 * int(shown)
            else:
                gain = self.value(tuple(sorted(view.hand)), view.melds, reported, shown)
            # 声明后本家也会为别人的和牌多付。明牌还降低暗处接炮机会。
            commitment = 0.6 * (reported + shown) + 0.8 * shown
            if reported and gain < 7:
                commitment += 3
            if shown and not reported and view.forbidden and gain >= 7:
                commitment -= 0.65
            return gain - commitment
        return {"action_type": max(view.actions, key=value)}

    def continuation_hand(self, hand, melds, target):
        # 服务端按公开补牌顺序使用首张能保持原听口的牌。
        upgraded = f"k{target}" in melds
        for draw in self.view.public_kong_tiles:
            used = hand + (draw,)
            if upgraded and target in used:
                resulting = _remove(used, target)
                fixed = tuple(f"g{target}" if meld == f"k{target}" else meld for meld in melds)
            elif used.count(target) == 4:
                resulting = _remove(used, *([target] * 4))
                fixed = melds + (f"G{target}",)
            else:
                continue
            if any(not self.view.lock_active or wait in dict(self.view.locked)
                   for wait, _ in _wait_values(resulting, fixed, self.view.reported)):
                return used
        return None

    def kong(self, hand, melds, action, tile, claim):
        view = self.view
        upgrade = "k" + str(tile)
        if action == "jiagang" or not claim and upgrade in melds:
            rest = _remove(hand, tile)
            fixed = tuple("g" + str(tile) if meld == upgrade else meld for meld in melds)
        else:
            rest = _remove(hand, *([tile] * (3 if claim else 4)))
            fixed = melds + ((("g" if claim else "G") + str(tile)),)
        declaration = int(view.reported) + int(view.shown)
        formal = action != "buzhang"
        # 计算未来摸牌而不读取真正的骰子或牌墙。闷杠另有一张先摸的私牌。
        blind = action == "changsha_blind_kong"
        if not formal:
            gain = self.value(rest, fixed, view.reported, view.shown)
            return gain + (0.55 if not view.lock_active else 0.35) - (
                self.risk(tile, declaration) if upgrade in melds else 0)
        locks = dict(view.locked)
        blind_pool = [draw for draw in TILES if self.unknown[draw]] if blind else [None]
        weighted = 0.0
        for draw in blind_pool:
            after_hidden = tuple(sorted(rest + (draw,))) if blind else rest
            waits = {wait: locks[wait][0] if view.lock_active else weight for wait, weight in _wait_values(after_hidden, fixed, view.reported)
                     if not view.lock_active or wait in locks}
            value = self.value(after_hidden, fixed, view.reported, view.shown)
            rows = [(wait, self.unknown[wait] - int(wait == draw), weight + declaration)
                    for wait, weight in waits.items() if self.unknown[wait] > int(wait == draw)]
            population = self.population - int(blind)
            expected_draws = sum(view.kong_draw_counts) / len(view.kong_draw_counts)
            opponent_loss = (sum((count - int(other == draw))
                                 * self.risk(other, declaration, way="杠上炮", blind=blind)
                                 for other, count in self.unknown.items() if count and other not in waits)
                             / population if population else 0)
            if rows and population:
                hits = sum(count for _, count, _ in rows)
                # 对可能的批次张数分别算无放回命中概率，再估算同批双张命中的升番。
                chance = sum(_hit_chance(hits, population, count) for count in view.kong_draw_counts) / len(view.kong_draw_counts)
                single_pay = sum(count * self.win_value(weight + 1 + int(blind))
                                 for _, count, weight in rows) / hits
                gain = chance * single_pay
                if hits > 1 and expected_draws > 1:
                    gain += self.batch_bonus(rows, expected_draws, population, blind, after_hidden, fixed)
                value = (value * (1 - chance) + min(18, gain)
                         - (1 - chance) * expected_draws * opponent_loss)
            else:
                value -= expected_draws * opponent_loss
                if blind:
                    value -= 4.5
            weighted += value * (self.unknown[draw] if blind else 1)
        total = weighted / max(1, self.population if blind else 1)
        return total - self.risk(tile, declaration, way="抢杠胡", only_thirteen=not claim and upgrade not in melds) - 0.6

    def batch_bonus(self, rows, draws, population, blind, hand, melds):
        if population < 2:
            return 0.0
        groups = Counter()
        for tile, count, weight in rows:
            _, fans = evaluate([*hand, tile], melds, reported_ready=self.view.reported)
            if self.view.lock_active:
                fans = dict(self.view.locked)[tile][1]
            if self.view.reported:
                fans = [*fans, "报听"]
            if self.view.shown:
                fans = [*fans, "明牌"]
            group = group_kong_wins([(tile, fans)], "杠上开花")[0]
            groups[(tuple(group["patterns"]), weight)] += count
        # 二阶项覆盖两张命中：同型追加杠花权重，异型分别收分。
        factor = draws * (draws - 1) / (population * (population - 1))
        additional = 0.0
        for (patterns, weight), count in groups.items():
            additional += comb(count, 2) * (self.win_value(weight + 2 + int(blind))
                                            - self.win_value(weight + 1 + int(blind)))
        for index, ((_, weight), count) in enumerate(groups.items()):
            for (_, other_weight), other_count in list(groups.items())[index + 1:]:
                additional += count * other_count * min(self.win_value(weight + 1 + int(blind)),
                                                        self.win_value(other_weight + 1 + int(blind)))
        return additional * factor

    def act(self):
        view = self.view
        if view.phase == "declarations":
            return self.declare()
        if view.phase == "sea_bottom":
            locked = dict(view.locked)
            declaration = int(view.reported) + int(view.shown)
            waits = dict(_wait_values(tuple(sorted(view.hand)), view.melds, view.reported))
            value = 0
            for tile, count in self.unknown.items():
                if tile in waits and (not view.lock_active or tile in locked):
                    weight = locked[tile][0] if view.lock_active else waits[tile]
                    value += count * self.win_value(weight + declaration + 1)
                else:
                    value -= count * self.risk(tile, declaration, way="海底")
            return {"action_type": "sea_bottom" if value > 0 else "pass"}

        hand, melds = tuple(sorted(view.hand)), view.melds
        if view.legal_cuts:
            best, _, tile = self.cut(hand, melds, view.legal_cuts, view.reported, view.shown)
            selected = {"action_type": "cut", "TileId": tile}
        else:
            best = self.value(hand, melds, view.reported, view.shown)
            selected = {"action_type": "pass"}
        if view.blocked:
            return selected
        for action, targets in view.targets:
            for tile in targets:
                if action in CHOW or action == "peng":
                    needed = (tile, tile) if action == "peng" else tuple(tile + n for n in CHOW[action])
                    added = f"k{tile}" if action == "peng" else f"s{sorted((tile, *needed))[1]}"
                    rest = _remove(hand, *needed)
                    score = self.cut(rest, melds + (added,), tuple(sorted(set(rest))), view.reported, view.shown)[0]
                    score -= 0.55 if action == "peng" else 0.8
                elif action in KONGS:
                    use = hand
                    if view.phase == "kong_continue":
                        use = self.continuation_hand(hand, melds, tile)
                        if use is None:
                            continue
                    claim = view.phase in ("claims", "claims_recheck")
                    evaluator = self
                    if claim and action == "gang" and view.lock_active:
                        # 主线允许锁手后直杠改变听口，成功后由服务端重新锁定。
                        evaluator = Decision(replace(view, locked=(), lock_active=False))
                        evaluator.use_early_routes = False
                    score = evaluator.kong(use, melds, action, tile, claim)
                else:
                    continue
                if score > best:
                    best = score
                    selected = {"action_type": action, "target_tile": tile}
        return selected


def choose_action(observation):
    actions = observation.actions
    for action in actions:
        if action.startswith("hu_") or action in ("changsha_four_joy", "changsha_blind_reveal"):
            return {"action_type": action}
    if len(actions) == 1 and actions[0] != "cut":
        return {"action_type": actions[0]}
    return Decision(observation).act()
