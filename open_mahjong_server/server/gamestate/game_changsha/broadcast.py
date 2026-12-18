from ..public.settlement_sync import send_game_packet, remember_result
from ..public.action_window import prepare_action_window, prepare_ready_window
from ..public.ready_phase import ready_status_by_seat
from ..public.ask_timing import send_ask_response_to_viewer as _send_ask_response_to_viewer
from ...response import Response,GameInfo,Ask_hand_action_info,Ask_other_action_info,Do_action_info,Show_result_info,Game_end_info,Player_final_data,Switch_seat_info,Refresh_player_tag_list_info,Ready_status_info
from typing import List, Dict, Optional
import logging
import asyncio
import math
import time
from ..public.lifecycle import start_owned_task
from ..public.ai.auto_cut_ai import auto_cut_action
from .bot import changsha_smart_bot_action as smart_bot_action
from ..public.deal_tile_view import sanitize_deal_tile_for_viewer
from ..public.hand_slot_utils import bot_ask_hand_game_status, has_draw_slot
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
from ..public.ask_timing import begin_ask_round, reconnect_clock
from ...game_calculation.changsha.changsha_hepai_check import INITIAL_HU_NAMES

logger = logging.getLogger(__name__)




def _forced_cut_tiles_for_hand_ask(self, player_index: int) -> List[int]:
    """返回本次手牌操作中由服务端限定的可出牌。"""
    forced_cut_tiles = list(getattr(self, "forced_cut_tiles", []) or [])
    forced_cut_tile = getattr(self, "forced_cut_tile", None)
    if not forced_cut_tiles and forced_cut_tile is not None:
        forced_cut_tiles = [forced_cut_tile]
    if forced_cut_tiles:
        return forced_cut_tiles

    player = self.player_list[player_index]
    if (
        getattr(player, "open_kong_locked", False)
        and has_draw_slot(player)
        and player.hand_tiles
    ):
        return [player.hand_tiles[-1]]
    return []

