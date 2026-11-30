"""长沙高性能罗伯特。搜索仅接收本家可观察的局面，两个子规则共用搜索和攻守估值。"""
from collections import Counter
from dataclasses import dataclass, replace
from functools import lru_cache
from itertools import combinations
from math import comb, log2
from random import Random

from ...game_calculation.changsha.changsha_hepai_check import (
    Changsha_Hepai_Check, _expand_meld, changsha_base_from_fans,
)
from ...game_calculation.changsha.changsha_tingpai_check import Changsha_Tingpai_Check
from ...game_calculation.changsha import exchange_six as six
from . import bot, exchange_six_bot
from .action_check import DISCARD_BUZHANG

TILES = tuple(sorted(six.VALID_TILES))
CLASSIC_WINS = Changsha_Hepai_Check()
CLASSIC_WAITS = Changsha_Tingpai_Check()
CHOW = {"chi_left": (-2, -1), "chi_mid": (-1, 1), "chi_right": (1, 2)}


@dataclass(frozen=True)
class Opponent:
    river: tuple
    melds: tuple
    known: tuple
    open_hand: bool
    ready: bool
    blocked: bool
    declared: int


@dataclass(frozen=True)
class Position:
    exchange: bool
    hand: tuple
    melds: tuple
    opponents: tuple
    unseen: tuple
    wall: int
    reported: bool
    shown: bool
    forbidden: bool
    blocked: bool
    locks: tuple | None
    self_draw_small: bool
    small_score: int
    big_score: int
    seat: int
    no_dealer: bool
    cap_type: str
    cap: int
    kong_batch: tuple
    kong_draws: int


def observe(state, seat, flow=None):
    player = state.player_list[seat]
    public = Counter()
    for other in state.player_list:
        public.update(other.discard_tiles)
        for code in other.combination_tiles:
            public.update(_expand_meld(code))
    if flow and not (flow.pending_kong and flow.pending_kong["discarded"]):
        public.update(flow.public_kong_tiles)
    given = getattr(flow, "bot_exchange_memory", {}).get(seat)
    seen = public + Counter(player.hand_tiles)
    opponents = []
    for index, other in enumerate(state.player_list):
        if index == seat:
            continue
        opened = bool(flow and index in flow.open_hands)
        reported = bool(flow and index in flow.reported_ready)
        known = Counter()
        if opened:
            known.update(other.hand_tiles[:-1] if flow.private_reveal_pending == index else other.hand_tiles)
        elif flow:
            known.update(flow.four_joy_revealed.get(index, ()))
            if given and given[0] == index:
                # 已打出后被第三家吃碰的赠牌也可能离开收牌者。只保留可证明的下界。
                known |= Counter(given[1]) - public
        seen.update(known)
        opponents.append(Opponent(tuple(other.discard_tiles), tuple(other.combination_tiles),
                                  tuple(known.elements()), opened, reported or other.open_kong_locked,
                                  "peida" in other.tag_list or bool(flow and index in flow.disqualified),
                                  int(opened) + int(reported)))
    locks = None
    if flow and seat in flow.locked_patterns:
        locks = tuple((tile, tuple(fans)) for tile, fans in flow.locked_patterns[seat].items())
    return Position(exchange=bool(flow), hand=tuple(player.hand_tiles), melds=tuple(player.combination_tiles),
                    opponents=tuple(opponents), unseen=tuple(max(0, 4 - seen[t]) for t in TILES),
                    wall=len(state.tiles_list), reported=bool(flow and seat in flow.reported_ready),
                    shown=bool(flow and seat in flow.open_hands), forbidden=bool(flow and flow.small_hu_forbidden_seat == seat),
                    blocked="peida" in player.tag_list or bool(flow and seat in flow.disqualified), locks=locks,
                    self_draw_small=state.small_hu_self_draw_only, small_score=state.small_hu_score,
                    big_score=state.big_hu_score, seat=seat, no_dealer=state.base_score_no_dealer,
                    cap_type=state.score_cap_type, cap=state.score_cap_value,
                    kong_batch=tuple(flow.public_kong_tiles) if flow else (),
                    kong_draws=state.open_kong_replacement_count)


@lru_cache(maxsize=65536)
def distance(hand, melds, exchange):
    return (exchange_six_bot if exchange else bot)._distance(hand, melds)


