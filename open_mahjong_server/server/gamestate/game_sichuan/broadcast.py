from ..public.settlement_sync import send_game_packet, remember_result
from ..public.action_window import prepare_ready_window
from ..public.ready_phase import ready_status_by_seat
from ..public.ask_timing import send_ask_response_to_viewer as _send_ask_response_to_viewer
"""四川麻将（血战到底）广播。消息前缀 gamestate/sichuan/*。"""
from ...response import (
    Response, GameInfo, Ask_hand_action_info, Ask_other_action_info, Do_action_info,
    Show_result_info, Game_end_info, Player_final_data, Refresh_player_tag_list_info,
    Ready_status_info,
)
from typing import List, Dict, Optional
import logging
import asyncio
import math
from ..public.lifecycle import start_owned_task
import time
from ..public.ai.auto_cut_ai import auto_cut_action
from ..public.offline import offline_auto_action
from .xueliu_bot import xueliu_smart_bot_action as smart_bot_action
from .heuristic_bot import sichuan_heuristic_bot_action as heuristic_bot_action
from ..public.deal_tile_view import sanitize_deal_tile_for_viewer
from ..public.hand_slot_utils import bot_ask_hand_game_status
from ..public.hand_draw_source import ensure_hand_draw_source_round, get_hand_draw_source, update_hand_draw_source
from ..public.game_record_manager import local_record_detail_for_end
from ..public.claim_protection import (
    claim_protection_enabled,
    is_protected_viewer,
    stash_protected_cut_payload,
    arm_claim_protection_timer,
    prepare_protected_meld_for_viewers,
    end_claim_protection_interval,
    mark_post_meld_gap,
    take_post_meld_gap_delay,
    REAL_MELD_ACTIONS,
)
from .shunhe import tag_list_for_viewer
from .action_window import prepare_action_window
from .duplicate_wall import wall_display_masks
from ..public.duplicate_wall import duplicate_fields, uses_duplicate_wall
from .action_check import xueliu_post_hu_kong_candidates, is_xueliu_required_hu

from ..public.ask_timing import begin_ask_round, reconnect_clock, note_ask_delivered
from .real_time import claim_clock_fields, initial_real_time, DUPLICATE_SUB_RULES

logger = logging.getLogger(__name__)
XUELIU_DOUBLES_SECOND_EXCHANGE_DELAY_SEC = 3.0
# 所有需定缺的川麻子规则均同时揭示四家定缺。
DINGQUE_REVEAL_DELAY_SEC = 1.0




def _sync_xueliu_score_history(self):
    """血流起分为 0；用总分扣除已结束局，覆盖本局累计行，重复广播不重复加分。"""
    if not getattr(self, "is_xueliu", False):
        return
    for player in self.player_list:
        if not player.round_number_history or player.round_number_history[-1] != self.current_round:
            player.round_number_history.append(self.current_round)
            player.score_history.append("0")
        delta = player.score - sum(int(value) for value in player.score_history[:-1])
        player.score_history[-1] = f"+{delta}" if delta > 0 else str(delta)


def _build_players_info(self, viewer_user_id: Optional[int]):
    _sync_xueliu_score_history(self)
    viewer_index = None
    if viewer_user_id is not None:
        for p in self.player_list:
            if p.user_id == viewer_user_id:
                viewer_index = p.player_index
                break
    retired = {}
    if getattr(self, "blood_battle", False) and not getattr(self, "is_xueliu", False):
        retired = {win["winner"]: win for win in getattr(self, "deferred_hu_settlements", ())}
    players_info = []
    for player in self.player_list:
        tags = tag_list_for_viewer(player.tag_list, player.player_index, viewer_index)
        players_info.append({
            'team_id': player.team_id if getattr(self, 'is_team_game', False) else None,
            'user_id': player.user_id,
            'username': player.username,
            'hand_tiles_count': len(player.hand_tiles),
            'hand_tiles': player.hand_tiles if (viewer_user_id is not None and player.user_id == viewer_user_id) else None,
            'discard_tiles': player.discard_tiles,
            'discard_moqie_flags': list(getattr(player, 'discard_moqie_flags', [])) if getattr(self, 'show_moqie_hint', False) else None,
            'discard_origin_tiles': player.discard_origin_tiles,
            'combination_tiles': player.combination_tiles,
            "combination_mask": player.combination_mask,
            "huapai_list": player.huapai_list,
            'remaining_time': player.remaining_time,
            'player_index': player.player_index,
            'original_player_index': player.original_player_index,
            'score': player.score,
            "title_used": player.title_used,
            'profile_used': player.profile_used,
            "avatar_frame_used": getattr(player, "avatar_frame_used", 0),
            'character_used': player.character_used,
            'voice_used': player.voice_used,
            'score_history': player.score_history,
            'round_number_history': player.round_number_history,
            'tag_list': tags,
            'dingque_suit': 0 if (getattr(self, 'is_sbr_exchange', False) and self.game_status == 'waiting_dingque'
                                  and self.waiting_players_list and player.player_index != viewer_index)
                            else getattr(player, 'dingque_suit', 0),
            'is_hu': getattr(player, 'is_hu', False),
            # 血流赢家留桌状态；standard 客户端会忽略这些附加字段。
            'has_won': getattr(player, 'has_won', False),
            'win_count': getattr(player, 'win_count', 0),
            'post_hu_lock': getattr(player, 'post_hu_lock', False),
            'xueliu_throw_tiles': list(getattr(player, 'xueliu_throw_tiles', [])) if not getattr(self, 'xueliu_exchange', False) or player.user_id == viewer_user_id else [],
        })
        if self.game_status in ("sbr_exchange_received", "xueliu_exchange_received") and player.player_index == viewer_index:
            direction = self.exchange_direction if self.game_status == "sbr_exchange_received" else self.xueliu_exchange_direction
            sender = self.player_list[(viewer_index - direction) % 4]
            players_info[-1]["sbr_received_tiles"] = list(sender.xueliu_throw_tiles)
        seat = player.player_index
        if seat in retired:
            win = retired[seat]
            hand = player.hand_tiles[:-1]
            players_info[-1].update(
                hand_tiles_count=len(hand), hand_tiles=hand if seat == viewer_index else None,
                blood_hu_tile=0 if win["is_zimo"] and seat != viewer_index else win["hepai_tile"],
                blood_hu_zimo=win["is_zimo"], blood_hu_source=win["discarder"], blood_hu_multi=win["multi_ron"],
            )
    return players_info


