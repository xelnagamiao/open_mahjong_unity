from fastapi import FastAPI, WebSocket
from fastapi.middleware.cors import CORSMiddleware
from typing import Dict, Optional, Any
import asyncio
import logging
from logging.handlers import RotatingFileHandler
from contextlib import asynccontextmanager
from datetime import datetime, timedelta
from zoneinfo import ZoneInfo
from .response import Response
from .room.room_manager import RoomManager
from .room.room_router import handle_room_message
from .gamestate.gamestate_router import handle_gamestate_message
from .database.data_router import handle_data_message
from .database.title_router import handle_title_message
from .database.inventory_router import handle_inventory_message, register_inventory_routes
from .database.commerce_router import register_commerce_routes
from .database.redemption_router import handle_redemption_message, register_redemption_routes
from .database.mail_router import handle_mail_message, register_mail_routes
from .match.match_router import handle_match_message
from .friend.friend_router import handle_friend_message
from .event.event_router import handle_event_message
from .event.auto_match import EventAutoMatcher
from .friend.friend_manager import FriendManager
from .gamestate.gamestate_manager import GameStateManager
from .database.db_manager import DatabaseManager
from .public.client_ip import get_client_ip_from_websocket
from .public.ip_registration_limiter import IpRegistrationLimiter
from .public.username_validation import normalize_username, validate_username
from .public.account_bans import enforce_online_bans
from .chat_server.chat_server import ChatServer
from .chat_server.access import register_chat_access
from .chat_server.conversation_router import handle_conversation_message
from .gamestate.public.critical_log import setup_critical_logging
from .game_calculation.game_calculation_service import GameCalculationService
from .game_calculation.async_calculation_service import AsyncCalculationService
from .runtime.cpu_allocation import resolve_server_cpu_allocation
from .match.match_manager import MatchManager
import secrets
import re
import os

# 有 local_config（生产/本机私有配置）则用之；否则回退 test_config。
# 切勿把 Debug=True 的开发默认值直接覆盖到生产，否则会读错 JWT 密钥。
try:
    from .local_config import Config
    Debug = False
except ImportError:
    from .test_config import Config
    Debug = True

# 获取当前文件所在目录
PROJECT_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LOG_DIR = os.path.join(PROJECT_ROOT, "logs")
os.makedirs(LOG_DIR, exist_ok=True)

# 构建绝对路径的日志文件
log_file_path = os.path.join(LOG_DIR, "app.log")
LOG_MAX_BYTES = 512 * 1024  # 单文件 512KB
LOG_BACKUP_COUNT = 99  # 保留 app.log.1 ~ app.log.99，共 100 个切片文件

# 构建 handlers
handlers = [
    RotatingFileHandler(log_file_path, maxBytes=LOG_MAX_BYTES, backupCount=LOG_BACKUP_COUNT, encoding='utf-8')
]

if Config.logging_do_stream_handler:
    handlers.append(logging.StreamHandler())

# 配置 logging
logging.basicConfig(
    level=logging.INFO,
    format='%(asctime)s - %(name)s - %(levelname)s - %(message)s',
    handlers=handlers
)

setup_critical_logging(LOG_DIR)

logger = logging.getLogger(__name__)


# 创建数据库实例
db_manager = DatabaseManager(
    host = Config.host,
    user = Config.user,
    password = Config.password,
    database = Config.database,
    port = Config.port
)

# 创建聊天服务器实例
chat_server = ChatServer()

# 进程内 IP 注册限流（每日 04:00 Asia/Shanghai 清空）
ip_registration_limiter = IpRegistrationLimiter()


async def _daily_ip_limit_reset_loop() -> None:
    tz = ZoneInfo("Asia/Shanghai")
    while True:
        now = datetime.now(tz)
        next_reset = now.replace(hour=4, minute=0, second=0, microsecond=0)
        if now >= next_reset:
            next_reset += timedelta(days=1)
        await asyncio.sleep((next_reset - now).total_seconds())
        ip_registration_limiter.reset()
        logging.info("IP 注册限流缓存已清空（Asia/Shanghai 04:00）")


# 每日全站统计：在线人数采样（60s，持久化到 daily_online_cache）+ 04:00 聚合


async def _online_sampler_loop() -> None:
    """每 60s 采样当前在线连接数，UPSERT(GREATEST) 当日峰值到 daily_online_cache。

    持久化峰值，保证服务端在凌晨 3-4 点关闭、5 点重启后仍可据此正确重写当日 max_online。
    """
    while True:
        try:
            current = len(game_server.players) if game_server else 0
            from .database.daily_aggregator import current_stat_date
            stat_today = current_stat_date()
            conn = db_manager._get_connection()
            cursor = conn.cursor()
            cursor.execute("""
                INSERT INTO daily_online_cache (stat_date, max_online, updated_at)
                VALUES (%s, %s, CURRENT_TIMESTAMP)
                ON CONFLICT (stat_date) DO UPDATE SET
                    max_online = GREATEST(daily_online_cache.max_online, EXCLUDED.max_online),
                    updated_at = CURRENT_TIMESTAMP
            """, (stat_today, current))
            conn.commit()
            cursor.close()
            db_manager._put_connection(conn)
        except Exception as e:
            logging.warning("在线采样失败: %s", e)
        await asyncio.sleep(60)


async def _daily_stats_loop() -> None:
    """每天 04:00 (Asia/Shanghai) 聚合昨日 daily_stats 与 scene_daily_stats。

    max_online 从 daily_online_cache 读取（持久化峰值），无需依赖内存。
    """
    tz = ZoneInfo("Asia/Shanghai")
    while True:
        now = datetime.now(tz)
        next_reset = now.replace(hour=4, minute=0, second=0, microsecond=0)
        if now >= next_reset:
            next_reset += timedelta(days=1)
        await asyncio.sleep((next_reset - now).total_seconds())
        from .database.daily_aggregator import run_daily_aggregation, current_stat_date
        yesterday = current_stat_date() - timedelta(days=1)
        for attempt in range(3):
            try:
                await asyncio.to_thread(run_daily_aggregation, db_manager, yesterday)
                logging.info("每日统计已聚合 %s", yesterday)
                break
            except Exception as e:
                logging.error("每日统计聚合失败（第 %d 次）: %s", attempt + 1, e, exc_info=True)
                if attempt < 2:
                    await asyncio.sleep(60)


async def _daily_stats_startup_restore() -> None:
    """使用结算时已写入的指标，补齐已结束统计日的聚合。"""
    try:
        from .database.daily_aggregator import run_startup_stats_restore
        await asyncio.to_thread(run_startup_stats_restore, db_manager)
    except Exception as e:
        logging.error("每日统计启动维护失败: %s", e, exc_info=True)


