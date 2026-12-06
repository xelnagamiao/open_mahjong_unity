"""Consent-only hand projection to the Java server that owns a Minecraft table."""
import asyncio
import secrets
import time
from dataclasses import dataclass

from fastapi import WebSocketDisconnect

from ..gamestate.public.connection_delivery import send_bounded
from .room_seats import get_seats


@dataclass
class Reveal:
    nonce: str
    uid: int
    actor: object
    seat: int
    state: object
    version: tuple
    deadline: float
    hand: tuple = ()


class TableDisplay:
    def __init__(self, server, room):
        self.server = server
        self.room = room
        self.token = secrets.token_urlsafe(32)
        self.pending = {}
        self.revealed = {}
        self.last_request = 0
        self.open = False
        self.closed = False
        self.until = time.monotonic() + 900

    def alive(self):
        return not self.closed and self.server.room_manager.rooms.get(self.room["room_id"]) is self.room

    def state(self):
        gid = self.room.get("active_gamestate_id")
        state = self.server.gamestate_manager.gamestate_id_to_game_state.get(gid)
        if (state is None or not self.alive() or not self.room.get("is_game_running")
                or state.origin_room_instance_id != self.room["instance_id"]
                or state.game_status in {"END", "finished", "waiting", "deal_card", "match_end"}):
            return None
        return state

    def player(self, state, seat, uid):
        if get_seats(self.room)[seat] != uid:
            return None
        return next((p for p in state.player_list if p.user_id == uid), None)

    @staticmethod
    def version(state, player):
        return (state.current_round, state.server_action_tick, state.game_status,
                tuple(player.hand_tiles))

    def valid(self, entry, state, now):
        if entry.deadline <= now or state is None or entry.state is not state:
            return False
        if self.server.user_id_to_connection.get(entry.uid) is not entry.actor:
            return False
        p = self.player(state, entry.seat, entry.uid)
        return p is not None and self.version(state, p) == entry.version

    def snapshot(self):
        if not self.pending and not self.revealed:
            return None
        state, now = self.state(), time.monotonic()
        for entries in (self.pending, self.revealed):
            for key, entry in list(entries.items()):
                if not self.valid(entry, state, now):
                    del entries[key]
        if not self.revealed:
            return None
        return dict(gamestate_id=state.gamestate_id, room_rule=self.room["room_rule"],
                    hand_only=True,
                    players_info=[dict(player_index=seat, hand_tiles=list(entry.hand))
                                  for seat, entry in sorted(self.revealed.items())])

    async def request(self, seat):
        self.snapshot()
        state, now = self.state(), time.monotonic()
        seat_count = len(get_seats(self.room))
        if type(seat) is not int or not 0 <= seat < seat_count or state is None:
            raise ValueError("平台牌桌尚未开局")
        if now - self.last_request < 2 or any(r.seat == seat for r in self.pending.values()):
            raise ValueError("请勿重复申请公开手牌")
        uid = get_seats(self.room)[seat]
        actor = self.server.user_id_to_connection.get(uid) if uid > 10 else None
        player = self.player(state, seat, uid) if actor else None
        if player is None or not player.hand_tiles:
            raise ValueError("当前座位没有可申请的在线真人手牌")
        self.last_request = now
        nonce = secrets.token_urlsafe(24)
        entry = Reveal(nonce, uid, actor, seat, state, self.version(state, player), now + 12)
        self.pending[nonce] = entry
        try:
            await send_bounded(actor.websocket, dict(
                type="room/minecraft_reveal_prompt", success=True, request_id=nonce), timeout=1)
        except Exception:
            self.pending.pop(nonce, None)
            raise ValueError("未能送达手牌公开请求") from None

    def respond(self, actor, nonce, accept):
        entry = self.pending.get(nonce)
        if entry is None or actor is not entry.actor or type(accept) is not bool:
            return False
        del self.pending[nonce]
        now = time.monotonic()
        if not self.valid(entry, self.state(), now):
            return False
        if accept:
            entry.hand = entry.version[-1]
            entry.deadline = now + 15
            self.revealed[entry.seat] = entry
        return True

    async def stream(self, websocket):
        if self.open or not self.alive():
            await websocket.close(code=1008)
            return
        self.open = True
        last, heartbeat = object(), time.monotonic()
        game_id = None
        try:
            await send_bounded(websocket, dict(type="ready"))
            incoming = asyncio.create_task(websocket.receive_json())
            try:
                while self.alive():
                    active_id = self.room.get("active_gamestate_id")
                    if game_id is not None and active_id != game_id:
                        break
                    if active_id is not None:
                        game_id = active_id
                    elif time.monotonic() >= self.until:
                        break
                    snapshot = self.snapshot()
                    if snapshot != last:
                        await send_bounded(websocket, dict(type="view", projection=snapshot))
                        last = snapshot
                    elif time.monotonic() - heartbeat >= 3:
                        await send_bounded(websocket, dict(type="heartbeat"))
                        heartbeat = time.monotonic()
                    done, _ = await asyncio.wait({incoming}, timeout=.2 if self.pending or self.revealed else 1)
                    if done:
                        message = incoming.result()
                        if not isinstance(message, dict) or message.get("type") != "request":
                            break
                        try:
                            await self.request(message.get("seat"))
                        except ValueError as error:
                            await send_bounded(websocket, dict(type="notice", message=str(error)))
                        incoming = asyncio.create_task(websocket.receive_json())
            finally:
                incoming.cancel()
                await asyncio.gather(incoming, return_exceptions=True)
        except (WebSocketDisconnect, OSError, TimeoutError):
            pass
        finally:
            self.pending.clear()
            self.revealed.clear()
            self.open = False
            self.closed = True
