"""
好友模块消息路由器，处理 type 以 "friend/" 开头的消息。
"""
import logging
from typing import Optional

from ..response import Response, FriendInfo, FriendRequestInfo

logger = logging.getLogger(__name__)


def _require_login(game_server, Connect_id: str) -> Optional[tuple]:
    """返回 (user_id, username, websocket) 或 None（已发送 tips）。"""
    player = game_server.players.get(Connect_id)
    if not player or not player.user_id:
        return None
    return player.user_id, player.username or "", player.websocket


async def _send(websocket, response: Response):
    try:
        await websocket.send_json(response.model_dump(exclude_none=True))
    except Exception as exc:  # pragma: no cover
        logger.warning(f"_send 发送失败: {exc}")


async def handle_friend_message(game_server, Connect_id: str, message: dict, websocket):
    """好友/关注/实时观战的总入口。"""
    message_type = message.get("type", "").strip("/")

    auth = _require_login(game_server, Connect_id)
    if auth is None:
        await _send(
            websocket,
            Response(type=message_type, success=False, message="请先登录"),
        )
        return
    user_id, username, _ws = auth

    try:
        if message_type == "friend/minecraft_relay":
            from .minecraft_relay import dispatch
            result = await dispatch(game_server, game_server.players[Connect_id], message)
            if result is not None:
                await websocket.send_json(result)
            return
        if message_type == "friend/minecraft_local_ticket":
            from .minecraft_local_ticket import issue
            challenge = message.get("challenge")
            ticket = issue(game_server, game_server.players[Connect_id], challenge)
            if ticket is None:
                await _send(websocket, Response(type=message_type, success=False, message="观战验证失败，请重新登录或稍后重试"))
            else:
                await websocket.send_json(dict(type=message_type, success=True, challenge=challenge, ticket=ticket))
            return
        if message_type in ("friend/add_friend", "friend/add_following"):
            await _handle_add_friend(game_server, user_id, message, websocket)
        elif message_type in ("friend/remove_friend", "friend/remove_following"):
            await _handle_remove_friend(game_server, user_id, message, websocket)
        elif message_type in ("friend/list_following",):
            await _handle_list_following(game_server, user_id, websocket)
        elif message_type == "friend/list_friends":
            await _handle_list_friends(game_server, user_id, websocket)
        elif message_type == "friend/request_friend":
            await _handle_request_friend(game_server, user_id, message, websocket)
        elif message_type == "friend/list_friend_requests":
            await _handle_list_friend_requests(game_server, user_id, websocket)
        elif message_type == "friend/respond_friend_request":
            await _handle_respond_friend_request(game_server, user_id, message, websocket)
        elif message_type == "friend/delete_friend":
            await _handle_delete_friend(game_server, user_id, message, websocket)
        elif message_type in ("friend/minecraft_publish", "friend/minecraft_watch"):
            from .minecraft_spectator import minecraft_request
            response = await minecraft_request(game_server, game_server.players[Connect_id], message)
            await _send(websocket, response)
        elif message_type == "friend/request_realtime":
            await _handle_request_realtime(game_server, user_id, username, message, websocket)
        elif message_type == "friend/respond_realtime":
            await _handle_respond_realtime(game_server, user_id, message, websocket)
        elif message_type == "friend/cancel_realtime":
            await _handle_cancel_realtime(game_server, user_id, message, websocket)
        elif message_type == "friend/exit_realtime":
            await _handle_exit_realtime(game_server, user_id, websocket)
        elif message_type == "friend/kick_realtime":
            await _handle_kick_realtime(game_server, user_id, message, websocket)
        elif message_type == "friend/list_realtime_spectators":
            await _handle_list_realtime_spectators(game_server, user_id, websocket)
        else:
            logger.warning(f"未知的好友消息路径: {message_type}")
    except Exception as exc:
        logger.error(f"处理 {message_type} 失败: {exc}", exc_info=True)
        await _send(
            websocket,
            Response(type=message_type, success=False, message="服务器异常"),
        )


