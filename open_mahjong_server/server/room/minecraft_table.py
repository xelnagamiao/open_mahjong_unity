"""Transfer a Minecraft waiting lobby to a platform-owned room exactly once."""
import asyncio
from contextvars import ContextVar
from hashlib import sha256
import json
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
        self.receipts = {}
        self.displays = {}
        self.handoff_lock = asyncio.Lock()

    def prune(self):
        now = time.monotonic()
        for records in (self.tickets, self.bindings):
            for key, entry in list(records.items()):
                if entry["end"] <= now or self.server.user_id_to_connection.get(entry["uid"]) is not entry["actor"]:
                    del records[key]
        for key, receipt in list(self.receipts.items()):
            if receipt["end"] <= now:
                del self.receipts[key]
        for key, display in list(self.displays.items()):
            if not display.alive():
                del self.displays[key]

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
        entry["end"] = time.monotonic() + 1800
        self.bindings[lease] = entry
        return dict(lease=lease, uid=entry["uid"], name=entry["actor"].username)

    def account(self, table, lease):
        e = self.bindings.get(lease) if _valid(_secret, lease) else None
        if not e or e["table"] != table:
            raise ValueError("座位登录已失效，请重新登录")
        return e

    async def _create_platform_room(self, table, body):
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
            await _dispatch_room_message(self.server, owner["connection"], config, response)
            if not response.value or not response.value.get("success") or not response.value.get("room_info"):
                raise ValueError((response.value or {}).get("message", "平台建房失败"))
            room = manager.rooms[response.value["room_info"]["room_id"]]
            seats = get_seats(room)
            start = seats.index(owner["uid"])
            target = members.index(owner)
            seats[start], seats[target] = seats[target], seats[start]
            for index, member in enumerate(members):
                if member is None or member is owner:
                    continue
                joined = await manager.join_room(member["connection"], room["room_id"], config.get("password", ""),
                                                 seat_index=index)
                if not joined.success:
                    raise ValueError(joined.message)
            if "bot_speed" in config:
                from ..gamestate.public.ai.pacing import normalize_bot_speed
                room["bot_speed"] = normalize_bot_speed(config["bot_speed"])
            for index, kind in bots.items():
                added = await manager._add_room_bot(owner["connection"], room["room_id"], kind, index)
                if not added.success:
                    raise ValueError(added.message)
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
        return room

    async def handle(self, body):
        op, table = body.get("op"), body.get("table")
        if not _valid(_hex, table):
            raise ValueError("牌桌标识无效")
        if op == "bind":
            self.prune()
            return self.bind(body)
        key = body.get("key")
        if op != "handoff" or not _valid(_secret, key):
            raise ValueError("牌桌操作无效")
        fingerprint = sha256(json.dumps(body, sort_keys=True, separators=(",", ":")).encode()).digest()
        async with self.handoff_lock:
            self.prune()
            receipt = self.receipts.get(key)
            if receipt:
                if receipt["fingerprint"] != fingerprint:
                    raise ValueError("交接请求与原请求不一致")
                return receipt["result"]
            if len(self.receipts) >= 4096:
                raise ValueError("请稍后重试")
            room = await self._create_platform_room(table, body)
            result = dict(handed_off=True, room_id=room["room_id"], instance_id=room["instance_id"])
            if body.get("display") is True:
                from .minecraft_display import TableDisplay
                display = self.displays[table] = TableDisplay(self.server, room)
                result["display_token"] = display.token
            self.receipts[key] = dict(fingerprint=fingerprint, result=result, end=time.monotonic() + 1800)
            for lease in body["seats"]:
                if isinstance(lease, str):
                    self.bindings.pop(lease, None)
        # Save the receipt before sending state. Retries never create a second room.
        await self.server.room_manager._broadcast_room_info(room["room_id"])
        return result

    def respond_display(self, connection_id, message):
        nonce = message.get("request_id")
        actor = self.server.players.get(connection_id)
        if not isinstance(nonce, str) or len(nonce) != 32 or actor is None:
            return False
        return any(display.open and display.respond(actor, nonce, message.get("accept"))
                   for display in self.displays.values())

def registry(server):
    if not hasattr(server, "minecraft_table_registry"):
        server.minecraft_table_registry = TableRegistry(server)
    return server.minecraft_table_registry
