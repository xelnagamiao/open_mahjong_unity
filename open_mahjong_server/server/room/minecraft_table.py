"""Bind individually authenticated players to a physical MC table. Only public seat data leaves the platform."""
from contextvars import ContextVar
import re
import secrets
import time

from .room_seats import get_seats

staging = ContextVar("minecraft_table_staging", default=False)
_hex = re.compile(r"[a-f0-9]{32}")
_secret = re.compile(r"[A-Za-z0-9_-]{43}")
_rules = {"room/create_GB_room": {"guobiao/standard"}, "room/create_Riichi_room": {"riichi/standard"},
          "room/create_Sichuan_room": {"sichuan/standard", "sichuan/xuezhan_exchange"}}


def _valid(regex, value):
    return isinstance(value, str) and regex.fullmatch(value) is not None


class TableRegistry:
    def __init__(self, server):
        self.server = server
        self.tickets = {}
        self.bindings = {}
        self.tables = {}
        self.sequence = 0

    def prune(self):
        now = time.monotonic()
        for records in (self.tickets, self.bindings):
            for key, entry in list(records.items()):
                if entry["end"] <= now or self.server.user_id_to_connection.get(entry["uid"]) is not entry["actor"]:
                    del records[key]
        rooms = self.server.room_manager.rooms
        for key, entry in list(self.tables.items()):
            if rooms.get(entry["room"]["room_id"]) is not entry["room"]:
                del self.tables[key]

    def issue(self, connection_id, msg):
        self.prune()
        actor = self.server.players.get(connection_id)
        table, challenge = msg.get("table"), msg.get("challenge")
        if (not actor or not actor.user_id or actor.is_tourist or
                self.server.user_id_to_connection.get(actor.user_id) is not actor or
                not _valid(_hex, table) or not _valid(_hex, challenge)):
            raise ValueError("请在本席登录 Salasasa 后重试")
        for key in [k for k, v in self.tickets.items() if v["actor"] is actor]:
            del self.tickets[key]
        if len(self.tickets) >= 4096:
            raise ValueError("请稍后重试")
        ticket = secrets.token_urlsafe(32)
        self.tickets[ticket] = dict(actor=actor, uid=actor.user_id, connection=connection_id, table=table,
                                    challenge=challenge, end=time.monotonic() + 60)
        return dict(type="room/minecraft_bind", success=True, table=table, challenge=challenge, ticket=ticket)

    def bind(self, body):
        ticket = body.get("ticket")
        entry = self.tickets.get(ticket) if _valid(_secret, ticket) else None
        if not entry or (entry["table"], entry["challenge"]) != (body.get("table"), body.get("challenge")):
            raise ValueError("座位验证已过期")
        del self.tickets[ticket]
        for key in [k for k, v in self.bindings.items() if v["actor"] is entry["actor"]]:
            del self.bindings[key]
        lease = secrets.token_urlsafe(32)
        entry["end"] = time.monotonic() + 180
        self.bindings[lease] = entry
        return dict(lease=lease, uid=entry["uid"], name=entry["actor"].username)

    def account(self, table, lease):
        e = self.bindings.get(lease) if _valid(_secret, lease) else None
        if not e or e["table"] != table:
            raise ValueError("座位登录已失效，请重新登录")
        e["end"] = time.monotonic() + 180
        return e

    async def publish(self, table, key, body):
        from .room_router import _dispatch_room_message, _reject_room_entry
        seats, config = body.get("seats"), body.get("config")
        if not isinstance(seats, list) or len(seats) != 4 or not isinstance(config, dict):
            raise ValueError("请重新确认四个座位和规则")
        members, bots = [], {}
        for index, slot in enumerate(seats):
            if isinstance(slot, dict):
                kind = slot.get("bot")
                if set(slot) != {"bot"} or type(kind) is not int or kind not in (0, 2, 3):
                    raise ValueError("机器人配置无效")
                bots[index] = kind
                members.append(None)
            else:
                members.append(self.account(table, slot) if slot is not None else None)
        uids = [a["uid"] for a in members if a]
        owner = self.account(table, body.get("owner"))
        if len(set(uids)) != len(uids) or owner["uid"] not in uids:
            raise ValueError("每名在座玩家必须使用自己的账号")
        if config.get("sub_rule") not in _rules.get(config.get("type"), set()) or config.get("event_id") or config.get("duplicate_key"):
            raise ValueError("牌桌暂不支持此规则")
        for actor in filter(None, members):
            blocked = _reject_room_entry(self.server, actor["actor"])
            if blocked:
                raise ValueError(blocked.message)
        manager = self.server.room_manager
        room = None
        token = staging.set(True)
        class Reply:
            value = None
            async def send_json(self, value):
                self.value = value
        try:
            response = Reply()
            await _dispatch_room_message(self.server, owner["connection"], dict(config, tourist_limit=True), response)
            if not response.value or not response.value.get("success") or not response.value.get("room_info"):
                raise ValueError((response.value or {}).get("message", "平台建房失败"))
            room = manager.rooms[response.value["room_info"]["room_id"]]
            for member in filter(None, members):
                if member is owner:
                    continue
                joined = await manager.join_room(member["connection"], room["room_id"], config.get("password", ""))
                if not joined.success:
                    raise ValueError(joined.message)
            room["minecraft_table"] = True
            if "bot_speed" in config:
                from ..gamestate.public.ai.pacing import normalize_bot_speed
                room["bot_speed"] = normalize_bot_speed(config["bot_speed"])
            room["seat_list"] = [a["uid"] if a else -1 for a in members]
            for index, kind in bots.items():
                added = await manager._add_room_bot(owner["connection"], room["room_id"], kind, index)
                if not added.success:
                    raise ValueError(added.message)
            room["roster_revision"] = 1
            self.tables[key] = dict(table=table, room=room)
        except BaseException:
            if room is not None:
                for a in filter(None, members):
                    if a["actor"].current_room_id == room["room_id"]:
                        a["actor"].current_room_id = None
                manager.rooms.pop(room["room_id"], None)
                manager.room_passwords.pop(room["room_id"], None)
            raise
        finally:
            staging.reset(token)
        await manager._broadcast_room_info(room["room_id"])
        return room

    def snapshot(self, room):
        from ..gamestate.public.ai.pacing import normalize_bot_speed
        seats = get_seats(room)
        profiles = room.get("player_settings", {})
        def profile(uid):
            p = profiles.get(uid, profiles.get(str(uid), {}))
            return dict(uid=uid, name=p.get("username", ""), ready=uid in room.get("ready_list", []))
        self.sequence += 1
        result = dict(sequence=self.sequence, room_id=room["room_id"], instance_id=room["instance_id"], owner=room.get("host_user_id", 0),
                      roster_revision=room.get("roster_revision", 0),
                      seats=[profile(uid) if uid >= 0 else None for uid in seats],
                      playing=bool(room.get("is_game_running")), bot_speed=normalize_bot_speed(room.get("bot_speed")))
        if result["playing"]:
            state = self.server.gamestate_manager.gamestate_id_to_game_state.get(room.get("active_gamestate_id"))
            if state is not None and len(state.player_list) == 4:
                result["game"] = state.gamestate_id
                result["winds"] = [p.user_id for p in sorted(state.player_list, key=lambda p: p.player_index)]
        return result

    async def handle(self, body):
        self.prune()
        op, table, key = body.get("op"), body.get("table"), body.get("key")
        if not _valid(_hex, table) or not _valid(_secret, key):
            raise ValueError("牌桌标识无效")
        if op == "bind":
            return self.bind(body)
        if op == "check":
            leases = body.get("seats")
            if not isinstance(leases, list) or len(leases) != 4:
                raise ValueError("座位无效")
            return dict(valid=[self.account(table, t)["uid"] if _valid(_secret, t) and
                               t in self.bindings and self.bindings[t]["table"] == table else 0 for t in leases])
        entry = self.tables.get(key)
        if entry and entry["table"] != table:
            raise ValueError("牌桌标识已变化")
        if not entry and op == "publish":
            room = await self.publish(table, key, body)
        elif not entry:
            return dict(closed=True)
        else:
            room = entry["room"]
        manager = self.server.room_manager
        if op in ("join", "leave", "transfer"):
            player = self.account(table, body.get("lease"))
            uid, rid = player["uid"], room["room_id"]
            if room.get("is_game_running"):
                raise ValueError("对局已经开始，参赛座位已锁定")
            if op == "join" and uid not in room["player_list"]:
                seat = body.get("seat")
                if type(seat) is not int or seat not in range(4) or get_seats(room)[seat] != -1:
                    raise ValueError("这个位置已有玩家")
                joined = await manager.join_room(player["connection"], rid, manager.room_passwords.get(rid, ""),
                                                 expected_instance_id=room["instance_id"], seat_index=seat)
                if not joined.success:
                    raise ValueError(joined.message)
            if op == "leave" and uid in room["player_list"]:
                left = await manager.leave_room(player["connection"], rid)
                if not left.success:
                    raise ValueError(left.message)
            if op == "transfer":
                await transfer(manager, room, uid, body.get("target"))
        if manager.rooms.get(room["room_id"]) is not room:
            return dict(closed=True)
        return self.snapshot(room)


async def transfer(manager, room, uid, target):
    if (not room.get("minecraft_table") or room.get("is_game_running") or uid != room.get("host_user_id") or
            type(target) is not int or target <= 10 or target not in room["player_list"]):
        raise ValueError("只有准备中的房主可以转让给房内真人")
    room["minecraft_host"] = target
    manager._sync_room_host(room)
    await manager._broadcast_room_info(room["room_id"])


async def move_seat(manager, room, uid, message):
    from .room_seats import move_waiting_seat
    if not room.get("minecraft_table"):
        raise ValueError("该房间未连接 Minecraft 牌桌")
    manager._sync_room_host(room)
    move_waiting_seat(room, uid, message.get("source_seat"), message.get("target_seat"), message.get("roster_revision"))
    await manager._broadcast_room_info(room["room_id"])


def registry(server):
    if not hasattr(server, "minecraft_table_registry"):
        server.minecraft_table_registry = TableRegistry(server)
    return server.minecraft_table_registry