async def _handle_add_friend(game_server, user_id: int, message: dict, websocket):
    friend_user_id = message.get("friend_user_id")
    try:
        friend_user_id = int(friend_user_id)
    except (TypeError, ValueError):
        await _send(
            websocket,
            Response(
                type="friend/add_following",
                success=False,
                message="目标 UID 非法",
            ),
        )
        return
    result = game_server.db_manager.add_friend(user_id, friend_user_id)
    friend_list = game_server.friend_manager.build_following_list_payload(user_id)
    payload_list = [FriendInfo(**item) for item in friend_list]
    await _send(
        websocket,
        Response(
            type="friend/add_following",
            success=result["success"],
            message=result["message"],
            friend_list=payload_list,
            friend_count=len(payload_list),
            friend_max=game_server.db_manager.FOLLOW_MAX,
        ),
    )


async def _handle_remove_friend(game_server, user_id: int, message: dict, websocket):
    friend_user_id = message.get("friend_user_id")
    try:
        friend_user_id = int(friend_user_id)
    except (TypeError, ValueError):
        await _send(
            websocket,
            Response(type="friend/remove_following", success=False, message="目标 UID 非法"),
        )
        return
    ok = game_server.db_manager.remove_friend(user_id, friend_user_id)
    friend_list = game_server.friend_manager.build_following_list_payload(user_id)
    payload_list = [FriendInfo(**item) for item in friend_list]
    await _send(
        websocket,
        Response(
            type="friend/remove_following",
            success=ok,
            message="已取消关注" if ok else "取消关注失败",
            friend_list=payload_list,
            friend_count=len(payload_list),
            friend_max=game_server.db_manager.FOLLOW_MAX,
        ),
    )


async def _handle_list_following(game_server, user_id: int, websocket):
    friend_list = game_server.friend_manager.build_following_list_payload(user_id)
    payload_list = [FriendInfo(**item) for item in friend_list]
    await _send(
        websocket,
        Response(
            type="friend/list_following",
            success=True,
            message="ok",
            friend_list=payload_list,
            friend_count=len(payload_list),
            friend_max=game_server.db_manager.FOLLOW_MAX,
        ),
    )


async def _handle_list_friends(game_server, user_id: int, websocket):
    friend_list = game_server.friend_manager.build_friend_list_payload(user_id)
    payload_list = [FriendInfo(**item) for item in friend_list]
    await _send(
        websocket,
        Response(
            type="friend/list_friends",
            success=True,
            message="ok",
            friend_list=payload_list,
            friend_count=len(payload_list),
            friend_max=game_server.db_manager.FRIEND_MAX,
        ),
    )


async def _handle_request_friend(game_server, user_id: int, message: dict, websocket):
    target_user_id = message.get("target_user_id")
    try:
        target_user_id = int(target_user_id)
    except (TypeError, ValueError):
        await _send(
            websocket,
            Response(type="friend/request_friend", success=False, message="目标 UID 非法"),
        )
        return
    result = game_server.db_manager.send_friend_request(user_id, target_user_id)
    friend_list = game_server.friend_manager.build_friend_list_payload(user_id)
    request_list = game_server.friend_manager.build_friend_request_list_payload(user_id)
    await _send(
        websocket,
        Response(
            type="friend/request_friend",
            success=result["success"],
            message=result["message"],
            friend_list=[FriendInfo(**item) for item in friend_list],
            friend_count=len(friend_list),
            friend_max=game_server.db_manager.FRIEND_MAX,
            friend_request_list=[FriendRequestInfo(**item) for item in request_list],
        ),
    )
    if result["success"]:
        target_rows = game_server.friend_manager.build_friend_request_list_payload(target_user_id)
        await game_server.friend_manager._send_to_user(
            target_user_id,
            Response(
                type="friend/list_friend_requests",
                success=True,
                message="ok",
                friend_request_list=[FriendRequestInfo(**item) for item in target_rows],
            ),
        )


async def _handle_list_friend_requests(game_server, user_id: int, websocket):
    rows = game_server.friend_manager.build_friend_request_list_payload(user_id)
    await _send(
        websocket,
        Response(
            type="friend/list_friend_requests",
            success=True,
            message="ok",
            friend_request_list=[FriendRequestInfo(**item) for item in rows],
        ),
    )