@asynccontextmanager
async def lifespan(app: FastAPI):
    # 启动时执行
    db_manager.init_database()
    from .match.qingque_session import recover_checkpoints, recovery_loop
    await asyncio.to_thread(recover_checkpoints, db_manager, True)
    # 重试近期记录缓存中登记的失败项；不扫描历史牌谱重算统计。
    from .database.player_recent_records import retry_player_recent_record_errors
    await asyncio.to_thread(retry_player_recent_record_errors, db_manager)
    # 只生成秘钥文件，不启动聊天服务器
    # 聊天服务器应由 supervisor/systemd 等进程管理工具独立管理
    await chat_server.generate_secret_key()
    # 测试环境下启动聊天服务器
    if Config.auto_create_chatserver:
        await chat_server.start_chat_server()
    from .game_calculation.calc_executor import warm_calc_executor, shutdown_calc_executor
    from .gamestate.public.ai.bot_executor import warm_bot_executor, shutdown_bot_executor
    cpu_allocation = resolve_server_cpu_allocation(getattr(Config, "cpu_budget", None))
    logging.info(cpu_allocation.summary())
    await warm_calc_executor(cpu_allocation)
    try:
        await warm_bot_executor(cpu_allocation)
    except Exception:
        # Warming is only an optimization. Keep the API available and let the
        # first bot request initialize the executor lazily if warm-up fails.
        logging.exception("机器人执行器预热失败，服务将继续启动并在首次使用时重试")
    reset_task = asyncio.create_task(_daily_ip_limit_reset_loop())
    sampler_task = asyncio.create_task(_online_sampler_loop())
    ban_task = asyncio.create_task(enforce_online_bans(game_server))
    stats_task = asyncio.create_task(_daily_stats_loop())
    restore_task = asyncio.create_task(_daily_stats_startup_restore())
    qingque_recovery_task = asyncio.create_task(recovery_loop(db_manager))
    game_server.event_auto_matcher.start()
    yield
    await game_server.event_auto_matcher.stop()
    reset_task.cancel()
    sampler_task.cancel()
    ban_task.cancel()
    stats_task.cancel()
    restore_task.cancel()
    qingque_recovery_task.cancel()
    await asyncio.gather(reset_task, sampler_task, stats_task, restore_task, ban_task,
                         qingque_recovery_task, return_exceptions=True)
    await shutdown_calc_executor()
    await shutdown_bot_executor()
    # 关闭时执行（如果需要清理资源，在这里添加）

# 创建游戏服务器实例
app = FastAPI(lifespan=lifespan)

@app.post("/game/minecraft-table")
async def minecraft_table_request(body: dict):
    from .room.minecraft_table import registry
    from fastapi.responses import JSONResponse
    try:
        result = await registry(game_server).handle(body)
        return JSONResponse(dict(ok=True, **result), headers={"Cache-Control": "no-store"})
    except (KeyError, TypeError, ValueError) as exc:
        return JSONResponse(dict(ok=False, message=str(exc)), status_code=400, headers={"Cache-Control": "no-store"})


@app.websocket("/game/minecraft-display/stream")
async def minecraft_display_stream(websocket: WebSocket):
    import secrets
    from fastapi import WebSocketDisconnect
    from .room.minecraft_table import registry

    await websocket.accept()
    try:
        auth = await asyncio.wait_for(websocket.receive_json(), 5)
        if not isinstance(auth, dict):
            await websocket.close(code=1008)
            return
        table, token = auth.get("table"), auth.get("token")
        if not isinstance(table, str) or not isinstance(token, str) or not token.isascii():
            await websocket.close(code=1008)
            return
        display = registry(game_server).displays.get(table)
        if display is None or not secrets.compare_digest(display.token, token):
            await websocket.close(code=1008)
            return
        await display.stream(websocket, with_status=auth.get("table_status") == 1,
                             board=auth.get("public_board") == 1)
        if websocket.client_state.name == "CONNECTED" and websocket.application_state.name == "CONNECTED":
            await websocket.close()
    except WebSocketDisconnect:
        pass
    except (ValueError, TimeoutError):
        await websocket.close(code=1008)


@app.get("/client-version")
async def get_client_version():
    from .android_version import client_version
    from fastapi.responses import JSONResponse
    return JSONResponse(client_version(Config), headers={"Cache-Control": "no-store"})

# HTTP 计算接口默认仅供 Node 端通过 localhost 代理调用；CORS 放开以便本地开发或日后直连测试
app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],
    allow_methods=["GET", "POST", "OPTIONS"],
    allow_headers=["*"],
)

# 玩家连接对象
class PlayerConnection:
    def __init__(self, websocket: WebSocket, Connect_id: str):
        self.websocket = websocket # WebSocket 连接实例
        self.Connect_id = Connect_id # 单次连接UUID
        self.user_id: Optional[int] = None  # 用户UID（数据库主键）
        self.username: Optional[str] = None  # 用户名
        self.current_room_id: Optional[str] = None # 所在房间ID
        self.is_tourist: bool = False  # 是否为游客
        self.release_version: Optional[int] = None  # 客户端兼容版本号
        self.version_declaration: str = "unknown"  # 客户端自报的发行版声明，旧客户端可能未提供

