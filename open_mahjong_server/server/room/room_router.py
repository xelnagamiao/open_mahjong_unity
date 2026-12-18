# 房间路由处理器
from importlib import import_module
import logging
from typing import Optional
from ..response import Response

logger = logging.getLogger(__name__)

# 标准建房消息路由表（规范 type -> (模块名或 None 表示本模块, 处理函数名)）
CREATE_ROOM_ROUTES = {
    "room/create_GB_room": (None, "handle_create_GB_room"),
    "room/create_Qingque_room": (None, "handle_create_Qingque_room"),
    "room/create_Changsha_room": (None, "handle_create_Changsha_room"),
    "room/create_Zhongyong_room": (None, "handle_create_Zhongyong_room"),
    "room/create_Hongque_room": (None, "handle_create_Hongque_room"),
    "room/create_Free_room": (None, "handle_create_Free_room"),
    "room/create_Classical_room": (None, "handle_create_Classical_room"),
    "room/create_Shanghai_room": (None, "handle_create_Shanghai_room"),
    "room/create_Sichuan_room": (None, "handle_create_Sichuan_room"),
    "room/create_Shenyang_room": (".shenyang_room", "handle_create_shenyang_room"),
    "room/create_Shanxi_room": (".shanxi_room", "handle_create_shanxi_room"),
    "room/create_Changchun_room": (".changchun_room", "handle_create_changchun_room"),
    "room/create_Tuidao_room": (".tuidao_room", "handle_create_tuidao_room"),
    "room/create_Guangdong_room": (".guangdong_room", "handle_create_guangdong_room"),
    "room/create_Guizhou_room": (".guizhou_room", "handle_create_guizhou_room"),
    "room/create_Singapore_room": (".singapore_room", "handle_create_singapore_room"),
    "room/create_Jiujiang_room": (".jiujiang_room", "handle_create_jiujiang_room"),
    "room/create_Malaysia_room": (".malaysia_room", "handle_create_malaysia_room"),
    "room/create_Wuhan_room": (".wuhan_room", "handle_create_wuhan_room"),
    "room/create_Hongzhong_room": (".hongzhong_room", "handle_create_hongzhong_room"),
    "room/create_Hangzhou_room": (".hangzhou_room", "handle_create_hangzhou_room"),
    "room/create_NewChinese_room": (".new_chinese_room", "handle_create_new_chinese_room"),
    "room/create_Xiangshan_room": (".xiangshan_room", "handle_create_xiangshan_room"),
    "room/create_Kawuxing_room": (".kawuxing_room", "handle_create_kawuxing_room"),
    "room/create_Beijing_room": (".beijing_room", "handle_create_beijing_room"),
    "room/create_Shangrao_room": (".shangrao_room", "handle_create_shangrao_room"),
    "room/create_Duocai_room": (".duocai_room", "handle_create_duocai_room"),
    "room/create_Nanchang_room": (".nanchang_room", "handle_create_nanchang_room"),
    "room/create_Wenzhou_room": (".wenzhou_room", "handle_create_wenzhou_room"),
    "room/create_Fuzhou_room": (".fuzhou_room", "handle_create_fuzhou_room"),
    "room/create_Nanjing_room": (".nanjing_room", "handle_create_nanjing_room"),
    "room/create_Yixing_room": (".yixing_room", "handle_create_yixing_room"),
    "room/create_Filipino_room": (".filipino_room", "handle_create_filipino_room"),
    "room/create_Vietnamese_room": (".vietnamese_room", "handle_create_vietnamese_room"),
    "room/create_HongKong_room": (".hongkong_room", "handle_create_hongkong_room"),
    "room/create_Taiwan_room": (None, "handle_create_Taiwan_room"),
    "room/create_Riichi_room": (None, "handle_create_Riichi_room"),
}

