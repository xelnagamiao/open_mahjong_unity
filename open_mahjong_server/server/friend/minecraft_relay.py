"""Transient, single-seat streams from opt-in Minecraft local games."""
import json
import time
import uuid
from types import SimpleNamespace

from ..response import Response


RULES = {"guobiao/standard", "riichi/standard", "sichuan/standard", "sichuan/xuezhan_exchange"}
EVENTS = {"game_start", "do_action", "ask_hand_action", "ask_other_action", "show_result", "game_end",
          "refresh_player_tag_list", "update_dora", "riichi_accepted", "settlement_sync", "ask_dingque",
          "dingque_result", "dingque_done", "xueliu_exchange_animation", "xueliu_exchange_received",
          "xueliu_exchange_three", "sbr_exchange_dice", "sbr_exchange_received", "round_score",
          "exchange_animation", "refresh_hand", "update_hand", "action", "ready", "result_sync",
          "refresh_hand_order", "reorder_hand", "ask_xueliu_throw", "xueliu_exchange_done",
          "broadcast_hand_action", "ready_status", "declare_riichi", "xueliu_continue"}


class LocalSeat:
    def __init__(self, server, actor, source):
        self.server = server
        self.owner = actor
        self.source = source
        self.gamestate_id = str(uuid.uuid4())
        self.player_list = [SimpleNamespace(user_id=actor.user_id, player_index=0)]
        self.realtime_spectators = []
        self.initialized = set()
        self.ready = False
        self.spectator_enabled = True
        self.last = time.monotonic()
        self.budget = 64
        self.host_original = None

    async def send_realtime_spectator_snapshot(self, viewer, _index):
        self.initialized.discard(viewer)
        await self.owner.websocket.send_json(dict(type="friend/minecraft_relay_refresh",
                                                   success=True, source=self.source))

    async def frame(self, packet):
        now = time.monotonic()
        self.budget = min(64, self.budget + 40 * (now-self.last))
        self.last = now
        if self.budget < 1:
            raise ValueError("本席消息过于频繁")
        self.budget -= 1
        if not isinstance(packet,dict) or len(json.dumps(packet,ensure_ascii=False)) > 131072:
            raise ValueError("无效的观战帧")
        kind = packet.get("type", "")
        parts = kind.split("/") if isinstance(kind,str) else []
        if kind not in ("switch_seat","refresh_player_tag_list","gamestate/settlement_sync") and (
                len(parts) != 3 or parts[0] != "gamestate" or parts[1] not in ("guobiao","GB","riichi","sichuan")
                or parts[2] not in EVENTS):
            return  # Unrelated game extensions do not interrupt sharing.
        # Serialize only declared platform response fields; never forward a transport message from the owner.
        keys = {"type","success","message","gamestate_id","game_info","do_action_info",
                "ask_hand_action_info","ask_other_action_info","refresh_player_tag_list_info",
                "show_result_info","ready_status_info","game_end_info","settlement_sync",
                "switch_seat_info","dora_indicators","kan_dora_indicators","dora_info"}
        clean = Response.model_validate({k:v for k,v in packet.items() if k in keys}).model_dump(
            exclude_none=True,exclude_unset=True)
        # Riichi adds indicators after the base Response serializer.
        if kind.endswith("/update_dora"):
            for key in ("dora_indicators","kan_dora_indicators"):
                values = packet.get(key)
                if values is not None:
                    if not isinstance(values,list) or len(values)>10 or any(type(t) is not int for t in values):
                        raise ValueError("无效宝牌指示")
                    clean[key] = values
            clean["dora_info"] = {key:clean[key] for key in ("dora_indicators","kan_dora_indicators") if key in clean}
        if "gamestate_id" in clean:
            clean["gamestate_id"] = self.gamestate_id
        for body in clean.values():
            if isinstance(body,dict) and "gamestate_id" in body:
                body["gamestate_id"] = self.gamestate_id
        game = clean.get("game_info")
        snapshot = isinstance(game, dict)
        if snapshot:
            info = packet["game_info"]
            if (info.get("gamestate_id") != self.source or info.get("sub_rule") not in RULES
                    or len(game.get("players_info", [])) != 4):
                raise ValueError("观战局或规则不匹配")
            view = game.get("view_player_index")
            rows = game["players_info"]
            # Live game_start broadcasts sometimes omit the explicitly marked view. Only the
            # owner may have a hand; infer the seat only when that identifies exactly one player.
            if view is None:
                visible = [r["player_index"] for r in rows if r.get("hand_tiles")]
                view = visible[0] if len(visible)==1 else None
            if type(view) is not int or {r.get("player_index") for r in rows} != set(range(4)) or view not in range(4):
                raise ValueError("缺少单席视角")
            for r in rows:
                orig = r.get("original_player_index",r["player_index"])
                if r["player_index"] == view:
                    if self.host_original is not None and orig != self.host_original:
                        raise ValueError("观战目标席身份已变化")
                    self.host_original = orig
                    r["user_id"] = self.owner.user_id
                else:
                    r.pop("hand_tiles",None)
                    r["user_id"] = -(orig+1)
            game["view_player_index"] = view
            self.ready = True
        if not self.ready:
            return
        # Prune stale ready flags, including someone who exited and reapplied.
        self.initialized.intersection_update(sp.user_id for sp in self.realtime_spectators)
        for sp in list(self.realtime_spectators):
            uid = sp.user_id
            if sp not in self.realtime_spectators or self.server.match_manager.blocks_spectator(uid):
                continue
            conn = self.server.user_id_to_connection.get(uid)
            if conn is None or (not snapshot and uid not in self.initialized):
                continue
            if snapshot:
                self.initialized.add(uid)
            try:
                await conn.websocket.send_json(clean)
            except (ConnectionError, RuntimeError):
                self.initialized.discard(uid)