def _base_game_info(self):
    base = {
        'sichuan_teams': {
            'team_by_player_index': [p.team_id for p in self.player_list],
            'settled_scores': self.settled_team_scores,
            'round_history': self.team_round_history,
        } if getattr(self, 'is_team_game', False) else None,
        'room_id': self.room_id,
        'gamestate_id': self.gamestate_id,
        "tips": self.tips,
        "count_tips": getattr(self, "count_tips", False),
        "pointer_tips": getattr(self, "pointer_tips", True),
        'current_player_index': self.current_player_index,
        "action_tick": self.server_action_tick,
        'max_round': self.max_round,
        'tile_count': max(0, len(self.tiles_list) - self.dead_wall_count),
        'commitment': self.commitment,
        'salt': self.salt,
        'current_round': self.current_round,
        'step_time': self.step_time,
        'round_time': self.round_time,
        'room_type': self.room_type,
        'match_queue_type': getattr(self, 'match_queue_type', None),
        'match_tier': getattr(self, 'match_tier', None),
        'room_rule': self.room_rule,
        'sub_rule': getattr(self, 'sub_rule', 'sichuan/standard'),
        'xueliu_rule_profile': getattr(self, 'xueliu_rule_profile', None),
        'detailed_config': {'xueliu_exchange_scoring': getattr(self, 'xueliu_exchange', False)} if getattr(self, 'is_xueliu', False) else None,
        'hepai_limit': getattr(self, 'hepai_limit', 0),
        'open_cuohe': getattr(self, 'open_cuohe', False),
        'show_moqie_hint': getattr(self, 'show_moqie_hint', False),
        'tactical_call': getattr(self, 'tactical_call', False),
        'claim_protection': getattr(self, 'claim_protection', False),
        'isPlayerSetRandomSeed': self.isPlayerSetRandomSeed,
        'blood_battle': getattr(self, 'blood_battle', True),
        'dealer_index': getattr(self, 'dealer_index', 0),
        'players_info': [],
    }
    from ..public.game_record_manager import build_player_entry_order_fields
    base.update(build_player_entry_order_fields(self))
    if self.game_status == "sbr_exchange_received":
        base["sbr_exchange_direction"] = self.exchange_direction
    elif self.game_status == "xueliu_exchange_received":
        base["sbr_exchange_direction"] = self.xueliu_exchange_direction
        base["exchange_receipt_seconds"] = max(0, self.exchange_receipt_deadline - time.monotonic())
    if self.sub_rule in DUPLICATE_SUB_RULES:
        base.update(real_time=self.real_time, tactical_grace_seconds=int(self.tactical_grace_seconds))
    if self.sub_rule == "sichuan/doubles_duplicate":
        base["hide_moqie"] = bool(getattr(self, "hide_moqie", False))
    if uses_duplicate_wall(self):
        from ..public.duplicate_wall import duplicate_fields, duplicate_remaining_tile_counts
        base.update(duplicate_fields(self), duplicate_remaining_tiles=duplicate_remaining_tile_counts(self),
                    sichuan_wall_masks=wall_display_masks(self), salt=None, commitment=None)
        if getattr(self, "duplicate_match", None):
            base["duplicate_match"] = duplicate_match_info(self)
    return base


def duplicate_match_info(self):
    info = {**self.duplicate_match.public_info(self.duplicate_table),
            "table": self.duplicate_table, "waiting": self.game_status == "duplicate_wait",
            "waiting_for": getattr(self, "duplicate_waiting_for", None), "current_board": self.current_round}
    deadline = getattr(self, "_duplicate_comparison_deadline", None)
    initial_ms = getattr(self, "_duplicate_comparison_initial_ms", None)
    if info["waiting_for"] == "comparison":
        if deadline is not None:
            info["comparison_remaining_ms"] = max(0, math.ceil((deadline - time.monotonic()) * 1000))
        elif initial_ms is not None:
            info["comparison_remaining_ms"] = initial_ms
    return info


async def broadcast_duplicate_status(self):
    response = Response(type="gamestate/sichuan/duplicate_status", success=True, message="复式比赛进度",
                        duplicate_match_info=duplicate_match_info(self))
    for player in self.player_list:
        conn = self.game_server.user_id_to_connection.get(player.user_id)
        if player.user_id > 10 and conn is not None:
            await send_game_packet(self, conn.websocket, response.model_dump(exclude_none=True))
        await self.send_to_realtime_spectators(player.player_index, response)


async def broadcast_game_start(self):
    ensure_hand_draw_source_round(self)
    base_game_info = _base_game_info(self)
    for current_player in self.player_list:
        try:
            if "offline" in current_player.tag_list or current_player.user_id == 0:
                continue
            if current_player.user_id in self.game_server.user_id_to_connection:
                player_conn = self.game_server.user_id_to_connection[current_player.user_id]
                game_info = GameInfo(
                    **{**base_game_info, 'players_info': _build_players_info(self, current_player.user_id)},
                    self_hand_tiles=None,
                )
                response = Response(type="gamestate/sichuan/game_start", success=True,
                                    message="游戏开始", game_info=game_info)
                await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
                await self.send_to_realtime_spectators(current_player.player_index, response)
        except Exception as e:
            logger.error(f"四川 game_start 广播失败 {current_player.user_id}: {e}")
    if hasattr(self, 'spectator_manager'):
        self.spectator_manager.record_game_title()
        self.spectator_manager.record_round_start()