_CREATE_ROOM_ALIASES = {
    "room/create_shenyang_room": "room/create_Shenyang_room",
    "room/create_changchun_room": "room/create_Changchun_room",
    "room/create_singapore_room": "room/create_Singapore_room",
    "room/create_jiujiang_room": "room/create_Jiujiang_room",
    "room/create_malaysia_room": "room/create_Malaysia_room",
    "room/create_wuhan_room": "room/create_Wuhan_room",
    "room/create_hongzhong_room": "room/create_Hongzhong_room",
    "room/create_hangzhou_room": "room/create_Hangzhou_room",
    "room/create_new_chinese_room": "room/create_NewChinese_room",
    "room/create_beijing_room": "room/create_Beijing_room",
    "room/create_shangrao_room": "room/create_Shangrao_room",
    "room/create_duocai_room": "room/create_Duocai_room",
    "room/create_nanchang_room": "room/create_Nanchang_room",
    "room/create_fuzhou_room": "room/create_Fuzhou_room",
    "room/create_nanjing_room": "room/create_Nanjing_room",
}


def canonical_create_room_type(message_type) -> Optional[str]:
    if not isinstance(message_type, str):
        return None
    normalized = message_type.strip("/")
    normalized = _CREATE_ROOM_ALIASES.get(normalized, normalized)
    return normalized if normalized in CREATE_ROOM_ROUTES else None


def is_create_room_type(message_type) -> bool:
    return canonical_create_room_type(message_type) is not None


def supported_create_room_types() -> list[str]:
    return sorted(CREATE_ROOM_ROUTES.keys())


def _resolve_create_room_handler(canonical_type: str):
    module_name, fn_name = CREATE_ROOM_ROUTES[canonical_type]
    if module_name is None:
        return globals()[fn_name]
    return getattr(import_module(module_name, package=__package__), fn_name)

def _reject_room_entry(game_server, player) -> Optional[Response]:
    """创建/加入房间前的统一拦截：已在房间，或仍在进行中的对局内。"""
    if player.current_room_id:
        return Response(
            type="tips",
            success=False,
            message="已经处于一个房间中，请先退出房间再创建新房间",
        )
    if player.user_id and game_server.gamestate_manager.is_user_in_active_game(player.user_id):
        return Response(
            type="tips",
            success=False,
            message="您正在对局中，无法进入或创建房间",
        )
    # 已匹配成功但对局尚未结束（含开局前 5 秒空窗）的玩家，同样禁止创建/加入房间
    if (
        player.user_id
        and getattr(game_server, "match_manager", None)
        and game_server.match_manager.is_user_committed(player.user_id)
    ):
        return Response(
            type="tips",
            success=False,
            message="您已匹配到对局，请完成当前对局后再进入或创建房间",
        )
    # 正在匹配等待队列中的玩家，禁止创建/加入房间
    if (
        player.user_id
        and getattr(game_server, "match_manager", None)
        and game_server.match_manager.is_user_in_queue(player.user_id)
    ):
        return Response(
            type="tips",
            success=False,
            message="您正在匹配队列中，请先取消匹配再进入或创建房间",
        )
    return None

async def handle_room_message(game_server, Connect_id: str, message: dict, websocket):
    from ..database.duplicate_walls import duplicate_room_context, load_duplicate_wall
    token = None
    try:
        if message.get("type", "").strip("/").startswith("room/create_") and message.get("duplicate_key"):
            kind = message.get("type", "").strip("/")
            if kind == "room/create_Sichuan_room":
                from ..game_calculation.sichuan.duplicate_rules import is_duplicate_sub_rule
                if not is_duplicate_sub_rule(message.get("sub_rule")):
                    raise ValueError("川麻复式密钥仅支持双打复式子规则，请成对创建")
            elif kind != "room/create_GB_room":
                raise ValueError("此建房入口仅支持国标复式密钥")
            if message.get("sub_rule") == "guobiao/blood_battle":
                raise ValueError("国标血战暂不支持复式牌墙")
            if kind == "room/create_GB_room":
                wall = load_duplicate_wall(game_server.db_manager, message["duplicate_key"])
                token = duplicate_room_context.set(wall)
        await _dispatch_room_message(game_server, Connect_id, message, websocket)
    except ValueError as error:
        await websocket.send_json(Response(type="tips", success=False, message=str(error)).model_dump(exclude_none=True))
    finally:
        if token is not None:
            duplicate_room_context.reset(token)


