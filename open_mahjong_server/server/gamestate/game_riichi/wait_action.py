from ..public.ask_timing import get_ask_elapsed
from ..public.action_window import expire_optional_claims, prepare_action_window, start_waiting_clocks
from ..public.claim_protection import begin_claim_protection_interval, finalize_claim_protection
from .broadcast import _send_do_action_payload_to_viewer, broadcast_update_dora
from .kan_actions import reveal_pending_kan_dora
"""
立直麻将等待行为：在古典逻辑基础上新增 riichi_cut 动作处理。
"""
import asyncio
from ..public.lifecycle import start_owned_task
import logging
from .rule_logic import option, record_pao_call

from .action_check import (
    check_action_after_cut,
    refresh_waiting_tiles,
    compute_kuikae_forbidden,
    _chi_pair_has_valid_discard,
    hand_kong_candidates,
)
from .broadcast import broadcast_do_action, broadcast_ready_status, broadcast_declare_riichi, broadcast_riichi_accepted, broadcast_refresh_player_tag_list
from ..public.logic_common import get_index_relative_position
from ..public.game_record_manager import (
    player_action_record_cut,
    player_action_record_chipenggang,
    player_action_record_riichi,
)
from ..public.hand_action_notify import apply_player_cut
from ..public.hand_slot_utils import (
    clear_draw_slot,
    hand_contains_tile,
    has_draw_slot,
    pick_timeout_discard_tile,
    remove_cut_tile,
)
from .ron_resolution import (
    RON_HU_ACTIONS,
    collect_ron_mode,
    record_ron_claim,
    resolve_collected_rons,
    should_interrupt_wait_for_action,
    action_priority,
)

logger = logging.getLogger(__name__)


def _normalize(tile: int) -> int:
    from ...game_calculation.riichi.washizu_tiles import normalize
    return normalize(tile)


def _is_kuikae_forbidden_cut(player, tile_id: int) -> bool:
    return _normalize(tile_id) in {
        _normalize(t) for t in (getattr(player, "kuikae_forbidden_tiles", None) or [])
    }


def _pick_timeout_cut_tile(player) -> int:
    forbidden = {
        _normalize(t) for t in (getattr(player, "kuikae_forbidden_tiles", None) or [])
    }
    for tile_id in reversed(player.hand_tiles):
        if _normalize(tile_id) not in forbidden:
            return tile_id
    return player.hand_tiles[-1]


def _is_valid_cut_action(self, player_index: int, action_data: dict) -> bool:
    action_type = action_data.get("action_type")
    player = self.player_list[player_index]
    from .washizu import enabled, valid_call_choice
    if getattr(self, 'sub_rule', None) == 'riichi/kansai':
        if action_type == 'peng':
            return valid_call_choice(player, action_type, action_data.get('chi_combo_index', 0))
        if action_type in ('cut', 'riichi_cut'):
            tile = action_data.get('TileId')
            if tile not in player.hand_tiles or _normalize(tile) == 44:
                return False
    if enabled(self) and action_type in ('chi_left', 'chi_mid', 'chi_right', 'peng'):
        return valid_call_choice(player, action_type, action_data.get('chi_combo_index', 0))
    if action_type == 'nuki':
        from .nuki_actions import can_nuki
        return can_nuki(self, player_index)
    if action_type in ('angang', 'jiagang'):
        return _normalize(action_data.get('target_tile')) in hand_kong_candidates(self, player_index)[action_type]
    if action_type not in ("cut", "riichi_cut"):
        return True
    tile_id = action_data.get("TileId")
    if not hand_contains_tile(player.hand_tiles, tile_id):
        logger.warning(f"丢弃非法切牌：tile_id {tile_id} 不在玩家{player_index}手牌 {player.hand_tiles}")
        return False
    if _is_kuikae_forbidden_cut(player, tile_id):
        logger.warning(f"丢弃食替禁切：player {player_index}, tile_id={tile_id}, forbidden={player.kuikae_forbidden_tiles}")
        return False
    if action_type == 'riichi_cut' and tile_id not in player.riichi_candidate_cuts:
        return False
    if 'riichi' in player.tag_list and not player.pending_riichi and action_type == 'cut':
        if tile_id != player.hand_tiles[-1]:
            return False
    return True


def _ron_eligible_indexes_from_action_dict(action_dict) -> list[int]:
    """从 action_dict 提取本巡可荣和/抢杠和的座位。

    必须在等待循环清空各家 action_dict 之前快照：玩家 pass 后自身列表已空，
    若事后再扫会漏掉立直振听/同巡振听。
    """
    return [
        pi for pi, acts in action_dict.items()
        if any(a in RON_HU_ACTIONS for a in acts)
    ]


