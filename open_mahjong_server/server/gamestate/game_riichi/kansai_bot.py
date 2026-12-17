"""关西牌效以向听数、剩余有效牌、保留彩牌为序。只使用本人手牌及明牌。"""
from collections import Counter

from ...game_calculation.riichi.kansai import FACES, face, successor
from ..public.ai.bot_executor import run_room_bot_cpu
from ..public.ai.get_action import get_ai_action
from ..public.ai.pacing import paced_bot, submit_bot_action
from ..public.ai.smart_bot_logic import calc_shanten


def distance(hand, melds):
    n = calc_shanten(hand, melds)
    if not melds:
        n = min(n, 6 - sum(v // 2 for v in Counter(hand).values()))
    return n


def best_cut(tiles, melds, visible, forbidden, dora):
    hand = list(map(face, tiles))
    values = {}
    for t in set(hand) - set(map(face, forbidden)) - {44}:
        after = hand.copy()
        after.remove(t)
        n = distance(after, melds)
        values[t] = (n, after)
    best = min(n for n, _ in values.values())
    acceptance = {t: sum(4 - visible[a] for a in FACES
                          if visible[a] < 4 and distance(after + [a], melds) < n)
                  for t, (n, after) in values.items() if n == best}
    return max((t for t in reversed(tiles) if face(t) in acceptance),
               key=lambda t: (acceptance[face(t)], -(dora[face(t)] + int(t != face(t)))))


@paced_bot()
async def play(game, seat, actions, phase):
    p = game.player_list[seat]
    hand = list(p.hand_tiles)
    tile = None
    simple = p.user_id == 0 or 'offline' in p.tag_list
    win = next((a for a in actions if a.startswith('hu_')), None)
    if not simple and win:
        action = win
    elif 'pass' in actions:
        action = 'pass'
    elif 'nuki' in actions and (not simple or face(hand[-1]) == 44 or 'cut' not in actions):
        action = 'nuki'
    elif 'cut' in actions:
        action = 'cut'
        if simple or 'riichi' in p.tag_list:
            tile = next(t for t in reversed(hand) if face(t) != 44 and t not in p.kuikae_forbidden_tiles)
        else:
            indicators = game.dora_indicators + game.kan_dora_indicators
            visible = Counter(map(face, hand + indicators))
            for other in game.player_list:
                visible.update(map(face, other.discard_tiles + other.huapai_list))
                for mask in other.combination_mask:
                    visible.update(map(face, mask[1::2]))
            tile = await run_room_bot_cpu(game, best_cut, hand, len(p.combination_tiles), visible,
                                          list(p.kuikae_forbidden_tiles), Counter(map(successor, indicators)))
            if 'riichi_cut' in actions and tile in p.riichi_candidate_cuts:
                action = 'riichi_cut'
    else:
        return
    await submit_bot_action(get_ai_action, game, seat, action, bool(tile and p.has_draw_slot and tile == hand[-1]),
                            tile, None, None)