async def _dispatch_room_message(game_server, Connect_id: str, message: dict, websocket):
    """
    处理房间相关的消息（根据 type 字段的完整路径分发）
    
    Args:
        game_server: 游戏服务器实例
        Connect_id: 连接ID
        message: 消息字典（type 字段应为 "room/xxx" 格式）
        websocket: WebSocket连接
    """
    message_type = message.get("type", "").strip("/")
    if message_type == "room/minecraft_bind":
        from .minecraft_table import registry
        await websocket.send_json(registry(game_server).issue(Connect_id, message))
        return
    if message_type == "room/minecraft_share":
        from .minecraft_table import registry
        actor = game_server.players.get(Connect_id)
        target = message.get("display_id")
        display = next((v for v in registry(game_server).displays.values() if v.public_id == target), None)
        nonce = display.volunteer(actor, message.get("gamestate_id")) if display else None
        await websocket.send_json(dict(type="room/minecraft_share", success=bool(nonce),
                                       request_id=nonce or "", gamestate_id=message.get("gamestate_id")))
        return
    if message_type == "room/minecraft_reveal_response":
        from .minecraft_table import registry
        ok = registry(game_server).respond_display(Connect_id, message)
        if not ok:
            if message.get("live") is True:
                await websocket.send_json(dict(type="room/minecraft_reveal_end", success=True,
                                               request_id=message.get("request_id")))
            raise ValueError("手牌公开请求已失效")
        return
    
    # 根据完整路径分发
    create_type = canonical_create_room_type(message_type)
    if create_type is not None:
        handler = _resolve_create_room_handler(create_type)
        await handler(game_server, Connect_id, message, websocket)
    elif message_type == "room/get_room_list":
        await handle_get_room_list(game_server, Connect_id, message, websocket)
    elif message_type == "room/join_room":
        await handle_join_room(game_server, Connect_id, message, websocket)
    elif message_type in ("room/resolve_invite", "room/join_invite"):
        from .room_invites import handle_invite_message
        response = await handle_invite_message(game_server.room_manager, Connect_id, message)
        await websocket.send_json(response.model_dump(exclude_none=True))
    elif message_type == "room/leave_room":
        await handle_leave_room(game_server, Connect_id, message, websocket)
    elif message_type == "room/start_game":
        await handle_start_game(game_server, Connect_id, message, websocket)
    elif message_type == "room/add_bot":
        await handle_add_bot_to_room(game_server, Connect_id, message, websocket)
    elif message_type == "room/add_smart_bot":
        await handle_add_smart_bot_to_room(game_server, Connect_id, message, websocket)
    elif message_type == "room/add_guobiao_heuristic_bot":
        await handle_add_guobiao_heuristic_bot_to_room(game_server, Connect_id, message, websocket)
    elif message_type == "room/kick_player":
        await handle_kick_player_from_room(game_server, Connect_id, message, websocket)
    elif message_type == "room/set_ready":
        await handle_set_ready(game_server, Connect_id, message, websocket)
    elif message_type == "room/set_team":
        response = await game_server.room_manager.set_room_team(
            Connect_id, message.get("room_id"), revision=message.get("roster_revision"),
            seat_index=message.get("seat_index"), team_id=message.get("team_id"), role_id=message.get("role_id"))
        if response is not None:
            await websocket.send_json(response.model_dump(exclude_none=True))
    elif message_type == "room/duplicate_lobby_action":
        from .sichuan_lobby import action
        response = await action(game_server.room_manager, Connect_id, str(message.get("room_id", "")), message)
        if response is not None:
            await websocket.send_json(response.model_dump(exclude_none=True))
    elif message_type == "room/move_duplicate_seat":
        response = await game_server.room_manager.move_duplicate_seat(
            Connect_id, message.get("room_id"), revision=message.get("roster_revision"),
            seat_index=message.get("seat_index"), target_seat=message.get("target_seat"))
        if response is not None:
            await websocket.send_json(response.model_dump(exclude_none=True))
    elif message_type == "room/set_sichuan_real_time":
        response = await game_server.room_manager.set_sichuan_real_time(
            Connect_id, message.get("room_id"), message.get("real_time"), message.get("tactical_grace_seconds"))
        if response:
            await websocket.send_json(response.model_dump(exclude_none=True))
    elif message_type == "room/set_claim_protection":
        response = await game_server.room_manager.set_claim_protection(
            Connect_id, message.get("room_id"), message.get("claim_protection"))
        if response is not None:
            await websocket.send_json(response.model_dump(exclude_none=True))
    elif message_type == "room/set_bot_speed":
        response = await game_server.room_manager.set_bot_speed(
            Connect_id, str(message.get("room_id", "")), message.get("bot_speed"))
        if response is not None:
            await websocket.send_json(response.model_dump(exclude_none=True))
    elif message_type == "room/sync_my_room":
        await handle_sync_my_room(game_server, Connect_id, websocket)
    else:
        logger.warning(f"未知的房间消息路径: {message_type}")