# 广播游戏开始/重连 方法
def _build_game_start_payload_for_viewer(self, viewer_index: int, *, private_notices: bool = True) -> dict:
    """按指定座位视角构建 game_start 的 game_info 载荷（与 broadcast_game_start 完全一致）。"""
    # 基础游戏信息（与国标一致固定下发 sub_rule、hepai_limit，供 NormalGameStateManager 番表/起和用）
    base_game_info = {
        'room_id': self.room_id, # 房间ID
        'gamestate_id': self.gamestate_id, # 游戏状态ID
        "tips": self.tips, # 是否提示
        "count_tips": getattr(self, "count_tips", False),
        "pointer_tips": getattr(self, "pointer_tips", True),
        'current_player_index': self.current_player_index, # 当前轮到的玩家索引
        "action_tick": self.server_action_tick, # 操作帧
        'max_round': self.max_round, # 最大局数
        'tile_count': len(self.tiles_list), # 牌山剩余牌数
        'commitment': self.commitment,  # 承诺值
        'salt': self.salt, # 盐字符串
        'current_round': self.current_round, # 当前轮数
        'step_time': self.step_time, # 步时
        'round_time': self.round_time, # 局时
        'room_type': self.room_type, # 房间类型（custom/match等）
        'room_rule': self.room_rule, # 房间规则（changsha）
        'sub_rule': getattr(self, 'sub_rule', 'changsha/classic_double_bird'), # 子规则
        'hepai_limit': getattr(self, 'hepai_limit', 1), # 长沙起和固定 1
        'open_cuohe': self.open_cuohe, # 是否开启错和
        'show_moqie_hint': getattr(self, 'show_moqie_hint', False), # 手摸切灰显
        'tactical_call': getattr(self, 'tactical_call', False), # 战术鸣牌
        'claim_protection': getattr(self, 'claim_protection', False), # 鸣牌保护
        'open_kong_replacement_count': getattr(self, 'open_kong_replacement_count', 2),
        'initial_hu_si_xi': getattr(self, 'initial_hu_enabled', {}).get(INITIAL_HU_NAMES["siXi"], True),
        'initial_hu_ban_ban_hu': getattr(self, 'initial_hu_enabled', {}).get(INITIAL_HU_NAMES["banBanHu"], True),
        'initial_hu_que_yi_se': getattr(self, 'initial_hu_enabled', {}).get(INITIAL_HU_NAMES["queYiSe"], True),
        'initial_hu_liu_liu_shun': getattr(self, 'initial_hu_enabled', {}).get(INITIAL_HU_NAMES["liuLiuShun"], True),
        'initial_hu_san_tong': getattr(self, 'initial_hu_enabled', {}).get(INITIAL_HU_NAMES["sanTong"], True),
        'bird_count': getattr(self, 'bird_count', 2),
        'dealer_bird': getattr(self, 'dealer_bird', True),
        'base_score_no_dealer': getattr(self, 'base_score_no_dealer', False),
        'small_hu_score': getattr(self, 'small_hu_score', 2),
        'big_hu_score': getattr(self, 'big_hu_score', 8),
        'detailed_config': {
            'small_hu_self_draw_only': getattr(self, 'small_hu_self_draw_only', False),
            'score_cap_type': getattr(self, 'score_cap_type', 'none'),
            'score_cap_value': getattr(self, 'score_cap_value', 0),
            'open_kong_dice': list(getattr(self, 'open_kong_dice', [])),
            'open_kong_wall_positions': list(getattr(self, 'open_kong_wall_positions', [])),
            'open_kong_player': self.current_player_index if getattr(self, 'forced_cut_tiles', []) else None,
            'open_kong_tiles': list(getattr(self, 'forced_cut_tiles', [])),
            **({'exchange_round_count': self.exchange_round_count} if getattr(self, 'exchange_round_count', None) is not None else {}),
        },
        'isPlayerSetRandomSeed': self.isPlayerSetRandomSeed, # 是否玩家设置了随机种子
        'players_info': [] # ↓玩家信息
    }
    from ..public.game_record_manager import build_player_entry_order_fields
    base_game_info.update(build_player_entry_order_fields(self))

    viewer_player = self.player_list[viewer_index]
    players_info = []
    for player in self.player_list:
        players_info.append({
            'user_id': player.user_id, # 用户ID
            'username': player.username, # 用户名（用于显示）
            'hand_tiles_count': len(player.hand_tiles), # 手牌数量
            'hand_tiles': player.hand_tiles if player.user_id == viewer_player.user_id else None,  # 只有视角玩家的手牌
            'discard_tiles': player.discard_tiles, # 弃牌
            'discard_origin_tiles': player.discard_origin_tiles, # 理论弃牌
            'combination_tiles': player.combination_tiles, # 组合
            "combination_mask": player.combination_mask, # 组合形状
            "huapai_list": player.huapai_list, # 花牌列表
            'remaining_time': player.remaining_time, # 剩余局时
            'player_index': player.player_index, # 东南西北位置
            'original_player_index': player.original_player_index, # 原始玩家索引 东南西北 0 1 2 3
            'score': player.score, # 分数
            "title_used": player.title_used, # 称号ID
            'profile_used': player.profile_used, # 使用的头像ID
            "avatar_frame_used": getattr(player, "avatar_frame_used", 0),
            'character_used': player.character_used, # 使用的角色ID
            'voice_used': player.voice_used, # 使用的音色ID
            'score_history': player.score_history, # 分数历史变化列表
            'tag_list': player.tag_list, # 标签列表
            'initial_hu_types': getattr(self, 'initial_hu_types', {}).get(player.player_index, []),
        })

    exchange_flow = getattr(self, "exchange_six", None)
    if exchange_flow is not None:
        base_game_info['exchange_six_info'] = exchange_flow.restore_payload(
            viewer_index, private_notices=private_notices
        )

    return {
        **base_game_info,
        'players_info': players_info,
        'self_hand_tiles': None, # 手牌在 PlayerInfo 中，不再使用 self_hand_tiles
    }


async def broadcast_game_start(self):
    """广播游戏开始信息"""
    ensure_hand_draw_source_round(self)

    # 为每个玩家发送消息
    for current_player in self.player_list:
        try:
            # 如果玩家掉线，跳过广播
            if "offline" in current_player.tag_list:
                logger.info(f"玩家 {current_player.username} 已掉线，跳过广播")
                continue

            # 机器人占用 user_id < 10 的保留段，无需网络广播
            if current_player.user_id < 10:
                continue

            # 如果 player_list 中有玩家在 self.game_server.user_id_to_connection:
            if current_player.user_id not in self.game_server.user_id_to_connection:
                logger.warning(f"玩家 {current_player.username} (user_id={current_player.user_id}) 未连接，跳过广播")
                continue

            player_conn = self.game_server.user_id_to_connection[current_player.user_id]
            game_info = GameInfo(**_build_game_start_payload_for_viewer(self, current_player.player_index))

            response = Response(
                type="gamestate/changsha/game_start",
                success=True,
                message="游戏开始",
                game_info=game_info,
            )

            await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
            await self.send_to_realtime_spectators(current_player.player_index, response)
            logger.info(f"已向玩家 {current_player.username} 发送游戏开始信息")
        except Exception as e:
            logger.error(f"向玩家 {current_player.username} (user_id={current_player.user_id}) 发送消息失败: {e}")
            # 允许广播出错，继续向其他玩家广播

    # 为观战系统记录局开始数据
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
    payload = _build_game_start_payload_for_viewer(self, view_player_index, private_notices=False)
    payload["view_player_index"] = view_player_index
    response = Response(
        type="gamestate/changsha/game_start",
        success=True,
        message="实时观战初始化",
        game_info=GameInfo(**payload),
    )
    await send_game_packet(self, conn.websocket, response.model_dump(exclude_none=True))
    logger.info(f"已向实时观战玩家 {spectator_user_id} 发送长沙 game_start（视角座位 {view_player_index}）")
    await reconnected_send_pending_ask_for_viewer(self, spectator_user_id, view_player_index)