async def wait_action(self):
    prepare_action_window(self)
    start_waiting_clocks(self)
    self._pending_ron_claims = {}

    # 真实玩家立直后若只剩 "cut"，给客户端 0.5 秒提交自动摸切；超时后服务端强制摸切。
    # AI 仍进入自动行为入口，由 AI 统一停顿后提交摸切，保证视觉节奏一致。
    if self.game_status == "waiting_hand_action":
        cur = self.current_player_index
        cur_player = self.player_list[cur]
        is_riichi = "riichi" in cur_player.tag_list or "daburu_riichi" in cur_player.tag_list
        if is_riichi and cur_player.user_id > 10 and self.action_dict.get(cur, []) == ["cut"]:
            self.waiting_players_list = [cur]
            try:
                await asyncio.wait_for(self.action_events[cur].wait(), timeout=0.5)
            except asyncio.TimeoutError:
                pass
            if not self.action_queues[cur].empty():
                action_data = await self.action_queues[cur].get()
                if action_data.get("action_type") == "cut" and _is_valid_cut_action(self, cur, action_data):
                    cut = dict(action_data)
                    # Forced post-riichi discards are normal play for this window.
                    cut.pop("_server_automatic_discard", None)
                    await _do_cut(self, cur, cut, is_riichi=False)
                    return
            forced_tile = _pick_timeout_cut_tile(cur_player)
            draw_slot = has_draw_slot(cur_player)
            is_moqie = draw_slot
            remove_cut_tile(cur_player.hand_tiles, forced_tile, is_moqie, draw_slot=draw_slot)
            clear_draw_slot(cur_player)
            await _execute_cut(self, cur, forced_tile, is_moqie, None, is_riichi=False, already_removed=True)
            return

    # 切牌后/抢杠询问：在等待循环清空 action_dict 前快照可荣和座位，供放过振听使用。
    ron_eligible_snapshot: list[int] = []
    if self.game_status in ("waiting_action_after_cut", "waiting_action_qianggang"):
        ron_eligible_snapshot = sorted(set(_ron_eligible_indexes_from_action_dict(self.action_dict))
                                       | set(getattr(self, '_ron_shape_waiters', [])))

    player_index = None
    action_data = None
    action_type = None

    timeout_grace = 0 if self.game_status == "waiting_ready" else self.step_time

    while self.waiting_players_list:
        expire_optional_claims(self)
        if action_type is not None and should_interrupt_wait_for_action(
                self, action_type, self.waiting_players_list, self.action_dict):
            self.waiting_players_list.clear()
            break
        if not any(self.player_list[i].remaining_time + timeout_grace > get_ask_elapsed(self, i)
                   for i in self.waiting_players_list):
            break
        task_list = []
        task_to_player = {}
        for waiting_player_index in self.waiting_players_list:
            t = start_owned_task(self, self.action_events[waiting_player_index].wait())
            task_list.append(t)
            task_to_player[t] = waiting_player_index
        timer_task = start_owned_task(self, asyncio.sleep(1))
        task_list.append(timer_task)

        done, pending = await asyncio.wait(task_list, return_when=asyncio.FIRST_COMPLETED)

        for t in pending:
            t.cancel()

        for t in done:
            if t == timer_task:
                continue
            else:
                temp_player_index = task_to_player[t]
                temp_action_data = await self.action_queues[temp_player_index].get()
                if self.action_queues[temp_player_index].empty():
                    self.action_events[temp_player_index].clear()
                temp_action_type = temp_action_data.get("action_type")
                temp_action_data = dict(temp_action_data)
                if not _is_valid_cut_action(self, temp_player_index, temp_action_data):
                    if self.game_status in ('waiting_hand_action', 'onlycut_after_action'):
                        # The client closes its controls on submission. Restore
                        # this same ask without advancing its tick or restarting time.
                        from .broadcast import reconnected_send_pending_ask
                        await reconnected_send_pending_ask(self, self.player_list[temp_player_index].user_id)
                    continue

                used_int_time = int(get_ask_elapsed(self, temp_player_index))
                if timeout_grace > 0 and used_int_time >= timeout_grace:
                    self.player_list[temp_player_index].remaining_time -= (used_int_time - timeout_grace)

                self.action_dict[temp_player_index] = []
                # 同一批完成任务中可能已有更高优先级操作清空等待列表，因此移除前先确认仍在等待。
                if temp_player_index in self.waiting_players_list:
                    self.waiting_players_list.remove(temp_player_index)

                if temp_action_type in RON_HU_ACTIONS and collect_ron_mode(getattr(self, "hepai_way", "head_bump")):
                    record_ron_claim(self, temp_player_index, temp_action_type)

                if not action_data:
                    action_data = dict(temp_action_data)
                    action_type = temp_action_type
                    player_index = temp_player_index
                elif action_priority(self, temp_action_type) > action_priority(self, action_type):
                    action_data = dict(temp_action_data)
                    action_type = temp_action_type
                    player_index = temp_player_index

    if self.waiting_players_list:
        for i in self.waiting_players_list:
            self.player_list[i].remaining_time = 0

    if getattr(self, 'kansai_fourth_choice', False):
        self.game_status = 'END' if action_type == 'hu_self' else 'deal_card_after_gang'
        self.hu_class = 'hu_self' if action_type == 'hu_self' else None
        return
    if (getattr(self, 'sub_rule', None) == 'riichi/kansai' and self.game_status == 'waiting_action_qianggang'
            and (self._pending_kan or {}).get('kind') == 'nuki' and action_type in ('peng', 'gang')
            and not self._pending_ron_claims):
        from .kansai_actions import expose_called_north
        await expose_called_north(self)
        self._first_round_valid = False

    match self.game_status:
        case "waiting_hand_action":
            if action_data:
                if action_type == "cut":
                    await _do_cut(self, player_index, action_data, is_riichi=False)
                    return
                elif action_type == "riichi_cut":
                    player_score = self.player_list[player_index].score
                    if not self._can_declare_riichi_by_score(player_score):
                        logger.warning(
                            f"非法立直（击飞开启且点数不足 1000）：player={player_index}, score={player_score}"
                        )
                        return
                    await _do_cut(self, player_index, action_data, is_riichi=True)
                    return
                elif action_type in ("angang", "jiagang"):
                    from .kan_actions import begin_kan
                    await begin_kan(self, action_type, action_data.get("target_tile"))
                    return
                elif action_type == 'nuki':
                    from .nuki_actions import begin_nuki
                    await begin_nuki(self)
                    return
                elif action_type == "hu_self":
                    await _broadcast_hu_and_end(self, self.current_player_index, "hu_self")
                    return
                elif action_type == "jiuzhongjiupai":
                    self.hu_class = "jiuzhongjiupai"
                    self.game_status = "END"
                    return
                else:
                    logger.error(f"waiting_hand_action 阶段未知动作: {action_type}")
                    return
            else:
                player = self.player_list[self.current_player_index]
                draw_slot = has_draw_slot(player)
                if self.sub_rule == 'riichi/kansai':
                    from .nuki_actions import can_nuki, begin_nuki
                    if (can_nuki(self, self.current_player_index)
                            and (_normalize(player.hand_tiles[-1]) == 44 or
                                 _normalize(_pick_timeout_cut_tile(player)) in
                                 {_normalize(t) for t in player.kuikae_forbidden_tiles})):
                        await begin_nuki(self)
                        return
                    tile_id = _pick_timeout_cut_tile(player)
                    is_moqie = draw_slot and tile_id == player.hand_tiles[-1]
                else:
                    is_moqie = draw_slot
                    tile_id = player.hand_tiles[-1] if draw_slot else _pick_timeout_cut_tile(player)
                remove_cut_tile(player.hand_tiles, tile_id, is_moqie, draw_slot=draw_slot)
                clear_draw_slot(player)
                await _execute_cut(self, self.current_player_index, tile_id, is_moqie, None, is_riichi=False, already_removed=True, is_timeout_action=True)
                return

        case "waiting_action_after_cut":
            tile_id = self.player_list[self.current_player_index].discard_tiles[-1]
            combination_mask = []
            combination_target = ""
            # 使用等待开始时的快照：等待循环会清空已响应玩家的 action_dict，事后再扫会漏挂振听
            ron_eligible_indexes = list(ron_eligible_snapshot)
            if self._pending_ron_claims:
                if await resolve_collected_rons(self, tile_id, ron_eligible_indexes):
                    return

            if action_data:
                refresh_waiting_tiles(self, player_index)
                normal_tile = _normalize(tile_id)
                if action_type not in ("hu_first", "hu_second", "hu_third", "pass"):
                    _apply_passed_ron_furiten(self, ron_eligible_indexes)
                    if self.sync_furiten_tags():
                        await broadcast_refresh_player_tag_list(self)
                if action_type == "chi_left":
                    # 组合掩码中记录真实牌 ID（含赤 5 的 105/205/305），便于客户端正确从手牌移除并渲染副露
                    r1, r2 = _pick_chi_pair(self.player_list[player_index], action_type,
                                            normal_tile - 1, normal_tile - 2,
                                            int(action_data.get("chi_combo_index") or 0))
                    if self._kuikae_enabled() and not _chi_pair_has_valid_discard(
                        self.player_list[player_index].hand_tiles, action_type, tile_id, r1, r2
                    ):
                        logger.warning(
                            f"非法chi_left（食替无合法切牌）：player={player_index}, tile_id={tile_id}, "
                            f"pair=({r1},{r2}), hand={self.player_list[player_index].hand_tiles}"
                        )
                        return
                    self.player_list[player_index].hand_tiles.remove(r1)
                    self.player_list[player_index].hand_tiles.remove(r2)
                    self.player_list[player_index].combination_tiles.append(f"s{normal_tile - 1}")
                    combination_target = f"s{normal_tile - 1}"
                    combination_mask = [1, tile_id, 0, r2, 0, r1]
                elif action_type == "chi_mid":
                    r1, r2 = _pick_chi_pair(self.player_list[player_index], action_type,
                                            normal_tile - 1, normal_tile + 1,
                                            int(action_data.get("chi_combo_index") or 0))
                    if self._kuikae_enabled() and not _chi_pair_has_valid_discard(
                        self.player_list[player_index].hand_tiles, action_type, tile_id, r1, r2
                    ):
                        logger.warning(
                            f"非法chi_mid（食替无合法切牌）：player={player_index}, tile_id={tile_id}, "
                            f"pair=({r1},{r2}), hand={self.player_list[player_index].hand_tiles}"
                        )
                        return
                    self.player_list[player_index].hand_tiles.remove(r1)
                    self.player_list[player_index].hand_tiles.remove(r2)
                    self.player_list[player_index].combination_tiles.append(f"s{normal_tile}")
                    combination_target = f"s{normal_tile}"
                    combination_mask = [1, tile_id, 0, r1, 0, r2]
                elif action_type == "chi_right":
                    r1, r2 = _pick_chi_pair(self.player_list[player_index], action_type,
                                            normal_tile + 1, normal_tile + 2,
                                            int(action_data.get("chi_combo_index") or 0))
                    if self._kuikae_enabled() and not _chi_pair_has_valid_discard(
                        self.player_list[player_index].hand_tiles, action_type, tile_id, r1, r2
                    ):
                        logger.warning(
                            f"非法chi_right（食替无合法切牌）：player={player_index}, tile_id={tile_id}, "
                            f"pair=({r1},{r2}), hand={self.player_list[player_index].hand_tiles}"
                        )
                        return
                    self.player_list[player_index].hand_tiles.remove(r1)
                    self.player_list[player_index].hand_tiles.remove(r2)
                    self.player_list[player_index].combination_tiles.append(f"s{normal_tile + 1}")
                    combination_target = f"s{normal_tile + 1}"
                    combination_mask = [1, tile_id, 0, r1, 0, r2]
                elif action_type == "peng":
                    from .washizu import enabled
                    if enabled(self) or self.sub_rule == "riichi/kansai":
                        p = self.player_list[player_index]
                        r1, r2 = p.chi_candidates['peng'][action_data.get('chi_combo_index', 0)]
                        p.hand_tiles.remove(r1)
                        p.hand_tiles.remove(r2)
                    else:
                        r1 = _remove_by_normal(self.player_list[player_index].hand_tiles, normal_tile)
                        r2 = _remove_by_normal(self.player_list[player_index].hand_tiles, normal_tile)
                    self.player_list[player_index].combination_tiles.append(f"k{normal_tile}")
                    rel = get_index_relative_position(player_index, self.current_player_index, len(self.player_list))
                    combination_target = f"k{normal_tile}"
                    if rel == "left":
                        combination_mask = [1, tile_id, 0, r1, 0, r2]
                    elif rel == "right":
                        combination_mask = [0, r1, 0, r2, 1, tile_id]
                    else:
                        combination_mask = [0, r1, 1, tile_id, 0, r2]
                elif action_type == "gang":
                    r1 = _remove_by_normal(self.player_list[player_index].hand_tiles, normal_tile)
                    r2 = _remove_by_normal(self.player_list[player_index].hand_tiles, normal_tile)
                    r3 = _remove_by_normal(self.player_list[player_index].hand_tiles, normal_tile)
                    self.player_list[player_index].combination_tiles.append(f"g{normal_tile}")
                    rel = get_index_relative_position(player_index, self.current_player_index, len(self.player_list))
                    combination_target = f"g{normal_tile}"
                    if rel == "left":
                        combination_mask = [1, tile_id, 0, r1, 0, r2, 0, r3]
                    elif rel == "right":
                        combination_mask = [0, r1, 0, r2, 0, r3, 1, tile_id]
                    else:
                        combination_mask = [0, r1, 1, tile_id, 0, r2, 0, r3]
                elif action_type in ("hu_first", "hu_second", "hu_third"):
                    await _broadcast_hu_and_end(self, player_index, action_type, tile_id)
                    return

                if action_type in ("chi_left", "chi_mid", "chi_right", "peng", "gang"):
                    discarder_index = self.current_player_index
                    record_pao_call(self, player_index, discarder_index, action_type, normal_tile)
                    discarder = self.player_list[discarder_index]
                    discarder.discard_tiles.pop(-1)
                    # 同步移除横置标记；如果被吃/碰/明杠走的就是立直家刚摆出的横置弃牌，
                    # 则给该玩家 riichi_marker_pending 置位，使其下一张弃牌仍横置（视觉上"续横"）
                    if discarder.discard_riichi_flags:
                        was_horizontal = discarder.discard_riichi_flags.pop(-1)
                        if was_horizontal:
                            discarder.riichi_marker_pending = True
                    self.player_list[player_index].combination_mask.append(combination_mask)
                    clear_draw_slot(self.player_list[player_index])
                    self.current_player_index = player_index
                    player_action_record_chipenggang(self, action_type=action_type, mingpai_tile=tile_id,
                                                     action_player=player_index, combination_mask=combination_mask)
                    await broadcast_do_action(self, action_list=[action_type], action_player=self.current_player_index,
                                              combination_mask=combination_mask, combination_target=combination_target,
                                              cut_from_player=discarder_index, cut_tile=tile_id)
                    if self.sync_furiten_tags():
                        await broadcast_refresh_player_tag_list(self)
                    await self._broadcast_langyong_tags_if_changed()
                    # 吃/碰/明杠：清除所有家一发；若被鸣的是尚未提交供托的立直家，提交时也不再补一发
                    if getattr(discarder, "pending_riichi", False):
                        discarder.skip_ippatsu = True
                    await _clear_ippatsu_and_notify(self)
                    await _accept_pending_riichi(self)
                    # 食替：吃/碰后到本家切牌前不可丢回的牌（吃来源 + 两面搭子的筋）
                    # 浪涌麻将可食替：不设禁切牌，允许吃什么打什么。
                    if self._kuikae_enabled() and action_type in ("chi_left", "chi_mid", "chi_right", "peng"):
                        self.player_list[self.current_player_index].kuikae_forbidden_tiles = compute_kuikae_forbidden(
                            self.player_list[self.current_player_index]
                        )
                    if action_type == "gang":
                        self._last_kan_type = "daiminkan"
                        self.game_status = "deal_card_after_gang"
                    else:
                        self.game_status = "onlycut_after_action"
                    return

                if action_type == "pass":
                    await finalize_claim_protection(self, _send_do_action_payload_to_viewer)
                    await _accept_pending_riichi(self)
                    _apply_passed_ron_furiten(self, ron_eligible_indexes)
                    # 立直振听/同巡振听挂上后立刻同步给客户端，否则 furiten 图标需等到下次广播才显示
                    if self.sync_furiten_tags():
                        await broadcast_refresh_player_tag_list(self)
                    if getattr(self, "_pending_four_kan_abort", False):
                        self.hu_class = "four_kan_abort"
                        self.game_status = "END"
                    else:
                        self.game_status = "deal_card"
                    return
            else:
                await finalize_claim_protection(self, _send_do_action_payload_to_viewer)
                await _accept_pending_riichi(self)
                _apply_passed_ron_furiten(self, ron_eligible_indexes)
                if self.sync_furiten_tags():
                    await broadcast_refresh_player_tag_list(self)
                if getattr(self, "_pending_four_kan_abort", False):
                    self.hu_class = "four_kan_abort"
                    self.game_status = "END"
                else:
                    self.game_status = "deal_card"
                return

        case "onlycut_after_action":
            if action_data and action_type == "cut":
                await _do_cut(self, self.current_player_index, action_data, is_riichi=False)
                return
            else:
                player = self.player_list[self.current_player_index]
                forbidden = {
                    _normalize(t) for t in (getattr(player, "kuikae_forbidden_tiles", None) or [])
                }
                tile_id = pick_timeout_discard_tile(player.hand_tiles, forbidden)
                remove_cut_tile(player.hand_tiles, tile_id, False, draw_slot=False)
                clear_draw_slot(player)
                await _execute_cut(self, self.current_player_index, tile_id, False, None, is_riichi=False, already_removed=True, is_timeout_action=True)
                return

        case "waiting_action_qianggang":
            # 抢杠和：放过抢杠机会的玩家与放过荣和同等处理——同巡振听；立直家则永久振听到本局结束
            # 同样使用等待开始时的快照，避免 pass 后 action_dict 已空导致漏挂振听
            chankan_eligible_indexes = list(ron_eligible_snapshot)
            temp_jiagang_tile = self.jiagang_tile
            self.jiagang_tile = None
            if self._pending_ron_claims:
                if await resolve_collected_rons(self, temp_jiagang_tile, chankan_eligible_indexes):
                    return
            if action_data:
                if action_type in ("hu_first", "hu_second", "hu_third"):
                    await _broadcast_hu_and_end(self, player_index, action_type, temp_jiagang_tile)
                    return
                else:
                    # 抢杠和不成立，继续加杠流程：摸岭上、翻宝牌指示；放过的玩家挂同巡/立直振听
                    _apply_passed_ron_furiten(self, chankan_eligible_indexes)
                    if self.sync_furiten_tags():
                        await broadcast_refresh_player_tag_list(self)
                    from .kan_actions import commit_kan
                    await commit_kan(self)
                    return
            else:
                _apply_passed_ron_furiten(self, chankan_eligible_indexes)
                if self.sync_furiten_tags():
                    await broadcast_refresh_player_tag_list(self)
                from .kan_actions import commit_kan
                await commit_kan(self)
                return

        case "waiting_ready":
            if action_data and action_type == "ready":
                await broadcast_ready_status(self)
                return True
            for wait_player_index, wait_actions in self.action_dict.items():
                if "ready" in wait_actions:
                    self.action_dict[wait_player_index] = []
            await broadcast_ready_status(self)
            return False


