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
_bot_kinds = (0, 2, 3)
_blocked_sub_rules = frozenset({
    "riichi/washizu_doubles",
    "sichuan/xuezhan_duplicate",
    "sichuan/xueliu_duplicate",
})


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

    def _end_seat_display(self, *, actor=None, lease=None):
        for key, view in list(self.displays.items()):
            if not view.personal or not ((actor is not None and view.actor is actor)
                                         or (lease is not None and view.lease == lease)):
                continue
            view.closed = True
            view.pending.clear()
            # The stream notifies live sharers during finalization.
            view.call_ready.set()
            del self.displays[key]

    def bind(self, body):
        ticket = body.get("ticket")
        entry = self.tickets.get(ticket) if _valid(_secret, ticket) else None
        if not entry or (entry["table"], entry["challenge"]) != (body.get("table"), body.get("challenge")):
            raise ValueError("座位验证已过期")
        del self.tickets[ticket]
        self._end_seat_display(actor=entry["actor"])
        for key in [k for k, v in self.bindings.items() if v["actor"] is entry["actor"]]:
            del self.bindings[key]
        lease = secrets.token_urlsafe(32)
        entry["end"] = time.monotonic() + 1800
        self.bindings[lease] = entry
        reply = dict(lease=lease, uid=entry["uid"], name=entry["actor"].username,
                     capabilities=self.capabilities())
        if body.get("seat_display") is True:
            from .minecraft_display import SeatDisplay
            key = secrets.token_hex(16)
            display = self.displays[key] = SeatDisplay(self, lease)
            reply.update(seat_display=dict(table=key, token=display.token))
        return reply

    def capabilities(self):
        from .room_router import supported_create_room_types
        return dict(
            protocol=2, table_status=1, public_board=1,
            create_types=supported_create_room_types(),
            blocked_sub_rules=sorted(_blocked_sub_rules),
            seat_counts=[2, 3, 4],
            bot_kinds=list(_bot_kinds),
        )

    @staticmethod
    def _fit_seats(raw_slots, seat_count):
        if len(raw_slots) == seat_count:
            return list(raw_slots)
        if len(raw_slots) < seat_count:
            return list(raw_slots) + [None] * (seat_count - len(raw_slots))
        occupied = [slot for slot in raw_slots if slot is not None]
        if len(occupied) > seat_count:
            raise ValueError(f"当前规则最多支持 {seat_count} 个座位")
        if all(slot is None for slot in raw_slots[seat_count:]):
            return list(raw_slots[:seat_count])
        return occupied + [None] * (seat_count - len(occupied))

    def account(self, table, lease):
        e = self.bindings.get(lease) if _valid(_secret, lease) else None
        if not e or e["table"] != table:
            raise ValueError("座位登录已失效，请重新登录")
        return e

    async def _create_platform_room(self, table, body):
        from .room_router import _dispatch_room_message, _reject_room_entry, is_create_room_type
        seats, config = body.get("seats"), body.get("config")
        if not isinstance(seats, list) or not 2 <= len(seats) <= 4 or not isinstance(config, dict):
            raise ValueError("请重新确认座位和规则")
        raw_slots = []
        for slot in seats:
            if isinstance(slot, dict):
                kind = slot.get("bot")
                if set(slot) != {"bot"} or type(kind) is not int or kind not in _bot_kinds:
                    raise ValueError("机器人配置无效")
                raw_slots.append(("bot", kind))
            elif slot is None:
                raw_slots.append(None)
            else:
                raw_slots.append(("human", self.account(table, slot)))
        members_all = [item[1] for item in raw_slots if item and item[0] == "human"]
        uids = [a["uid"] for a in members_all]
        owner = self.account(table, body.get("owner"))
        if len(set(uids)) != len(uids) or owner["uid"] not in uids:
            raise ValueError("每名在座玩家必须使用自己的账号")
        sub_rule = config.get("sub_rule")
        if (not is_create_room_type(config.get("type"))
                or (isinstance(sub_rule, str) and sub_rule in _blocked_sub_rules)
                or config.get("event_id")
                or config.get("duplicate_key")
                or config.get("is_duplicate")):
            raise ValueError("牌桌暂不支持此规则")
        for actor in members_all:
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
            if room.get("is_duplicate") or room.get("event_id") or room.get("is_team_room") or room.get("team_mode"):
                raise ValueError("牌桌暂不支持此规则")
            room_seats = get_seats(room)
            fitted = self._fit_seats(raw_slots, len(room_seats))
            members = [item[1] if item and item[0] == "human" else None for item in fitted]
            bots = {index: item[1] for index, item in enumerate(fitted) if item and item[0] == "bot"}
            start = room_seats.index(owner["uid"])
            target = members.index(owner)
            room_seats[start], room_seats[target] = room_seats[target], room_seats[start]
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
                for a in members_all:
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
                    self._end_seat_display(lease=lease)
        # Save the receipt before sending state. Retries never create a second room.
        await self.server.room_manager._broadcast_room_info(room["room_id"])
        return result

    def respond_display(self, connection_id, message):
        nonce = message.get("request_id")
        actor = self.server.players.get(connection_id)
        if not isinstance(nonce, str) or len(nonce) != 32 or actor is None:
            return False
        if message.get("revoke") is True:
            for display in self.displays.values():
                display.revoke(actor, nonce)
            return True
        return any(display.open and display.respond(actor, nonce, message.get("accept"), message.get("live") is True)
                   for display in self.displays.values())

    def offer_calls(self, state, packet):
        for display in self.displays.values():
            if display.open and ((display.personal and display.board and display.current() is state)
                                 or (not display.personal and display.room.get("active_gamestate_id") == state.gamestate_id)):
                display.offer_calls(state, packet)

def registry(server):
    if not hasattr(server, "minecraft_table_registry"):
        server.minecraft_table_registry = TableRegistry(server)
    return server.minecraft_table_registry