# 广播询问手牌操作 补花 加杠 暗杠 自摸 出牌
async def broadcast_ask_hand_action(self):
    self.server_action_tick += 1
    prepare_action_window(self, new_ask=True)
    begin_ask_round(self)
    bot_status = "waiting_hand_action" if self.game_status == "waiting_gang_replacement_self_hu" else bot_ask_hand_game_status(self, self.current_player_index)
    forced_cut_tiles = _forced_cut_tiles_for_hand_ask(
        self, self.current_player_index
    )
    # 当前行动者优先 await；其余座位 schedule，避免 post_gap/延迟鸣牌卡住出牌权
    seat_order = [self.current_player_index] + [
        i for i in range(len(self.player_list)) if i != self.current_player_index
    ]
    for i in seat_order:
        current_player = self.player_list[i]
        try:
            # 如果玩家掉线，启动自动操作并跳过广播
            if "offline" in current_player.tag_list:
                logger.info(f"玩家 {current_player.username} 已掉线，跳过广播")
                if self.action_dict.get(i, []):
                    start_owned_task(self, auto_cut_action(self, i, self.action_dict[i], bot_status))
                continue

            # 机器人 user_id < 10 整段视为机器人，分发对应 AI
            if current_player.user_id == 0:
                if self.action_dict.get(i, []):
                    start_owned_task(self, auto_cut_action(self, i, self.action_dict[i], bot_status))
                continue
            elif current_player.user_id in (2, 3):
                if self.action_dict.get(i, []):
                    start_owned_task(self, smart_bot_action(self, i, self.action_dict[i], bot_status))
                continue
            elif current_player.user_id < 10:
                continue

            if i == self.current_player_index:
                response = Response(
                    type="gamestate/changsha/broadcast_hand_action",
                    success=True,
                    message="发牌，并询问手牌操作",
                    ask_hand_action_info = Ask_hand_action_info(
                        remaining_time=current_player.remaining_time,
                        player_index= self.current_player_index,
                        remain_tiles=len(self.tiles_list),
                        action_list=self.action_dict[i],
                        action_tick=self.server_action_tick,
                        deal_tile_type=get_hand_draw_source(self, self.current_player_index),
                        forced_cut_tiles=forced_cut_tiles or None
                    )
                )
            else:
                response = Response(
                    type="gamestate/changsha/broadcast_hand_action",
                    success=True,
                    message="发牌，并询问手牌操作",
                    ask_hand_action_info = Ask_hand_action_info(
                        remaining_time=current_player.remaining_time,
                        player_index= self.current_player_index,
                        remain_tiles=len(self.tiles_list),
                        action_list=self.action_dict[i],
                        action_tick=self.server_action_tick,
                        deal_tile_type=get_hand_draw_source(self, self.current_player_index),
                    )
                )
            is_actor = i == self.current_player_index
            await _send_ask_response_to_viewer(self, i, response, block=is_actor)
            logger.info(f"已向玩家 {current_player.username} 广播手牌操作信息 block={is_actor}")
        except Exception as e:
            logger.error(f"向玩家 {current_player.username} (user_id={current_player.user_id}) 广播手牌操作信息失败: {e}")
            # 允许广播出错，继续向其他玩家广播

    # 为观战系统记录 ask_hand tick
    if hasattr(self, 'spectator_manager'):
        self.spectator_manager.record_ask_hand(self.current_player_index, self.action_dict.get(self.current_player_index, []))