async def _broadcast_hu_and_end(self, player_index: int, action_type: str, tile_id: int | None = None):
    """广播和牌/荣和行动后再进入 END，客户端可立即播放荣/自摸语音与动作文字。"""
    if tile_id is not None:
        from .kan_actions import rob_pending_kan
        await rob_pending_kan(self)
        self.player_list[player_index].hand_tiles.append(tile_id)
    await broadcast_do_action(self, action_list=[action_type], action_player=player_index)
    self.hu_class = action_type
    if action_type in ("hu_first", "hu_second", "hu_third"):
        self.ron_player_index = player_index
    self.game_status = "END"


async def _do_cut(self, player_index: int, action_data: dict, is_riichi: bool):
    player = self.player_list[player_index]
    if _is_kuikae_forbidden_cut(player, action_data.get("TileId")):
        logger.error(
            f"player {player_index} 试图食替切回禁牌 {action_data.get('TileId')}, "
            f"forbidden={player.kuikae_forbidden_tiles}"
        )
        return False
    cut_result = await apply_player_cut(self, player_index, action_data)
    if cut_result is None:
        return False
    removed, is_moqie, cut_tile_index = cut_result
    return await _execute_cut(
        self, player_index, removed, is_moqie, cut_tile_index, is_riichi=is_riichi, already_removed=True
    )