# 主服务器
class GameServer:
    def __init__(self):
        # 玩家连接集合保存每个websocket连接的信息
        self.players: Dict[str, PlayerConnection] = {}
        # 用户ID到玩家连接的映射（用于游戏逻辑）
        self.user_id_to_connection: Dict[int, PlayerConnection] = {}
        # 房间管理器
        self.room_manager = RoomManager(self)
        # 游戏状态管理器
        self.gamestate_manager = GameStateManager(self)
        # 全局计算服务
        self.calculation_service = GameCalculationService()
        # 统一异步协程算牌服务（内置手牌脏标记缓存与 CalcExecutor 多核调度）
        self.async_calculation_service = AsyncCalculationService(self.calculation_service)
        # 数据库管理器
        self.db_manager = db_manager
        # 聊天服务器
        self.chat_server = chat_server
        # 匹配管理器
        self.match_manager = MatchManager(self)
        from .match.party_manager import PartyManager
        self.party_manager = PartyManager(self)
        # 好友 / 实时观战 管理器
        self.friend_manager = FriendManager(self)
        self.event_auto_matcher = EventAutoMatcher(self)

    # 玩家连接：使用websocket为key 存储[sebsocket,uuid] : PlayerConnection[1,1,0,0]
    async def connect(self, websocket: WebSocket, Connect_id: str):
        await websocket.accept() # 接受玩家连接
        self.players[Connect_id] = PlayerConnection(websocket, Connect_id) # 存储玩家连接
        logging.info(f"玩家 {Connect_id} 已连接")

    # 玩家断开连接：
    async def disconnect(self, Connect_id: str):
        if Connect_id in self.players:
            player = self.players[Connect_id]
            if getattr(player, "event_disconnecting", False):
                return
            if player.user_id and self.user_id_to_connection.get(player.user_id) is not player:
                self.players.pop(Connect_id, None)
                await self.gamestate_manager.player_disconnect(player.user_id, connection=player)
                return
            player.event_disconnecting = True
            if player.user_id and self.user_id_to_connection.get(player.user_id) is player:
                try:
                    self.db_manager.clear_user_event_ready(player.user_id)
                except Exception:
                    logging.exception("清理断线玩家的赛事准备记录失败")
            # 帮助玩家自动离开房间（异步执行）
            if not player.current_room_id and player.user_id:
                room = self.room_manager.find_player_room(player.user_id)
                player.current_room_id = room["room_id"] if room else None
            if player.current_room_id:
                await self.room_manager.leave_room(Connect_id, player.current_room_id)
                logging.info(f"玩家 {Connect_id} 已离开房间 {player.current_room_id}")

            if player.user_id:
                await self.gamestate_manager.player_disconnect(player.user_id, connection=player)

            # A replacement connection can log in while leave_room broadcasts.
            if player.user_id and self.user_id_to_connection.get(player.user_id) is not player:
                self.players.pop(Connect_id, None)
                return
            
            # 如果是游客账户，尝试删除（只有在用户名包含"游客"且 is_tourist 为 True 时才删除）
            if player.user_id and player.is_tourist:
                if db_manager.delete_tourist_user(player.user_id, player.username):
                    logging.info(f"已删除游客账户 user_id={player.user_id}, username={player.username}")
                else:
                    logging.warning(f"删除游客账户失败 user_id={player.user_id}, username={player.username}")

            # 从匹配队列中移除
            if player.user_id:
                self.match_manager.player_disconnect(player.user_id)

            # 清理好友实时观战相关：撤回请求、移除观战者
            if player.user_id:
                try:
                    await self.friend_manager.on_player_disconnect(player.user_id)
                except Exception as exc:
                    logging.warning(f"friend_manager.on_player_disconnect 异常: {exc}")

            
            # 删除用户ID到玩家连接的映射
            if player.user_id and self.user_id_to_connection.get(player.user_id) is player:
                self.user_id_to_connection.pop(player.user_id, None)
                
            # 删除玩家连接并更新玩家信息
            self.players.pop(Connect_id, None)
            logging.info(f"玩家 {Connect_id} 已断开连接")

    async def kick_user_by_id(self, user_id: int, reason: str) -> bool:
        """管理员强制踢下线：发送提示后断开 WebSocket。"""
        player = self.user_id_to_connection.get(user_id)
        if player is None:
            return False
        connect_id = player.Connect_id
        try:
            from .response import MessageInfo
            kick_message = Response(
                type="message",
                success=False,
                message="login_kickout",
                message_info=MessageInfo(
                    title="账号已被踢下线",
                    content=reason or "服务器管理员已将您的账号踢下线",
                ),
            )
            await player.websocket.send_json(kick_message.model_dump(exclude_none=True))
        except Exception as exc:
            logging.warning(f"向 user_id={user_id} 发送踢下线消息失败: {exc}")
        await self.disconnect(connect_id)
        try:
            await player.websocket.close()
        except Exception:
            pass
        logging.info(f"已踢下线 user_id={user_id}, Connect_id={connect_id}")
        return True

    # 玩家登录：存储用户ID和用户名到玩家连接的映射
    def store_player_session(self, Connect_id: str, user_id: int, username: str, is_tourist: bool = False):
        if Connect_id in self.players:
            player = self.players[Connect_id]
            player.user_id = user_id
            player.username = username
            player.is_tourist = is_tourist
            self.user_id_to_connection[user_id] = player # 存储用户ID到玩家连接的映射
            room = self.room_manager.find_player_room(user_id)
            player.current_room_id = room["room_id"] if room else None
            logging.info(f"已存储{'游客' if is_tourist else '玩家'} user_id={user_id}, username={username} 的会话数据")

    # 创建国标房间
    async def create_GB_room(self, Connect_id: str, room_name: str, gameround: int, password: str, roundTimerValue: int, stepTimerValue: int, tips: bool, random_seed: int = 0, open_cuohe: bool = False, sub_rule: str = "guobiao/standard", hepai_limit: int = 8, tourist_limit: bool = False, allow_spectator: bool = True, tactical_call: bool = False, claim_protection: bool = True, cuohe_type: int = 0, event_id=None, count_tips: bool = False, use_flowers: bool = True, pointer_tips: bool = True, tian_di_ren_he: bool = False, joker_multi_wait: bool = False, no_joker_bonus: str = "add8", black_flower_progressive: bool = True, jinluo_mode: bool = False, jinluo_weather: str = "dragon_pairs", show_moqie_hint: bool = False) -> Response:
        return await self.room_manager.create_GB_room(Connect_id, room_name, gameround, password, roundTimerValue, stepTimerValue, tips, random_seed, open_cuohe, sub_rule, hepai_limit, tourist_limit, allow_spectator, tactical_call, claim_protection, cuohe_type, event_id, count_tips=count_tips, use_flowers=use_flowers, pointer_tips=pointer_tips, tian_di_ren_he=tian_di_ren_he, joker_multi_wait=joker_multi_wait, no_joker_bonus=no_joker_bonus, black_flower_progressive=black_flower_progressive, jinluo_mode=jinluo_mode, jinluo_weather=jinluo_weather, show_moqie_hint=show_moqie_hint)

    # 创建青雀房间
    async def create_Qingque_room(self, Connect_id: str, room_name: str, gameround: int, password: str, roundTimerValue: int, stepTimerValue: int, tips: bool, random_seed: int = 0, sub_rule: str = "qingque/standard", tourist_limit: bool = False, allow_spectator: bool = True, tactical_call: bool = True, claim_protection: bool = True, event_id=None, count_tips: bool = False, pointer_tips: bool = True, unlimited_rounds: bool = False) -> Response:
        return await self.room_manager.create_Qingque_room(Connect_id, room_name, gameround, password, roundTimerValue, stepTimerValue, tips, random_seed, False, sub_rule, tourist_limit, allow_spectator, tactical_call, claim_protection, event_id, count_tips=count_tips, pointer_tips=pointer_tips, unlimited_rounds=unlimited_rounds)

    # 创建长沙麻将房间
    async def create_Changsha_room(self, Connect_id: str, room_name: str, gameround: int, password: str, roundTimerValue: int, stepTimerValue: int, tips: bool, random_seed: int = 0, sub_rule: str = "changsha/classic_double_bird", tourist_limit: bool = False, allow_spectator: bool = True, tactical_call: bool = False, claim_protection: bool = True, open_kong_replacement_count: int = 2, initial_hu_si_xi: bool = True, initial_hu_ban_ban_hu: bool = True, initial_hu_que_yi_se: bool = True, initial_hu_liu_liu_shun: bool = True, initial_hu_san_tong: bool = True, bird_count: int = 2, dealer_bird: bool = True, base_score_no_dealer: bool = False, small_hu_score: int = 2, big_hu_score: int = 8, event_id=None, count_tips: bool = False, pointer_tips: bool = True, small_hu_self_draw_only: bool = False, score_cap_type: str = "none", score_cap_value: int = 0, exchange_selection_seconds: int = 30, first_exchange_wait_seconds: int = 2, exchange_round_count: Optional[int] = None, early_birds_enabled: bool = False, big_hu_points_enabled: bool = False) -> Response:
        return await self.room_manager.create_Changsha_room(Connect_id, room_name, gameround, password, roundTimerValue, stepTimerValue, tips, random_seed, sub_rule, tourist_limit, allow_spectator, tactical_call, claim_protection, open_kong_replacement_count, initial_hu_si_xi, initial_hu_ban_ban_hu, initial_hu_que_yi_se, initial_hu_liu_liu_shun, initial_hu_san_tong, bird_count, dealer_bird, base_score_no_dealer, small_hu_score, big_hu_score, event_id, count_tips=count_tips, pointer_tips=pointer_tips, small_hu_self_draw_only=small_hu_self_draw_only, score_cap_type=score_cap_type, score_cap_value=score_cap_value, exchange_selection_seconds=exchange_selection_seconds, first_exchange_wait_seconds=first_exchange_wait_seconds, exchange_round_count=exchange_round_count, early_birds_enabled=early_birds_enabled, big_hu_points_enabled=big_hu_points_enabled)

    # Nanque is a fixed first-win rule; room creation intentionally exposes no hand-flow option.
    async def create_Zhongyong_room(self, Connect_id: str, room_name: str, gameround: int, password: str, roundTimerValue: int, stepTimerValue: int, tips: bool, random_seed: int = 0, sub_rule: str = "zhongyong/standard", tourist_limit: bool = False, allow_spectator: bool = True, tactical_call: bool = False, claim_protection: bool = True, event_id=None, count_tips: bool = False, pointer_tips: bool = True) -> Response:
        return await self.room_manager.create_Zhongyong_room(Connect_id, room_name, gameround, password, roundTimerValue, stepTimerValue, tips, random_seed, sub_rule, tourist_limit, allow_spectator, tactical_call, claim_protection, event_id, count_tips=count_tips, pointer_tips=pointer_tips)

    async def create_Hongque_room(self, Connect_id: str, room_name: str, gameround: int, password: str, roundTimerValue: int, stepTimerValue: int, tips: bool, random_seed: int = 0, sub_rule: str = "hongque/v1.6", tourist_limit: bool = False, allow_spectator: bool = False, hepai_way: str = "multi_ron", count_tips: bool = False, pointer_tips: bool = True, hongque_colourless: bool = True, hongque_min_fan: int = 0, hongque_min_points: int = 0) -> Response:
        return await self.room_manager.create_Hongque_room(Connect_id, room_name, gameround, password, roundTimerValue, stepTimerValue, tips, random_seed, sub_rule, tourist_limit, allow_spectator, hepai_way, count_tips=count_tips, pointer_tips=pointer_tips, hongque_colourless=hongque_colourless, hongque_min_fan=hongque_min_fan, hongque_min_points=hongque_min_points)

    async def create_Free_room(self, Connect_id: str, room_name: str, password: str, random_seed: int = 0, sub_rule: str = "free/standard", tourist_limit: bool = False, wall_wan: bool = True, wall_tong: bool = True, wall_suo: bool = True, wall_winds: bool = True, wall_dragons: bool = True, wall_flowers: bool = True, pointer_tips: bool = True) -> Response:
        return await self.room_manager.create_Free_room(Connect_id, room_name, password, random_seed, sub_rule, tourist_limit, wall_wan, wall_tong, wall_suo, wall_winds, wall_dragons, wall_flowers, pointer_tips=pointer_tips)

    # 创建古典麻将房间
    async def create_Classical_room(self, Connect_id: str, room_name: str, gameround: int, password: str, roundTimerValue: int, stepTimerValue: int, tips: bool, random_seed: int = 0, sub_rule: str = "classical/standard", tourist_limit: bool = False, allow_spectator: bool = True, event_id=None, count_tips: bool = False, pointer_tips: bool = True) -> Response:
        return await self.room_manager.create_Classical_room(Connect_id, room_name, gameround, password, roundTimerValue, stepTimerValue, tips, random_seed, sub_rule, tourist_limit, allow_spectator, event_id, count_tips=count_tips, pointer_tips=pointer_tips)

    async def create_Riichi_room(self, Connect_id: str, room_name: str, gameround: int, password: str, roundTimerValue: int, stepTimerValue: int, tips: bool, random_seed: int = 0, sub_rule: str = "riichi/standard", open_cuohe: bool = False, hepai_limit: int = 1, red_dora: bool = True, allow_kuikae: bool = False, open_xiru: bool = True, open_tobi: bool = True, hepai_way: str = "head_bump", tourist_limit: bool = False, allow_spectator: bool = True, event_id=None, count_tips: bool = False, starting_score: Optional[int] = None, pointer_tips: bool = True, detailed_config: Optional[dict] = None, claim_protection: bool = False, dora_tips: bool = True, show_moqie_hint: bool = False) -> Response:
        return await self.room_manager.create_Riichi_room(Connect_id, room_name, gameround, password, roundTimerValue, stepTimerValue, tips, random_seed, sub_rule, open_cuohe, hepai_limit, red_dora, allow_kuikae, open_xiru, open_tobi, hepai_way, tourist_limit, allow_spectator, event_id, count_tips=count_tips, starting_score=starting_score, pointer_tips=pointer_tips, detailed_config=detailed_config, claim_protection=claim_protection, dora_tips=dora_tips, show_moqie_hint=show_moqie_hint)

    # 创建四川麻将（血战到底）房间
    async def create_Shanghai_room(self, Connect_id: str, room_name: str, gameround: int, password: str, roundTimerValue: int, stepTimerValue: int, tips: bool, random_seed: int = 0, sub_rule: str = "shanghai/qiaoma", tourist_limit: bool = False, allow_spectator: bool = True, event_id=None, count_tips: bool = False, pointer_tips: bool = True, hepai_limit: int = 0, detailed_config: dict = None) -> Response:
        return await self.room_manager.create_Shanghai_room(Connect_id, room_name, gameround, password, roundTimerValue, stepTimerValue, tips, random_seed, sub_rule, tourist_limit, allow_spectator, event_id, count_tips=count_tips, pointer_tips=pointer_tips, hepai_limit=hepai_limit, detailed_config=detailed_config)

    async def create_Sichuan_room(self, Connect_id: str, room_name: str, gameround: int, password: str, roundTimerValue: int, stepTimerValue: int, tips: bool, random_seed: int = 0, sub_rule: str = "sichuan/standard", tourist_limit: bool = False, allow_spectator: bool = True, tactical_call: bool = False, blood_battle: bool = True, claim_protection: bool = True, event_id=None, count_tips: bool = False, pointer_tips: bool = True, hepai_limit: int = 0, duplicate_key: str = "", duplicate_round_count=None, duplicate_sync_mode: bool = False, wall_source=None, real_time: bool = False, tactical_grace_seconds: int = 5, reuse_training_room: bool = False, show_moqie_hint: bool = False, hide_moqie: bool = False) -> Response:
        return await self.room_manager.create_Sichuan_room(Connect_id, room_name, gameround, password, roundTimerValue, stepTimerValue, tips, random_seed, sub_rule, tourist_limit, allow_spectator, tactical_call, blood_battle, claim_protection, event_id, count_tips=count_tips, pointer_tips=pointer_tips, hepai_limit=hepai_limit, duplicate_key=duplicate_key, duplicate_round_count=duplicate_round_count, duplicate_sync_mode=duplicate_sync_mode, wall_source=wall_source, real_time=real_time, tactical_grace_seconds=tactical_grace_seconds, reuse_training_room=reuse_training_room, show_moqie_hint=show_moqie_hint, hide_moqie=hide_moqie)

    # 创建台湾麻将房间
    async def create_Taiwan_room(self, Connect_id: str, room_name: str, gameround: int, password: str, roundTimerValue: int, stepTimerValue: int, tips: bool, random_seed: int = 0, sub_rule: str = "taiwan/standard", tourist_limit: bool = False, allow_spectator: bool = True, open_cuohe: bool = False, cuohe_type: int = 0, detailed_config: dict = None, event_id=None, count_tips: bool = False, pointer_tips: bool = True) -> Response:
        return await self.room_manager.create_Taiwan_room(Connect_id, room_name, gameround, password, roundTimerValue, stepTimerValue, tips, random_seed, sub_rule, tourist_limit, allow_spectator, open_cuohe, cuohe_type, detailed_config, event_id, count_tips=count_tips, pointer_tips=pointer_tips)

    # 获取房间列表
    def get_room_list(self, show_tip: bool = False, event_id=None) -> Response:
        return self.room_manager.get_room_list(show_tip=show_tip, event_id=event_id)

    async def sync_my_room(self, Connect_id: str) -> Response:
        return await self.room_manager.sync_my_room(Connect_id)

    # 加入房间
    async def join_room(self, Connect_id: str, room_id: str, password: str):
        response = await self.room_manager.join_room(Connect_id, room_id, password)
        await self.players[Connect_id].websocket.send_json(response.model_dump(exclude_none=True))

    # 离开房间
    async def leave_room(self, Connect_id: str, room_id: str):
        player = self.players[Connect_id]
        state = self.gamestate_manager.get_game_state_by_user_id(player.user_id)
        room = self.room_manager.rooms.get(room_id)
        leaving_active_game = (state is not None and state.room_id == room_id
                               and room is not None and room.get("active_gamestate_id") == state.gamestate_id)
        response = await self.room_manager.leave_room(Connect_id, room_id)
        if (response.success and leaving_active_game
                and self.gamestate_manager.get_game_state_by_user_id(player.user_id) is state):
            await self.gamestate_manager.player_disconnect(player.user_id, connection=player)
        await player.websocket.send_json(response.model_dump(exclude_none=True))

    # 添加机器人到房间
    async def add_bot_to_room(self, Connect_id: str, room_id: str, seat_index=None):
        response = await self.room_manager.add_bot_to_room(Connect_id, room_id, seat_index)
        await self.players[Connect_id].websocket.send_json(response.model_dump(exclude_none=True))

    # 添加牌效机器人到房间
    async def add_smart_bot_to_room(self, Connect_id: str, room_id: str, seat_index=None):
        response = await self.room_manager.add_smart_bot_to_room(Connect_id, room_id, seat_index)
        await self.players[Connect_id].websocket.send_json(response.model_dump(exclude_none=True))

    # 添加国标启发式机器人（高性能罗伯特）到房间
    async def add_guobiao_heuristic_bot_to_room(self, Connect_id: str, room_id: str, seat_index=None):
        response = await self.room_manager.add_guobiao_heuristic_bot_to_room(Connect_id, room_id, seat_index)
        await self.players[Connect_id].websocket.send_json(response.model_dump(exclude_none=True))

    # 房主移除玩家
    async def kick_player_from_room(self, Connect_id: str, room_id: str, target_user_id: int, seat_index=None):
        response = await self.room_manager.kick_player_from_room(Connect_id, room_id, target_user_id, seat_index)
        await self.players[Connect_id].websocket.send_json(response.model_dump(exclude_none=True))

    # 设置玩家准备状态
    async def set_player_ready(self, Connect_id: str, room_id: str, ready: bool, roster_revision=None):
        response = await self.room_manager.set_player_ready(Connect_id, room_id, ready, roster_revision=roster_revision)
        if response:
            await self.players[Connect_id].websocket.send_json(response.model_dump(exclude_none=True))

    # 开始游戏
    async def start_game(self, Connect_id: str, room_id: str, roster_revision=None):
        """开始游戏（委托给游戏状态管理器）"""
        response = await self.gamestate_manager.start_game(Connect_id, room_id, roster_revision=roster_revision)
        if response:
            await self.players[Connect_id].websocket.send_json(response.model_dump(exclude_none=True))

    async def check_player_reconnect(self, Connect_id: str, user_id: int):
        """检查玩家是否需要重连并发送提示（委托给游戏状态管理器）"""
        await self.gamestate_manager.check_player_reconnect(Connect_id, user_id)

    # 获取服务器统计数据
    def get_server_stats(self) -> Dict[str, int]:
        """
        获取服务器统计数据
        返回：在线人数、等待房间数、进行房间数、匹配对局数
        """
        # 在线人数：所有已连接的玩家
        online_players = len(self.players)

        # 自定义房间统计仅基于 room_manager.rooms；匹配对局不注册到房间列表
        waiting_rooms = 0
        venue_waiting_rooms = 0
        playing_rooms = 0
        for room_data in self.room_manager.rooms.values():
            if room_data.get("is_game_running", False):
                playing_rooms += 1
            elif room_data.get("room_type") == "events" or room_data.get("event_id"):
                venue_waiting_rooms += 1
            else:
                waiting_rooms += 1

        match_playing_games = self.gamestate_manager.get_match_playing_games_count()

        return {
            "online_players": online_players,
            "waiting_rooms": waiting_rooms,
            "venue_waiting_rooms": venue_waiting_rooms,
            "playing_rooms": playing_rooms,
            "match_playing_games": match_playing_games,
        }