# 广播询问切牌后操作 碰 杠 胡
async def broadcast_ask_other_action(self, remaining_time_override: Optional[int] = None, is_tactical_recheck: bool = False):
    if self.game_status == "waiting_action_qianggang":
        cut_tile = self.jiagang_tile
    else:
        cut_tile = getattr(self, "current_claim_cut_tile", None)
    if cut_tile is None:
        if self.game_status in ("waiting_action_qianggang", "waiting_gang_replacement_ron"):
            logger.error("长沙荣和询问缺少服务端指定牌张: %s", self.game_status)
            return
        cut_tile = self.player_list[self.current_player_index].discard_tiles[-1]
    bot_game_status = (
        "waiting_action_after_cut"
        if self.game_status == "waiting_gang_replacement_ron"
        else self.game_status
    )
    self.server_action_tick += 1
    prepare_action_window(self, new_ask=True, is_tactical_recheck=is_tactical_recheck)
    begin_ask_round(self)
    track_discard_recheck = is_tactical_recheck and getattr(self, "_discard_tactical_responses", None) is not None
    if track_discard_recheck:
        self._discard_tactical_recheck = (self.server_action_tick, None)
    # 遍历列表时获取索引
    for i, current_player in enumerate(self.player_list):
        try:
            # 如果玩家掉线，启动自动操作并跳过广播
            if "offline" in current_player.tag_list:
                logger.info(f"玩家 {current_player.username} 已掉线，跳过广播")
                if self.action_dict.get(i, []):
                    start_owned_task(self, auto_cut_action(self, i, self.action_dict[i], bot_game_status))
                continue

            # 机器人 user_id < 10 整段视为机器人，分发对应 AI
            if current_player.user_id == 0:
                if self.action_dict.get(i, []):
                    start_owned_task(self, auto_cut_action(self, i, self.action_dict[i], bot_game_status))
                continue
            elif current_player.user_id in (2, 3):
                if self.action_dict.get(i, []):
                    start_owned_task(self, smart_bot_action(self, i, self.action_dict[i], bot_game_status))
                continue
            elif current_player.user_id < 10:
                continue

            remaining_time_for_player = remaining_time_override if remaining_time_override is not None else current_player.remaining_time
            if self.action_dict[i] != []:
                response = Response(
                    type="gamestate/changsha/ask_other_action",
                    success=True,
                    message="询问操作",
                    ask_other_action_info = Ask_other_action_info(
                        remaining_time=remaining_time_for_player,
                        action_list=self.action_dict[i],
                        cut_tile=cut_tile,
                        action_tick=self.server_action_tick,
                        is_tactical_recheck=is_tactical_recheck if is_tactical_recheck else None,
                    )
                )
                await _send_ask_response_to_viewer(self, i, response, block=is_tactical_recheck)
                logger.info(f"已向玩家 {current_player.username} 广播询问操作信息")
            elif not is_tactical_recheck:
                # 发送通用信息（战术鸣牌的再询问不需要给无可选操作的玩家额外发送通用通知）
                response = Response(
                    type="gamestate/changsha/ask_other_action",
                    success=True,
                    message="询问操作",
                    ask_other_action_info = Ask_other_action_info(
                        remaining_time=remaining_time_for_player,
                        action_list=[],
                        cut_tile=cut_tile,
                        action_tick=self.server_action_tick
                    )
                )
                await _send_ask_response_to_viewer(self, i, response, block=False)
                logger.info(f"已向玩家 {current_player.username} 广播通用询问操作信息")
        except Exception as e:
            logger.error(f"向玩家 {current_player.username} (user_id={current_player.user_id}) 广播询问操作信息失败: {e}")
            # 允许广播出错，继续向其他玩家广播

    # 与战术等待循环一致，从再问全部发出后开始计时。
    if track_discard_recheck:
        self._discard_tactical_recheck = (self.server_action_tick, time.monotonic() + float(self.tactical_grace_seconds))

    # 为观战系统记录 ask_other tick；战术鸣牌再询问不影响观战录制
    if hasattr(self, 'spectator_manager') and not is_tactical_recheck:
        player_action_map = {}
        for idx, actions in self.action_dict.items():
            if actions:
                player_action_map[idx] = actions
        if player_action_map:
            self.spectator_manager.record_ask_other(player_action_map, cut_tile)


