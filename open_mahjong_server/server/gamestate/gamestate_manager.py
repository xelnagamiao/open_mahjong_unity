# 游戏状态管理器
import logging
import asyncio
import uuid
from copy import deepcopy
from .public.lifecycle import (
    cancel_auxiliary_tasks, cancel_game_task, human_players, is_offline, should_close_when_offline,
)
from typing import Dict, Any, Optional
from .game_guobiao.GuobiaoGameState import GuobiaoGameState
from ..response import Response, MessageInfo
from ..room.room_seats import get_seats
from ..database.inventory_router import attach_game_frames
from .public.duplicate_wall import configure_duplicate_state
from .game_mmcr.QingqueGameState import QingqueGameState
from .game_changsha.ChangshaGameState import ChangshaGameState
from .game_classical.ClassicalGameState import ClassicalGameState
from .game_riichi.RiichiGameState import RiichiGameState
from .game_sichuan.SichuanGameState import SichuanGameState
from .game_sichuan.XueliuGameState import XueliuGameState
from .game_sichuan.SbrExchangeGameState import SbrExchangeGameState
from ..game_calculation.sichuan.xueliu_rules import SBR_EXCHANGE_SUB_RULE
from .game_sichuan.XueliuDoublesGameState import XueliuDoublesGameState
from .game_zhongyong import ZhongyongGameState, NanqueGameState
from .game_taiwan.TaiwanGameState import TaiwanGameState
from .game_hongkong import HongKongGameState
from .game_filipino import FilipinoGameState
from .game_vietnamese import VietnameseGameState
from .game_guizhou import GuizhouGameState
from .game_hangzhou import HangzhouGameState
from .game_yixing import YixingGameState
from .game_malaysia import MalaysiaGameState
from .game_nanjing import NanjingGameState
from .game_fuzhou import FuzhouGameState
from .game_wenzhou.WenzhouGameState import WenzhouGameState
from .game_nanchang.NanchangGameState import NanchangGameState
from .game_shangrao.ShangraoGameState import ShangraoGameState
from .game_new_chinese.NewChineseGameState import NewChineseGameState
from .game_xiangshan import XiangshanGameState
from .game_kawuxing import KawuxingGameState
from .game_four_seas import FourSeasGameState
from .game_beijing.BeijingGameState import BeijingGameState
from .game_duocai.DuocaiGameState import DuocaiGameState
from .game_hongzhong.HongzhongGameState import HongzhongGameState
from .game_jiujiang.JiujiangGameState import JiujiangGameState
from .game_singapore.SingaporeGameState import SingaporeGameState
from .game_tuidao import TuidaoGameState
from .game_guangdong import GuangdongGameState
from .game_guangdong.doubles import GuangdongDoublesGameState
from .game_guangdong.standard import GuangdongStandardGameState
from ..game_calculation.guangdong.config import DOUBLES_SUB_RULE as GUANGDONG_DOUBLES
from .game_shenyang import ShenyangGameState
from .game_shanxi import ShanxiGameState
from .game_wuhan import WuhanGameState
from .game_changchun import ChangchunGameState
from .game_shanghai.ShanghaiGameState import ShanghaiGameState
from .game_shanghai.QinghunpengGameState import QinghunpengGameState
from .game_shanghai.LajiheGameState import LajiheGameState
from .game_hongque.HongqueGameState import HongqueGameState
from .game_free.FreeGameState import FreeGameState
logger = logging.getLogger(__name__)