game_server = GameServer()

from .webapi.calc import register_calc_routes
from .webapi.admin_message import register_admin_message_routes
from .webapi.admin_user import register_admin_user_routes
from .webapi.admin_game import register_admin_game_routes
from .webapi.admin_event_room import register_admin_event_room_routes
from .webapi.admin_room import register_admin_room_routes
register_calc_routes(app, game_server)
register_chat_access(app, game_server)
register_admin_message_routes(app, game_server)
register_admin_user_routes(app, game_server)
register_inventory_routes(app, game_server)
register_commerce_routes(app, game_server)
register_mail_routes(app, game_server)
from .database.player_account_router import register_player_account_routes
register_player_account_routes(app, game_server)
register_redemption_routes(app, game_server)
register_admin_game_routes(app, game_server)
register_admin_event_room_routes(app, game_server)
register_admin_room_routes(app, game_server, proxy_secret=(
    os.environ.get("PLAYER_JWT_SECRET") or os.environ.get("ADMIN_JWT_SECRET")
    or getattr(Config, "player_jwt_secret", "") or getattr(Config, "admin_jwt_secret", "")))

@app.websocket("/game/{Connect_id}")
async def message_input(websocket: WebSocket, Connect_id: str):
    logging.info(f"收到新的连接请求: {Connect_id}")
    from .gamestate.public.seat_stream import SeatSocket
    websocket = SeatSocket(websocket)
    await game_server.connect(websocket, Connect_id)
    connection = game_server.players[Connect_id]
    websocket.identity = lambda: connection.user_id
    logging.info(f"连接建立成功: {Connect_id}")

    try:
        while True:
            message = await websocket.receive_json()
            # 心跳消息频繁发送，跳过日志以避免刷屏
            if message.get("type") != "ping":
                log_message = message
                if message.get("type") in ("login", "register", "reward/redeem", "room/join_invite"):
                    log_message = {
                        key: "[REDACTED]" if key in ("token", "password", "confirm_password", "email", "code") else value
                        for key, value in message.items()
                    }
                logging.info(f"收到消息: {log_message}")

            if message["type"] == "send_release_version":
                release_version = message["release_version"]
                websocket.enabled = message.get("table_sync_version") == 1
                declaration = message.get("version_declaration")
                player = game_server.players[Connect_id]
                player.release_version = release_version
                player.version_declaration = (
                    declaration.strip() or "unknown" if isinstance(declaration, str) else "unknown"
                )
                # 声明用于区分发行版，不作为真实性认证或额外的兼容性限制。
                from .android_version import framework_mismatch
                base_mismatch = framework_mismatch(message, Config)
                if release_version != Config.release_version or base_mismatch:
                    from .response import MessageInfo
                    response = Response(
                        type="message",
                        success=False,
                        message="error_version",
                        message_info=MessageInfo(
                            title="版本检查失败",
                            required_release_version=Config.release_version,
                            required_base_version=getattr(Config, "base_version", 1) if base_mismatch else None,
                            content=(
                                "您的客户端版本高于服务器版本，请等待服务器更新完毕后再试。"
                                if release_version > Config.release_version
                                else "您的客户端版本与服务器版本不匹配，请更新客户端到最新版本后再试。"
                            )
                        )
                    )
                    await websocket.send_json(response.model_dump(exclude_none=True))
                    # 断开连接
                    await websocket.close()
                    break

            if message["type"] in ("login", "register"):
                is_registration = message["type"] == "register"
                is_tourist = not is_registration and message.get("is_tourist", False)
                client_ip = get_client_ip_from_websocket(websocket)
                web_token = (message.get("token") or "").strip()
                
                if is_registration:
                    response = await player_register(
                        message.get("username", ""), message.get("password", ""),
                        message.get("confirm_password", ""), message.get("email", ""),
                        client_ip=client_ip,
                    )
                elif is_tourist:
                    # 游客登录：创建新账户，不需要密码验证
                    logging.info(f"游客登录请求 - Connect_id: {Connect_id}, IP: {client_ip}")
                    response = await player_login("", "", is_tourist=True, client_ip=client_ip)
                elif web_token:
                    # 网站玩家 JWT：与 open_mahjong_web 的 player_token 共享登录态
                    logging.info(f"Token 登录请求 - Connect_id: {Connect_id}, IP: {client_ip}")
                    response = await player_login_by_token(web_token, client_ip=client_ip)
                else:
                    # 普通用户登录：需要用户名和密码
                    username = message.get("username", "")
                    password = message.get("password", "")
                    logging.info(f"账户密码登录请求 - Connect_id: {Connect_id}, IP: {client_ip}")
                    response = await player_login(username, password, is_tourist=False, client_ip=client_ip,
                                                  login_type=message.get("login_type", "username"))
                
                if response.success and response.login_info:
                    user_id = response.login_info.user_id
                    # 检查该账户是否已经在其他地方登录
                    if user_id in game_server.user_id_to_connection and game_server.user_id_to_connection[user_id].Connect_id != Connect_id:
                        old_player = game_server.user_id_to_connection[user_id]
                        old_connect_id = old_player.Connect_id
                        
                        # 获取当前时间
                        current_time = datetime.now().strftime("%Y-%m-%d %H:%M:%S")
                        
                        # 给之前的连接发送提示消息
                        try:
                            from .response import MessageInfo
                            kickout_message = Response(
                                type="message",
                                success=False,
                                message="login_kickout",
                                message_info=MessageInfo(
                                    title="账户于其他地方登陆",
                                    content=f"您的账户已于{current_time}在其他地方登录。如果不是您本人行为，可能账户已被他人冒用，请及时修改密码以确保账户安全。"
                                )
                            )
                            await old_player.websocket.send_json(kickout_message.model_dump(exclude_none=True))
                            logging.info(f"已向旧连接 {old_connect_id} 发送账户被顶替提示")
                        except Exception as e:
                            logging.error(f"向旧连接发送提示消息失败: {e}")
                        
                        # 断开之前的连接
                        await game_server.disconnect(old_connect_id)
                        # Removing the registry entry alone leaves a live,
                        # unauthenticated socket which still looks connected.
                        try:
                            await old_player.websocket.close(code=1008, reason="login_kickout")
                        except Exception:
                            logging.debug("Replaced game connection already closed")
                        logging.info(f"已断开旧连接 {old_connect_id}，用户ID: {user_id}")
                    
                    # 存储新登录的会话
                    game_server.store_player_session(Connect_id, user_id, response.login_info.username, is_tourist=is_tourist)
                    
                    # 发送登录成功的响应
                    await websocket.send_json(response.model_dump(exclude_none=True))
                    
                    # 检测玩家是否需要重连并发送 message 类型的通知
                    await handle_title_message(game_server, Connect_id, {"type": "title/get"}, websocket)
                    await handle_inventory_message(game_server, Connect_id, {"type": "inventory/get"}, websocket)
                    await game_server.check_player_reconnect(Connect_id, user_id)
                    await game_server.party_manager.reconnected(user_id)
                    continue
                
                await websocket.send_json(response.model_dump(exclude_none=True))

            elif message.get("type", "").startswith("party/"):
                response = await game_server.party_manager.handle(Connect_id, message)
                await websocket.send_json(response.model_dump(exclude_none=True))
            elif message.get("type", "").startswith("chat/"):
                await handle_conversation_message(game_server, Connect_id, message, websocket)
            elif message.get("type", "").startswith("reward/"):
                await handle_redemption_message(game_server, Connect_id, message, websocket)
            elif message.get("type", "").startswith("mail/"):
                await handle_mail_message(game_server, Connect_id, message, websocket)
            elif message.get("type", "").startswith("inventory/"):
                await handle_inventory_message(game_server, Connect_id, message, websocket)
            elif message.get("type", "").startswith(("shop/", "wallet/")):
                from .database.commerce_router import handle_commerce_message
                await handle_commerce_message(game_server, Connect_id, message, websocket)
            elif message.get("type", "").startswith("title/"):
                await handle_title_message(game_server, Connect_id, message, websocket)

            # 检查是否是房间相关消息（type 字段以 "room/" 开头）
            elif message.get("type", "").startswith("room/"):
                # 房间相关消息，交由房间路由处理器处理
                await handle_room_message(game_server, Connect_id, message, websocket)

            elif message.get("type", "").startswith("event/"):
                await handle_event_message(game_server, Connect_id, message, websocket)

            # 检查是否是游戏状态相关消息（type 字段以 "gamestate/" 开头）
            elif message.get("type", "").startswith("spectator/"):
                from .records.spectator import handle_message as handle_match_spectator
                await handle_match_spectator(game_server, Connect_id, message, websocket)

            elif message.get("type", "").startswith("gamestate/"):
                # 游戏状态相关消息，交由游戏状态路由处理器处理
                await handle_gamestate_message(game_server, Connect_id, message, websocket)

            # 检查是否是匹配相关消息（type 字段以 "match/" 开头）
            elif message.get("type", "").startswith("match/"):
                await handle_match_message(game_server, Connect_id, message, websocket)

            # 检查是否是数据相关消息（type 字段以 "data/" 开头）
            elif message.get("type", "").startswith("data/"):
                # 数据相关消息，交由数据路由处理器处理
                await handle_data_message(game_server, Connect_id, message, websocket)

            # 检查是否是好友 / 实时观战相关消息（type 字段以 "friend/" 开头）
            elif message.get("type", "").startswith("friend/"):
                await handle_friend_message(game_server, Connect_id, message, websocket)

            elif message["type"] == "ping":
                # 心跳/延迟测量：原样回传客户端发送时刻，由客户端自行计算往返时间
                websocket.acknowledge(message.get("table_epoch"), message.get("table_seq"))
                pong = Response(
                    type="pong",
                    success=True,
                    message="pong",
                    client_ts=int(message.get("client_ts", 0)),
                )
                await websocket.send_json(pong.model_dump(exclude_none=True))

            elif message["type"] == "get_server_stats":
                # 获取服务器统计数据
                from .response import ServerStatsInfo
                stats = game_server.get_server_stats()
                server_stats = ServerStatsInfo(
                    online_players=stats["online_players"],
                    waiting_rooms=stats["waiting_rooms"],
                    venue_waiting_rooms=stats["venue_waiting_rooms"],
                    playing_rooms=stats["playing_rooms"],
                    match_playing_games=stats["match_playing_games"],
                )
                response = Response(
                    type="get_server_stats",
                    success=True,
                    message="获取服务器统计成功",
                    server_stats=server_stats
                )
                await websocket.send_json(response.model_dump(exclude_none=True))

            elif message["type"] == "reconnect_response":
                player = game_server.players.get(Connect_id)
                if player and player.user_id:
                    user_id = player.user_id
                    game_state = game_server.gamestate_manager.get_game_state_by_user_id(user_id)
                    if not game_state:
                        response = Response(
                            type="tips",
                            success=False,
                            message="当前没有可重连的对局"
                        )
                        await player.websocket.send_json(response.model_dump(exclude_none=True))
                        logging.info(f"玩家 {user_id} 请求重连，但未找到对应 game_state")
                        continue

                    if message.get("reconnect"):
                        # 玩家确认重连：由 game_state.player_reconnect 向该玩家推送 game_start_GB（含当前对局状态）
                        restored = await game_server.gamestate_manager.player_reconnect(user_id, connection=player)
                        if not restored:
                            await player.websocket.send_json({"type": "gamestate/closed", "success": False,
                                "gamestate_id": game_state.gamestate_id, "reason": "unavailable", "message": "当前对局无法重连"})
                            continue
                        response = Response(
                            type="tips",
                            success=True,
                            message="重连成功，返回游戏"
                        )
                        await player.websocket.send_json(response.model_dump(exclude_none=True))
                        logging.info(f"玩家 {user_id} 重连成功")
                    else:
                        # 放弃后取消重连资格、退出大厅房间，对局结束前仍保留占位。
                        await game_server.gamestate_manager.abandon_player_game(Connect_id, user_id)
                        response = Response(
                            type="tips",
                            success=True,
                            message="已放弃重连"
                        )
                        await player.websocket.send_json(response.model_dump(exclude_none=True))
                        logging.info(f"玩家 {user_id} 放弃重连，对局占位保留至结束")

            elif message["type"] == "resync_gamestate":
                player = game_server.players.get(Connect_id)
                if player and player.user_id:
                    await websocket.recover(game_server.gamestate_manager, player, message)

            elif message["type"] == "cancel_timeout_auto_moqie":
                player = game_server.players.get(Connect_id)
                if player and player.user_id:
                    user_id = player.user_id
                    game_state = game_server.gamestate_manager.get_game_state_by_user_id(user_id)
                    if game_state is not None:
                        from .gamestate.public.timeout_hosting import (
                            clear_timeout_hosting,
                            notify_timeout_hosting_state,
                        )
                        clear_timeout_hosting(game_state, user_id)
                        await notify_timeout_hosting_state(game_state, user_id, False)
    
    except Exception as e:
        # WebSocket 连接断开或其他异常
        logging.error(f"WebSocket 连接异常: {Connect_id}, 错误: {e}", exc_info=True)
    finally:
        # 确保在连接断开时调用 disconnect 方法
        asyncio.create_task(game_server.disconnect(Connect_id))