async def _execute_cut(
    self,
    player_index: int,
    tile_id: int,
    is_moqie: bool,
    cut_tile_index,
    is_riichi: bool,
    already_removed: bool = False,
    is_timeout_action: bool = False,
):
    """切牌/立直切，更新振听并广播。
    立直家被鸣后续切的牌也需横置，由 player.riichi_marker_pending 触发——和 is_riichi 任一为真都会让本次弃牌标记为横置。"""
    player = self.player_list[player_index]
    if not already_removed:
        if not hand_contains_tile(player.hand_tiles, tile_id):
            logger.error(f"tile_id {tile_id} 不在玩家{player_index}手牌 {player.hand_tiles}")
            return False
        if _is_kuikae_forbidden_cut(player, tile_id):
            logger.error(f"player {player_index} 试图食替切回禁牌 {tile_id}, forbidden={player.kuikae_forbidden_tiles}")
            return False
        removed = remove_cut_tile(
            player.hand_tiles, tile_id, is_moqie, draw_slot=has_draw_slot(player)
        )
        if removed is None:
            logger.error(f"remove_cut_tile 失败 player={player_index} tile_id={tile_id}")
            return False
        tile_id = removed
        clear_draw_slot(player)

    # 在写入本次弃牌前判定首张宣告；xunmu 在庄家切牌后递增，不能表示各家的首巡。
    is_daburu = is_riichi and _is_first_discard_untouched(self, player_index)
    horizontal_flag = bool(is_riichi or player.riichi_marker_pending)

    player.discard_tiles.append(tile_id)
    player.discard_origin_tiles.append(tile_id)
    player.discard_riichi_flags.append(horizontal_flag)
    player.kuikae_forbidden_tiles = []
    player.riichi_marker_pending = False
    from .realtime_hand import note_cut
    if is_timeout_action:
        from ..public.disconnect_score import track_automatic_discard
        track_automatic_discard(self, player)
    player._realtime_cut_key = note_cut(self, player, tile_id, is_moqie, cut_tile_index)
    player_action_record_cut(self, cut_tile=tile_id, is_moqie=is_moqie, is_riichi_horizontal=horizontal_flag)

    if self.current_player_index == 0:
        self.xunmu += 1

    if not is_riichi and "ippatsu" in player.tag_list:
        player.tag_list.remove("ippatsu")

    if is_riichi:
        # 立直宣告后并未立刻收取立直棒——若本切牌未被荣和，则在 pass 后结算
        player.pending_riichi = True
        player.pending_daburu = is_daburu
        if "riichi" not in player.tag_list:
            player.tag_list.append("riichi")
        # 保留基础立直标记供摸切锁定、振听和里宝牌使用，额外标记双立直供计分与客户端读取。
        if is_daburu and "daburu_riichi" not in player.tag_list:
            player.tag_list.append("daburu_riichi")
        # 此时宣言弃牌已写入；使用本家的弃牌序号，不使用全桌 xunmu。
        player.riichi_turn = len(player.discard_origin_tiles)

    # Update dora before scoring the response snapshot, but send its notification
    # after the discard. No second hand analysis and no change to scoring order.
    new_indicators = await reveal_pending_kan_dora(self, broadcast=False)
    refresh_waiting_tiles(self, self.current_player_index)
    if option(self, 'furiten_clear') == 'discard' and player.temp_furiten_drawn:
        player.temp_furiten = False
    player.temp_furiten_drawn = False
    tags_changed = self.sync_furiten_tags()
    is_post_kan_discard = getattr(self, "_post_kan_discard_player", None) == player_index
    self.action_dict = check_action_after_cut(
        self,
        tile_id,
        is_riichi_declaration=is_riichi,
        is_post_kan_discard=is_post_kan_discard,
    )
    if is_post_kan_discard:
        self._post_kan_discard_player = None
    # 岭上包付只对大明杠后的第一张补牌自摸有效，摸后切牌即消费事件。
    self._rinshan_daiminkan_liable = None
    if getattr(self, "_pending_four_kan_abort", False):
        self.action_dict = {i: [a for a in acts if a.startswith("hu") or a == "pass"]
                            for i, acts in self.action_dict.items()}
    begin_claim_protection_interval(self, self.action_dict, self.current_player_index)
    if is_riichi:
        await broadcast_declare_riichi(self, player_index, is_daburu=player.pending_daburu)
    await broadcast_do_action(self, action_list=["cut"], action_player=self.current_player_index,
                              cut_tile=tile_id, cut_class=is_moqie, cut_tile_index=cut_tile_index,
                              is_riichi_horizontal=horizontal_flag, is_timeout_action=is_timeout_action)
    for indicator in new_indicators:
        await broadcast_update_dora(self, new_indicator=indicator, is_kan_dora=True)
    if tags_changed:
        await broadcast_refresh_player_tag_list(self)

    # 四杠散了：由 ≥2 家合计 4 杠后，必须等到打完牌无人和牌才触发流局；期间禁止吃/碰/杠/加杠。
    if getattr(self, "_pending_four_kan_abort", False):
        for i in self.action_dict:
            self.action_dict[i] = [a for a in self.action_dict[i] if a in ("hu_first", "hu_second", "hu_third", "pass")]
        has_ron = any(a in ("hu_first", "hu_second", "hu_third") for acts in self.action_dict.values() for a in acts)
        if has_ron:
            self.game_status = "waiting_action_after_cut"
        else:
            await _accept_pending_riichi(self)
            self.hu_class = "four_kan_abort"
            self.game_status = "END"
        return

    if any(self.action_dict[i] for i in self.action_dict):
        self.game_status = "waiting_action_after_cut"
    else:
        await _accept_pending_riichi(self)
        _apply_passed_ron_furiten(self, getattr(self, '_ron_shape_waiters', []))
        if self.sync_furiten_tags():
            await broadcast_refresh_player_tag_list(self)
        self.game_status = "deal_card"
    return True