def _reconnect_clock(self, player):
    """重连补发：(剩余局时, 剩余步时)。"""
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
    exchange_flow = getattr(self, "exchange_six", None)
    if exchange_flow is not None and self.game_status == "waiting_changsha_exchange_six":
        await exchange_flow.send_pending_ask(connection_user_id, view_player_index)
        return
    remaining_sent, step_sent = _reconnect_clock(self, player)
    if self.game_status in ("waiting_hand_action", "waiting_gang_replacement_self_hu", "waiting_initial_hu", "waiting_sea_bottom"):
        if view_player_index == self.current_player_index:
            response = Response(
                type="gamestate/changsha/broadcast_hand_action",
                success=True,
                message="发牌，并询问手牌操作",
                ask_hand_action_info=Ask_hand_action_info(
                    remaining_time=remaining_sent,
                    step_remaining=step_sent,
                    player_index=self.current_player_index,
                    remain_tiles=len(self.tiles_list),
                    action_list=self.action_dict.get(view_player_index, []),
                    action_tick=self.server_action_tick,
                    deal_tile_type=get_hand_draw_source(self, self.current_player_index),
                    forced_cut_tiles=(
                        _forced_cut_tiles_for_hand_ask(self, view_player_index) or None
                    ),
                ),
            )
            await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
            logger.info(f"重连补发 ask_hand 给玩家 {player.username}，剩余时间 {remaining_sent}s")
    elif self.game_status in ("waiting_action_after_cut", "waiting_action_qianggang", "waiting_gang_replacement_ron"):
        if self.action_dict.get(view_player_index):
            if self.game_status == "waiting_action_qianggang":
                cut_tile = self.jiagang_tile
            else:
                cut_tile = getattr(self, "current_claim_cut_tile", None)
            if cut_tile is None:
                if self.game_status in ("waiting_action_qianggang", "waiting_gang_replacement_ron"):
                    logger.error("长沙重连缺少服务端指定牌张: %s", self.game_status)
                    return
                cut_tile = self.player_list[self.current_player_index].discard_tiles[-1]
            recheck = getattr(self, "_discard_tactical_recheck", None)
            is_tactical_recheck = recheck is not None and recheck[0] == self.server_action_tick
            if is_tactical_recheck:
                deadline = recheck[1]
                seconds = float(self.tactical_grace_seconds) if deadline is None else deadline - time.monotonic()
                remaining_sent, step_sent = max(0, math.ceil(seconds)), 0
            response = Response(
                type="gamestate/changsha/ask_other_action",
                success=True,
                message="询问操作",
                ask_other_action_info=Ask_other_action_info(
                    remaining_time=remaining_sent,
                    step_remaining=step_sent,
                    action_list=self.action_dict[view_player_index],
                    cut_tile=cut_tile,
                    action_tick=self.server_action_tick,
                    is_tactical_recheck=True if is_tactical_recheck else None,
                ),
            )
            await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
            logger.info(f"重连补发 ask_other 给玩家 {player.username}，剩余时间 {remaining_sent}s")


async def reconnected_send_pending_ask(self, user_id: int):
    """重连后若当前处于 ask_hand 或 ask_other 等待中，向该玩家补发对应消息；剩余时间按经过时间重算（与正常广播逻辑一致：ask_hand 仅当前出牌者收，ask_other 仅有待选操作的玩家收）。"""
    reconnect_idx = next((i for i, p in enumerate(self.player_list) if p.user_id == user_id), None)
    if reconnect_idx is None:
        return
    await reconnected_send_pending_ask_for_viewer(self, user_id, reconnect_idx)


# 广播操作
def _build_do_action_payload(
    self,
    action_list,
    action_player,
    viewer_index,
    *,
    cut_tile=None,
    cut_tiles=None,
    cut_class=None,
    cut_tile_index=None,
    deal_tile=None,
    deal_tiles=None,
    buhua_tile=None,
    combination_mask=None,
    combination_target=None,
    is_claim=False,
    silent=False,
    is_mo_gang=None,
    cut_from_player=None,
    sea_bottom_discard=None,
    is_timeout_action=False,
):
    viewer_mask = combination_mask
    viewer_target = combination_target
    open_kong_batch = "deal_gang_tile" in action_list and getattr(self, "pending_gang_forced_discard", False)
    # 换六张闷杠的私摸标量与公开补牌批次共用强制弃牌状态。
    if getattr(self, "exchange_six", None) is not None and not deal_tiles:
        open_kong_batch = False
    viewer_deal_tile = deal_tile if open_kong_batch else sanitize_deal_tile_for_viewer(deal_tile, action_player, viewer_index)
    viewer_deal_tiles = None
    if "deal_gang_tile" in action_list and not open_kong_batch:
        # 普通补张只给本家标量牌值；数组中的真实牌仅用于公开开杠批次。
        viewer_deal_tiles = None if action_player == viewer_index else [0]
    elif deal_tiles is not None:
        viewer_deal_tiles = list(deal_tiles) if open_kong_batch or action_player == viewer_index else [0 for _ in deal_tiles]
    return {
        "action_list": action_list,
        "action_player": action_player,
        "action_tick": self.server_action_tick,
        "cut_tile": cut_tile,
        "cut_tiles": cut_tiles,
        "cut_class": cut_class,
        "cut_tile_index": cut_tile_index,
        "is_timeout_action": True if is_timeout_action else None,
        "deal_tile": viewer_deal_tile,
        "deal_tiles": viewer_deal_tiles,
        "buhua_tile": buhua_tile,
        "combination_mask": viewer_mask,
        "combination_target": viewer_target,
        "is_claim": True if is_claim else None,
        "silent": True if silent else None,
        "is_mo_gang": is_mo_gang,
        "cut_from_player": cut_from_player,
        "sea_bottom_discard": sea_bottom_discard,
    }