async def handle_create_GB_room(game_server, Connect_id: str, message: dict, websocket):
    """处理创建国标房间请求"""
    logging.info(f"创建房间请求 - 用户名: {Connect_id}")
    # 检查玩家是否已经在房间中
    if Connect_id in game_server.players:
        player = game_server.players[Connect_id]
        blocked = _reject_room_entry(game_server, player)
        if blocked:
            await websocket.send_json(blocked.model_dump(exclude_none=True))
            return

    response = await game_server.create_GB_room(
        Connect_id,
        message["roomname"],
        message["gameround"],
        message["password"],
        message["roundTimerValue"],
        message["stepTimerValue"],
        message["tips"],
        message.get("random_seed", 0),
        message["open_cuohe"],
        message.get("sub_rule", "guobiao/standard"),
        message.get("hepai_limit", 8),
        message.get("tourist_limit", False),
        message.get("allow_spectator", True),
        message.get("tactical_call", False),
        message.get("claim_protection", True),
        message.get("cuohe_type", 0),
        message.get("event_id"),
        count_tips=message.get("count_tips", False),
        show_moqie_hint=message.get("show_moqie_hint", False),
        pointer_tips=message.get("pointer_tips", True),
        use_flowers=message.get("use_flowers", True),
        tian_di_ren_he=message.get("tian_di_ren_he", False),
        jinluo_mode=message.get("jinluo_mode", False),
        jinluo_weather=message.get("jinluo_weather", "dragon_pairs"),
        joker_multi_wait=message.get("joker_multi_wait", False),
        no_joker_bonus=message.get("no_joker_bonus", "add8"),
        black_flower_progressive=message.get("black_flower_progressive", True),
    )
    await websocket.send_json(response.model_dump(exclude_none=True))