def validate_password(password: str) -> Optional[str]:
    """
    验证密码：6-32个字符，只能包含英文、数字或特殊字符
    Returns:
        如果验证失败返回错误消息，否则返回None
    """
    if not password:
        return "密码不能为空"
    
    if len(password) < 6 or len(password) > 32:
        return "密码至少需要6个字符" if len(password) < 6 else "密码不能超过32个字符"
    
    for char in password:
        is_letter = char.isalpha() and char.isascii()
        is_digit = char.isdigit()
        is_special = 33 <= ord(char) <= 126 and not (char.isalpha() or char.isdigit())
        
        if not (is_letter or is_digit or is_special):
            return "密码只能包含英文、数字或特殊字符"
    
    return None

def _resolve_player_jwt_secret() -> str:
    return (
        os.environ.get("PLAYER_JWT_SECRET")
        or os.environ.get("ADMIN_JWT_SECRET")
        or getattr(Config, "player_jwt_secret", "")
        or getattr(Config, "admin_jwt_secret", "")
        or ""
    ).strip()


def _resolve_player_jwt_audience() -> str:
    return (
        os.environ.get("PLAYER_JWT_AUDIENCE")
        or getattr(Config, "player_jwt_audience", "player")
        or "player"
    ).strip()


async def _finalize_player_login(
    user_id: int,
    username: str,
    *,
    is_tourist: bool,
    client_ip: str,
    success_message: str,
) -> Response:
    """登录校验通过后组装 LoginInfo / 段位等响应。"""
    db_manager.record_user_login_ip(user_id, client_ip)

    user_key = await chat_server.hash_username(username)

    from .response import LoginInfo, UserSettings, UserConfig, RankData
    user_settings_data = db_manager.get_user_settings(user_id)
    user_config_data = db_manager.get_user_config(user_id)

    user_settings = None
    if user_settings_data:
        user_settings = UserSettings(
            user_id=user_settings_data.get('user_id'),
            username=user_settings_data.get('username'),
            title_id=user_settings_data.get('title_id'),
            profile_image_id=user_settings_data.get('profile_image_id'),
            avatar_frame_id=user_settings_data.get('avatar_frame_id', 0),
            character_id=user_settings_data.get('character_id'),
            voice_id=user_settings_data.get('voice_id')
        )

    user_config = None
    if user_config_data:
        user_config = UserConfig(
            user_id=user_config_data.get('user_id'),
            volume=user_config_data.get('volume', 100)
        )

    rank_data_raw = db_manager.get_rank_data(user_id)
    sponsor_mcrpl = db_manager.get_user_sponsor_mcrpl(user_id)
    rank_data = None
    if rank_data_raw:
        rank_data = RankData(
            ratings=rank_data_raw.get('ratings', {}),
            guobiao_rank=rank_data_raw.get('guobiao_rank', '10级'),
            guobiao_score=rank_data_raw.get('guobiao_score', 0.0),
            is_sponsor=sponsor_mcrpl.get('is_sponsor', False) if sponsor_mcrpl else False,
            is_beginner_qualified=sponsor_mcrpl.get('is_beginner_qualified', False) if sponsor_mcrpl else False,
            is_intermediate_qualified=sponsor_mcrpl.get('is_intermediate_qualified', False) if sponsor_mcrpl else False,
            is_advanced_qualified=sponsor_mcrpl.get('is_advanced_qualified', False) if sponsor_mcrpl else False,
            is_mcrpl_qualified=sponsor_mcrpl.get('is_mcrpl_qualified', False) if sponsor_mcrpl else False,
        )

    login_info = LoginInfo(
        user_id=user_id,
        username=username,
        userkey=user_key,
        is_tourist=is_tourist,
    )

    return Response(
        type="login",
        success=True,
        message=success_message,
        login_info=login_info,
        user_settings=user_settings,
        user_config=user_config,
        rank_data=rank_data,
    )