def seats(friends):
    return friends.minecraft_relays


def by_user(friends, uid):
    normal = friends.game_server.gamestate_manager.get_game_state_by_user_id(uid)
    local = seats(friends).get(uid)
    return normal or (local if local is not None and local.ready else None)


async def close(friends, uid):
    state = seats(friends).pop(uid,None)
    if state is not None:
        await friends.on_game_end(state)


async def dispatch(server, actor, msg):
    op = msg.get("op")
    source = msg.get("source")
    friends = server.friend_manager
    def status(ok,reason):
        return dict(type="friend/minecraft_relay",success=ok,op=op,source=source,message=reason)
    if (server.user_id_to_connection.get(actor.user_id) is not actor or actor.is_tourist
            or not actor.version_declaration.startswith("Salasasa for Minecraft (")):
        return status(False,"需要 Minecraft 平台账号")
    try:
        source = str(uuid.UUID(source))
    except (ValueError,TypeError,AttributeError):
        return status(False,"无效的本地对局")
    state = seats(friends).get(actor.user_id)
    if op == "close":
        if state and state.source == source:
            await close(friends,actor.user_id)
        return status(True,"已关闭本席好友观战")
    if server.gamestate_manager.is_user_in_active_game(actor.user_id) or server.match_manager.blocks_spectator(actor.user_id):
        await close(friends,actor.user_id)
        return status(False,"平台对局或排队期间无法转发本地观战")
    if op == "open":
        if state is None or state.source != source or state.owner is not actor:
            if state is None and len(seats(friends)) >= 512:
                return status(False,"平台观战席已满")
            await close(friends,actor.user_id)
            seats(friends)[actor.user_id] = LocalSeat(server,actor,source)
        return status(True,"已开启本席好友观战")
    if op == "frame" and state is not None and state.owner is actor and state.source == source:
        try:
            await state.frame(msg.get("packet"))
        except (ValueError,TypeError,KeyError,IndexError,RecursionError):
            await close(friends,actor.user_id)
            return status(False,"本席转发已中止，收到的观战帧不符合规则")
        return None
    return status(False,"本席转发未开启")