async def handle_create_Qingque_room(game_server, Connect_id: str, message: dict, websocket):
    """处理创建青雀房间请求"""
    logging.info(f"创建青雀房间请求 - 用户名: {Connect_id}")
    # 与国标相同：先检查是否已经在房间中
    if Connect_id in game_server.players:
        player = game_server.players[Connect_id]
        blocked = _reject_room_entry(game_server, player)
        if blocked:
            await websocket.send_json(blocked.model_dump(exclude_none=True))
            return

    response = await game_server.create_Qingque_room(
        Connect_id,
        message["roomname"],
        message["gameround"],
        message["password"],
        message["roundTimerValue"],
        message["stepTimerValue"],
        message["tips"],
        message.get("random_seed", 0),
        message.get("sub_rule", "qingque/standard"),
        message.get("tourist_limit", False),
        message.get("allow_spectator", True),
        message.get("tactical_call", True),
        message.get("claim_protection", True),
        message.get("event_id"),
        count_tips=message.get("count_tips", False),
        pointer_tips=message.get("pointer_tips", True),
        unlimited_rounds=message.get("unlimited_rounds", False),
    )
    await websocket.send_json(response.model_dump(exclude_none=True))

async def handle_create_Changsha_room(game_server, Connect_id: str, message: dict, websocket):
    """处理创建长沙麻将房间请求"""
    logging.info(f"创建长沙麻将房间请求 - 用户名: {Connect_id}")
    if Connect_id in game_server.players:
        player = game_server.players[Connect_id]
        blocked = _reject_room_entry(game_server, player)
        if blocked:
            await websocket.send_json(blocked.model_dump(exclude_none=True))
            return

    response = await game_server.create_Changsha_room(
        Connect_id,
        message["roomname"],
        message["gameround"],
        message["password"],
        message["roundTimerValue"],
        message["stepTimerValue"],
        message["tips"],
        message.get("random_seed", 0),
        message.get("sub_rule", "changsha/classic_double_bird"),
        message.get("tourist_limit", False),
        message.get("allow_spectator", True),
        message.get("tactical_call", False),
        message.get("claim_protection", True),
        message.get("open_kong_replacement_count", 2),
        message.get("initial_hu_si_xi", True),
        message.get("initial_hu_ban_ban_hu", True),
        message.get("initial_hu_que_yi_se", True),
        message.get("initial_hu_liu_liu_shun", True),
        message.get("initial_hu_san_tong", True),
        message.get("bird_count", 2),
        message.get("dealer_bird", True),
        message.get("base_score_no_dealer", False),
        message.get("small_hu_score", 2),
        message.get("big_hu_score", 8),
        message.get("event_id"),
        count_tips=message.get("count_tips", False),
        pointer_tips=message.get("pointer_tips", True),
        small_hu_self_draw_only=message.get("small_hu_self_draw_only", False),
        score_cap_type=message.get("score_cap_type", "none"),
        score_cap_value=message.get("score_cap_value", 0),
        exchange_selection_seconds=message.get("exchange_selection_seconds", 30),
        first_exchange_wait_seconds=message.get("first_exchange_wait_seconds", 2),
        early_birds_enabled=message.get("early_birds_enabled", False),
        big_hu_points_enabled=message.get("big_hu_points_enabled", False),
        exchange_round_count=message.get("exchange_round_count"),
    )
    await websocket.send_json(response.model_dump(exclude_none=True))


async def handle_create_Zhongyong_room(game_server, Connect_id: str, message: dict, websocket):
    """Handle Zhongyong family rooms and the legacy Nanque request."""
    logging.info(f"创建中庸／南雀房间请求 - 用户名: {Connect_id}")
    if Connect_id in game_server.players:
        player = game_server.players[Connect_id]
        blocked = _reject_room_entry(game_server, player)
        if blocked:
            await websocket.send_json(blocked.model_dump(exclude_none=True))
            return

    response = await game_server.create_Zhongyong_room(
        Connect_id,
        message["roomname"],
        message["gameround"],
        message["password"],
        message["roundTimerValue"],
        message["stepTimerValue"],
        message["tips"],
        message.get("random_seed", 0),
        message.get("sub_rule", "zhongyong/standard"),
        message.get("tourist_limit", False),
        message.get("allow_spectator", True),
        False,
        message.get("claim_protection", True),
        message.get("event_id"),
        count_tips=message.get("count_tips", False),
        pointer_tips=message.get("pointer_tips", True),
    )
    await websocket.send_json(response.model_dump(exclude_none=True))