async def player_login_by_token(token: str, client_ip: str = "unknown") -> Response:
    """用网站 player_token（JWT）登录游戏服，不存明文密码。"""
    from .public.player_jwt import verify_player_token

    ip_ban = db_manager.get_active_ip_ban(client_ip)
    if ip_ban:
        return Response(
            type="tips",
            success=False,
            message=db_manager.build_ip_ban_message(ip_ban),
        )

    secret = _resolve_player_jwt_secret()
    if not secret:
        return Response(
            type="tips",
            success=False,
            message="服务器未配置网站登录密钥，无法使用网站登录态",
        )

    payload = verify_player_token(token, secret, audience=_resolve_player_jwt_audience())
    if not payload:
        return Response(
            type="tips",
            success=False,
            message="网站登录已失效，请重新登录",
        )

    user_id = payload["user_id"]
    player = db_manager.get_user_by_user_id(user_id)
    if not player:
        return Response(
            type="tips",
            success=False,
            message="用户不存在",
        )
    if player.get("is_tourist"):
        return Response(
            type="tips",
            success=False,
            message="游客账号不能使用网站登录态",
        )
    if db_manager.is_login_ban_active(player):
        return Response(
            type="tips",
            success=False,
            message=db_manager.build_login_ban_message(player),
        )

    username = player.get("username") or payload["username"]
    return await _finalize_player_login(
        user_id,
        username,
        is_tourist=False,
        client_ip=client_ip,
        success_message="登录成功",
    )


