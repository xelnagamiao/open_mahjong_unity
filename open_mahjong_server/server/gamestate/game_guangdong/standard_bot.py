"""Actions for the Guangdong Standard tile-efficiency bot."""

from collections import Counter

from ...game_calculation.guangdong.standard import structural_waits
from ..public.ai.bot_executor import bot_action_is_current, run_room_bot_cpu
from ..public.ai.get_action import get_ai_action
from ..public.ai.pacing import paced_bot, submit_bot_action
from ..public.ai.smart_bot_ai import _BOT_DELAY, _wait_until_actionable
from ..public.ai.structural_shanten import distance
from ..public.hand_slot_utils import has_draw_slot, infer_bot_cut_class


def choose_cut(hand, melds):
    counts = Counter(hand)
    for code in melds:
        tile = int(code[1:])
        counts.update((tile - 1, tile, tile + 1) if code[0] == "s"
                      else [tile] * (3 if code[0] == "k" else 4))
    best = None
    for tile in sorted(set(hand)):
        rest = list(hand)
        rest.remove(tile)
        waits = structural_waits(rest, melds)
        steps = distance(rest, len(melds), 4)
        if not melds:
            closed = Counter(rest)
            steps = min(steps, 6 - sum(value // 2 for value in closed.values()))
        quality = (bool(waits), sum(4 - counts[t] for t in waits), -steps, tile == hand[-1], tile)
        if best is None or quality > best:
            best = quality
    return best


def choose_claim(hand, melds, candidates):
    baseline = distance(list(hand), len(melds), 4)
    best = None
    action = "pass"
    for candidate, code, required in candidates:
        rest = list(hand)
        for tile in required:
            rest.remove(tile)
        exposed = (*melds, code)
        if candidate == "gang":
            shape = (False, 0, -distance(rest, len(exposed), 4))
        else:
            shape = choose_cut(rest, exposed)[:3]
        if shape[2] <= -baseline:
            continue
        if best is None or shape > best:
            best, action = shape, candidate
    return action


@paced_bot(lambda: _BOT_DELAY)
async def standard_bot_action(state, index, available, status):
    tick = state.server_action_tick
    if not await _wait_until_actionable(state, index) or not bot_action_is_current(state, index, tick):
        return
    action = next((a for a in available if a.startswith("hu_")), None)
    player = state.player_list[index]
    target = tile = cut_index = cut_class = None
    if action is None and "cut" not in available:
        river = state.player_list[state.current_player_index].discard_tiles
        candidates = []
        if status == "waiting_action_after_cut" and river:
            for option in ("gang", "peng", *state.claims):
                if option in available:
                    code, required, _ = state._claim_mask(option, river[-1], "left")
                    candidates.append((option, code, required))
        action = await run_room_bot_cpu(state, choose_claim, tuple(player.hand_tiles),
                                       tuple(player.combination_tiles), candidates) if candidates else "pass"
    if action is None:
        hand = list(player.hand_tiles)
        for option, kind in (("angang", "concealed"), ("jiagang", "added")):
            if option in available:
                target = next((t for t in sorted(set(hand)) if state.kong_allowed(index, t, kind)), None)
                if target is not None:
                    action = option
                    break
        if action is None and hand:
            result = await run_room_bot_cpu(state, choose_cut, hand, tuple(player.combination_tiles))
            if result is None:
                return
            action, tile = "cut", result[-1]
            draw_slot = has_draw_slot(player)
            cut_index = len(hand) - 1 if draw_slot and tile == hand[-1] else hand.index(tile)
            cut_class = infer_bot_cut_class(hand, tile, cut_index, draw_slot=draw_slot)
    if action in available and bot_action_is_current(state, index, tick):
        await submit_bot_action(get_ai_action, state, index, action, cut_class, tile, cut_index, target)