def _is_first_discard_untouched(self, player_index: int) -> bool:
    """双立直条件：本家尚未弃牌，且此前无人鸣牌、暗杠或成功拔北。"""
    if self.player_list[player_index].discard_origin_tiles:
        return False
    # 拔北不占副露组，但同样中断全桌首巡；已经成立的双立直不受后续拔北影响。
    return not any(p.combination_tiles or p.huapai_list for p in self.player_list)


def _commit_pending_riichi(self):
    accepted = []
    for p in self.player_list:
        if getattr(p, "pending_riichi", False):
            if not self._can_declare_riichi_by_score(p.score):
                logger.warning(
                    f"跳过立直棒结算（击飞开启且点数不足 1000）：player={p.player_index}, score={p.score}"
                )
                p.pending_riichi = False
                continue
            p.pending_riichi = False
            p.score -= 1000
            self.riichi_sticks += 1
            from .doubles import accepted_deposit
            accepted_deposit(self, p)
            p.riichi_paid_this_round = True
            player_action_record_riichi(self, player_index=p.player_index, is_daburu=p.pending_daburu)
            if option(self, 'ippatsu') and not getattr(p, "skip_ippatsu", False) and "ippatsu" not in p.tag_list:
                p.tag_list.append("ippatsu")
            accepted.append(p.player_index)
    return accepted