async def player_register(username, password, confirm_password, email, client_ip="unknown") -> Response:
    """显式注册：邮箱仅记录为未验证，不发送邮件。"""
    def failure(message):
        return Response(type="tips", success=False, message=message)

    ip_ban = db_manager.get_active_ip_ban(client_ip)
    if ip_ban:
        return failure(db_manager.build_ip_ban_message(ip_ban))
    if not all(isinstance(value, str) for value in (username, password, confirm_password, email)):
        return failure("注册信息格式不正确")
    username = normalize_username(username)
    error = validate_username(username) or validate_password(password)
    if error:
        return failure(error)
    if password != confirm_password:
        return failure("两次输入的密码不一致")
    email = email.strip().lower()
    if len(email) > 255 or not re.fullmatch(r"[^\s@]+@[^\s@]+\.[^\s@]+", email):
        return failure("请填写正确的邮箱地址")
    if db_manager.get_user_by_username(username) is not None:
        return failure("用户名已存在")
    if not ip_registration_limiter.can_register(client_ip):
        return failure("该 IP 今日注册次数已达上限（3 次），请明日再试")
    user_id = db_manager.create_user(username, password, is_tourist=False, email=email)
    if not user_id:
        return failure("注册失败，用户名可能已被使用，请稍后重试")
    ip_registration_limiter.record_registration(client_ip)
    return await _finalize_player_login(
        user_id, username, is_tourist=False, client_ip=client_ip,
        success_message="注册并登录成功",
    )


