# 游戏状态路由处理器
import logging
import re
import time
from .public.ai.get_action import get_action
from .game_zhongyong.get_action import get_action as zhongyong_get_action
from .public.sticker import broadcast_sticker, resolve_sticker_sender
from ..response import Response
from ..public.account_bans import CHAT_BANS

logger = logging.getLogger(__name__)

STICKER_PATTERN = re.compile(r"^[a-zA-Z0-9_]+/[1-9]$")
STICKER_SEND_INTERVAL_SECONDS = 3.0

async def handle_gamestate_message(game_server, Connect_id: str, message: dict, websocket):
    """
    处理游戏状态相关的消息（根据 type 字段的完整路径分发）
    
    Args:
        game_server: 游戏服务器实例
        Connect_id: 连接ID
        message: 消息字典（type 字段应为 "gamestate/GB/xxx" 格式）
        websocket: WebSocket连接
    """
    gid = message.get("gamestate_id")
    if gid:
        state = game_server.gamestate_manager.get_game_state_by_gamestate_id(gid)
        if state is None:
            await websocket.send_json({"type": "gamestate/closed", "success": False,
                "gamestate_id": gid, "reason": "unavailable", "message": "对局已结束或不存在"})
            return
        conn = game_server.players.get(Connect_id)
        if conn is not None and conn.user_id in getattr(state, "abandoned_users", ()):
            await websocket.send_json({"type": "tips", "success": False, "message": "您已放弃当前对局"})
            return

    if gid and message.get("action", message.get("action_type")) == "ready":
        from .public.settlement_sync import accepts_ready
        if not accepts_ready(state, message.get("settlement_id")):
            return

    message_type = message.get("type", "").strip("/")

    if gid and state is not None and message_type not in {
        "gamestate/get_spectator_list",
        "gamestate/broadcast_sticker",
        "gamestate/vote/propose",
        "gamestate/vote/cast",
    }:
        conn = game_server.players.get(Connect_id)
        if conn is not None and conn.user_id:
            from .public.timeout_hosting import clear_timeout_hosting, notify_timeout_hosting_state
            if clear_timeout_hosting(state, conn.user_id):
                await notify_timeout_hosting_state(state, conn.user_id, False)

    if message_type == "gamestate/cancel_timeout_auto_moqie":
        conn = game_server.players.get(Connect_id)
        if conn is not None and conn.user_id:
            target_state = state if gid else game_server.gamestate_manager.get_game_state_by_user_id(conn.user_id)
            if target_state is not None:
                from .public.timeout_hosting import clear_timeout_hosting, notify_timeout_hosting_state
                clear_timeout_hosting(target_state, conn.user_id)
                await notify_timeout_hosting_state(target_state, conn.user_id, False)
        return
    
    # 根据完整路径分发
    if message_type == "gamestate/GB/cut_tile":
        await handle_cut_tile(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/GB/send_action":
        await handle_send_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/singapore/cut_tile", "gamestate/singapore/send_action"}:
        state = game_server.gamestate_manager.get_game_state_by_gamestate_id(message.get("gamestate_id"))
        if state is None or getattr(state, "room_rule", None) != "singapore":
            return
        if type(message.get("action_tick")) is not int:
            return
        if message_type.endswith("/cut_tile"):
            await handle_cut_tile(game_server, Connect_id, message, websocket)
        else:
            await handle_send_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/jiujiang/cut_tile", "gamestate/jiujiang/send_action", "gamestate/jiujiang/riichi_cut"}:
        state = game_server.gamestate_manager.get_game_state_by_gamestate_id(message.get("gamestate_id"))
        if state is None or getattr(state, "room_rule", None) != "jiujiang":
            return
        if message_type.endswith("/cut_tile"):
            await handle_cut_tile(game_server, Connect_id, message, websocket)
        elif message_type.endswith("/riichi_cut"):
            await handle_riichi_cut(game_server, Connect_id, message, websocket)
        else:
            await handle_send_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/changchun/cut_tile", "gamestate/changchun/send_action", "gamestate/changchun/riichi_cut"}:
        state = game_server.gamestate_manager.get_game_state_by_gamestate_id(message.get("gamestate_id"))
        if state is None or getattr(state, "room_rule", None) != "changchun":
            return
        if message_type.endswith("/cut_tile"):
            await handle_cut_tile(game_server, Connect_id, message, websocket)
        elif message_type.endswith("/riichi_cut"):
            await handle_riichi_cut(game_server, Connect_id, message, websocket)
        else:
            await handle_send_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/shenyang/cut_tile", "gamestate/shenyang/send_action", "gamestate/shenyang/riichi_cut"}:
        state = game_server.gamestate_manager.get_game_state_by_gamestate_id(message.get("gamestate_id"))
        if state is None or getattr(state, "room_rule", None) != "shenyang":
            return
        if message_type.endswith("/cut_tile"):
            await handle_cut_tile(game_server, Connect_id, message, websocket)
        elif message_type.endswith("/riichi_cut"):
            await handle_riichi_cut(game_server, Connect_id, message, websocket)
        else:
            await handle_send_action(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/shanxi/cut_tile":
        await handle_cut_tile(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/shanxi/send_action":
        await handle_send_action(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/shanxi/riichi_cut":
        await handle_riichi_cut(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/riichi/cut_tile":
        await handle_cut_tile(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/riichi/riichi_cut":
        await handle_riichi_cut(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/riichi/send_action":
        await handle_send_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/riichi/reorder_hand", "gamestate/guobiao/reorder_hand"}:
        from .game_riichi.realtime_hand import handle_reorder
        await handle_reorder(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/zhongyong/cut_tile"}:
        await handle_zhongyong_cut_tile(game_server, Connect_id, message)
    elif message_type in {"gamestate/zhongyong/send_action"}:
        await handle_zhongyong_send_action(game_server, Connect_id, message)
    elif message_type in {"gamestate/filipino/cut_tile", "gamestate/filipino/send_action"}:
        from .game_filipino.get_action import handle_action
        await handle_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/vietnamese/cut_tile", "gamestate/vietnamese/send_action"}:
        from .game_vietnamese.get_action import handle_action
        await handle_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/hongkong/cut_tile", "gamestate/hongkong/send_action"}:
        from .game_hongkong.get_action import handle_action
        await handle_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/guizhou/cut_tile", "gamestate/guizhou/send_action"}:
        from .game_guizhou.get_action import handle_action
        await handle_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/guangdong/cut_tile", "gamestate/guangdong/send_action", "gamestate/guangdong/riichi_cut"}:
        state = game_server.gamestate_manager.get_game_state_by_gamestate_id(message.get("gamestate_id"))
        if state is None or getattr(state, "room_rule", None) != "guangdong":
            return
        if message_type.endswith("/cut_tile"):
            await handle_cut_tile(game_server, Connect_id, message, websocket)
        elif message_type.endswith("/riichi_cut"):
            await handle_riichi_cut(game_server, Connect_id, message, websocket)
        else:
            await handle_send_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/wuhan/cut_tile", "gamestate/wuhan/send_action"}:
        state = game_server.gamestate_manager.get_game_state_by_gamestate_id(message.get("gamestate_id"))
        if state is None or getattr(state, "room_rule", None) != "wuhan":
            return
        if message_type.endswith("/cut_tile"):
            await handle_cut_tile(game_server, Connect_id, message, websocket)
        else:
            await handle_send_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/hongzhong/cut_tile", "gamestate/hongzhong/send_action"}:
        state = game_server.gamestate_manager.get_game_state_by_gamestate_id(message.get("gamestate_id"))
        if state is None or getattr(state, "room_rule", None) != "hongzhong":
            return
        if message_type.endswith("/cut_tile"):
            await handle_cut_tile(game_server, Connect_id, message, websocket)
        else:
            await handle_send_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/hangzhou/cut_tile", "gamestate/hangzhou/send_action"}:
        from .game_hangzhou.get_action import handle_action
        await handle_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/new_chinese/cut_tile", "gamestate/new_chinese/send_action", "gamestate/new_chinese/riichi_cut"}:
        from .game_four_seas import FourSeasGameState
        if gid and isinstance(state, FourSeasGameState):
            from .regional_turn_game import handle_action
            await handle_action(game_server, Connect_id, message, websocket, "new_chinese")
        else:
            from .game_new_chinese.get_action import handle_action
            await handle_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/xiangshan/cut_tile", "gamestate/xiangshan/send_action", "gamestate/kawuxing/cut_tile", "gamestate/kawuxing/send_action"}:
        from .regional_turn_game import handle_action
        await handle_action(game_server, Connect_id, message, websocket, "xiangshan" if "xiangshan" in message_type else "kawuxing")
    elif message_type in {"gamestate/beijing/cut_tile", "gamestate/beijing/send_action"}:
        from .game_beijing.get_action import handle_action
        await handle_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/shangrao/cut_tile", "gamestate/shangrao/send_action"}:
        from .game_shangrao.get_action import handle_action
        await handle_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/duocai/cut_tile", "gamestate/duocai/riichi_cut", "gamestate/duocai/send_action"}:
        from .game_duocai.get_action import handle_action
        await handle_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/nanchang/cut_tile", "gamestate/nanchang/send_action"}:
        from .game_nanchang.get_action import handle_action
        await handle_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/wenzhou/cut_tile", "gamestate/wenzhou/send_action"}:
        from .game_wenzhou.get_action import handle_action
        await handle_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/fuzhou/cut_tile", "gamestate/fuzhou/send_action"}:
        from .game_fuzhou.get_action import handle_action
        await handle_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/nanjing/cut_tile", "gamestate/nanjing/send_action"}:
        from .game_nanjing.get_action import handle_action
        await handle_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/malaysia/cut_tile", "gamestate/malaysia/send_action"}:
        from .game_malaysia.get_action import handle_action
        await handle_action(game_server, Connect_id, message, websocket)
    elif message_type in {"gamestate/yixing/cut_tile", "gamestate/yixing/send_action"}:
        from .game_yixing.get_action import handle_action
        await handle_action(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/hongque/action":
        await handle_hongque_action(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/free/cut_tile":
        await handle_free_cut_tile(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/free/send_action":
        await handle_free_send_action(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/free/set_scores":
        await handle_free_set_scores(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/free/set_vote":
        await handle_free_set_vote(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/riichi/set_ryuukyoku_tenpai":
        await handle_set_ryuukyoku_tenpai(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/GB/add_spectator":
        await handle_add_spectator(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/GB/remove_spectator":
        await handle_remove_spectator(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/get_spectator_list":
        await handle_get_spectator_list(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/send_sticker":
        await handle_send_sticker(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/unlimited_end":
        await handle_unlimited_end(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/vote_start":
        await handle_vote_start(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/vote_response":
        await handle_vote_response(game_server, Connect_id, message, websocket)
    elif message_type == "gamestate/vote_resume":
        await handle_vote_resume(game_server, Connect_id, message, websocket)
    else:
        logger.warning(f"未知的游戏状态消息路径: {message_type}")


async def handle_hongque_action(game_server, Connect_id: str, message: dict, websocket):
    """Validate and apply one memory-only Hongque prototype action."""
    gamestate_id = message.get("gamestate_id")
    game_state = game_server.gamestate_manager.get_game_state_by_gamestate_id(gamestate_id)
    if game_state is None or getattr(game_state, "room_rule", None) != "hongque":
        await websocket.send_json({"type": "tips", "success": False, "message": "虹雀对局不存在"})
        return
    player = game_server.players.get(Connect_id)
    if player is None or player.user_id is None:
        await websocket.send_json({"type": "tips", "success": False, "message": "请先登录"})
        return
    try:
        await game_state.submit_action(
            player.user_id,
            message.get("action", ""),
            tile=message.get("tile"),
            candidate_id=message.get("candidate_id"),
            action_tick=message.get("action_tick"),
        )
    except (ValueError, TypeError) as exc:
        await websocket.send_json({"type": "tips", "success": False, "message": str(exc)})


def _get_free_state(game_server, message: dict):
    gamestate_id = message.get("gamestate_id")
    if not gamestate_id:
        return None
    game_state = game_server.gamestate_manager.get_game_state_by_gamestate_id(gamestate_id)
    if game_state is None or getattr(game_state, "room_rule", None) != "free":
        return None
    return game_state


async def _free_user_id(game_server, Connect_id: str):
    player = game_server.players.get(Connect_id)
    if player is None or not player.user_id:
        return None
    return player.user_id


async def handle_free_cut_tile(game_server, Connect_id: str, message: dict, websocket):
    game_state = _get_free_state(game_server, message)
    user_id = await _free_user_id(game_server, Connect_id)
    if game_state is None or user_id is None:
        return
    await game_state.handle_command(user_id, {
        "action": "cut",
        "TileId": message.get("TileId") or message.get("tile") or 0,
    })


async def handle_free_send_action(game_server, Connect_id: str, message: dict, websocket):
    game_state = _get_free_state(game_server, message)
    user_id = await _free_user_id(game_server, Connect_id)
    if game_state is None or user_id is None:
        return
    await game_state.handle_command(user_id, message)


async def handle_free_set_scores(game_server, Connect_id: str, message: dict, websocket):
    game_state = _get_free_state(game_server, message)
    user_id = await _free_user_id(game_server, Connect_id)
    if game_state is None or user_id is None:
        return
    payload = dict(message)
    payload["action"] = "set_scores"
    await game_state.handle_command(user_id, payload)


async def handle_free_set_vote(game_server, Connect_id: str, message: dict, websocket):
    game_state = _get_free_state(game_server, message)
    user_id = await _free_user_id(game_server, Connect_id)
    if game_state is None or user_id is None:
        return
    payload = dict(message)
    payload["action"] = "set_vote"
    await game_state.handle_command(user_id, payload)

async def handle_cut_tile(game_server, Connect_id: str, message: dict, websocket):
    """处理切牌请求"""
    try:
        gamestate_id = message.get("gamestate_id")
        if not gamestate_id:
            logger.warning(f"切牌请求缺少 gamestate_id: {message}")
            return
        
        guobiao_game_state = game_server.gamestate_manager.get_game_state_by_gamestate_id(gamestate_id)
        if not guobiao_game_state:
            logger.warning(f"gamestate_id {gamestate_id} 的游戏状态不存在")
            return
        await get_action(
            guobiao_game_state, 
            Connect_id, 
            "cut", 
            message.get("cutClass"), 
            message.get("TileId"), 
            cutIndex=message.get("cutIndex"),
            target_tile=None,
            action_tick=message.get("action_tick"),
        )
    except Exception as e:
        logger.error(f"处理切牌请求失败: {e}", exc_info=True)

async def handle_riichi_cut(game_server, Connect_id: str, message: dict, websocket):
    """处理立直切牌请求"""
    try:
        gamestate_id = message.get("gamestate_id")
        if not gamestate_id:
            return
        game_state = game_server.gamestate_manager.get_game_state_by_gamestate_id(gamestate_id)
        if not game_state:
            return
        await get_action(
            game_state,
            Connect_id,
            "riichi_cut",
            message.get("cutClass"),
            message.get("TileId"),
            cutIndex=message.get("cutIndex"),
            target_tile=None,
            action_tick=message.get("action_tick"),
        )
    except Exception as e:
        logger.error(f"处理立直切牌请求失败: {e}", exc_info=True)


async def handle_send_action(game_server, Connect_id: str, message: dict, websocket):
    """处理发送操作请求"""
    try:
        gamestate_id = message.get("gamestate_id")
        if not gamestate_id:
            logger.warning(f"发送操作请求缺少 gamestate_id: {message}")
            return
        
        guobiao_game_state = game_server.gamestate_manager.get_game_state_by_gamestate_id(gamestate_id)
        if not guobiao_game_state:
            logger.warning(f"gamestate_id {gamestate_id} 的游戏状态不存在")
            return
        if (getattr(guobiao_game_state, 'game_status', '') == 'waiting_dealer_choice'
                or message.get('action') in ('dealer_continue', 'dealer_end')):
            from .game_riichi.dealer_choice import submit
            await submit(guobiao_game_state, Connect_id, message)
            return
        await get_action(
            guobiao_game_state, 
            Connect_id, 
            message.get("action"), 
            cutClass=None, 
            TileId=None, 
            cutIndex=None,
            target_tile=message.get("targetTile"),
            chi_combo_index=message.get("chiComboIndex", 0) or 0,
            action_tick=message.get("action_tick"),
            selected_tiles=message.get("selectedTiles"),
            selected_types=message.get("selectedTypes") if "selectedTypes" in message else message.get("selected_types"),
        )
    except Exception as e:
        logger.error(f"处理发送操作请求失败: {e}", exc_info=True)


def _get_zhongyong_state(game_server, message: dict):
    """Resolve a Nanque state without allowing cross-rule action routing."""
    gamestate_id = message.get("gamestate_id")
    if not gamestate_id:
        logger.warning(f"中庸／南雀操作缺少 gamestate_id: {message}")
        return None
    game_state = game_server.gamestate_manager.get_game_state_by_gamestate_id(gamestate_id)
    if game_state is None:
        logger.warning(f"中庸／南雀游戏状态不存在: {gamestate_id}")
        return None
    if getattr(game_state, "room_rule", None) != "zhongyong":
        logger.warning(f"中庸／南雀操作被路由到其他规则: {gamestate_id}")
        return None
    return game_state


async def handle_zhongyong_cut_tile(game_server, Connect_id: str, message: dict):
    """Forward a Nanque discard to the rule's action adapter."""
    try:
        game_state = _get_zhongyong_state(game_server, message)
        if game_state is None:
            return
        await zhongyong_get_action(
            game_state,
            Connect_id,
            "cut",
            message.get("cutClass"),
            message.get("TileId"),
            cutIndex=message.get("cutIndex"),
            target_tile=None,
            action_tick=message.get("action_tick"),
        )
    except Exception as e:
        logger.error(f"处理中庸／南雀切牌请求失败: {e}", exc_info=True)


async def handle_zhongyong_send_action(game_server, Connect_id: str, message: dict):
    """Forward a Nanque non-discard action to the rule's action adapter."""
    try:
        game_state = _get_zhongyong_state(game_server, message)
        if game_state is None:
            return
        await zhongyong_get_action(
            game_state,
            Connect_id,
            message.get("action"),
            cutClass=None,
            TileId=None,
            cutIndex=None,
            target_tile=message.get("targetTile"),
            action_tick=message.get("action_tick"),
        )
    except Exception as e:
        logger.error(f"处理中庸／南雀操作请求失败: {e}", exc_info=True)

async def handle_send_sticker(game_server, Connect_id: str, message: dict, websocket):
    """处理对局表情包发送请求（仅对局玩家可发）。"""
    try:
        gamestate_id = message.get("gamestate_id")
        sticker = (message.get("sticker") or "").strip()
        if not gamestate_id or not sticker:
            logger.warning(f"表情包请求缺少参数: {message}")
            return
        if not STICKER_PATTERN.match(sticker):
            logger.warning(f"表情包格式非法: {sticker}")
            return

        game_state = game_server.gamestate_manager.get_game_state_by_gamestate_id(gamestate_id)
        if not game_state:
            logger.warning(f"gamestate_id {gamestate_id} 的游戏状态不存在")
            return

        if Connect_id not in game_server.players:
            logger.warning(f"连接 {Connect_id} 不存在")
            return
        player_connection = game_server.players[Connect_id]
        user_id = player_connection.user_id
        if not user_id:
            logger.warning(f"连接 {Connect_id} 未登录")
            return

        sender_index = None
        sender_original_index = None
        for player in getattr(game_state, "player_list", None) or []:
            if player.user_id == user_id:
                sender_index, sender_original_index = resolve_sticker_sender(player)
                break
        if sender_index is None:
            logger.warning(f"用户 {user_id} 不是对局玩家，拒绝发送表情包")
            return

        if game_server.db_manager.active_account_bans([user_id], CHAT_BANS):
            await websocket.send_json({"type": "tips", "success": False, "message": "账号当前已被禁言"})
            return
        last_send_map = getattr(game_state, "sticker_last_send_mono", None)
        if last_send_map is None:
            last_send_map = {}
            game_state.sticker_last_send_mono = last_send_map
        now = time.monotonic()
        last_send = last_send_map.get(user_id, 0.0)
        if now - last_send < STICKER_SEND_INTERVAL_SECONDS:
            logger.info(f"用户 {user_id} 表情包发送过于频繁，间隔需 {STICKER_SEND_INTERVAL_SECONDS}s")
            return
        last_send_map[user_id] = now

        await broadcast_sticker(game_state, sender_index, sender_original_index, sticker)
        logger.info(
            f"用户 {user_id} 发送表情包: {sticker}, "
            f"player_index={sender_index}, original_player_index={sender_original_index}"
        )
    except Exception as e:
        logger.error(f"处理表情包请求失败: {e}", exc_info=True)

async def handle_set_ryuukyoku_tenpai(game_server, Connect_id: str, message: dict, websocket):
    """设置立直麻将荒牌流局时的听牌申报。"""
    try:
        gamestate_id = message.get("gamestate_id")
        game_state = game_server.gamestate_manager.get_game_state_by_gamestate_id(gamestate_id)
        player_conn = game_server.players.get(Connect_id)
        if not game_state or not player_conn or not player_conn.user_id:
            return
        for player in game_state.player_list:
            if player.user_id == player_conn.user_id:
                player.ryuukyoku_declared_tenpai = bool(message.get("tenpai", True))
                logger.info(
                    f"设置荒牌听牌申报: gamestate_id={gamestate_id}, "
                    f"user_id={player.user_id}, tenpai={player.ryuukyoku_declared_tenpai}"
                )
                return
    except Exception as e:
        logger.error(f"处理荒牌听牌申报失败: {e}", exc_info=True)

async def handle_add_spectator(game_server, Connect_id: str, message: dict, websocket):
    # Serialize the complete initial replay with event seating, including async sends.
    lock = getattr(getattr(game_server, "room_manager", None), "event_seating_lock", None)
    if lock is None:
        return await _handle_add_spectator_locked(game_server, Connect_id, message, websocket)
    async with lock:
        return await _handle_add_spectator_locked(game_server, Connect_id, message, websocket)


async def _handle_add_spectator_locked(game_server, Connect_id: str, message: dict, websocket):
    """处理添加观战玩家请求"""
    try:
        gamestate_id = message.get("gamestate_id")
        if not gamestate_id:
            logger.warning(f"添加观战请求缺少 gamestate_id: {message}")
            response = Response(
                type="spectator/add_spectator",
                success=False,
                message="缺少 gamestate_id"
            )
            await websocket.send_json(response.model_dump(exclude_none=True))
            return
        
        # 获取游戏状态
        guobiao_game_state = game_server.gamestate_manager.get_game_state_by_gamestate_id(gamestate_id)
        if not guobiao_game_state:
            logger.warning(f"gamestate_id {gamestate_id} 的游戏状态不存在")
            response = Response(
                type="spectator/add_spectator",
                success=False,
                message="游戏状态不存在",
                gamestate_id=gamestate_id,
            )
            await websocket.send_json(response.model_dump(exclude_none=True))
            return
        
        # 获取用户ID
        if Connect_id not in game_server.players:
            logger.warning(f"连接 {Connect_id} 不存在")
            response = Response(
                type="spectator/add_spectator",
                success=False,
                message="连接不存在",
                gamestate_id=gamestate_id,
            )
            await websocket.send_json(response.model_dump(exclude_none=True))
            return
        
        player_connection = game_server.players[Connect_id]
        user_id = player_connection.user_id
        
        if not user_id:
            logger.warning(f"连接 {Connect_id} 未登录")
            response = Response(
                type="spectator/add_spectator",
                success=False,
                message="请先登录",
                gamestate_id=gamestate_id,
            )
            await websocket.send_json(response.model_dump(exclude_none=True))
            return

        if game_server.match_manager.blocks_spectator(user_id):
            response = Response(
                type="spectator/add_spectator",
                success=False,
                message="正在匹配队列中，请先取消匹配再进入观战",
                gamestate_id=gamestate_id,
            )
            await websocket.send_json(response.model_dump(exclude_none=True))
            return
        
        # 检查是否已经是玩家
        is_player = any(p.user_id == user_id for p in guobiao_game_state.player_list)
        if is_player:
            logger.warning(f"用户 {user_id} 已经是游戏玩家，不能观战")
            response = Response(
                type="spectator/add_spectator",
                success=False,
                message="您已经是游戏玩家，不能观战",
                gamestate_id=gamestate_id,
            )
            await websocket.send_json(response.model_dump(exclude_none=True))
            return

        # 同一用户只能挂一场延时观战，避免多场推流串台
        await game_server.gamestate_manager.remove_spectator_from_all_games(user_id)
        
        # 添加观战玩家
        await guobiao_game_state.add_spectator(user_id, player_connection)
        
        logger.info(f"用户 {user_id} 已添加为观战玩家，gamestate_id: {gamestate_id}")

        
    except Exception as e:
        logger.error(f"处理添加观战请求失败: {e}", exc_info=True)
        response = Response(
            type="spectator/add_spectator",
            success=False,
            message=f"添加观战失败: {str(e)}",
            gamestate_id=message.get("gamestate_id"),
        )
        try:
            await websocket.send_json(response.model_dump(exclude_none=True))
        except Exception:
            pass

async def handle_remove_spectator(game_server, Connect_id: str, message: dict, websocket):
    """处理移除观战玩家请求"""
    try:
        gamestate_id = message.get("gamestate_id")
        if not gamestate_id:
            logger.warning(f"移除观战请求缺少 gamestate_id: {message}")
            response = Response(
                type="spectator/remove_spectator",
                success=False,
                message="缺少 gamestate_id"
            )
            await websocket.send_json(response.model_dump(exclude_none=True))
            return
        
        manager = game_server.gamestate_manager
        guobiao_game_state = (getattr(manager, "spectator_tails", {}).get(gamestate_id)
                              or manager.get_game_state_by_gamestate_id(gamestate_id))
        if not guobiao_game_state:
            logger.warning(f"gamestate_id {gamestate_id} 的游戏状态不存在")
            response = Response(
                type="spectator/remove_spectator",
                success=False,
                message="游戏状态不存在"
            )
            await websocket.send_json(response.model_dump(exclude_none=True))
            return
        
        # 获取用户ID
        if Connect_id not in game_server.players:
            logger.warning(f"连接 {Connect_id} 不存在")
            response = Response(
                type="spectator/remove_spectator",
                success=False,
                message="连接不存在"
            )
            await websocket.send_json(response.model_dump(exclude_none=True))
            return
        
        player_connection = game_server.players[Connect_id]
        user_id = player_connection.user_id
        
        if not user_id:
            logger.warning(f"连接 {Connect_id} 未登录")
            response = Response(
                type="spectator/remove_spectator",
                success=False,
                message="请先登录"
            )
            await websocket.send_json(response.model_dump(exclude_none=True))
            return
        
        # 移除观战玩家
        await guobiao_game_state.remove_spectator(user_id)
        
        logger.info(f"用户 {user_id} 已移除观战，gamestate_id: {gamestate_id}")
        response = Response(
            type="spectator/remove_spectator",
            success=True,
            message="已成功退出观战"
        )
        await websocket.send_json(response.model_dump(exclude_none=True))
        
    except Exception as e:
        logger.error(f"处理移除观战请求失败: {e}", exc_info=True)
        response = Response(
            type="spectator/remove_spectator",
            success=False,
            message=f"移除观战失败: {str(e)}"
        )
        try:
            await websocket.send_json(response.model_dump(exclude_none=True))
        except Exception:
            pass

async def handle_get_spectator_list(game_server, Connect_id: str, message: dict, websocket):
    """处理获取观战列表请求"""
    try:
        spectator_list = game_server.gamestate_manager.get_spectator_list()
        
        response = Response(
            type="gamestate/get_spectator_list",
            success=True,
            message=f"获取到 {len(spectator_list)} 个可观战游戏",
            spectator_list=spectator_list
        )
        await websocket.send_json(response.model_dump(exclude_none=True))
    except Exception as e:
        logger.error(f"处理获取观战列表请求失败: {e}", exc_info=True)
        response = Response(
            type="gamestate/get_spectator_list",
            success=False,
            message=f"获取观战列表失败: {str(e)}"
        )
        try:
            await websocket.send_json(response.model_dump(exclude_none=True))
        except Exception:
            pass


# ========== 房间对局投票暂停/结束 ==========

async def _resolve_player_context(game_server, Connect_id, message):
    """Resolve the table and the authenticated sender for a table request."""
    gamestate_id = message.get("gamestate_id")
    if not gamestate_id:
        return None, None, "缺少 gamestate_id"
    game_state = game_server.gamestate_manager.get_game_state_by_gamestate_id(gamestate_id)
    if not game_state:
        return None, None, "游戏状态不存在"
    player_conn = game_server.players.get(Connect_id)
    if not player_conn or not player_conn.user_id:
        return None, None, "未登录"
    return game_state, player_conn.user_id, None


async def _resolve_vote_context(game_server, Connect_id, message):
    state, uid, error = await _resolve_player_context(game_server, Connect_id, message)
    if not error and state.room_type != "custom":
        return None, None, "仅自定义房间对局支持投票"
    return state, uid, error


async def handle_unlimited_end(game_server, Connect_id, message, websocket):
    game_state, user_id, error = await _resolve_player_context(game_server, Connect_id, message)
    if error:
        await _send_vote_tip(websocket, "gamestate/unlimited_end", False, error)
        return
    session = getattr(game_state, "unlimited_session", None)
    if session is None:
        await _send_vote_tip(websocket, "gamestate/unlimited_end", False, "此房间未开启无固定时限")
        return
    ok, error = await session.set_withdrawn(user_id, message.get("withdrawn"))
    if not ok:
        await _send_vote_tip(websocket, "gamestate/unlimited_end", False, error)


async def handle_vote_start(game_server, Connect_id, message, websocket):
    try:
        game_state, user_id, err = await _resolve_vote_context(game_server, Connect_id, message)
        if err:
            await _send_vote_tip(websocket, "gamestate/vote_start", False, err)
            return
        if getattr(game_state, "unlimited_rounds", False) and message.get("vote_type") == "end":
            await _send_vote_tip(websocket, "gamestate/vote_start", False, "无固定时限对局请使用结束游戏，在本局后结算")
            return
        from .public.vote_manager import get_or_create_vote_manager
        vm = get_or_create_vote_manager(game_state)
        if message.get("vote_type") == "redeal" and message.get("deal_id") != getattr(game_state, "round_index", -1):
            await _send_vote_tip(websocket, "gamestate/vote_start", False, "和掉申请已过期")
            return
        ok, msg = await vm.initiate_vote(user_id, message.get("vote_type"))
        if not ok:
            await _send_vote_tip(websocket, "gamestate/vote_start", False, msg)
    except Exception as e:
        logger.error(f"处理投票发起失败: {e}", exc_info=True)


async def handle_vote_response(game_server, Connect_id, message, websocket):
    try:
        game_state, user_id, err = await _resolve_vote_context(game_server, Connect_id, message)
        if err:
            await _send_vote_tip(websocket, "gamestate/vote_response", False, err)
            return
        vm = getattr(game_state, "vote_manager", None)
        if vm is None:
            await _send_vote_tip(websocket, "gamestate/vote_response", False, "当前没有进行中的投票")
            return
        expected = vm.exchange_vote_id if vm.vote_type in ("redeal", "early_birds") else None
        if message.get("exchange_vote_id") != expected:
            await _send_vote_tip(websocket, "gamestate/vote_response", False, "投票已过期")
            return
        ok, msg = await vm.cast_vote(user_id, message.get("vote"))
        if not ok:
            await _send_vote_tip(websocket, "gamestate/vote_response", False, msg)
    except Exception as e:
        logger.error(f"处理投票响应失败: {e}", exc_info=True)


async def handle_vote_resume(game_server, Connect_id, message, websocket):
    try:
        game_state, user_id, err = await _resolve_vote_context(game_server, Connect_id, message)
        if err:
            await _send_vote_tip(websocket, "gamestate/vote_resume", False, err)
            return
        vm = getattr(game_state, "vote_manager", None)
        if vm is None:
            await _send_vote_tip(websocket, "gamestate/vote_resume", False, "当前未处于暂停状态")
            return
        ok, msg = await vm.request_resume(user_id)
        if not ok:
            await _send_vote_tip(websocket, "gamestate/vote_resume", False, msg)
    except Exception as e:
        logger.error(f"处理解除暂停失败: {e}", exc_info=True)


async def _send_vote_tip(websocket, msg_type, success, message):
    # 用客户端已识别的 error_message 通道回执失败提示，避免下发客户端无法识别的 vote_* 类型
    try:
        response = Response(type="error_message", success=success, message=message)
        await websocket.send_json(response.model_dump(exclude_none=True))
    except Exception:
        pass