async def send_realtime_spectator_snapshot(self, spectator_user_id: int, view_player_index: int):
    """实时观战接入：按被观战座位视角补发 game_start 与当前 pending ask（与被观战玩家收到的 game_start 完全一致）。"""
    if spectator_user_id not in self.game_server.user_id_to_connection:
        return
    if view_player_index < 0 or view_player_index >= len(self.player_list):
        return
    from ..public.outbound_pipe import drain_viewer
    await drain_viewer(self, view_player_index)
    conn = self.game_server.user_id_to_connection[spectator_user_id]
    host_player = self.player_list[view_player_index]
    game_info = GameInfo(
        **{**_base_game_info(self), 'players_info': _build_players_info(self, host_player.user_id)},
        self_hand_tiles=None,
        view_player_index=view_player_index,
    )
    response = Response(
        type="gamestate/sichuan/game_start",
        success=True,
        message="实时观战初始化",
        game_info=game_info,
    )
    await send_game_packet(self, conn.websocket, response.model_dump(exclude_none=True))
    logger.info(f"已向实时观战玩家 {spectator_user_id} 发送四川 game_start（视角座位 {view_player_index}）")
    await reconnected_send_pending_ask_for_viewer(self, spectator_user_id, view_player_index)


async def broadcast_dingque_ask(self):
    """定缺阶段：询问四家选择缺门花色（action_list=['dingque']）。"""
    self.server_action_tick += 1
    begin_ask_round(self)
    for i, current_player in enumerate(self.player_list):
        try:
            if "offline" in current_player.tag_list:
                if self.action_dict.get(i, []):
                    start_owned_task(self, _auto_dingque(self, i))
                continue
            # 机器人 user_id < 10 整段自动定缺（与国标/长沙等规则一致）
            if current_player.user_id < 10:
                if self.action_dict.get(i, []):
                    start_owned_task(self, _auto_dingque(self, i))
                continue
            if current_player.user_id in self.game_server.user_id_to_connection:
                player_conn = self.game_server.user_id_to_connection[current_player.user_id]
                response = Response(
                    type="gamestate/sichuan/ask_dingque", success=True, message="请选择定缺花色",
                    ask_hand_action_info=Ask_hand_action_info(
                        remaining_time=max(1, int(self.dingque_deadline - time.time() + 0.999)), step_remaining=0,
                        player_index=i,
                        remain_tiles=max(0, len(self.tiles_list) - self.dead_wall_count),
                        action_list=self.action_dict.get(i, []),
                        action_tick=self.server_action_tick,
                    ),
                )
                await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
        except Exception as e:
            logger.error(f"四川 ask_dingque 广播失败 {current_player.user_id}: {e}")