class GameStateManager:
    """管理所有游戏状态实例"""
    
    def __init__(self, game_server):
        """
        初始化游戏状态管理器
        
        Args:
            game_server: 游戏服务器实例
        """
        self.game_server = game_server
        self.spectator_tails = {}
        # 房间来源号的辅助索引；对局存续由 gamestate_id 管理。
        self.room_id_to_GuobiaoGameState: Dict[str, GuobiaoGameState] = {}
        self.room_id_to_QingqueGameState: Dict[str, QingqueGameState] = {}
        self.room_id_to_ChangshaGameState: Dict[str, ChangshaGameState] = {}
        self.room_id_to_ClassicalGameState: Dict[str, ClassicalGameState] = {}
        self.room_id_to_RiichiGameState: Dict[str, RiichiGameState] = {}
        self.room_id_to_SichuanGameState: Dict[str, SichuanGameState] = {}
        self.room_id_to_ZhongyongGameState: Dict[str, ZhongyongGameState] = {}
        self.room_id_to_TaiwanGameState: Dict[str, TaiwanGameState] = {}
        self.room_id_to_FilipinoGameState: Dict[str, FilipinoGameState] = {}
        self.room_id_to_VietnameseGameState: Dict[str, VietnameseGameState] = {}
        self.room_id_to_HongKongGameState: Dict[str, HongKongGameState] = {}
        self.room_id_to_TuidaoGameState: Dict[str, TuidaoGameState] = {}
        self.room_id_to_ShanghaiGameState: Dict[str, ShanghaiGameState] = {}
        self.room_id_to_HongqueGameState: Dict[str, HongqueGameState] = {}
        self.room_id_to_FreeGameState: Dict[str, FreeGameState] = {}
        self.room_id_to_GuizhouGameState: Dict[str, GuizhouGameState] = {}
        self.room_id_to_YixingGameState: Dict[str, YixingGameState] = {}
        self.room_id_to_MalaysiaGameState: Dict[str, MalaysiaGameState] = {}
        self.room_id_to_WenzhouGameState: Dict[str, WenzhouGameState] = {}
        self.room_id_to_HangzhouGameState: Dict[str, HangzhouGameState] = {}
        self.room_id_to_HongzhongGameState: Dict[str, HongzhongGameState] = {}
        self.room_id_to_JiujiangGameState: Dict[str, JiujiangGameState] = {}
        self.room_id_to_SingaporeGameState: Dict[str, SingaporeGameState] = {}
        self.room_id_to_ShanxiGameState: Dict[str, ShanxiGameState] = {}
        self.room_id_to_ChangchunGameState: Dict[str, ChangchunGameState] = {}
        # gamestate_id 到游戏状态的映射（主要管理方式）
        self.gamestate_id_to_game_state: Dict[str, Any] = {}
        # 用户ID到游戏状态的映射（用于快速查找玩家所在的活跃游戏）
        self.user_id_to_game_state: Dict[int, Any] = {}
        self.room_id_to_NanchangGameState: Dict[str, NanchangGameState] = {}
        self.room_id_to_ShangraoGameState: Dict[str, ShangraoGameState] = {}
        self.room_id_to_new_chinese: Dict[str, NewChineseGameState] = {}
        self.room_id_to_xiangshan: Dict[str, XiangshanGameState] = {}
        self.room_id_to_kawuxing: Dict[str, KawuxingGameState] = {}
        self.room_id_to_BeijingGameState: Dict[str, BeijingGameState] = {}
        self.room_id_to_DuocaiGameState: Dict[str, DuocaiGameState] = {}
        self.room_id_to_WuhanGameState: Dict[str, WuhanGameState] = {}
        self.room_id_to_ShenyangGameState: Dict[str, ShenyangGameState] = {}
        self.room_id_to_NanjingGameState: Dict[str, NanjingGameState] = {}
        self.room_id_to_FuzhouGameState: Dict[str, FuzhouGameState] = {}
        self._closing_games = {}
        self.sichuan_duplicate_matches = {}
    
    async def start_game(self, Connect_id: str, room_id: str, *, event_auto_start: bool = False, roster_revision=None, _paired_prepare=False) -> Optional[Response]:
        """
        开始游戏
        
        Args:
            Connect_id: 连接ID
            room_id: 房间ID
            
        Returns:
            Response对象，如果成功返回None
        """
        # 检查房间是否存在
        if room_id not in self.game_server.room_manager.rooms:
            return Response(type="error_message", success=False, message="房间不存在")
            
        room_data = self.game_server.room_manager.rooms[room_id]
        if room_data.get("duplicate_lobby_room_id") and not _paired_prepare:
            from ..room.sichuan_duplicate import request_start
            return await request_start(self, room_data, Connect_id, lobby_revision=roster_revision)
        if room_data.get("admin_closing"):
            return Response(type="error_message", success=False, message="房间正在关闭")
        from ..room.changchun_room import enforce_changchun_tactical_room
        enforce_changchun_tactical_room(room_data)
        from ..room.tuidao_room import enforce_tuidao_tactical_room
        enforce_tuidao_tactical_room(room_data)
        if room_data.get("duplicate_key") and room_data.get("room_rule") != "guobiao" and not room_data.get("duplicate_match_id"):
            return Response(type="error_message", success=False, message="复式牌墙仅支持国标麻将（含蓝十改）")
        if room_data.get("event_seating_pending") and not event_auto_start:
            return Response(type="error_message", success=False, message="自动匹配正在安排入座，请稍候")
        
        # 检查是否是房主
        from ..room.room_seats import is_full_bot_table
        from ..game_calculation.sichuan.duplicate_rules import is_duplicate_sub_rule
        pair = self.sichuan_duplicate_matches.get(room_data.get("duplicate_match_id"))
        bot_peer_prepare = (_paired_prepare and pair is not None and pair.lock.locked()
                            and pair.data["room_ids"].get(room_data.get("duplicate_table")) == room_id
                            and is_duplicate_sub_rule(room_data.get("sub_rule"))
                            and (is_full_bot_table(room_data) or "lobby" in pair.data))
        player = self.game_server.players.get(Connect_id)
        self.game_server.room_manager._sync_room_host(room_data)
        if not bot_peer_prepare and (player is None or player.user_id != room_data.get("host_user_id")):
            return Response(type="error_message", success=False, message="只有房主能开始游戏")

        # 三人立直默认满 3 人；其余默认满 4 人，自由模式可声明最少 1 人。
        from .public.player_count import player_count_for_sub_rule
        default_min_players = player_count_for_sub_rule(room_data.get("sub_rule"))
        try:
            min_players = int(room_data.get("min_players_to_start", default_min_players) or default_min_players)
        except (TypeError, ValueError):
            min_players = default_min_players
        if min_players < 1:
            min_players = 1
        if len(room_data["player_list"]) < min_players:
            return Response(type="error_message", success=False, message="人数不足")

        from ..room.room_teams import validate_team_start
        get_seats(room_data)
        try:
            validate_team_start(room_data, room_data.get("roster_revision") if event_auto_start else roster_revision)
        except ValueError as exc:
            return Response(type="error_message", success=False, message=str(exc))

        # 检查除房主外的所有玩家是否都已准备（机器人默认已准备）
        if not self.game_server.room_manager.all_players_ready(room_data):
            return Response(type="error_message", success=False, message="有玩家尚未准备")
        
        # 检查游戏是否已经在运行
        if room_data.get("is_game_running", False):
            return Response(type="error_message", success=False, message="游戏已在进行中")

        # 任一在房玩家若仍在其他对局中，禁止重复开局
        for player_id in room_data["player_list"]:
            if player_id <= 10:
                continue
            if self.is_user_in_active_game(player_id):
                return Response(
                    type="error_message",
                    success=False,
                    message="有玩家正在对局中，无法开始游戏",
                )
            
        from ..game_calculation.sichuan.duplicate_rules import is_duplicate_sub_rule
        if is_duplicate_sub_rule(room_data.get("sub_rule")) and not _paired_prepare:
            from ..room.sichuan_duplicate import request_start
            return await request_start(self, room_data, Connect_id)

        # Re-read equipment at start, including rooms created before an admin revoked a grant.
        # Matchmaking already reads get_user_settings when constructing its room data.
        for player_id in room_data["player_list"]:
            if player_id > 10:
                settings = self.game_server.db_manager.get_user_settings(player_id)
                profiles = room_data.get("player_settings", {})
                for key in (player_id, str(player_id)):
                    if key in profiles:
                        for field, default in (("title_id",1),("character_id",1),("voice_id",1),("profile_image_id",1),("avatar_frame_id",0)):
                            profiles[key][field] = settings.get(field,default) if settings else default

        classes = {
            "duocai": DuocaiGameState,
            "guobiao": GuobiaoGameState, "qingque": QingqueGameState,
            "changsha": ChangshaGameState, "classical": ClassicalGameState,
            "riichi": RiichiGameState, "sichuan": SichuanGameState,
            "zhongyong": ZhongyongGameState, "taiwan": TaiwanGameState,
            "shanghai": ShanghaiGameState, "hongque": HongqueGameState, "hongkong": HongKongGameState, "filipino": FilipinoGameState, "vietnamese": VietnameseGameState, "guangdong": TuidaoGameState,
            "shanxi": ShanxiGameState, "wuhan": WuhanGameState, "shenyang": ShenyangGameState,
            "changchun": ChangchunGameState, "new_chinese": NewChineseGameState, "xiangshan": XiangshanGameState, "kawuxing": KawuxingGameState,
            "free": FreeGameState, "guizhou": GuizhouGameState, "yixing": YixingGameState, "nanjing": NanjingGameState, "fuzhou": FuzhouGameState, "wenzhou": WenzhouGameState, "nanchang": NanchangGameState, "shangrao": ShangraoGameState, "beijing": BeijingGameState, "hangzhou": HangzhouGameState, "hongzhong": HongzhongGameState, "jiujiang": JiujiangGameState, "singapore": SingaporeGameState, "malaysia": MalaysiaGameState,
        }
        state_class = classes.get(room_data["room_rule"])
        if room_data["room_rule"] == "guangdong" and room_data.get("sub_rule") == "guangdong/mil2023":
            state_class = GuangdongGameState
        if room_data["room_rule"] == "guangdong" and room_data.get("sub_rule") == GUANGDONG_DOUBLES:
            state_class = GuangdongDoublesGameState
        if room_data["room_rule"] == "guangdong" and room_data.get("sub_rule") == GuangdongStandardGameState.profile:
            state_class = GuangdongStandardGameState
        if room_data["room_rule"] == "new_chinese" and room_data.get("sub_rule") == "new_chinese/sanhua":
            from .game_sanhua.SanhuaGameState import SanhuaGameState
            state_class = SanhuaGameState
        if room_data["room_rule"] == "new_chinese" and room_data.get("sub_rule") == FourSeasGameState.rules.SUB_RULE:
            state_class = FourSeasGameState
        if state_class is None:
            return Response(type="error_message", success=False, message="房间类型不支持")
        if room_data["room_rule"] == "sichuan" and room_data.get("sub_rule") == SBR_EXCHANGE_SUB_RULE:
            state_class = SbrExchangeGameState
        if room_data["room_rule"] == "sichuan" and room_data.get("sub_rule") in ("sichuan/xueliu", "sichuan/xueliu_exchange"):
            state_class = XueliuGameState
        if room_data["room_rule"] == "sichuan" and room_data.get("sub_rule") == "sichuan/xueliu_doubles":
            state_class = XueliuDoublesGameState
        if room_data["room_rule"] == "shanghai" and room_data.get("sub_rule") == "shanghai/qinghunpeng":
            state_class = QinghunpengGameState
        if room_data["room_rule"] == "shanghai" and room_data.get("sub_rule") == "shanghai/lajihe":
            state_class = LajiheGameState
        if room_data["room_rule"] == "zhongyong" and room_data.get("sub_rule") == "zhongyong/nanque":
            state_class = NanqueGameState
        if is_duplicate_sub_rule(room_data.get("sub_rule")):
            from .game_sichuan.DuplicateGameState import SbrDuplicateGameState, XueliuDuplicateGameState
            state_class = XueliuDuplicateGameState if room_data["sub_rule"] == "sichuan/xueliu_doubles_duplicate" else SbrDuplicateGameState
        room_data.setdefault("instance_id", str(uuid.uuid4()))
        from ..room.guangdong_room import enforce_guangdong_tactical
        enforce_guangdong_tactical(room_data)
        game_state = None
        try:
            snapshot = deepcopy(room_data)
            snapshot["player_list"] = [user_id for user_id in get_seats(room_data) if user_id >= 0]
            game_state = state_class(
                self.game_server, snapshot, self.game_server.calculation_service,
                self.game_server.db_manager, str(uuid.uuid4()),
            )
            from .public.ai.pacing import configure_bot_pacing, DEFAULT_BOT_SPEED
            snapshot.setdefault("bot_speed", DEFAULT_BOT_SPEED)
            configure_bot_pacing(game_state, snapshot)
            self.register_game(game_state, room_data)
            if not room_data.get("duplicate_match_id"):
                configure_duplicate_state(game_state, snapshot)
            attach_game_frames(game_state, snapshot)
            if not _paired_prepare:
                game_state.game_task = asyncio.create_task(self.run_game(game_state, game_state.run_game_loop))
            logger.info("对局已启动 room_id=%s gamestate_id=%s", room_id, game_state.gamestate_id)
        except Exception as exc:
            logger.exception("启动对局失败 room_id=%s", room_id)
            if game_state is not None and self.gamestate_id_to_game_state.get(game_state.gamestate_id) is game_state:
                await self.cleanup_game_state_complete(gamestate_id=game_state.gamestate_id, reason="start_failed")
            return Response(type="error_message", success=False, message=f"启动游戏失败: {exc}")
        return None

    def _rule_room_indexes(self):
        return {(name.removeprefix("room_id_to_").removesuffix("GameState").lower()
                 if name != "room_id_to_TuidaoGameState" else "guangdong"): index
                for name, index in vars(self).items() if name.startswith("room_id_to_")}

    def _room_indexes(self):
        return tuple(self._rule_room_indexes().values())

    def register_game(self, state, room_data):
        """Register one independent game and reserve its display/chat room number."""
        indexes = self._rule_room_indexes()
        index = indexes[state.room_rule]
        if self.get_game_state_by_room_id(state.room_id) is not None:
            raise ValueError("房间已有活跃对局")
        for player in state.player_list:
            if player.user_id > 10 and self.is_user_in_active_game(player.user_id):
                raise ValueError("玩家已有活跃对局")
        if room_data.get("event_id"):
            state.event_id = room_data["event_id"]
        state.origin_room_instance_id = room_data.get("instance_id")
        state.lifecycle_state = "running"
        state.close_reason = None
        state.abandoned_users = set()
        state._presence_lock = asyncio.Lock()
        state._player_connections = {}
        connections = getattr(self.game_server, "user_id_to_connection", {})
        self.gamestate_id_to_game_state[state.gamestate_id] = state
        index[state.room_id] = state
        for player in state.player_list:
            if player.user_id > 10:
                self.user_id_to_game_state[player.user_id] = state
                if not is_offline(player):
                    state._player_connections[player.user_id] = connections.get(player.user_id)
        room_manager = self.game_server.room_manager
        room_manager.active_game_room_ids[state.gamestate_id] = state.room_id
        if room_manager.rooms.get(state.room_id) is room_data:
            room_data["active_gamestate_id"] = state.gamestate_id
            room_data["is_game_running"] = True

    async def run_game(self, state, loop):
        """Catch rule-loop failures/early returns that would otherwise leak indexes."""
        try:
            await loop()
        except asyncio.CancelledError:
            raise
        except Exception:
            logger.exception("对局任务异常 gamestate_id=%s", state.gamestate_id)
        finally:
            if getattr(state, "lifecycle_state", None) == "running":
                await self.cleanup_game_state_complete(gamestate_id=state.gamestate_id, reason="runtime_error")

    async def check_player_reconnect(self, Connect_id: str, user_id: int):
        """
        检查玩家是否需要重连并发送提示
        
        Args:
            Connect_id: 连接ID
            user_id: 用户ID
        """
        if user_id in self.user_id_to_game_state:
            game_state = self.user_id_to_game_state[user_id]
            if getattr(game_state, "lifecycle_state", "running") != "running" or user_id in getattr(game_state, "abandoned_users", ()):
                return
            reconnect_message = Response(
                type="message",
                success=True,
                message="reconnect_ask",
                message_info=MessageInfo(
                    title="对局重连",
                    content=f"检测到您有一场正在进行的游戏，是否返回游戏？"
                )
            )
            
            # 在响应中添加额外字段方便客户端处理逻辑
            response_dict = reconnect_message.model_dump(exclude_none=True)
            response_dict["gamestate_id"] = str(game_state.gamestate_id)
            
            if Connect_id in self.game_server.players:
                await self.game_server.players[Connect_id].websocket.send_json(response_dict)
                
                room_id = game_state.room_id
                logger.info(f"已向玩家 {user_id} 发送重连请求，房间 ID: {room_id}")
    
    async def player_disconnect(self, user_id: int, connection=None):
        state = self.user_id_to_game_state.get(user_id)
        if state is not None:
            async with state._presence_lock:
                # A fresh login does not take ownership of the game seat until it reconnects.
                if connection is None or state._player_connections.get(user_id) is connection:
                    state._player_connections.pop(user_id, None)
                    if state.lifecycle_state == "running":
                        try:
                            await state.player_disconnect(user_id)
                        finally:
                            if should_close_when_offline(state):
                                await self.cleanup_game_state_complete(gamestate_id=state.gamestate_id, reason="all_humans_offline")
        if connection is None or self.game_server.user_id_to_connection.get(user_id) is connection:
            await self.remove_spectator_from_all_games(user_id)
    
    async def remove_spectator_from_all_games(self, user_id: int):
        """从所有进行中对局的延时观战列表移除用户（退出观战、加入匹配等场景）。"""
        hub = getattr(self, "match_spectator_hub", None)
        if hub is not None:
            await hub.remove(user_id)
        for game_state in list(self.gamestate_id_to_game_state.values()):
            if hasattr(game_state, "remove_spectator"):
                await game_state.remove_spectator(user_id)
        for tail in list(getattr(self, "spectator_tails", {}).values()):
            if user_id in tail.spectator_connections:
                await tail.remove_spectator(user_id)
    
    async def player_reconnect(self, user_id: int, connection=None, expected_game_id=None):
        state = self.user_id_to_game_state.get(user_id)
        if state is None or (expected_game_id is not None and str(state.gamestate_id) != expected_game_id):
            return False
        async with state._presence_lock:
            if (self.user_id_to_game_state.get(user_id) is not state or getattr(state, "lifecycle_state", "running") != "running"
                    or user_id in getattr(state, "abandoned_users", ())):
                return False
            current = self.game_server.user_id_to_connection.get(user_id)
            if (current is None or getattr(current, "event_disconnecting", False)
                    or connection is not None and current is not connection):
                return False
            state._player_connections[user_id] = current
            await state.player_reconnect(user_id)
            vm = getattr(state, "vote_manager", None)
            if vm is not None:
                await vm.sync_to_user(user_id)
            return True
    
    def remove_player_from_game_state(self, user_id: int):
        """
        从游戏状态映射中移除玩家
        
        Args:
            user_id: 用户ID
        """
        if user_id in self.user_id_to_game_state:
            del self.user_id_to_game_state[user_id]
            logger.info(f"已从游戏状态映射中移除玩家 {user_id}")

    async def abandon_player_game(self, Connect_id: str, user_id: int):
        """Forfeit reconnect eligibility, while retaining occupancy until game end."""
        state = self.user_id_to_game_state.get(user_id)
        if state is None:
            return
        async with state._presence_lock:
            state.abandoned_users.add(user_id)
            if getattr(state, "lifecycle_state", "running") == "running":
                try:
                    await state.player_disconnect(user_id)
                finally:
                    if should_close_when_offline(state):
                        await self.cleanup_game_state_complete(gamestate_id=state.gamestate_id, reason="all_humans_offline")
        room_manager = self.game_server.room_manager
        room = room_manager.rooms.get(state.room_id)
        if (room is not None and room.get("instance_id") == state.origin_room_instance_id
                and user_id in room.get("player_list", [])):
            await room_manager.leave_room(Connect_id, state.room_id)
    
    def get_game_state_by_room_id(self, room_id: str) -> Optional[Any]:
        """
        根据房间ID获取游戏状态（仅用于开始游戏时检查，之后不再使用）
        
        Args:
            room_id: 房间ID
            
        Returns:
            游戏状态对象，如果不存在返回None
        """
        if room_id in self.room_id_to_GuobiaoGameState:
            return self.room_id_to_GuobiaoGameState.get(room_id)
        elif room_id in self.room_id_to_QingqueGameState:
            return self.room_id_to_QingqueGameState.get(room_id)
        elif room_id in self.room_id_to_ChangshaGameState:
            return self.room_id_to_ChangshaGameState.get(room_id)
        elif room_id in self.room_id_to_ClassicalGameState:
            return self.room_id_to_ClassicalGameState.get(room_id)
        elif room_id in self.room_id_to_RiichiGameState:
            return self.room_id_to_RiichiGameState.get(room_id)
        elif room_id in self.room_id_to_SichuanGameState:
            return self.room_id_to_SichuanGameState.get(room_id)
        elif room_id in self.room_id_to_ZhongyongGameState:
            return self.room_id_to_ZhongyongGameState.get(room_id)
        elif room_id in self.room_id_to_TaiwanGameState:
            return self.room_id_to_TaiwanGameState.get(room_id)
        elif room_id in self.room_id_to_ShanghaiGameState:
            return self.room_id_to_ShanghaiGameState.get(room_id)
        elif room_id in self.room_id_to_HongqueGameState:
            return self.room_id_to_HongqueGameState.get(room_id)
        elif room_id in self.room_id_to_FilipinoGameState:
            return self.room_id_to_FilipinoGameState.get(room_id)
        elif room_id in self.room_id_to_VietnameseGameState:
            return self.room_id_to_VietnameseGameState.get(room_id)
        elif room_id in self.room_id_to_HongKongGameState:
            return self.room_id_to_HongKongGameState.get(room_id)
        elif room_id in self.room_id_to_TuidaoGameState:
            return self.room_id_to_TuidaoGameState.get(room_id)
        elif room_id in self.room_id_to_MalaysiaGameState:
            return self.room_id_to_MalaysiaGameState.get(room_id)
        elif room_id in self.room_id_to_YixingGameState:
            return self.room_id_to_YixingGameState.get(room_id)
        elif room_id in self.room_id_to_GuizhouGameState:
            return self.room_id_to_GuizhouGameState.get(room_id)
        elif room_id in self.room_id_to_ShanxiGameState:
            return self.room_id_to_ShanxiGameState.get(room_id)
        elif room_id in self.room_id_to_FreeGameState:
            return self.room_id_to_FreeGameState.get(room_id)
        # New rule families use the same registered indexes for lookup and cleanup.
        for index in self._room_indexes():
            if room_id in index:
                return index[room_id]
        return None
    
    def get_game_state_by_gamestate_id(self, gamestate_id: str) -> Optional[Any]:
        """
        根据 gamestate_id 获取游戏状态
        
        Args:
            gamestate_id: 游戏状态ID
            
        Returns:
            游戏状态对象，如果不存在返回None
        """
        state = self.gamestate_id_to_game_state.get(gamestate_id)
        return state if state is not None and getattr(state, "lifecycle_state", "running") == "running" else None
    
    def get_game_state_by_user_id(self, user_id: int) -> Optional[Any]:
        """
        根据用户ID获取游戏状态
        
        Args:
            user_id: 用户ID
            
        Returns:
            游戏状态对象，如果不存在返回None
        """
        return self.user_id_to_game_state.get(user_id)

    def is_user_in_active_game(self, user_id: int) -> bool:
        """
        玩家是否处于尚未结束的对局（以 user_id_to_game_state 及座位名单为准）。
        与 current_room_id 无关：退房后仍可处于对局中。
        """
        game_state = self.user_id_to_game_state.get(user_id)
        if game_state is None:
            return False
        player_list = getattr(game_state, "player_list", None)
        if player_list is not None:
            return any(p.user_id == user_id for p in player_list)
        return True
    
    def get_playing_rooms_count(self) -> int:
        """
        获取正在进行的游戏房间数量
        
        Returns:
            正在进行的游戏房间数量
        """
        return len(self.gamestate_id_to_game_state)

    def get_match_playing_games_count(self) -> int:
        """获取正在进行的排位匹配对局数量（不写入 room_manager.rooms）。"""
        return sum(
            1 for game_state in self.gamestate_id_to_game_state.values()
            if getattr(game_state, "room_type", None) == "match"
        )
    
    def get_spectator_list(self) -> list:
        """
        获取所有正在进行的游戏的观战列表
        
        Returns:
            观战信息列表，每个元素包含规则、玩家名称、gamestate_id 和当前局次
        """
        from ..response import SpectatorInfo
        from .public.player_count import player_count_for_sub_rule
        from .public.spectator_rules import too_many_ai_for_spectator
        from ..game_calculation.team_rules import is_team_sub_rule
        spectator_list = []
        
        # 遍历所有游戏状态
        for gamestate_id, game_state in self.gamestate_id_to_game_state.items():
            if getattr(game_state, "lifecycle_state", "running") != "running":
                continue
            # 按子规则检查人数，三麻满 3 人即可进入观战列表。
            required_players = player_count_for_sub_rule(getattr(game_state, "sub_rule", None))
            if hasattr(game_state, 'player_list') and len(game_state.player_list) >= required_players:
                # 含 3 个及以上 AI(uid<=10) 的对局不开放观战
                if too_many_ai_for_spectator(game_state.player_list):
                    continue
                # 若游戏状态显式关闭观战，也不返回
                if hasattr(game_state, "spectator_enabled") and not game_state.spectator_enabled:
                    continue
                # 获取规则类型
                rule = game_state.room_rule or ""
                sub_rule = getattr(game_state, "sub_rule", None) or rule
                
                # 保留四个名称字段兼容现有客户端，三麻的第四个名称留空。
                player1_name = game_state.player_list[0].username or str(game_state.player_list[0].user_id)
                player2_name = game_state.player_list[1].username or str(game_state.player_list[1].user_id)
                player3_name = game_state.player_list[2].username or str(game_state.player_list[2].user_id)
                player4_name = (
                    game_state.player_list[3].username or str(game_state.player_list[3].user_id)
                ) if len(game_state.player_list) > 3 else ""
                
                # 创建观战信息
                room_id = getattr(game_state, "room_id", None)
                room = self.game_server.room_manager.rooms.get(room_id, {}) if room_id else {}
                event_id = getattr(game_state, "event_id", None) or room.get("event_id")
                room_type = getattr(game_state, "room_type", None) or room.get("room_type", "custom")
                ranked = room_type == "match"
                # Names and teams use the same current player order, including after seat rotation.
                teams = None
                if is_team_sub_rule(sub_rule):
                    teams = [getattr(player, "team_id", -1) for player in game_state.player_list[:4]]
                # 使用圈内局号而非含连庄的 round_index，与对局中的风位进度一致。
                max_round = getattr(game_state, "max_round", None)
                total_rounds = None
                if getattr(game_state, "unlimited_rounds", False):
                    total_rounds = 0
                elif getattr(game_state, "duplicate_round_count", None) is not None:
                    total_rounds = game_state.duplicate_round_count
                elif sub_rule == "changsha/exchange_six" and type(getattr(game_state, "exchange_round_count", None)) is int and game_state.exchange_round_count > 0:
                    total_rounds = game_state.exchange_round_count
                elif max_round is not None and max_round > 0:
                    # 虹雀的 max_round 已是副数；其他规则保存圈数，三麻每圈三副。
                    total_rounds = max_round if rule == "hongque" else max_round * required_players
                spectator_info = SpectatorInfo(
                    match_id=getattr(getattr(game_state, "duplicate_match", None), "data", {}).get("id"),
                    table_id=getattr(game_state, "duplicate_table", None),
                    rule=rule,
                    sub_rule=sub_rule,
                    player1_name=player1_name,
                    player2_name=player2_name,
                    player3_name=player3_name,
                    player4_name=player4_name,
                    gamestate_id=gamestate_id,
                    event_id=event_id,
                    room_type=room_type,
                    match_queue_type=(getattr(game_state, "match_queue_type", None) or room.get("match_queue_type")) if ranked else None,
                    match_tier=(getattr(game_state, "match_tier", None) or room.get("match_tier")) if ranked else None,
                    team_by_player_index=teams,
                    current_round=getattr(game_state, "current_round", None),
                    total_rounds=total_rounds,
                )
                spectator_list.append(spectator_info)
        
        return spectator_list
    
    async def cleanup_game_state_complete(self, gamestate_id: str = None, room_id: str = None, *, reason=None):
        state = self.gamestate_id_to_game_state.get(gamestate_id) if gamestate_id else self.get_game_state_by_room_id(room_id)
        if state is None:
            return
        gid = state.gamestate_id
        current = asyncio.current_task()
        closing = self._closing_games.get(gid)
        if closing is not None:
            # The closer may be waiting for game_task; never make that task wait back.
            if current is not closing[0] and current is not getattr(state, "game_task", None):
                await asyncio.shield(closing[1])
            return
        finished = asyncio.get_running_loop().create_future()
        self._closing_games[gid] = (current, finished)
        state.lifecycle_state = "closing"
        state.close_reason = reason or getattr(state, "close_reason", None) or "completed"
        room_manager = self.game_server.room_manager
        try:
            pair = getattr(state, "duplicate_match", None)
            if pair and state.close_reason != "completed" and len(pair.record_inputs) < 2:
                pair.record_commit_event.set()
                pair.final_record_event.set()
            if pair and not pair.completed:
                try:
                    pair.interrupt(state.close_reason)
                except Exception:
                    logger.exception("关闭复式对局失败 gamestate_id=%s", gid)
            try:
                await cancel_auxiliary_tasks(state)
                await state.cleanup_game_state()
            except Exception:
                logger.exception("清理对局任务失败 gamestate_id=%s", gid)
            finally:
                # Even a rule-specific cleanup failure must stop the main loop.
                await cancel_game_task(state)
            if getattr(state, "_duplicate_game_id", None) and not pair:
                from ..database.duplicate_walls import mark_duplicate_game_ended
                try:
                    mark_duplicate_game_ended(state.db_manager, state._duplicate_game_id)
                except Exception:
                    logger.exception("结束复式比赛关联失败 gamestate_id=%s", gid)
            if getattr(self.game_server, "friend_manager", None):
                try:
                    await self.game_server.friend_manager.on_game_end(state)
                except Exception:
                    logger.exception("结束实时观战失败 gamestate_id=%s", gid)
            if state.close_reason not in ("completed", "start_failed"):
                payload = {"type": "gamestate/closed", "success": True, "gamestate_id": gid,
                           "reason": state.close_reason, "message": "对局已结束"}
                for player in state.player_list:
                    conn = self.game_server.user_id_to_connection.get(player.user_id)
                    if conn is not None and player.user_id > 10:
                        try:
                            await asyncio.wait_for(conn.websocket.send_json(payload), timeout=3)
                        except Exception:
                            logger.debug("对局结束通知发送失败 user_id=%s", player.user_id, exc_info=True)
        finally:
            # Every removal must still belong to this game, even after an await.
            for player in state.player_list:
                if self.user_id_to_game_state.get(player.user_id) is state:
                    self.user_id_to_game_state.pop(player.user_id)
            for index in self._room_indexes():
                if index.get(state.room_id) is state:
                    index.pop(state.room_id)
            if self.gamestate_id_to_game_state.get(gid) is state:
                self.gamestate_id_to_game_state.pop(gid)
            try:
                if getattr(state, "room_type", None) == "match" and getattr(self.game_server, "match_manager", None):
                    self.game_server.match_manager.release_match(gid)
                else:
                    departed_users = state.abandoned_users
                    if state.close_reason == "all_humans_offline":
                        departed_users = departed_users | {player.user_id for player in human_players(state) if is_offline(player)}
                    reattach_players = {}
                    if getattr(state, "room_type", None) != "match":
                        for player in human_players(state):
                            connection = self.game_server.user_id_to_connection.get(player.user_id)
                            if player.user_id not in departed_users and connection is not None:
                                reattach_players[player.user_id] = {
                                    "seat_index": getattr(player, "player_index", None),
                                    "settings": {
                                        "user_id": player.user_id,
                                        "username": getattr(player, "username", str(player.user_id)),
                                        "title_id": getattr(player, "title_id", 1),
                                        "profile_image_id": getattr(player, "profile_image_id", 1),
                                        "character_id": getattr(player, "character_id", 1),
                                        "voice_id": getattr(player, "voice_id", 1),
                                    },
                                }
                    await room_manager.finish_custom_game_room(
                        state.room_id, expected_gamestate_id=gid,
                        expected_instance_id=getattr(state, "origin_room_instance_id", None),
                        departed_users=departed_users, reattach_players=reattach_players,
                    )
            finally:
                room_manager.active_game_room_ids.pop(gid, None)
                state.lifecycle_state = "closed"
                self._closing_games.pop(gid, None)
                finished.set_result(None)
                logger.info("对局已清理 gamestate_id=%s reason=%s", gid, state.close_reason)
        # A cancelled task that never entered run_game cannot run its finally block.
        if pair and pair.data["status"] in ("interrupted", "cancelled"):
            for peer in pair.states.values():
                peer_id = peer.gamestate_id
                if peer_id not in self._closing_games and self.gamestate_id_to_game_state.get(peer_id) is peer:
                    await self.cleanup_game_state_complete(gamestate_id=peer_id, reason=state.close_reason)
