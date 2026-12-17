"""关西的千点支付、按役满分摊的包牌、祝仪与终局成绩。"""
from collections import Counter

from .rule_logic import nagashi_winners


def payments(game, winner, result, loser=None):
    """Return gross point and chip liabilities by current seat (no deposits)."""
    p = game.player_list[winner]
    liability = p.pao_liability
    limits = result.get('yakuman', 0)
    chips = result.get('chips', 0)
    other = [i for i in range(3) if i != winner]
    pay, tips = Counter(), Counter()
    liable = [liability.get(name) for name in result['yaku']] if limits else [None]
    if loser is not None:
        # There is only one possible third party. Round the combined shared chips once.
        shared = [i for i in liable if i is not None and i != loser]
        pay[loser] = result['cost']['main']
        tips[loser] = 15 * limits + chips
        if shared:
            seat = shared[0]
            half = (24000 if winner == 0 else 16000) * len(shared)
            pay[seat] += half
            pay[loser] -= half
            split = (15 * len(shared) + chips + 1) // 2
            tips[seat] = split
            tips[loser] = split + 15 * (limits - len(shared))
            pay[seat] += 1000 * game.honba
        else:
            pay[loser] += 1000 * game.honba
        return pay, tips

    chain = getattr(game, '_rinshan_daiminkan_liable', None)
    if chain is not None:
        result['daiminkan_pao_liable'] = chain
    responsible = set()
    for seat in liable:
        owners = {i for i in (seat, chain) if i is not None}
        responsible.update(owners)
        parts = {i: (16000 if i == 0 or winner == 0 else 8000) if limits else
                 result['cost']['main' if i == 0 or winner == 0 else 'additional'] - 1000 for i in other}
        for i in owners or other:
            pay[i] += sum(parts.values()) // len(owners) if owners else parts[i]
            if limits:
                tips[i] += 20 // len(owners) if owners else 10
    for i in responsible or other:
        pay[i] += (1000 if len(responsible) != 1 else 2000) * (1 + game.honba)
    all_covered = chain is not None or all(i is not None for i in liable)
    for i in responsible if all_covered else other:
        tips[i] += 2 * chips if all_covered and len(responsible) == 1 else chips
    return pay, tips


def transfer(game, payer, winner, amount, chips):
    """收方足额入账，付方持点封底。归零瞬间确定击飞赏。"""
    a, b = game.player_list[payer], game.player_list[winner]
    if amount and a.score <= amount and not getattr(a, 'kansai_busted', False):
        a.kansai_busted = True
        a.kansai_tobi -= 1
        b.kansai_tobi += 1
    a.score = max(0, a.score - amount)
    b.score += amount
    a.kansai_chips -= chips
    b.kansai_chips += chips


def settle_win(game, winner, result):
    before = [p.score for p in game.player_list]
    loser = None if game.hu_class == 'hu_self' else game.current_player_index
    pay, tips = payments(game, winner, result, loser)
    for i in pay:
        transfer(game, i, winner, pay[i], tips[i])
    result['chip_changes'] = [sum(tips.values()) if i == winner else -tips[i] for i in range(3)]
    return {i: p.score - before[i] for i, p in enumerate(game.player_list)}


def draw(game, tenpai):
    before = [p.score for p in game.player_list]
    winners = nagashi_winners(game)
    game.nagashi_mangan_winners = winners
    if winners:
        game.player_list[winners[0]].score += game.riichi_sticks * 1000
        game.riichi_sticks = 0
        for w in winners:
            counter = game.player_list[w].record_counter
            counter.recorded_fans.append(['流局役满'])
            counter.zimo_times += 1
            counter.win_score += 13
            counter.win_turn += len(game.player_list[w].discard_origin_tiles) + 1
    for payer in range(3):
        for offset in (1, 2):
            w = (payer + offset) % 3
            if winners:
                if w in winners:
                    transfer(game, payer, w, (17000 if 0 in (w, payer) else 9000) + game.honba * 1000, 0)
            elif payer not in tenpai and w in tenpai:
                transfer(game, payer, w, 1000, 0)
    return {i: p.score - before[i] for i, p in enumerate(game.player_list)}


def finalize(game):
    players = sorted(game.player_list, key=lambda p: p.original_player_index)
    game._riichi_final_tie_scores = {p.original_player_index: p.score for p in players}
    high = max(p.score for p in players)
    first = [p for p in players if p.score == high]
    total = 0
    for p in players:
        if p in first:
            p.score += game.riichi_sticks * 1000 // len(first)
        else:
            p.riichi_points = (p.score - 40000) / 1000 - (10 if p.score < 40000 else 0)
            total += p.riichi_points
    for p in first:
        p.riichi_points = -total / len(first)
    for p in players:
        p.riichi_points += 10 * p.kansai_tobi + 3 * p.kansai_chips
    game.riichi_sticks = 0
    game.game_record.setdefault('game_title', {}).update(
        riichi_final_scores=[p.score for p in players], riichi_final_sticks=0,
        kansai_busted=[p.score <= 0 or getattr(p, 'kansai_busted', False) for p in players],
        kansai_chips=[p.kansai_chips for p in players], kansai_tobi=[p.kansai_tobi for p in players])