async def handle_create_Hongque_room(game_server, Connect_id: str, message: dict, websocket):
    """Create a no-stats/no-record Hongque prototype room."""
    if Connect_id in game_server.players:
        blocked = _reject_room_entry(game_server, game_server.players[Connect_id])
        if blocked:
            await websocket.send_json(blocked.model_dump(exclude_none=True))
            return
    response = await game_server.create_Hongque_room(
        Connect_id,
        message["roomname"],
        message["gameround"],
        message["password"],
        message.get("roundTimerValue", 20),
        message.get("stepTimerValue", 5),
        message.get("tips", True),
        message.get("random_seed", 0),
        message.get("sub_rule", "hongque/v1.6"),
        message.get("tourist_limit", False),
        message.get("allow_spectator", False),
        message.get("hepai_way", "multi_ron"),
        count_tips=message.get("count_tips", False),
        pointer_tips=message.get("pointer_tips", True),
        hongque_colourless=message.get("hongque_colourless", True),
        hongque_min_fan=message.get("hongque_min_fan", 0),
        hongque_min_points=message.get("hongque_min_points", 0),
    )
    await websocket.send_json(response.model_dump(exclude_none=True))


async def handle_create_Free_room(game_server, Connect_id: str, message: dict, websocket):
    """创建自由模式房间。"""
    if Connect_id in game_server.players:
        blocked = _reject_room_entry(game_server, game_server.players[Connect_id])
        if blocked:
            await websocket.send_json(blocked.model_dump(exclude_none=True))
            return
    response = await game_server.create_Free_room(
        Connect_id,
        message["roomname"],
        message.get("password", ""),
        message.get("random_seed", 0),
        message.get("sub_rule", "free/standard"),
        message.get("tourist_limit", False),
        message.get("wall_wan", True),
        message.get("wall_tong", True),
        message.get("wall_suo", True),
        message.get("wall_winds", True),
        message.get("wall_dragons", True),
        message.get("wall_flowers", True),
        pointer_tips=message.get("pointer_tips", True),
    )
    await websocket.send_json(response.model_dump(exclude_none=True))

async def handle_create_Classical_room(game_server, Connect_id: str, message: dict, websocket):
    """处理创建古典麻将房间请求"""
    logging.info(f"创建古典麻将房间请求 - 用户名: {Connect_id}")
    if Connect_id in game_server.players:
        player = game_server.players[Connect_id]
        blocked = _reject_room_entry(game_server, player)
        if blocked:
            await websocket.send_json(blocked.model_dump(exclude_none=True))
            return

    response = await game_server.create_Classical_room(
        Connect_id,
        message["roomname"],
        message["gameround"],
        message["password"],
        message["roundTimerValue"],
        message["stepTimerValue"],
        message["tips"],
        message.get("random_seed", 0),
        message.get("sub_rule", "classical/standard"),
        message.get("tourist_limit", False),
        message.get("allow_spectator", True),
        message.get("event_id"),
        count_tips=message.get("count_tips", False),
        pointer_tips=message.get("pointer_tips", True),
    )
    await websocket.send_json(response.model_dump(exclude_none=True))

async def handle_create_Shanghai_room(game_server, Connect_id: str, message: dict, websocket):
    """处理创建上海敲麻麻将房间请求"""
    logging.info(f"创建上海敲麻麻将房间请求 - 用户名: {Connect_id}")
    if Connect_id in game_server.players:
        player = game_server.players[Connect_id]
        blocked = _reject_room_entry(game_server, player)
        if blocked:
            await websocket.send_json(blocked.model_dump(exclude_none=True))
            return

    response = await game_server.create_Shanghai_room(
        Connect_id,
        message["roomname"],
        message["gameround"],
        message["password"],
        message["roundTimerValue"],
        message["stepTimerValue"],
        message["tips"],
        message.get("random_seed", 0),
        message.get("sub_rule", "shanghai/qiaoma"),
        message.get("tourist_limit", False),
        message.get("allow_spectator", True),
        message.get("event_id"),
        count_tips=message.get("count_tips", False),
        pointer_tips=message.get("pointer_tips", True),
        hepai_limit=message.get("hepai_limit", 0),
        detailed_config=message.get("detailed_config"),
    )
    await websocket.send_json(response.model_dump(exclude_none=True))