@lru_cache(maxsize=32768)
def wait_patterns(hand, melds, exchange, reported):
    if exchange:
        waits = six.waiting_tiles(list(hand), melds, reported_ready=reported)
        return tuple((t, tuple(six.evaluate([*hand, t], melds, reported_ready=reported)[1])) for t in sorted(waits))
    return tuple((t, tuple(CLASSIC_WINS.hepai_check([*hand, t], melds, [], t)[1]))
                 for t in sorted(CLASSIC_WAITS.tingpai_check(list(hand), list(melds))))


def remove(hand, *tiles):
    rest = list(hand)
    for tile in tiles:
        rest.remove(tile)
    return tuple(sorted(rest))


class Search:
    def __init__(self, view):
        self.v = view
        self.live = dict(zip(TILES, view.unseen))
        self.lock = None if view.locks is None else dict(view.locks)
        self.shapes = {}
        self.dangers = {}
        self.payouts = {}
        # 对方手里的已知牌摸不到，但未锁手的玩家仍有机会打出。
        self.discardable = Counter(t for opp in view.opponents if not opp.ready for t in opp.known)

    def payments(self, fans):
        v = self.v
        if v.blocked:
            return 0, 0
        if v.exchange:
            weight = six.big_weight(fans) + int(v.reported) + int(v.shown)
            pays = [six.base_score(weight + opp.declared) for opp in v.opponents]
            ron = [p if weight or not v.forbidden or opp.declared else 0
                   for p, opp in zip(pays, v.opponents)]
            return (sum(pays) if any(ron) else 0), sum(ron) / 3
        def pay(dealer):
            value = changsha_base_from_fans(fans, dealer, small_hu_score=v.small_score,
                        big_hu_score=v.big_score, base_score_no_dealer=v.no_dealer,
                        big_hu_limit=v.cap if v.cap_type == "big_hu" else None)
            return min(value, v.cap) if v.cap_type == "score" else value
        pays = [pay(v.seat == 0 or i == 0) for i in range(4) if i != v.seat]
        return sum(pays), 0 if v.self_draw_small and list(fans) == ["小胡"] else sum(pays) / 3

    def live_wait(self, hand, melds, drawn=None, way=None):
        value = 0
        for t, fans in wait_patterns(hand, melds, self.v.exchange, self.v.reported):
            if self.lock is not None:
                if t not in self.lock:
                    continue
                fans = self.lock[t]
            copies = self.live[t] - int(t == drawn)
            released = self.discardable[t]
            if copies <= 0 and not released:
                continue
            if way:
                fans = tuple(f for f in fans if f != "小胡") + (way,)
            if fans not in self.payouts:
                self.payouts[fans] = self.payments(fans)
            tsumo, ron = self.payouts[fans]
            value += max(0, copies) * tsumo ** .65 + (1.7 * max(0, copies) + .6 * released) * ron ** .65
        return value

    def progress(self, hand, melds, draw):
        future = tuple(sorted((*hand, draw)))
        if distance(future, melds, self.v.exchange) > 0:
            return 0
        best = 0
        for cut in set(future):
            rest = remove(future, cut)
            if distance(rest, melds, self.v.exchange) <= 0:
                best = max(best, self.live_wait(rest, melds, draw))
        return best

    def shape(self, hand, melds):
        key = hand, melds
        if key not in self.shapes:
            self.shapes[key] = self._shape(hand, melds)
        return self.shapes[key]

    def _shape(self, hand, melds):
        v = self.v
        d = distance(hand, melds, v.exchange)
        if d <= 0:
            value = self.live_wait(hand, melds)
            if value:
                return 10 + 1.8 * log2(1 + value)
        d = max(1, d)
        if d == 1:
            outs = sum(n * log2(1 + self.progress(hand, melds, t)) / 3
                       for t, n in self.live.items() if n)
        else:
            outs = sum(n for t, n in self.live.items() if n and
                       distance(tuple(sorted((*hand, t))), melds, v.exchange) < d)
        counts = Counter(hand)
        suits = Counter(t // 10 for t in hand)
        fixed = {t // 10 for code in melds for t in _expand_meld(code)}
        suited = max((n for s, n in suits.items() if not fixed or fixed == {s}), default=0)
        route = max(0, suited + 3 * len(melds) - 8) * .36
        if not melds:
            route += max(0, sum(n // 2 for n in counts.values()) - 3) * .42
        pairs = sum(n >= 2 for n in counts.values()) + len(melds)
        if all(code[0] in "kKgG" for code in melds):
            route += max(0, pairs - 3) * .45
        return 8 - 3.4 * d + 1.15 * log2(1 + outs) + route - (2 if outs == 0 else 0)

    def risk(self, tile):
        if tile in self.dangers:
            return self.dangers[tile]
        loss = 0
        for opp in self.v.opponents:
            if opp.blocked:
                continue
            if opp.open_hand and len(opp.known) == 13 - 3 * len(opp.melds):
                waits = dict(wait_patterns(tuple(sorted(opp.known)), opp.melds, True, opp.declared == 2))
                if tile in waits:
                    loss += 9 + six.big_weight(waits[tile]) + opp.declared
                continue
            suit = tile // 10
            meld_suits = [int(code[1:]) // 10 for code in opp.melds]
            threat = (1 + len(meld_suits) * .3 + 2.3 * opp.ready) * (1 + max(0, 35 - self.v.wall) / 24)
            if len(meld_suits) >= 2 and set(meld_suits) == {suit}:
                threat *= 1.6
            support = sum(self.live.get(tile + k, 0) + opp.known.count(tile + k)
                          for k in (-2, -1, 1, 2) if (tile + k) // 10 == suit)
            loss += .09 * threat * (.4 + support / 10 + .3 * opp.known.count(tile)) * (.62 if tile in opp.river else 1)
        self.dangers[tile] = loss
        return loss

    def cut(self, hand, melds, legal):
        return max((self.shape(remove(hand, t), melds) - self.risk(t), t == hand[-1], t) for t in set(legal))

    def kong_gain(self, hand, melds):
        """按公开余张估计批次自摸和被他家接炮的代价，短墙用可取张数上界。"""
        population = sum(self.live.values())
        draws = min(self.v.kong_draws, max(0, self.v.wall - 1), population)
        if not draws:
            return -2
        hits = total = 0
        waits = {}
        for t, fans in wait_patterns(hand, melds, self.v.exchange, self.v.reported):
            if self.lock is not None and t not in self.lock:
                continue
            patterns = self.lock[t] if self.lock is not None else fans
            tsumo, _ = self.payments(tuple(p for p in patterns if p != "小胡") + ("杠上开花",))
            waits[t] = tsumo
            hits += self.live[t]
            total += self.live[t] * tsumo
        chance = 1 - comb(population - hits, draws) / comb(population, draws)
        danger = sum(n * self.risk(t) for t, n in self.live.items() if n and t not in waits) / population
        return chance * log2(1 + total / max(1, hits)) * 2 - (1 - chance) * draws * danger * .55


def exchange_selection(view):
    """合法送牌先按保留牌形筛选，再用相同的随机来牌比较候选。"""
    hand = tuple(sorted(view.hand))
    def potential(cards):
        counts = Counter(cards)
        color = max(Counter(t // 10 for t in cards).values())
        links = sum(min(n, counts[t + k]) for t, n in counts.items() for k in (1, 2) if t % 10 + k <= 9)
        return -2.5 * distance(cards, (), True) + .3 * color + .22 * links + 1.35 * sum(n == 4 for n in counts.values())
    options = {out for out in combinations(hand, 6) if out[0] // 10 == out[-1] // 10
               or len({t // 10 for t in out}) == 2}
    def retention(out):
        counts = Counter(out)
        pairs = sum(n // 2 for n in counts.values())
        neighbors = sum(min(n, counts[t + 1]) for t, n in counts.items())
        gift = .12 * sum(3 <= t % 10 <= 7 for t in out) + .25 * (pairs + neighbors)
        return potential(remove(hand, *out)) - gift
    shortlist = sorted(options, key=lambda out: (retention(out), out), reverse=True)[:8]
    rng = Random(str((hand, view.seat, view.unseen)))
    bag = [t for t, n in zip(TILES, view.unseen) for _ in range(n)]
    samples = []
    seats = [i for i in range(4) if i != view.seat]
    for i in range(12):
        # 双骰奇数换对家，另两向各占四分之一。同一批来牌用于比较所有候选。
        donor = (view.seat + (2, 1, 2, 3)[i % 4]) % 4
        known = view.opponents[seats.index(donor)].known
        source = sorted((*known, *rng.sample(bag, 13 + int(donor == 0) - len(known))))
        colors = Counter(t // 10 for t in source)
        keep = max(colors, key=colors.get)
        surplus = [t for t in source if t // 10 != keep]
        if len(surplus) < 6:
            suits = {s for s, _ in colors.most_common(2)}
            surplus = [t for t in source if t // 10 in suits]
        samples.append(surplus[:6] if i % 3 else rng.sample(surplus, 6))
    def value(out):
        rest = remove(hand, *out)
        return sum(potential(tuple(sorted((*rest, *incoming)))) for incoming in samples) + retention(out)
    return list(max(shortlist, key=value))


def evaluate_action(view, phase, actions, cuts, targets):
    hand, melds = view.hand, view.melds
    search = Search(view)
    if phase == "exchange":
        return {"action_type": actions[0], "selected_tiles": exchange_selection(view)}
    if phase == "declarations":
        options = {
            "pass": (False, False), "changsha_report_ready": (True, False),
            "changsha_open_hand": (False, True), "changsha_open_hand_ready": (True, True),
        }
        def opening_value(action):
            reported, shown = options[action]
            plan = Search(replace(view, reported=reported, shown=shown))
            if len(hand) == 14:
                if six.evaluate(hand, melds, ["天胡"], reported_ready=reported)[0]:
                    return 100 + int(reported) + int(shown)
                legal = cuts if reported else hand
                return plan.cut(hand, melds, legal)[0] - reported - 1.8 * shown if legal else -100
            return plan.shape(tuple(sorted(hand)), melds) - reported - 1.8 * shown
        return {"action_type": max((a for a in actions if a in options), key=opening_value)}
    if "sea_bottom" in actions:
        waits = search.live_wait(tuple(sorted(hand)), melds, way="海底")
        danger = sum(search.risk(t) * n for t, n in search.live.items())
        return {"action_type": "sea_bottom" if waits * 4 > danger else "pass"}
    if view.blocked:
        return {"action_type": "cut", "TileId": min(cuts, key=search.risk)} if cuts else {"action_type": "pass"}
    if cuts:
        # 多张开杠补牌的强制摸切阶段不构成普通的十四张牌形。
        if len(hand) != 14 - 3 * len(melds):
            return {"action_type": "cut", "TileId": min(cuts, key=search.risk)}
        best, _, tile = search.cut(hand, melds, cuts)
        answer = {"action_type": "cut", "TileId": tile}
    else:
        best = search.shape(tuple(sorted(hand)), melds)
        answer = {"action_type": "pass"}
    for action, tiles in targets.items():
        for tile in tiles:
            codes = list(melds)
            held = hand
            if action in CHOW or action == "peng":
                needed = tuple(tile + i for i in CHOW[action]) if action in CHOW else (tile, tile)
                codes.append(f"s{sorted((*needed, tile))[1]}" if action in CHOW else f"k{tile}")
                rest = remove(hand, *needed)
                value = search.cut(rest, tuple(codes), rest)[0] - .65
            elif action in ("angang", "jiagang", "gang", "buzhang", DISCARD_BUZHANG, "changsha_blind_kong"):
                claimed = phase in ("claims", "claims_recheck")
                upgrade = f"k{tile}"
                if phase == "kong_continue":
                    for draw in view.kong_batch:
                        candidate = tuple(sorted((*hand, draw)))
                        if upgrade in codes and tile in candidate:
                            trial = remove(candidate, tile)
                            fixed = tuple(f"g{tile}" if m == upgrade else m for m in melds)
                        elif candidate.count(tile) == 4:
                            trial = remove(candidate, *([tile] * 4))
                            fixed = (*melds, f"G{tile}")
                        else:
                            continue
                        if any(search.lock is None or t in search.lock
                               for t, _ in wait_patterns(trial, fixed, True, view.reported)):
                            held = candidate
                            break
                    else:
                        continue
                if not claimed and upgrade in codes:
                    codes[codes.index(upgrade)] = f"g{tile}"
                    rest = remove(held, tile)
                else:
                    copies = 3 if claimed else 4
                    if held.count(tile) < copies:
                        continue
                    rest = remove(held, *([tile] * copies))
                    codes.append(f"{'g' if claimed else 'G'}{tile}")
                codes = tuple(codes)
                if action == "changsha_blind_kong":
                    values = [(n, search.live_wait(tuple(sorted((*rest, t))), codes, t))
                              for t, n in search.live.items() if n]
                    weight = sum(n for n, _ in values)
                    chance = sum(n for n, v in values if v) / max(1, weight)
                    value = best + 3 * chance - 1.7 - search.risk(tile)
                else:
                    after = Search(replace(view, locks=None)) if claimed and action == "gang" and view.exchange and view.locks is not None else search
                    value = after.shape(rest, codes) + .8
                    if action not in ("buzhang", DISCARD_BUZHANG):
                        value += after.kong_gain(rest, codes)
                    if upgrade in melds:
                        value -= search.risk(tile)
            else:
                continue
            if value > best:
                best = value
                answer = {"action_type": action, "target_tile": tile}
    return answer


async def decide(state, seat, phase, actions, cuts, targets, fallback, flow=None):
    import asyncio
    import logging
    import time
    from ..public.ask_timing import get_ask_elapsed
    from ..public.ai.bot_executor import run_room_bot_cpu

    for a in actions:
        if a.startswith("hu_") or a in ("initial_hu", "changsha_four_joy", "changsha_blind_reveal"):
            return {"action_type": a}
    if len(actions) == 1 and phase != "exchange" and (actions[0] != "cut" or len(set(cuts)) <= 1):
        return fallback
    budget = 1.2 if phase == "exchange" else .8
    if flow:
        if phase == "claims_recheck":
            remaining = flow.recheck_deadline - time.time()
        else:
            limit = state.exchange_selection_seconds if phase == "exchange" else state.step_time + state.player_list[seat].remaining_time
            remaining = limit - get_ask_elapsed(state, seat)
        budget = min(budget, remaining)
        if budget <= 0:
            return fallback
    view = observe(state, seat, flow)
    try:
        async with asyncio.timeout(budget):
            return await run_room_bot_cpu(state, evaluate_action, view, phase, tuple(actions),
                                          tuple(cuts), {a: tuple(ts) for a, ts in targets.items() if a in actions})
    except TimeoutError:
        return fallback
    except Exception:
        logging.getLogger(__name__).exception("长沙机器人决策失败 phase=%s", phase)
        return fallback


async def classic_action(state, seat, actions, status):
    from .broadcast import _forced_cut_tiles_for_hand_ask
    from ..public.ai.bot_executor import bot_action_is_current
    from ..public.ai.get_action import get_ai_action
    from ..public.ai.pacing import submit_bot_action
    from ..public.hand_slot_utils import has_draw_slot, infer_bot_cut_class

    tick = state.server_action_tick
    player = state.player_list[seat]
    hand = player.hand_tiles
    cuts = (_forced_cut_tiles_for_hand_ask(state, seat) or hand) if "cut" in actions else ()
    targets = {}
    if status == "waiting_action_after_cut":
        discarder = state.player_list[state.current_player_index]
        tile = getattr(state, "current_claim_cut_tile", None) or (discarder.discard_tiles or [None])[-1]
        if tile is not None:
            targets = {a: (tile,) for a in actions if a in (*CHOW, "peng", "gang", DISCARD_BUZHANG)}
    else:
        quads = {t for t, n in Counter(hand).items() if n == 4}
        upgrades = {int(code[1:]) for code in player.combination_tiles
                    if code.startswith("k") and int(code[1:]) in hand}
        for a in ("angang", "jiagang", "buzhang"):
            if a in actions:
                pool = quads if a == "angang" else upgrades if a == "jiagang" else quads | upgrades
                targets[a] = sorted(t for t in pool if a == "buzhang" or state._is_open_kong_ready_after_declared(player, t))
    fallback = {"action_type": "cut", "TileId": cuts[-1]} if cuts else {"action_type": "pass"}
    result = await decide(state, seat, "claims" if status == "waiting_action_after_cut" else status,
                          actions, cuts, targets, fallback)
    if not bot_action_is_current(state, seat, tick):
        return
    action = result["action_type"]
    if action == "cut":
        tile = result["TileId"]
        index = len(hand) - 1 if tile == hand[-1] else hand.index(tile)
        drawn = infer_bot_cut_class(hand, tile, index, draw_slot=has_draw_slot(player))
        await submit_bot_action(get_ai_action, state, seat, action, drawn, tile, index, None)
    else:
        await submit_bot_action(get_ai_action, state, seat, action, None, None, None, result.get("target_tile"))