async def _auto_dingque(self, player_index):
    """AI/掉线托管自动定缺：高性能罗伯特按向听与大番势能定缺，其余选数量最少的花色。"""
    player = self.player_list[player_index]
    if getattr(player, "user_id", None) == 3:
        from .heuristic_bot import choose_dingque_suit
        meld_count = int(getattr(self, "xueliu_meld_count", 3) if getattr(self, "is_xueliu", False) else 4)
        suit = choose_dingque_suit(player.hand_tiles, meld_count=meld_count)
    else:
        counts = {1: 0, 2: 0, 3: 0}
        for t in player.hand_tiles:
            counts[t // 10] = counts.get(t // 10, 0) + 1
        suit = min(counts, key=lambda s: counts[s])
    await self.action_queues[player_index].put({"action_type": "dingque", "target_tile": suit})
    self.action_events[player_index].set()


async def broadcast_dingque_done(self):
    """定缺完成：广播各家定缺花色（自己可见全部，用于头像图标）。"""
    self.server_action_tick += 1
    player_to_dingque = {p.player_index: getattr(p, 'dingque_suit', 0) for p in self.player_list}
    for current_player in self.player_list:
        try:
            if "offline" in current_player.tag_list or current_player.user_id < 10:
                continue
            if current_player.user_id in self.game_server.user_id_to_connection:
                player_conn = self.game_server.user_id_to_connection[current_player.user_id]
                response = Response(
                    type="gamestate/sichuan/dingque_done", success=True, message="定缺完成",
                    show_result_info=Show_result_info(
                        hu_class="dingque_done",
                        action_tick=self.server_action_tick,
                        player_to_dingque=player_to_dingque,
                    ),
                )
                await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
                await self.send_to_realtime_spectators(current_player.player_index, response)
        except Exception as e:
            logger.error(f"四川 dingque_done 广播失败 {current_player.user_id}: {e}")
    # 卡片落位后才发首个行牌询问，不占用玩家的操作倒计时。
    if all(suit in (1, 2, 3) for suit in player_to_dingque.values()) and len(player_to_dingque) == 4:
        await asyncio.sleep(DINGQUE_REVEAL_DELAY_SEC)


async def broadcast_ask_hand_action(self):
    self.server_action_tick += 1
    prepare_action_window(self, new_ask=True)
    begin_ask_round(self)
    # 当前行动者优先 await；其余座位 schedule，避免 post_gap/延迟鸣牌卡住出牌权
    seat_order = [self.current_player_index] + [
        i for i in range(len(self.player_list)) if i != self.current_player_index
    ]
    for i in seat_order:
        current_player = self.player_list[i]
        try:
            if "offline" in current_player.tag_list:
                if self.action_dict.get(i, []):
                    start_owned_task(self, offline_auto_action(self, i, self.action_dict[i], bot_ask_hand_game_status(self, i)))
                continue
            # 机器人 user_id < 10 整段视为机器人，分发对应 AI
            if current_player.user_id == 0:
                if self.action_dict.get(i, []):
                    start_owned_task(self, auto_cut_action(self, i, self.action_dict[i], bot_ask_hand_game_status(self, i)))
                continue
            elif current_player.user_id == 2:
                if self.action_dict.get(i, []):
                    start_owned_task(self, smart_bot_action(self, i, self.action_dict[i], bot_ask_hand_game_status(self, i)))
                continue
            elif current_player.user_id == 3:
                if self.action_dict.get(i, []):
                    start_owned_task(self, heuristic_bot_action(self, i, self.action_dict[i], bot_ask_hand_game_status(self, i)))
                continue
            elif current_player.user_id < 10:
                if self.action_dict.get(i, []):
                    logger.warning(
                        f"未知保留机器人 user_id={current_player.user_id}，按摸切机器人处理 seat={i}"
                    )
                    start_owned_task(self, auto_cut_action(self, i, self.action_dict[i], bot_ask_hand_game_status(self, i)))
                continue
            response = Response(
                type="gamestate/sichuan/broadcast_hand_action", success=True,
                message="发牌并询问手牌操作",
                ask_hand_action_info=Ask_hand_action_info(
                    remaining_time=current_player.remaining_time,
                    player_index=self.current_player_index,
                    remain_tiles=max(0, len(self.tiles_list) - self.dead_wall_count),
                    action_list=self.action_dict[i],
                    action_tick=self.server_action_tick,
                    sbr_window=self.hint_window(i) if getattr(self, "is_sbr_exchange", False) else None,
                    kong_candidates=xueliu_post_hu_kong_candidates(self, i),
                    deal_tile_type=get_hand_draw_source(self, self.current_player_index),
                ),
            )
            is_actor = i == self.current_player_index
            await _send_ask_response_to_viewer(self, i, response, block=is_actor)
        except Exception as e:
            logger.error(f"四川 ask_hand 广播失败 {current_player.user_id}: {e}")
    if hasattr(self, 'spectator_manager'):
        self.spectator_manager.record_ask_hand(self.current_player_index, self.action_dict.get(self.current_player_index, []))


async def _auto_xueliu_throw_three(self, player_index: int) -> None:
    """机器人/掉线玩家的选三张，走与真人相同的状态校验入口。"""
    action_tick = self.server_action_tick
    action = self.xueliu_opening_action
    if getattr(self, "is_xueliu_doubles", False) and getattr(self, "exchange_stage", 0) == 2:
        # 后手提示送达后留出观察队友花色的时间，不随房间机器人速度缩短。
        await asyncio.sleep(XUELIU_DOUBLES_SECOND_EXCHANGE_DELAY_SEC)
    if (self.server_action_tick != action_tick
            or self.game_status != "waiting_xueliu_throw"
            or action not in self.action_dict.get(player_index, [])
            or getattr(self, "lifecycle_state", "running") != "running"):
        return
    chosen = self._default_xueliu_throw_tiles(player_index)
    await self.action_queues[player_index].put({
        "action_type": action,
        "selected_tiles": chosen,
        "_action_tick": action_tick,
    })
    self.action_events[player_index].set()


def _exchange_view(self, index):
    return self.exchange_view(index) if hasattr(self, "exchange_view") else None


def _exchange_animation_response(self, index):
    return Response(
        type="gamestate/sichuan/broadcast_hand_action", success=True,
        message="掷骰确定换牌方向" if self.game_status == "sbr_exchange_dice" else "换牌中",
        ask_hand_action_info=Ask_hand_action_info(
            xueliu_exchange=_exchange_view(self, index), remaining_time=0, step_remaining=0,
            player_index=index, remain_tiles=max(0, len(self.tiles_list) - self.dead_wall_count),
            action_list=[], action_tick=self.server_action_tick,
        ),
    )


async def broadcast_xueliu_exchange_animation(self):
    for i, player in enumerate(self.player_list):
        response = _exchange_animation_response(self, i)
        try:
            connection = self.game_server.user_id_to_connection.get(player.user_id) if player.user_id >= 10 else None
            if connection is not None and "offline" not in player.tag_list:
                await send_game_packet(self, connection.websocket, response.model_dump(exclude_none=True))
            await self.send_to_realtime_spectators(i, response)
        except Exception as exc:
            logger.error("血流双打换牌动画发送失败 player=%s: %s", i, exc)


async def broadcast_xueliu_throw_three_ask(self):
    """询问当前选牌组，其余玩家只收等待状态；标准四川不会调用。"""
    begin_ask_round(self)
    auto_players = []
    for i, player in enumerate(self.player_list):
        try:
            if player.user_id < 10 or "offline" in player.tag_list:
                if self.action_dict.get(i):
                    auto_players.append(i)
                continue
            if player.user_id not in self.game_server.user_id_to_connection:
                if self.action_dict.get(i):
                    auto_players.append(i)
                continue
            response = Response(
                type="gamestate/sichuan/broadcast_hand_action",
                success=True,
                message="请选择三张同花牌",
                ask_hand_action_info=Ask_hand_action_info(
                    xueliu_exchange=_exchange_view(self, i),
                    remaining_time=max(self.step_time, 10),
                    step_remaining=0,
                    player_index=i,
                    remain_tiles=max(0, len(self.tiles_list) - self.dead_wall_count),
                    action_list=self.action_dict.get(i, []),
                    action_tick=self.server_action_tick,
                ),
            )
            await _send_ask_response_to_viewer(self, i, response)
        except Exception as exc:
            logger.error("四川血流选三张询问失败 player=%s: %s", i, exc)
    # 先发完阶段提示，再并行开始自动选牌，避免排在前面的机器人抢先完成。
    for i in auto_players:
        start_owned_task(self, _auto_xueliu_throw_three(self, i))


async def broadcast_ask_other_action(self, remaining_time_override: Optional[int] = None, is_tactical_recheck: bool = False):
    cut_tile = self.jiagang_tile if self.game_status == "waiting_action_qianggang" else self.player_list[self.current_player_index].discard_tiles[-1]
    if not is_tactical_recheck:
        self._tactical_hu_claimants = set()
    self.server_action_tick += 1
    self._real_time_recheck = is_tactical_recheck
    prepare_action_window(self, new_ask=True, is_tactical_recheck=is_tactical_recheck)
    begin_ask_round(self)
    for i, current_player in enumerate(self.player_list):
        try:
            required_hu = is_xueliu_required_hu(self, i)
            if required_hu and (current_player.user_id < 10 or "offline" in current_player.tag_list):
                continue  # 必和由 wait_action 直接处理，不等待机器人/断线托管计时。
            if "offline" in current_player.tag_list:
                if self.action_dict.get(i, []):
                    start_owned_task(self, offline_auto_action(self, i, self.action_dict[i], self.game_status))
                continue
            # 机器人 user_id < 10 整段视为机器人，分发对应 AI
            if current_player.user_id == 0:
                if self.action_dict.get(i, []):
                    start_owned_task(self, auto_cut_action(self, i, self.action_dict[i], self.game_status))
                continue
            elif current_player.user_id == 2:
                if self.action_dict.get(i, []):
                    start_owned_task(self, smart_bot_action(self, i, self.action_dict[i], self.game_status))
                continue
            elif current_player.user_id == 3:
                if self.action_dict.get(i, []):
                    start_owned_task(self, heuristic_bot_action(self, i, self.action_dict[i], self.game_status))
                continue
            elif current_player.user_id < 10:
                if self.action_dict.get(i, []):
                    logger.warning(
                        f"未知保留机器人 user_id={current_player.user_id}，按摸切机器人处理 seat={i}"
                    )
                    start_owned_task(self, auto_cut_action(self, i, self.action_dict[i], self.game_status))
                continue
            remaining_time_for_player = (
                remaining_time_override if remaining_time_override is not None else current_player.remaining_time
            )
            if self.action_dict.get(i):
                ask_fields = dict(
                    remaining_time=remaining_time_for_player,
                    action_list=[] if required_hu else self.action_dict[i],
                    sbr_window=self.hint_window(i, cut_tile) if getattr(self, "is_sbr_exchange", False) else None,
                    cut_tile=cut_tile,
                    action_tick=self.server_action_tick,
                    is_tactical_recheck=is_tactical_recheck if is_tactical_recheck else None,
                )
                if not required_hu:
                    ask_fields.update(claim_clock_fields(self, i))
                response = Response(
                    type="gamestate/sichuan/ask_other_action", success=True, message="询问操作",
                    ask_other_action_info=Ask_other_action_info(**ask_fields),
                )
                await _send_ask_response_to_viewer(self, i, response, block=is_tactical_recheck)
            elif not is_tactical_recheck:
                response = Response(
                    type="gamestate/sichuan/ask_other_action", success=True, message="询问操作",
                    ask_other_action_info=Ask_other_action_info(
                        remaining_time=remaining_time_for_player,
                        action_list=[],
                        sbr_window=self.hint_window(i, cut_tile) if getattr(self, "is_sbr_exchange", False) else None,
                        cut_tile=cut_tile,
                        action_tick=self.server_action_tick,
                    ),
                )
                await _send_ask_response_to_viewer(self, i, response, block=False)
        except Exception as e:
            logger.error(f"四川 ask_other 广播失败 {current_player.user_id}: {e}")


def _reconnect_clock(self, player):
    return reconnect_clock(self, player)


async def reconnected_send_pending_ask_for_viewer(
    self,
    connection_user_id: int,
    view_player_index: int,
):
    """按指定座位视角向连接补发当前操作询问（实时观战快照与断线重连共用）。"""
    if connection_user_id not in self.game_server.user_id_to_connection:
        return
    if view_player_index < 0 or view_player_index >= len(self.player_list):
        return
    player_conn = self.game_server.user_id_to_connection[connection_user_id]
    player = self.player_list[view_player_index]
    remaining_sent, step_sent = _reconnect_clock(self, player)
    if self.game_status == "waiting_dingque" and self.action_dict.get(view_player_index):
        response = Response(
            type="gamestate/sichuan/ask_dingque", success=True, message="请选择定缺花色",
            ask_hand_action_info=Ask_hand_action_info(
                remaining_time=max(1, int(getattr(self, "dingque_deadline", time.time()) - time.time() + 0.999)), step_remaining=0, player_index=view_player_index,
                remain_tiles=max(0, len(self.tiles_list) - self.dead_wall_count),
                action_list=self.action_dict.get(view_player_index, []), action_tick=self.server_action_tick,
                deal_tile_type=get_hand_draw_source(self, self.current_player_index),
            ),
        )
        await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
    elif self.game_status in ("sbr_exchange_dice", "xueliu_exchange_animation") and hasattr(self, "exchange_view"):
        await send_game_packet(self, player_conn.websocket, _exchange_animation_response(self, view_player_index).model_dump(exclude_none=True))
    elif self.game_status == "waiting_xueliu_throw" and (self.action_dict.get(view_player_index)
            or getattr(self, "xueliu_exchange", False)):
        response = Response(
            type="gamestate/sichuan/broadcast_hand_action", success=True,
            message="请选择三张同花牌",
            ask_hand_action_info=Ask_hand_action_info(
                xueliu_exchange=_exchange_view(self, view_player_index),
                remaining_time=max(0, int(getattr(self, "xueliu_throw_deadline", time.time()) - time.time() + 0.999)),
                step_remaining=0,
                player_index=view_player_index,
                remain_tiles=max(0, len(self.tiles_list) - self.dead_wall_count),
                action_list=self.action_dict.get(view_player_index, []),
                action_tick=self.server_action_tick,
            ),
        )
        await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
    elif self.game_status == "waiting_hand_action" and view_player_index == self.current_player_index:
        response = Response(
            type="gamestate/sichuan/broadcast_hand_action", success=True, message="发牌并询问手牌操作",
            ask_hand_action_info=Ask_hand_action_info(
                remaining_time=remaining_sent, step_remaining=step_sent, player_index=self.current_player_index,
                remain_tiles=max(0, len(self.tiles_list) - self.dead_wall_count),
                action_list=self.action_dict.get(view_player_index, []), action_tick=self.server_action_tick,
                sbr_window=self.hint_window(view_player_index) if getattr(self, "is_sbr_exchange", False) else None,
                kong_candidates=xueliu_post_hu_kong_candidates(self, view_player_index),
            ),
        )
        await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
    elif self.game_status in ("waiting_action_after_cut", "waiting_action_qianggang") and self.action_dict.get(view_player_index):
        cut_tile = self.jiagang_tile if self.game_status == "waiting_action_qianggang" else self.player_list[self.current_player_index].discard_tiles[-1]
        ask_fields = dict(
            remaining_time=remaining_sent, step_remaining=step_sent,
            action_list=[] if is_xueliu_required_hu(self, view_player_index) else self.action_dict[view_player_index],
            sbr_window=self.hint_window(view_player_index, cut_tile) if getattr(self, "is_sbr_exchange", False) else None,
            cut_tile=cut_tile, action_tick=self.server_action_tick,
        )
        ask_fields.update(claim_clock_fields(self, view_player_index))
        response = Response(
            type="gamestate/sichuan/ask_other_action", success=True, message="询问操作",
            ask_other_action_info=Ask_other_action_info(**ask_fields),
        )
        await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
        if (initial_real_time(self) and connection_user_id == player.user_id
                and self.server_action_tick == ask_fields["action_tick"]):
            # The new connection can deliver before a blocked old socket.
            # Spectator snapshots must never start a player's clock.
            note_ask_delivered(self, view_player_index)


async def reconnected_send_pending_ask(self, user_id: int):
    reconnect_idx = next((i for i, p in enumerate(self.player_list) if p.user_id == user_id), None)
    if reconnect_idx is None:
        return
    await reconnected_send_pending_ask_for_viewer(self, user_id, reconnect_idx)


async def broadcast_do_action(self, action_list: List[str], action_player: int,
                              cut_tile: int = None, cut_class: bool = None, cut_tile_index: int = None,
                              deal_tile: int = None, combination_target: str = None,
                              combination_mask: List[int] = None, is_mo_gang: bool = None,
                              gang_score_changes: Dict[int, int] = None, gang_score_type: str = None,
                              is_claim: bool = False, silent: bool = False,
                              cut_from_player: int = None, is_timeout_action: bool = False):
    _sync_xueliu_score_history(self)
    if not is_claim and not silent and getattr(self, "_tactical_silent_action", False):
        silent = True
        self._tactical_silent_action = False
    if not is_claim:
        update_hand_draw_source(self, action_list, action_player)
        self.server_action_tick += 1
        if hasattr(self, "_ask_broadcast_time"):
            delattr(self, "_ask_broadcast_time")
    elif action_list and cut_tile is not None:
        from ..public.game_record_manager import track_claim_application
        track_claim_application(self, action_player, action_list[0], cut_tile)
        if action_list[0] == "hu":
            self._tactical_hu_claimants.add(action_player)

    interval_active = claim_protection_enabled(self) and getattr(self, "_cp_active", False)
    is_cut = bool(action_list) and action_list[0] == "cut"
    if is_cut:
        from ..public.claim_protection import begin_discard
        begin_discard(self, action_player)
    is_real_meld = (not is_claim) and bool(action_list) and action_list[0] in REAL_MELD_ACTIONS
    cut_already_revealed = getattr(self, "_cp_cut_flushed", False)

    # 服务器驱动节奏：实际鸣牌与战术申请（is_claim）都先 flush 暂存 cut，
    # 受保护观众的鸣牌/申请在循环外内联延迟 gap 后发送（保证 wire 顺序 = 逻辑顺序），
    # 客户端按到达顺序即时呈现，无需 meld_reveal_delay 与补帧跳延迟启发式。
    protected_meld_delay = 0.0
    if interval_active and (is_real_meld or is_claim):
        protected_meld_delay = await prepare_protected_meld_for_viewers(
            self,
            _send_do_action_payload_to_viewer,
        )

    deferred_protected_sends = []  # [(viewer_index, payload)] 延迟 gap 后发给受保护观众

    for i, current_player in enumerate(self.player_list):
        try:
            if "offline" in current_player.tag_list or current_player.user_id == 0:
                continue
            if current_player.user_id < 10:
                continue

            protected = interval_active and is_protected_viewer(self, i)

            if protected and is_real_meld:
                viewer_silent = silent if cut_already_revealed else False
            else:
                viewer_silent = silent

            payload = _build_do_action_payload(
                self,
                action_list,
                action_player,
                i,
                cut_tile=cut_tile,
                cut_class=cut_class,
                cut_tile_index=cut_tile_index,
                deal_tile=deal_tile,
                combination_mask=combination_mask,
                combination_target=combination_target,
                is_claim=is_claim,
                silent=viewer_silent,
                is_mo_gang=is_mo_gang,
                gang_score_changes=gang_score_changes,
                gang_score_type=gang_score_type,
                cut_from_player=cut_from_player,
                is_timeout_action=is_timeout_action,
            )

            if protected and is_cut:
                from ..public.claim_protection import stage_protected_cut
                async def protected_cut(vi=i, p=dict(payload, silent=None)):
                    await _deliver_do_action_payload_to_viewer(self, vi, p)
                stage_protected_cut(self, i, payload, protected_cut)
                stash_protected_cut_payload(self, i, payload)
                continue

            if is_real_meld or is_claim:
                from ..public.claim_protection import schedule_meld
                async def paced_meld(vi=i, p=payload):
                    await _deliver_do_action_payload_to_viewer(self, vi, p)
                if schedule_meld(self, i, paced_meld, protected=protected):
                    if protected and is_real_meld:
                        mark_post_meld_gap(self, i)
                    continue

            if protected and (is_real_meld or is_claim) and protected_meld_delay > 0:
                deferred_protected_sends.append((i, payload, is_real_meld))
                continue

            if current_player.user_id in self.game_server.user_id_to_connection:
                await _send_do_action_payload_to_viewer(self, i, payload)
                if protected and is_real_meld:
                    mark_post_meld_gap(self, i)
        except Exception as e:
            logger.error(f"四川 do_action 广播失败 {current_player.user_id}: {e}")

    if deferred_protected_sends:
        from ..public.outbound_pipe import schedule_viewer_send

        for i, payload, defer_real_meld in deferred_protected_sends:
            def _make_send(vi=i, p=payload):
                async def _do():
                    await _deliver_do_action_payload_to_viewer(self, vi, p)
                return _do

            schedule_viewer_send(
                self, i, _make_send(), delay_before=protected_meld_delay,
            )
            if defer_real_meld:
                mark_post_meld_gap(self, i)

    if interval_active and is_cut:
        arm_claim_protection_timer(self, _send_do_action_payload_to_viewer)

    if interval_active and is_real_meld:
        end_claim_protection_interval(self)


def _build_do_action_payload(
    self,
    action_list,
    action_player,
    viewer_index,
    *,
    cut_tile=None,
    cut_class=None,
    cut_tile_index=None,
    deal_tile=None,
    combination_mask=None,
    combination_target=None,
    is_claim=False,
    silent=False,
    is_mo_gang=None,
    gang_score_changes=None,
    gang_score_type=None,
    cut_from_player=None,
    is_timeout_action=False,
):
    viewer_deal_tile = sanitize_deal_tile_for_viewer(deal_tile, action_player, viewer_index)
    if getattr(self, "hide_moqie", False) and action_list and action_list[0] == "cut":
        cut_class = False
        if viewer_index != action_player:
            cut_tile_index = None
    return {
        "action_list": action_list,
        "duplicate_remaining_tiles": self.tiles_list.remaining_counts() if hasattr(self.tiles_list, "remaining_counts") else None,
        "sichuan_wall_masks": wall_display_masks(self),
        "draw_from_seat": (getattr(self, "duplicate_last_draw", None) or {}).get("draw_from_seat") if deal_tile is not None else None,
        "action_player": action_player,
        "action_tick": self.server_action_tick,
        "cut_tile": cut_tile,
        "cut_class": cut_class,
        "cut_tile_index": cut_tile_index,
        "is_timeout_action": True if is_timeout_action else None,
        "deal_tile": viewer_deal_tile,
        "combination_mask": combination_mask,
        "combination_target": combination_target,
        "is_claim": True if is_claim else None,
        "silent": True if silent else None,
        "is_mo_gang": is_mo_gang,
        "gang_score_changes": gang_score_changes,
        "gang_score_type": gang_score_type,
        "cut_from_player": cut_from_player,
    }


async def _deliver_do_action_payload_to_viewer(
    self, viewer_index: int, payload: dict, msg_type: str = "gamestate/sichuan/do_action"
):
    current_player = self.player_list[viewer_index]
    if "offline" in current_player.tag_list or current_player.user_id == 0:
        return
    if current_player.user_id < 10:
        return
    if current_player.user_id not in self.game_server.user_id_to_connection:
        return
    player_conn = self.game_server.user_id_to_connection[current_player.user_id]
    response = Response(
        type=msg_type,
        success=True,
        message="返回操作内容",
        do_action_info=Do_action_info(**payload),
    )
    await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
    await self.send_to_realtime_spectators(current_player.player_index, response)



async def _send_do_action_payload_to_viewer(
    self, viewer_index: int, payload: dict, msg_type: str = "gamestate/sichuan/do_action"
):
    from ..public.outbound_pipe import send_to_viewer


    async def _do():
        await _deliver_do_action_payload_to_viewer(self, viewer_index, payload, msg_type)

    from ..public.claim_protection import send_cut
    if payload.get("action_list") == ["cut"] and await send_cut(self, viewer_index, payload, _do):
        return
    await send_to_viewer(self, viewer_index, _do, delay_before=take_post_meld_gap_delay(self, viewer_index))


def _sync_final_score_history(state, info):
    if getattr(state, "is_xueliu", False):
        return  # Blood-flow already upserts its running hand at every action.
    if not (info.get("liuju_status_final") or info.get("next_status") in ("round_end_by_ready", "match_end")):
        return
    if info.get("round_continues") or info.get("defer_score_settlement"):
        return
    for player in state.player_list:
        if not player.round_number_history or player.round_number_history[-1] != state.current_round:
            player.round_number_history.append(state.current_round)
            player.score_history.append("0")
        delta = player.score - sum(int(value) for value in player.score_history[:-1])
        player.score_history[-1] = f"+{delta}" if delta > 0 else str(delta)


async def broadcast_result(self, hu_class: str, **kwargs):
    """通用结算广播：透传 Show_result_info 字段（四川扩展见 kwargs）。"""
    _sync_xueliu_score_history(self)
    _sync_final_score_history(self, kwargs)
    if getattr(self, "_sichuan_grouped_endgame", False) and kwargs.get("liuju_step") != "reveal_hu":
        kwargs["sichuan_grouped_endgame"] = True
    if getattr(self, "is_doubles", False) and kwargs.get("defer_score_settlement"):
        # 局中只公开和牌事实；队友也不能通过番型推断隐藏手牌。
        kwargs.pop("hu_fan", None)
        kwargs.pop("hu_score", None)
    silent = kwargs.pop("silent", False)
    hu_claimants = getattr(self, "_tactical_hu_claimants", set())
    winner = kwargs.get("hepai_player_index")
    if winner is not None and hu_class.startswith("hu_"):
        # 多家可先后申请和牌；按玩家去重，不能只静音第一家的结算。
        silent = silent or winner in hu_claimants
        hu_claimants.discard(winner)
        self._tactical_silent_action = False
    elif not silent and getattr(self, "_tactical_silent_action", False):
        silent = True
        self._tactical_silent_action = False
    self.server_action_tick += 1
    for current_player in self.player_list:
        try:
            payload = dict(kwargs)
            payload = _viewer_sichuan_hu_payload(payload, current_player.player_index, public_win_tile=getattr(self, "is_xueliu", False))
            response = Response(
                type="gamestate/sichuan/show_result", success=True, message="显示结算结果",
                show_result_info=Show_result_info(
                    hu_class=hu_class,
                    action_tick=self.server_action_tick,
                    silent=True if silent else None,
                    **payload,
                ),
            )
            remember_result(self, response, current_player.player_index)
            if "offline" in current_player.tag_list or current_player.user_id == 0:
                continue
            if current_player.user_id in self.game_server.user_id_to_connection:
                player_conn = self.game_server.user_id_to_connection[current_player.user_id]
                from ..public.outbound_pipe import send_to_viewer

                async def _do(conn=player_conn, resp=response, idx=current_player.player_index):
                    await send_game_packet(self, conn.websocket, resp.model_dump(exclude_none=True))
                    await self.send_to_realtime_spectators(idx, resp)

                await send_to_viewer(
                    self,
                    current_player.player_index,
                    _do,
                    delay_before=take_post_meld_gap_delay(self, current_player.player_index),
                )
        except Exception as e:
            logger.error(f"四川 show_result 广播失败 {current_player.user_id}: {e}")


async def broadcast_xueliu_continue(self):
    """局中和牌后同步手牌、累计和牌张与锁手状态，不重启客户端回合。"""
    from ..public.outbound_pipe import send_to_viewer
    for player in self.player_list:
        conn = self.game_server.user_id_to_connection.get(player.user_id)
        if conn is None or "offline" in player.tag_list:
            continue
        info = GameInfo(**{**_base_game_info(self), 'players_info': _build_players_info(self, player.user_id)})
        response = Response(type="gamestate/sichuan/xueliu_continue", success=True,
                            message="血流续打状态", game_info=info)
        async def send(conn=conn, response=response, index=player.player_index):
            await send_game_packet(self, conn.websocket, response.model_dump(exclude_none=True))
            await self.send_to_realtime_spectators(index, response)
        await send_to_viewer(self, player.player_index, send)


def _viewer_sichuan_hu_payload(kwargs: dict, viewer_index: int, *, public_win_tile: bool = False) -> dict:
    """自摸和牌张：仅和牌者本人可见真实 tile id（0=牌背且不可 peek）。"""
    payload = dict(kwargs)
    hepai_tile = payload.get("hepai_tile")
    winner_index = payload.get("hepai_player_index")
    if not public_win_tile and payload.get("is_zimo") and hepai_tile is not None and winner_index is not None:
        if viewer_index != winner_index:
            payload["hepai_tile"] = 0
    return payload


async def broadcast_game_end(self):
    from ...match.settlement import rating_result_fields
    from .board_settlement import match_summary
    sichuan_match = match_summary(self)
    self.server_action_tick += 1
    player_final_data = {}
    for player in self.player_list:
        player_final_data[str(player.player_index)] = Player_final_data(
            **({"team_id": player.team_id, "team_score": self.team_result["scores"][player.team_id],
                "team_match_points": self.team_result["match_points"][player.team_id],
                "team_result_reason": self.team_result["reason"]} if getattr(self, "is_team_game", False) else {}),
            **({"team_small_score": self.team_result["small_scores"][player.team_id],
                "team_imp_score": self.team_result["imp_scores"][player.team_id]}
               if getattr(self, "duplicate_match", None) else {}),
            competition_points=getattr(player, "competition_points", None),
            **rating_result_fields(player),
            rank=player.record_counter.rank_result, score=player.score, pt=0,
            username=player.username, original_player_index=player.original_player_index,
        )
    for current_player in self.player_list:
        try:
            if "offline" in current_player.tag_list or current_player.user_id == 0:
                continue
            if current_player.user_id in self.game_server.user_id_to_connection:
                player_conn = self.game_server.user_id_to_connection[current_player.user_id]
                response = Response(
                    type="gamestate/sichuan/game_end", success=True, message="游戏结束",
                    game_end_info=Game_end_info(
                        sichuan_match=sichuan_match,
                        duplicate_match=self.duplicate_match.public_info(self.duplicate_table) if getattr(self, "duplicate_match", None) else None,
                        team_result=getattr(self, "team_result", None),
                        master_seed=None if getattr(self, "duplicate_key", None) else self.master_seed,
                        commitment=None if getattr(self, "duplicate_key", None) else self.commitment,
                        salt=None if getattr(self, "duplicate_key", None) else self.salt,
                        **duplicate_fields(self),
                        player_final_data=player_final_data,
                        record_detail=local_record_detail_for_end(self),
                    ),
                )
                await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
                await self.send_to_realtime_spectators(current_player.player_index, response)
        except Exception as e:
            logger.error(f"四川 game_end 广播失败 {current_player.user_id}: {e}")


async def broadcast_refresh_player_tag_list(self):
    if getattr(self, "is_sbr_exchange", False):
        self.record_passed_fans()
    for current_player in self.player_list:
        try:
            if "offline" in current_player.tag_list or current_player.user_id == 0:
                continue
            if current_player.user_id in self.game_server.user_id_to_connection:
                player_to_tag_list = {
                    p.player_index: tag_list_for_viewer(
                        p.tag_list, p.player_index, current_player.player_index,
                    )
                    for p in self.player_list
                }
                refresh_tag_info = Refresh_player_tag_list_info(player_to_tag_list=player_to_tag_list)
                player_conn = self.game_server.user_id_to_connection[current_player.user_id]
                response = Response(type="refresh_player_tag_list", success=True,
                                    message="刷新玩家标签列表", refresh_player_tag_list_info=refresh_tag_info)
                await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
                await self.send_to_realtime_spectators(current_player.player_index, response)
        except Exception as e:
            logger.error(f"四川 refresh_tag 广播失败 {current_player.user_id}: {e}")


async def broadcast_ready_status(self):
    prepare_ready_window(self)
    player_to_ready = ready_status_by_seat(self)
    ready_info = Ready_status_info(player_to_ready=player_to_ready)
    for current_player in self.player_list:
        try:
            if "offline" in current_player.tag_list or current_player.user_id == 0:
                continue
            if current_player.user_id in self.game_server.user_id_to_connection:
                player_conn = self.game_server.user_id_to_connection[current_player.user_id]
                response = Response(type="gamestate/sichuan/ready_status", success=True,
                                    message="准备状态更新", ready_status_info=ready_info)
                await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
                await self.send_to_realtime_spectators(current_player.player_index, response)
        except Exception as e:
            logger.error(f"四川 ready_status 广播失败 {current_player.user_id}: {e}")