async def handle_create_Sichuan_room(game_server, Connect_id: str, message: dict, websocket):
    """处理创建四川麻将（血战到底）房间请求"""
    logging.info(f"创建四川麻将房间请求 - 用户名: {Connect_id}")
    if Connect_id in game_server.players:
        player = game_server.players[Connect_id]
        blocked = _reject_room_entry(game_server, player)
        if blocked:
            await websocket.send_json(blocked.model_dump(exclude_none=True))
            return

    response = await game_server.create_Sichuan_room(
        Connect_id,
        message["roomname"],
        message["gameround"],
        message["password"],
        message["roundTimerValue"],
        message["stepTimerValue"],
        message["tips"],
        message.get("random_seed", 0),
        message.get("sub_rule", "sichuan/standard"),
        message.get("tourist_limit", False),
        message.get("allow_spectator", True),
        message.get("tactical_call", True),
        message.get("blood_battle", True),
        message.get("claim_protection", True),
        message.get("event_id"),
        count_tips=message.get("count_tips", False),
        pointer_tips=message.get("pointer_tips", True),
        hepai_limit=message.get("hepai_limit", 0),
        duplicate_key=message.get("duplicate_key", ""),
        duplicate_round_count=message.get("duplicate_round_count"),
        duplicate_sync_mode=message.get("duplicate_sync_mode", False),
        wall_source=message.get("wall_source"),
        reuse_training_room=message.get("reuse_training_room", False),
        real_time=message.get("real_time", False),
        tactical_grace_seconds=message.get("tactical_grace_seconds", 5),
        show_moqie_hint=message.get("show_moqie_hint", False),
        hide_moqie=message.get("hide_moqie", False),
    )
    await websocket.send_json(response.model_dump(exclude_none=True))

async def handle_create_Taiwan_room(game_server, Connect_id: str, message: dict, websocket):
    """处理创建台湾麻将房间请求。"""
    logging.info(f"创建台湾麻将房间请求 - 用户名: {Connect_id}")
    if Connect_id in game_server.players:
        player = game_server.players[Connect_id]
        blocked = _reject_room_entry(game_server, player)
        if blocked:
            await websocket.send_json(blocked.model_dump(exclude_none=True))
            return

    response = await game_server.create_Taiwan_room(
        Connect_id,
        message["roomname"],
        message["gameround"],
        message["password"],
        message["roundTimerValue"],
        message["stepTimerValue"],
        message.get("tips", False),
        message.get("random_seed", 0),
        message.get("sub_rule", "taiwan/standard"),
        message.get("tourist_limit", False),
        message.get("allow_spectator", True),
        message.get("open_cuohe", False),
        message.get("cuohe_type", 0),
        message.get("detailed_config"),
        message.get("event_id"),
        count_tips=message.get("count_tips", False),
        pointer_tips=message.get("pointer_tips", True),
    )
    await websocket.send_json(response.model_dump(exclude_none=True))