async def _deliver_do_action_payload_to_viewer(
    self, viewer_index: int, payload: dict, msg_type: str = "gamestate/changsha/do_action"
):
    current_player = self.player_list[viewer_index]
    if "offline" in current_player.tag_list:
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
    self, viewer_index: int, payload: dict, msg_type: str = "gamestate/changsha/do_action"
):
    from ..public.outbound_pipe import send_to_viewer


    async def _do():
        await _deliver_do_action_payload_to_viewer(self, viewer_index, payload, msg_type)

    from ..public.claim_protection import send_cut
    if payload.get("action_list") == ["cut"] and await send_cut(self, viewer_index, payload, _do):
        return
    await send_to_viewer(self, viewer_index, _do, delay_before=take_post_meld_gap_delay(self, viewer_index))


async def broadcast_do_action(
    self,
    action_list: List[str],
    action_player: int,
    cut_tile: int = None,
    cut_tiles: List[int] = None,
    cut_class: bool = None,
    cut_tile_index: int = None,
    deal_tile: int = None,
    deal_tiles: List[int] = None,
    buhua_tile: int = None,
    combination_target: str = None,
    combination_mask: List[int] = None,
    is_claim: bool = False,
    silent: bool = False,
    is_mo_gang: bool = None,
    cut_from_player: int = None,
    sea_bottom_discard: bool = None,
    is_timeout_action: bool = False,
    ):
    # 战术鸣牌实际行为静默执行：申请阶段已发声/动画
    if not is_claim and not silent and getattr(self, "_tactical_silent_action", False):
        silent = True
        self._tactical_silent_action = False
    # 战术鸣牌申请广播不递增操作帧；实际行为（含 silent）正常递增
    if not is_claim:
        update_hand_draw_source(self, action_list, action_player)
        self.server_action_tick += 1
        if hasattr(self, "_ask_broadcast_time"):
            delattr(self, "_ask_broadcast_time")
    elif action_list and cut_tile is not None:
        from ..public.game_record_manager import track_claim_application
        track_claim_application(self, action_player, action_list[0], cut_tile)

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
            if "offline" in current_player.tag_list:
                logger.info(f"玩家 {current_player.username} 已掉线，跳过广播")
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
                cut_tiles=cut_tiles,
                cut_class=cut_class,
                cut_tile_index=cut_tile_index,
                deal_tile=deal_tile,
                deal_tiles=deal_tiles,
                buhua_tile=buhua_tile,
                combination_mask=combination_mask,
                combination_target=combination_target,
                is_claim=is_claim,
                silent=viewer_silent,
                is_mo_gang=is_mo_gang,
                cut_from_player=cut_from_player,
                sea_bottom_discard=sea_bottom_discard,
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
                logger.info(f"已向玩家 {current_player.username} 广播操作信息")
            else:
                logger.warning(f"玩家 {current_player.username} (user_id={current_player.user_id}) 未连接，跳过广播")
        except Exception as e:
            logger.error(f"向玩家 {current_player.username} (user_id={current_player.user_id}) 广播操作信息失败: {e}")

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