async def _handle_respond_friend_request(game_server, user_id: int, message: dict, websocket):
    from_user_id = message.get("from_user_id")
    accept = bool(message.get("accept", False))
    try:
        from_user_id = int(from_user_id)
    except (TypeError, ValueError):
        await _send(
            websocket,
            Response(type="friend/respond_friend_request", success=False, message="目标 UID 非法"),
        )
        return
    result = game_server.db_manager.respond_friend_request(user_id, from_user_id, accept)
    friend_list = game_server.friend_manager.build_friend_list_payload(user_id)
    request_list = game_server.friend_manager.build_friend_request_list_payload(user_id)
    await _send(
        websocket,
        Response(
            type="friend/respond_friend_request",
            success=result["success"],
            message=result["message"],
            friend_list=[FriendInfo(**item) for item in friend_list],
            friend_count=len(friend_list),
            friend_max=game_server.db_manager.FRIEND_MAX,
            friend_request_list=[FriendRequestInfo(**item) for item in request_list],
        ),
    )


async def _handle_delete_friend(game_server, user_id: int, message: dict, websocket):
    friend_user_id = message.get("friend_user_id")
    try:
        friend_user_id = int(friend_user_id)
    except (TypeError, ValueError):
        await _send(
            websocket,
            Response(type="friend/delete_friend", success=False, message="目标 UID 非法"),
        )
        return
    ok = game_server.db_manager.delete_mutual_friend(user_id, friend_user_id)
    friend_list = game_server.friend_manager.build_friend_list_payload(user_id)
    await _send(
        websocket,
        Response(
            type="friend/delete_friend",
            success=ok,
            message="已删除好友" if ok else "删除好友失败",
            friend_list=[FriendInfo(**item) for item in friend_list],
            friend_count=len(friend_list),
            friend_max=game_server.db_manager.FRIEND_MAX,
        ),
    )


async def _handle_request_realtime(game_server, user_id: int, username: str, message: dict, websocket):
    target_user_id = message.get("target_user_id")
    try:
        target_user_id = int(target_user_id)
    except (TypeError, ValueError):
        await _send(
            websocket,
            Response(
                type="friend/realtime_request_result",
                success=False,
                message="目标 UID 非法",
            ),
        )
        return
    response = await game_server.friend_manager.request_realtime(user_id, username, target_user_id)
    await _send(websocket, response)


async def _handle_respond_realtime(game_server, user_id: int, message: dict, websocket):
    request_id = str(message.get("request_id") or "")
    accept = bool(message.get("accept", False))
    response = await game_server.friend_manager.respond_request(user_id, request_id, accept)
    await _send(websocket, response)


async def _handle_cancel_realtime(game_server, user_id: int, message: dict, websocket):
    request_id = str(message.get("request_id") or "")
    response = await game_server.friend_manager.cancel_request(user_id, request_id)
    await _send(websocket, response)


async def _handle_exit_realtime(game_server, user_id: int, websocket):
    response = await game_server.friend_manager.exit_realtime(user_id)
    await _send(websocket, response)


async def _handle_kick_realtime(game_server, user_id: int, message: dict, websocket):
    spectator_user_id = message.get("spectator_user_id")
    try:
        spectator_user_id = int(spectator_user_id)
    except (TypeError, ValueError):
        await _send(
            websocket,
            Response(type="friend/realtime_kick_result", success=False, message="UID 非法"),
        )
        return
    response = await game_server.friend_manager.kick_realtime(user_id, spectator_user_id)
    await _send(websocket, response)


async def _handle_list_realtime_spectators(game_server, user_id: int, websocket):
    """B 端用：返回当前正挂在自己座位的实时观战者。"""
    from ..response import RealtimeSpectatorEntry

    from .minecraft_relay import by_user
    game_state = by_user(game_server.friend_manager, user_id)
    if game_state is None:
        await _send(
            websocket,
            Response(
                type="friend/list_realtime_spectators",
                success=True,
                message="您当前不在游戏中",
                realtime_spectators=[],
            ),
        )
        return
    spectators = getattr(game_state, "realtime_spectators", [])
    entries = [
        RealtimeSpectatorEntry(user_id=sp.user_id, username=sp.username)
        for sp in spectators
        if sp.host_user_id == user_id
    ]
    await _send(
        websocket,
        Response(
            type="friend/list_realtime_spectators",
            success=True,
            message="ok",
            realtime_spectators=entries,
            realtime_gamestate_id=getattr(game_state, "gamestate_id", None),
        ),
    )