# Keep password hashing off the game loop and limit its CPU concurrency.
_login_password_checks = asyncio.Semaphore(1)


async def player_login(
    username: str,
    password: str,
    is_tourist: bool = False,
    client_ip: str = "unknown",
    login_type: str = "username",
) -> Response:
    """
    玩家登录功能
    正式账户必须已注册；游客登录仍创建临时账户
    游客登录时使用随机用户名和空密码
    Args:
        username: 用户名（游客登录时会被忽略，会自动生成）
        password: 密码（游客登录时使用空密码）
        is_tourist: 是否为游客登录
    Returns:
        Response 对象，包含登录结果和用户信息
    """
    ip_ban = db_manager.get_active_ip_ban(client_ip)
    if ip_ban:
        return Response(
            type="tips",
            success=False,
            message=db_manager.build_ip_ban_message(ip_ban),
        )

    # 如果是游客登录，生成随机用户名并使用空密码
    if is_tourist:
        max_attempts = 100  # 最大尝试次数，避免无限循环
        tourist_username = None
        
        for attempt in range(max_attempts):
            # 生成随机后缀，截断 2 字符以缩短游客 id 长度
            random_suffix = secrets.token_urlsafe(8)[:-2]
            candidate_username = f"游客_{random_suffix}"
            
            # 检查用户名是否已存在
            if db_manager.get_user_by_username(candidate_username) is None:
                tourist_username = candidate_username
                break
        
        # 如果所有尝试都失败
        if tourist_username is None:
            logging.error("无法生成唯一的游客用户名，已达到最大尝试次数")
            return Response(
                type="tips",
                success=False,
                message="游客登录失败，请稍后重试"
            )
        
        username = tourist_username
        password = ""
    
    # 登录仅检查类型和非空；注册时的字符、长度规则不能拦截已有账户。
    if not is_tourist:
        if not isinstance(username, str) or not isinstance(password, str) or login_type not in ("username", "account"):
            return Response(type="tips", success=False, message="登录信息格式不正确")
        username = normalize_username(username)
        if not username:
            return Response(type="tips", success=False, message="请输入用户名或邮箱")
        if not password:
            return Response(type="tips", success=False, message="请输入密码")
        is_email = (login_type == "account" and len(username) <= 255
                    and re.fullmatch(r"[^\s@]+@[^\s@]+\.[^\s@]+", username) is not None)
    
    # 检查用户是否存在
    player: Optional[Dict[str, Any]] = db_manager.get_user_by_username(username)
    # 旧客户端仍按用户名登录；合并输入框先精确匹配用户名，绝不因密码错误切到另一账户。
    if player is None and not is_tourist and is_email:
        matches = db_manager.get_users_by_login_email(username.lower())
        if len(matches) > 1:
            return Response(type="tips", success=False, message="此邮箱关联了多个账户，请使用用户名登录")
        if matches:
            player = matches[0]
            username = player["username"]
    
    if player is not None:
        # 用户存在，验证密码
        stored_password_hash = player.get('password')
        password_matches = False
        if stored_password_hash:
            await _login_password_checks.acquire()
            try:
                password_check = asyncio.get_running_loop().run_in_executor(
                    None, db_manager.verify_password, password, stored_password_hash
                )
            except BaseException:
                _login_password_checks.release()
                raise
            # A disconnected/cancelled login must not free the CPU slot early.
            def password_check_finished(future):
                _login_password_checks.release()
                if not future.cancelled():
                    future.exception()  # Consume errors if the login was cancelled.
            password_check.add_done_callback(password_check_finished)
            password_matches = await asyncio.shield(password_check)
        if password_matches:
            if db_manager.is_login_ban_active(player):
                return Response(
                    type="tips",
                    success=False,
                    message=db_manager.build_login_ban_message(player)
                )
            user_id = player.get('user_id')
        else:
            return Response(
                type="tips",
                success=False,
                message="密码错误"
            )
    else:
        if not is_tourist:
            return Response(
                type="tips",
                success=False,
                message="账户不存在，请先注册",
            )
        # 游客登录保留创建临时账户的行为。
        user_id = db_manager.create_user(username, password, is_tourist=is_tourist)
        if not user_id:
            return Response(
                type="tips",
                success=False,
                message="注册失败",
                username=username
            )
    return await _finalize_player_login(
        user_id,
        username,
        is_tourist=is_tourist,
        client_ip=client_ip,
        success_message=(
            "游客登录成功"
            if is_tourist
            else "登录成功"
        ),
    )