async def _accept_pending_riichi(self):
    for player_index in _commit_pending_riichi(self):
        await broadcast_riichi_accepted(self, player_index)


def _clear_ippatsu(self):
    for p in self.player_list:
        if "ippatsu" in p.tag_list:
            p.tag_list.remove("ippatsu")


async def _clear_ippatsu_and_notify(self):
    had_ippatsu = any("ippatsu" in p.tag_list for p in self.player_list)
    _clear_ippatsu(self)
    if had_ippatsu:
        await broadcast_refresh_player_tag_list(self)


def _apply_passed_ron_furiten(self, ron_eligible_indexes):
    """有荣和机会但未在本巡和牌的玩家进入同巡振听；立直家则永久振听到本局结束。"""
    if not ron_eligible_indexes:
        return
    for pi in ron_eligible_indexes:
        p = self.player_list[pi]
        p.temp_furiten = True
        p.temp_furiten_drawn = False
        if "riichi" in p.tag_list or "daburu_riichi" in p.tag_list:
            p.riichi_furiten = True


def _pick_chi_pair(player, action_type: str, req_a: int, req_b: int, chi_combo_index: int):
    """按客户端选择的 chi_combo_index 从候选列表中取出 (r1, r2) 两张真实牌 ID。
    若候选不存在（例如 AI/兜底），退化为优先非赤 5 的默认策略。"""
    candidates = (player.chi_candidates or {}).get(action_type) or []
    if candidates:
        idx = chi_combo_index if 0 <= chi_combo_index < len(candidates) else 0
        pair = candidates[idx]
        return pair[0], pair[1]
    # 兜底：依归一化从手牌查找实际牌 ID（优先非赤 5）
    def find_actual(hand, normal):
        for t in hand:
            if t == normal:
                return t
        for t in hand:
            if _normalize(t) == normal:
                return t
        return normal
    return find_actual(player.hand_tiles, req_a), find_actual(player.hand_tiles, req_b)


def _remove_by_normal(hand: list, normal_tile: int) -> int:
    """按归一化后的牌值从手牌移除一张（优先移除非赤 5）。返回被移除的真实牌 ID，未找到返回 normal_tile。"""
    for i, t in enumerate(hand):
        if t == normal_tile:
            hand.pop(i)
            return t
    for i, t in enumerate(hand):
        if _normalize(t) == normal_tile:
            hand.pop(i)
            return t
    logger.error(f"hand 中不存在归一化牌 {normal_tile}, hand={hand}")
    return normal_tile