async def handle_create_Riichi_room(game_server, Connect_id: str, message: dict, websocket):
    """处理创建立直麻将房间请求"""
    logging.info(f"创建立直麻将房间请求 - 用户名: {Connect_id}")
    if Connect_id in game_server.players:
        player = game_server.players[Connect_id]
        blocked = _reject_room_entry(game_server, player)
        if blocked:
            await websocket.send_json(blocked.model_dump(exclude_none=True))
            return

    response = await game_server.create_Riichi_room(
        Connect_id,
        message["roomname"],
        message["gameround"],
        message["password"],
        message["roundTimerValue"],
        message["stepTimerValue"],
        message["tips"],
        message.get("random_seed", 0),
        message.get("sub_rule", "riichi/standard"),
        message.get("open_cuohe", False),
        message.get("hepai_limit", 1),
        message.get("red_dora", True),
        message.get("allow_kuikae", False),
        message.get("open_xiru", True),
        message.get("open_tobi", True),
        message.get("hepai_way", "multi_ron"),
        message.get("tourist_limit", False),
        message.get("allow_spectator", True),
        message.get("event_id"),
        count_tips=message.get("count_tips", False),
        show_moqie_hint=message.get("show_moqie_hint", False),
        pointer_tips=message.get("pointer_tips", True),
        dora_tips=message.get("dora_tips", True),
        starting_score=message.get("starting_score"),
        detailed_config=message.get("detailed_config"),
        claim_protection=message.get("claim_protection", False),
    )
    await websocket.send_json(response.model_dump(exclude_none=True))


async def handle_get_room_list(game_server, Connect_id: str, message: dict, websocket):
    """处理获取房间列表请求。show_tip：True=手动刷新显示tips，False/null=静默刷新"""
    show_tip = message.get("show_tip", False)
    event_id = message.get("event_id")
    response = game_server.get_room_list(show_tip=show_tip, event_id=event_id)
    await websocket.send_json(response.model_dump(exclude_none=True))

async def handle_join_room(game_server, Connect_id: str, message: dict, websocket):
    """处理加入房间请求"""
    room = game_server.room_manager.rooms.get(message.get("room_id"))
    if room and room.get("duplicate_lobby_room_id") and message.get("duplicate_lobby_version") != 1:
        await websocket.send_json(Response(type="error_message", success=False,
            message="请更新客户端以加入八人复式房间").model_dump(exclude_none=True))
        return
    await game_server.join_room(Connect_id, message["room_id"], message["password"])

async def handle_leave_room(game_server, Connect_id: str, message: dict, websocket):
    """处理离开房间请求"""
    await game_server.leave_room(Connect_id, message["room_id"])

async def handle_start_game(game_server, Connect_id: str, message: dict, websocket):
    """处理开始游戏请求"""
    await game_server.start_game(Connect_id, message["room_id"], roster_revision=message.get("roster_revision"))

async def handle_add_bot_to_room(game_server, Connect_id: str, message: dict, websocket):
    """处理添加机器人到房间请求"""
    await game_server.add_bot_to_room(Connect_id, message["room_id"], message.get("seat_index"))

async def handle_add_smart_bot_to_room(game_server, Connect_id: str, message: dict, websocket):
    """处理添加牌效机器人到房间请求"""
    await game_server.add_smart_bot_to_room(Connect_id, message["room_id"], message.get("seat_index"))

async def handle_add_guobiao_heuristic_bot_to_room(game_server, Connect_id: str, message: dict, websocket):
    """处理添加国标启发式机器人（高性能罗伯特）到房间请求"""
    await game_server.add_guobiao_heuristic_bot_to_room(Connect_id, message["room_id"], message.get("seat_index"))

async def handle_kick_player_from_room(game_server, Connect_id: str, message: dict, websocket):
    """处理房主移除玩家请求"""
    await game_server.kick_player_from_room(Connect_id, message["room_id"], message["target_user_id"], message.get("seat_index"))

async def handle_set_ready(game_server, Connect_id: str, message: dict, websocket):
    """处理玩家准备状态变更请求"""
    await game_server.set_player_ready(Connect_id, message["room_id"], message.get("ready", True), roster_revision=message.get("roster_revision"))

async def handle_sync_my_room(game_server, Connect_id: str, websocket):
    """处理同步当前玩家房间状态请求"""
    response = await game_server.sync_my_room(Connect_id)
    await websocket.send_json(response.model_dump(exclude_none=True))
