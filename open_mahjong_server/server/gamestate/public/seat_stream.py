"""A bounded journal of the table packets actually addressed to one connection."""
import asyncio
import json
import time
from collections import deque
from contextvars import ContextVar
from dataclasses import dataclass
from uuid import uuid4

from .connection_delivery import send_bounded


@dataclass
class RestoreRequest:
    socket: object
    game_id: str
    request_id: str
    delivered: bool = False


_restore = ContextVar("seat_restore_request", default=None)


def _table_event(kind):
    return (kind.startswith("gamestate/") and kind.count("/") == 2
            or kind in {"switch_seat", "refresh_player_tag_list", "gamestate/timeout_auto_moqie",
                        "gamestate/unlimited_update", "gamestate/vote_update", "gamestate/vote_end"})


class SeatSocket:
    def __init__(self, socket):
        self.socket = socket
        self.enabled = False
        self.game_id = None
        self.identity = None
        self.owner = None
        self.epoch = ""
        self.seq = 0
        self.opening_pending = False
        self.history = deque()
        self.size = 0
        self.sender = asyncio.Lock()

    def __getattr__(self, name):
        return getattr(self.socket, name)

    def reset(self, gid):
        self.game_id = gid
        self.epoch = uuid4().hex
        self.seq = 0
        self.opening_pending = True
        self.history.clear()
        self.size = 0

    def check_identity(self):
        owner = self.identity() if self.identity else None
        if owner != self.owner:
            self.owner = owner
            self.reset(None)

    def acknowledge(self, epoch, seq):
        if epoch != self.epoch or type(seq) is not int or not 0 <= seq <= self.seq:
            return
        while self.history and self.history[0][0] <= seq:
            self.size -= len(self.history.popleft()[1])

    async def send_json(self, packet, *args, **kwargs):
        self.check_identity()
        kind = packet.get("type", "") if isinstance(packet, dict) else ""
        gid = packet.get("gamestate_id") if isinstance(packet, dict) else None
        if self.enabled and kind == "login":
            packet = dict(packet, table_sync_version=1)
        if self.enabled and kind == "pong" and self.game_id:
            packet = dict(packet, table_epoch=self.epoch, table_seq=self.seq, gamestate_id=self.game_id)
            if self.opening_pending:
                packet["table_needs_baseline"] = True
        if not self.enabled or not gid or not _table_event(kind):
            return await self.socket.send_json(packet, *args, **kwargs)

        snapshot = kind.endswith(("/game_start", "/reconnect"))
        if gid != self.game_id:
            if not snapshot:
                return await self.socket.send_json(packet, *args, **kwargs)
            self.reset(gid)
        # Assign and journal before the first await. A cancelled or timed-out queued send
        # must also create a recoverable gap in the recipient's stream.
        self.seq += 1
        packet = dict(packet, table_epoch=self.epoch, table_seq=self.seq)
        restore = _restore.get()
        tagged = snapshot and restore and restore.socket is self and restore.game_id == gid
        if tagged and restore.request_id:
            packet["table_sync_id"] = restore.request_id
        encoded = json.dumps(packet, ensure_ascii=False, separators=(",", ":")).encode()
        self.history.append((self.seq, encoded, time.monotonic()))
        self.size += len(encoded)
        while len(self.history) > 64 or self.size > 512 * 1024:
            self.size -= len(self.history.popleft()[1])
        async with self.sender:
            await self.socket.send_json(packet, *args, **kwargs)
        if self.epoch == packet["table_epoch"] and (snapshot or kind.endswith("/game_end")):
            self.opening_pending = False
        if tagged:
            restore.delivered = True

    async def recover(self, manager, player, request):
        self.check_identity()
        gid = request.get("gamestate_id")
        rid = request.get("table_sync_id")
        state = manager.get_game_state_by_user_id(player.user_id)
        if not self.enabled and "gamestate_id" not in request and state is not None:
            gid = str(state.gamestate_id)
        if (not gid or state is None or str(state.gamestate_id) != gid
                or getattr(state, "lifecycle_state", "running") != "running"
                or player.user_id in getattr(state, "abandoned_users", ())):
            await self.send_json(dict(type="gamestate/closed", gamestate_id=gid, reason="unavailable",
                                      table_sync_id=rid, message="原对局已结束或已离开"))
            return
        if self.enabled and rid:
            async with self.sender:
                if (manager.game_server.user_id_to_connection.get(player.user_id) is not player
                        or getattr(player, "event_disconnecting", False)
                        or manager.get_game_state_by_user_id(player.user_id) is not state):
                    return
                after = request.get("table_seq")
                earliest = self.history[0][0] - 1 if self.history else self.seq
                if (self.game_id == gid and self.epoch == request.get("table_epoch")
                        and type(after) is int and earliest <= after <= self.seq):
                    now = time.monotonic()
                    events = [dict(json.loads(raw), table_age_ms=int(1000 * (now - sent)))
                              for seq, raw, sent in self.history if seq > after]
                    await send_bounded(self.socket, dict(type="table/sync_delta", gamestate_id=gid,
                        table_epoch=self.epoch, table_seq=self.seq, table_sync_id=rid, table_events=events))
                    return

        restore = RestoreRequest(self, gid, rid)
        token = _restore.set(restore)
        try:
            restored = await manager.player_reconnect(player.user_id, connection=player, expected_game_id=gid)
        finally:
            _restore.reset(token)
        if not restored:
            await self.send_json(dict(type="gamestate/closed", gamestate_id=gid, table_sync_id=rid,
                                      reason="unavailable", message="当前对局无法恢复"))
        elif self.enabled and rid:
            completion = dict(type="table/sync_done", gamestate_id=gid, table_sync_id=rid,
                              success=restore.delivered, table_epoch=self.epoch, table_seq=self.seq)
            async with self.sender:
                await send_bounded(self.socket, completion)