# 广播结算结果
async def broadcast_result(self,
                          hepai_player_index: Optional[int] = None,
                          player_to_score: Optional[Dict[int, int]] = None,
                          hu_score: Optional[int] = None,
                          hu_fan: Optional[List[str]] = None,
                          hu_class: str = None,
                          hepai_player_hand: Optional[List[int]] = None,
                          hepai_player_huapai: Optional[List[int]] = None,
                          hepai_player_combination_mask: Optional[List[List[int]]] = None,
                          score_changes: Optional[Dict[int, int]] = None,
                          initial_hu_dice: Optional[List[int]] = None,
                          initial_hu_bird_seats: Optional[List[int]] = None,
                          initial_hu_payer_details: Optional[List[Dict]] = None,
                          bird_tiles: Optional[List[int]] = None,
                          round_continues: Optional[bool] = None,
                          hepai_tile: Optional[int] = None,
                          multi_ron: Optional[bool] = None,
                          ron_discarder_index: Optional[int] = None,
                          recycle_discard: Optional[bool] = None,
                          silent: bool = False,
                          next_status: Optional[str] = None,
                          simultaneous_hu_hands: Optional[Dict[int, List[int]]] = None):
    # 战术鸣牌：胡牌结算复用申请阶段的发声/动画，本次静默
    if not silent and getattr(self, "_tactical_silent_action", False):
        silent = True
        self._tactical_silent_action = False
    self.server_action_tick += 1
    # 遍历列表时获取索引
    for i, current_player in enumerate(self.player_list):
        try:
            # 如果玩家掉线，跳过广播
            response = Response(
                type="gamestate/changsha/show_result",
                success=True,
                message="显示结算结果",
                show_result_info=Show_result_info(
                    hepai_player_index=hepai_player_index, # 和牌玩家索引
                    player_to_score=player_to_score, # 所有玩家分数
                    big_hu_points=[p.big_hu_points for p in self.player_list] if getattr(self, "big_hu_points_enabled", False) else None,
                    hu_score=hu_score, # 和牌分数
                    hu_fan=hu_fan, # 和牌番种
                    hu_class=hu_class, # 和牌类别
                    hepai_player_hand=hepai_player_hand, # 和牌玩家手牌
                    hepai_player_huapai=hepai_player_huapai, # 和牌玩家花牌列表
                    hepai_player_combination_mask=hepai_player_combination_mask, # 和牌玩家组合掩码
                    action_tick=self.server_action_tick,
                    score_changes=score_changes,
                    initial_hu_dice=initial_hu_dice,
                    initial_hu_bird_seats=initial_hu_bird_seats,
                    initial_hu_payer_details=initial_hu_payer_details,
                    bird_tiles=bird_tiles,
                    hepai_tile=hepai_tile,
                    multi_ron=multi_ron,
                    simultaneous_hu_hands=simultaneous_hu_hands,
                    ron_discarder_index=ron_discarder_index,
                    round_continues=round_continues,
                    recycle_discard=recycle_discard,
                    silent=True if silent else None,
                    next_status=next_status,
                )
            )
            remember_result(self, response, current_player.player_index)
            if "offline" in current_player.tag_list:
                logger.info(f"玩家 {current_player.username} 已掉线，跳过广播")
                continue

            # 机器人占用 user_id < 10 的保留段，无需网络广播
            if current_player.user_id < 10:
                continue

            if current_player.user_id in self.game_server.user_id_to_connection:
                player_conn = self.game_server.user_id_to_connection[current_player.user_id]

                from ..public.outbound_pipe import send_to_viewer

                async def _do(conn=player_conn, resp=response, idx=current_player.player_index):
                    await send_game_packet(self, conn.websocket, resp.model_dump(exclude_none=True))
                    await self.send_to_realtime_spectators(idx, resp)

                await send_to_viewer(self, i, _do, delay_before=take_post_meld_gap_delay(self, i))
                logger.info(f"已向玩家 {current_player.username} 广播结算结果信息")
            else:
                logger.warning(f"玩家 {current_player.username} (user_id={current_player.user_id}) 未连接，跳过广播")
        except Exception as e:
            logger.error(f"向玩家 {current_player.username} (user_id={current_player.user_id}) 广播结算结果信息失败: {e}")
            # 允许广播出错，继续向其他玩家广播

async def broadcast_game_end(self):
    """广播游戏结束信息"""
    self.server_action_tick += 1

    # 构建玩家最终数据字典，键为座位索引 "0"～"3"（同分排序按 original_player_index）
    player_final_data = {}
    for player in self.player_list:
        player_final_data[str(player.player_index)] = Player_final_data(
            big_hu_points=player.big_hu_points if self.big_hu_points_enabled else None,
            rank=player.record_counter.rank_result,
            score=player.score,
            pt=0,
            username=player.username,
            original_player_index=player.original_player_index,
        )

    # 为每个玩家发送游戏结束信息
    for current_player in self.player_list:
        try:
            # 如果玩家掉线，跳过广播
            if "offline" in current_player.tag_list:
                logger.info(f"玩家 {current_player.username} 已掉线，跳过广播")
                continue

            # 机器人占用 user_id < 10 的保留段，无需网络广播
            if current_player.user_id < 10:
                continue

            if current_player.user_id in self.game_server.user_id_to_connection:
                player_conn = self.game_server.user_id_to_connection[current_player.user_id]

                response = Response(
                    type="gamestate/changsha/game_end",
                    success=True,
                    message="游戏结束",
                    game_end_info=Game_end_info(
                        master_seed=self.master_seed,  # 游戏结束时发送完整随机种子供验证
                        commitment=self.commitment,
                        salt=self.salt,
                        player_final_data=player_final_data,
                        record_detail=local_record_detail_for_end(self),
                    )
                )

                await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
                await self.send_to_realtime_spectators(current_player.player_index, response)
                logger.info(f"已向玩家 user_id={current_player.user_id}, username={current_player.username} 广播游戏结束信息")
            else:
                logger.warning(f"玩家 {current_player.username} (user_id={current_player.user_id}) 未连接，跳过广播")
        except Exception as e:
            logger.error(f"向玩家 {current_player.username} (user_id={current_player.user_id}) 广播游戏结束信息失败: {e}")
            # 允许广播出错，继续向其他玩家广播

