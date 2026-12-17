"""关西三麻独有的动作窗口。复用立直的鸣牌、抢杠、和牌与牌谱协议。"""
from ...game_calculation.riichi.kansai import face, score, waits
from ..public.hand_slot_utils import clear_draw_slot, remove_cut_tile
from .washizu import call_candidates


def peng_choices(player, tile):
    choices = call_candidates(player.hand_tiles, tile)
    # 碰后不可打同种牌。只剩北时须能合法拔北，避免裸单骑卡死。
    if not any(face(t) not in (face(tile), 44) for t in player.hand_tiles):
        if face(tile) == 44 or 'k44' in player.combination_tiles or not any(face(t) == 44 for t in player.hand_tiles):
            return []
    return choices


def north(player):
    return next((t for t in reversed(player.hand_tiles) if face(t) == 44), None)


def can_extract(game, player):
    tile = north(player)
    if tile is None or 'k44' in player.combination_tiles or game.rinshan_count >= 8:
        return False
    if 'riichi' not in player.tag_list:
        return True
    after = player.hand_tiles.copy()
    after.remove(tile)
    before = waits(player.hand_tiles[:-1])
    return bool(before) and before == waits(after)


def restrict_cuts(player, actions):
    forbidden = set(player.kuikae_forbidden_tiles) | {44}
    forbidden.update(t for t in player.hand_tiles if face(t) in forbidden)
    player.kuikae_forbidden_tiles = sorted(forbidden)
    hand = player.hand_tiles[-1:] if 'riichi' in player.tag_list else player.hand_tiles
    if any(t not in forbidden for t in hand):
        actions.append('cut')


def north_claims(game, tile):
    from .action_check import check_action_after_cut
    # 海底只许荣和。首巡拔北会中断人和，但仍须保留他家的一发。
    return check_action_after_cut(game, tile, is_nuki=True)


async def expose_called_north(game):
    """仅在北确实被碰杠时生成被鸣走的舍牌，确保河、振听和回放一致。"""
    from .broadcast import broadcast_do_action
    from ..public.game_record_manager import player_action_record_cut
    p = game.player_list[game.current_player_index]
    pending = game._pending_kan
    tile, mo = pending['actual'], pending['is_mo_gang']
    remove_cut_tile(p.hand_tiles, tile, mo, draw_slot=p.has_draw_slot)
    clear_draw_slot(p)
    p.discard_origin_tiles.append(tile)
    p.discard_tiles.append(tile)
    p.discard_riichi_flags.append(False)
    p.kuikae_forbidden_tiles = []
    game._pending_kan = game.jiagang_tile = game._rinshan_daiminkan_liable = None
    player_action_record_cut(game, cut_tile=tile, is_moqie=mo, is_riichi_horizontal=False)
    await broadcast_do_action(game, action_list=['cut'], action_player=p.player_index,
                              cut_tile=tile, cut_class=mo, silent=True)
    game.game_status = 'waiting_action_after_cut'


async def fourth_kan(game):
    """Return True when the fourth kan ends the hand before drawing a replacement."""
    from .broadcast import broadcast_do_action
    from .rule_logic import win_indicators
    seat = game.current_player_index
    p = game.player_list[seat]
    if sum(c[0] in 'gG' for c in p.combination_tiles) != 4:
        game.hu_class, game.game_status = 'four_kan_abort', 'END'
        return True
    supplier = game._pending_daiminkan_pao_liable if game._last_kan_type == 'daiminkan' else None
    if supplier is None and game._rinshan_daiminkan_liable is not None:
        p.pao_liability['四杠子'] = game._rinshan_daiminkan_liable
    dora, ura = win_indicators(game, p)
    ctx = dict(is_tsumo=supplier is None, player_wind=seat, is_riichi='riichi' in p.tag_list,
               dora_indicators=dora, ura_dora_indicators=ura, nuki_tiles=p.huapai_list)
    result = score(p.hand_tiles, p.combination_tiles, p.combination_mask, p.hand_tiles[-1], ctx, immediate=True)
    game.action_dict = {i: ['hu_self', 'pass'] if i == seat else [] for i in range(3)}
    game.game_status = 'waiting_hand_action'
    game.kansai_fourth_choice = True
    try:
        await game.broadcast_ask_hand_action()
        await game.wait_action()
    finally:
        game.kansai_fourth_choice = False
    if game.game_status != 'END':
        return False
    if supplier is not None:
        game.current_player_index = supplier
        game.ron_player_index = seat
        game.hu_class = ('hu_self', 'hu_first', 'hu_second')[(seat - supplier) % 3]
    result['instant_kan'] = True
    game.result_dict[game.hu_class] = result
    await broadcast_do_action(game, action_list=[game.hu_class], action_player=seat)
    return True
