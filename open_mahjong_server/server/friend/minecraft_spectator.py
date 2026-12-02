"""Opt-in MC seat perspective scoped to this authenticated connection and current game."""
import time
from ..response import Response
from ..gamestate.public.spectator_rules import duplicate_spectator_blocked, find_player_index_by_user_id
from .friend_manager import RealtimeSpectator


def shareable(state):
    return (state is not None and len(state.player_list) == 4
            and state.sub_rule in ("guobiao/standard", "riichi/standard", "sichuan/standard", "sichuan/xuezhan_exchange")
            and not duplicate_spectator_blocked(state))


async def minecraft_request(server, actor, msg):
    kind = msg["type"]
    def reply(ok, text):
        return Response(type=kind, success=ok, message=text)
    uid = actor.user_id
    if not uid or actor.is_tourist or server.user_id_to_connection.get(uid) is not actor:
        return reply(False, "需要登录正式账户")
    manager = server.gamestate_manager
    if kind == "friend/minecraft_publish":
        if msg.get("target_user_id", uid) != uid or not actor.version_declaration.startswith("Salasasa for Minecraft ("):
            return reply(False, "只能由 Minecraft 连接公开自己的座位")
        state = manager.get_game_state_by_user_id(uid)
        enabled = msg.get("enabled")
        if type(enabled) is not bool or state is None or state.gamestate_id != msg.get("gamestate_id"):
            return reply(False, "对局已变更")
        if enabled and (not shareable(state) or find_player_index_by_user_id(state, uid) is None):
            return reply(False, "当前牌桌不开放实时观战")
        actor.minecraft_public_game = state.gamestate_id if enabled else None
        if not enabled:
            for viewer in list(state.realtime_spectators):
                if viewer.host_user_id == uid and getattr(viewer, "minecraft_public", False):
                    await server.friend_manager.kick_realtime(uid, viewer.user_id)
        return reply(True, "本座旁观已开放" if enabled else "本座旁观已关闭")
    target_id = msg.get("target_user_id")
    if type(target_id) is not int or target_id == uid:
        return reply(False, "无效的观战目标")
    host = server.user_id_to_connection.get(target_id)
    state = manager.get_game_state_by_user_id(target_id)
    if (not shareable(state) or not host or host.is_tourist
            or getattr(host, "minecraft_public_game", None) != state.gamestate_id
            or state.gamestate_id != msg.get("gamestate_id")):
        return reply(False, "该座位尚未开放实时观战")
    index = find_player_index_by_user_id(state, target_id)
    if (index is None or server.match_manager.blocks_spectator(uid)
            or manager.is_user_in_active_game(uid)):
        return reply(False, "参与对局或排队时无法进入观战")
    if any(sp.user_id == uid for g in manager.gamestate_id_to_game_state.values()
           for sp in getattr(g, "realtime_spectators", ())):
        return reply(False, "请先退出当前实时观战")
    now = time.monotonic()
    if now - getattr(actor, "minecraft_last_watch", float("-inf")) < 2:
        return reply(False, "请稍后再试")
    actor.minecraft_last_watch = now
    viewer = RealtimeSpectator(uid, actor.username, target_id)
    viewer.minecraft_public = True
    state.realtime_spectators.append(viewer)
    friend = server.friend_manager
    try:
        await friend._send_to_user(uid, Response(type="friend/realtime_started", success=True,
            message="已进入本座视角", realtime_gamestate_id=state.gamestate_id,
            realtime_to_user_id=target_id, realtime_to_username=host.username))
        if (viewer not in state.realtime_spectators or server.user_id_to_connection.get(target_id) is not host
                or getattr(host, "minecraft_public_game", None) != state.gamestate_id):
            raise RuntimeError("spectator session changed")
        await state.send_realtime_spectator_snapshot(uid, index)
        await friend.broadcast_realtime_spectators_changed(state)
    except BaseException:
        if viewer in state.realtime_spectators:
            state.realtime_spectators.remove(viewer)
        raise
    return reply(True, "正在实时观战")