# 广播换位信息
async def broadcast_switch_seat(self):
    """广播换位信息"""
    switch_seat_info = Switch_seat_info(
        current_round=self.current_round
    )

    # 为每个玩家发送换位信息
    for current_player in self.player_list:
        try:
            # 如果玩家掉线，跳过广播
            if "offline" in current_player.tag_list:
                logger.info(f"玩家 {current_player.username} 已掉线，跳过广播")
                continue

            # 机器人占用 user_id < 10 的保留段，无需网络广播
            if current_player.user_id < 10:
                continue

            if current_player.user_id in self.game_server.user_id_to_connection:
                player_conn = self.game_server.user_id_to_connection[current_player.user_id]

                response = Response(
                    type="switch_seat",
                    success=True,
                    message="换位信息",
                    switch_seat_info=switch_seat_info
                )

                await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
                await self.send_to_realtime_spectators(current_player.player_index, response)
                logger.info(f"已向玩家 {current_player.username} 发送换位信息")
            else:
                logger.warning(f"玩家 {current_player.username} (user_id={current_player.user_id}) 未连接，跳过广播")
        except Exception as e:
            logger.error(f"向玩家 {current_player.username} (user_id={current_player.user_id}) 发送换位信息失败: {e}")

# 广播刷新玩家标签列表
async def broadcast_refresh_player_tag_list(self):
    """广播刷新所有玩家标签列表信息"""
    # 构建所有玩家的标签列表映射
    player_to_tag_list = {}
    for player in self.player_list:
        player_to_tag_list[player.player_index] = player.tag_list

    refresh_tag_info = Refresh_player_tag_list_info(
        player_to_tag_list=player_to_tag_list
    )

    # 为每个玩家发送刷新标签列表信息
    for current_player in self.player_list:
        try:

            # 如果玩家掉线，跳过广播
            if "offline" in current_player.tag_list:
                logger.info(f"玩家 {current_player.username} 已掉线，跳过广播")
                continue

            # 机器人占用 user_id < 10 的保留段，无需网络广播
            if current_player.user_id < 10:
                continue

            if current_player.user_id in self.game_server.user_id_to_connection:
                player_conn = self.game_server.user_id_to_connection[current_player.user_id]

                response = Response(
                    type="refresh_player_tag_list",
                    success=True,
                    message="刷新玩家标签列表",
                    refresh_player_tag_list_info=refresh_tag_info
                )

                await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
                await self.send_to_realtime_spectators(current_player.player_index, response)
                logger.info(f"已向玩家 {current_player.username} 发送刷新玩家标签列表信息")
            else:
                logger.warning(f"玩家 {current_player.username} (user_id={current_player.user_id}) 未连接，跳过广播")
        except Exception as e:
            logger.error(f"向玩家 {current_player.username} (user_id={current_player.user_id}) 发送刷新玩家标签列表信息失败: {e}")
            # 允许广播出错，继续向其他玩家广播

# 广播准备状态
async def broadcast_ready_status(self):
    """广播所有玩家的准备状态"""
    prepare_ready_window(self)
    player_to_ready = ready_status_by_seat(self)

    ready_info = Ready_status_info(
        player_to_ready=player_to_ready
    )

    # 为每个玩家发送准备状态信息
    for current_player in self.player_list:
        try:
            # 如果玩家掉线，跳过广播
            if "offline" in current_player.tag_list:
                logger.info(f"玩家 {current_player.username} 已掉线，跳过广播")
                continue

            # 机器人占用 user_id < 10 的保留段，无需网络广播
            if current_player.user_id < 10:
                continue

            if current_player.user_id in self.game_server.user_id_to_connection:
                player_conn = self.game_server.user_id_to_connection[current_player.user_id]

                response = Response(
                    type="gamestate/changsha/ready_status",
                    success=True,
                    message="准备状态更新",
                    ready_status_info=ready_info
                )

                await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
                await self.send_to_realtime_spectators(current_player.player_index, response)
                logger.info(f"已向玩家 {current_player.username} 发送准备状态信息")
            else:
                logger.warning(f"玩家 {current_player.username} (user_id={current_player.user_id}) 未连接，跳过广播")
        except Exception as e:
            logger.error(f"向玩家 {current_player.username} (user_id={current_player.user_id}) 发送准备状态信息失败: {e}")
            # 允许广播出错，继续向其他玩家广播
