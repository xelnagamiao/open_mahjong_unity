"""Consent-only hand projection to the Java server that owns a Minecraft table."""
import asyncio
from collections import deque
import secrets
import time
from dataclasses import dataclass

from fastapi import WebSocketDisconnect

from ..gamestate.public.connection_delivery import send_bounded
from .room_seats import get_seats
from .minecraft_board import hand_key, public_board, roster


MELD_WORDS = frozenset(("chi_left", "chi_mid", "chi_right", "chi_first", "chi_second", "chi_third", "peng",
                        "peng_first", "peng_second", "peng_third", "gang", "zhigang", "minggang", "angang",
                        "jiagang", "sequence", "triplet", "rainbow", "double", "kong"))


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
    live: bool = False
    boundary: tuple = ()


class TableDisplay:
    def __init__(self, server, room):
        self.server = server
        self.room = room
        self.personal = False
        self.board = False
        self.public_id = secrets.token_urlsafe(18)
        self.original_slots = {uid: i for i, uid in enumerate(get_seats(room)) if uid > 10} if room else {}
        self.token = secrets.token_urlsafe(32)
        self.pending = {}
        self.revealed = {}
        self.last_request = 0
        self.open = False
        self.closed = False
        self.until = time.monotonic() + 900
        self.calls = deque(maxlen=32)
        self.seen_calls = deque(maxlen=128)
        self.call_ready = asyncio.Event()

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
        seats = get_seats(self.room)
        if not 0 <= seat < len(seats) or seats[seat] != uid:
            return None
        return next((p for p in state.player_list if p.user_id == uid), None)

    @staticmethod
    def version(state, player):
        return (state.current_round, getattr(state, "server_action_tick", getattr(state, "action_tick", None)), state.game_status,
                tuple(player.hand_tiles))

    def participants(self, state):
        if self.board and roster(self, state):
            return [p.user_id for p in state.player_list]
        return self.seats()

    def participant(self, state, seat, uid):
        if self.board and roster(self, state):
            p = state.player_list[seat] if 0 <= seat < len(state.player_list) else None
            return p if p is not None and p.user_id == uid else None
        return self.player(state, seat, uid)

    def revoke(self, actor, nonce):
        for entries in (self.pending, self.revealed):
            for key, entry in list(entries.items()):
                if entry.actor is actor and entry.nonce == nonce:
                    del entries[key]
                    self.call_ready.set()

    def match(self):
        if self.personal:
            return self.current()
        if not self.alive() or not self.room.get("is_game_running"):
            return None
        game = self.server.gamestate_manager.gamestate_id_to_game_state.get(self.room.get("active_gamestate_id"))
        if (game and game.origin_room_instance_id == self.room["instance_id"]
                and getattr(game, "lifecycle_state", "running") == "running"
                and game.game_status not in {"finished", "match_end"}):
            return game
        return None

    def valid(self, entry, state, now):
        if entry.deadline <= now or state is None or entry.state is not state:
            return False
        if (self.server.user_id_to_connection.get(entry.uid) is not entry.actor
                or entry.uid in getattr(state, "abandoned_users", ())):
            return False
        if self.board and (entry.live or entry.nonce in self.pending):
            # Keep consent through inter-hand pauses and reindex it after a shuffle.
            seats = [i for i, p in enumerate(state.player_list) if p.user_id == entry.uid]
            if len(seats) != 1:
                return False
            entry.seat = seats[0]
            return True
        p = self.participant(state, entry.seat, entry.uid)
        return p is not None and entry.boundary == hand_key(state) and self.version(state, p) == entry.version

    def snapshot(self):
        if not self.pending and not self.revealed:
            return None
        state, now = self.match() if self.board else self.state(), time.monotonic()
        self.pending = {k: v for k, v in self.pending.items() if self.valid(v, state, now)}
        self.revealed = {entry.seat: entry for entry in self.revealed.values() if self.valid(entry, state, now)}
        if self.board or not self.revealed:
            return None
        return dict(gamestate_id=state.gamestate_id, room_rule=self.rule(state),
                    hand_only=True,
                    players_info=[dict(player_index=seat, hand_tiles=list(entry.hand))
                                  for seat, entry in sorted(self.revealed.items())])

    def rule(self, state):
        return self.room["room_rule"]

    def seats(self):
        return get_seats(self.room)

    def hand_status(self, state, seat, uid):
        if state is None or uid <= 10 or uid in getattr(state, "abandoned_users", ()):
            return "none"
        if seat in self.revealed:
            return "shown"
        if any(r.seat == seat for r in self.pending.values()):
            return "pending"
        player = self.participant(state, seat, uid)
        return "ask" if (player and player.hand_tiles and self.server.user_id_to_connection.get(uid)) else "none"

    def status(self):
        seats = self.seats()
        state = self.state()
        return dict(type="table_status", mode="custom",
                    phase="playing" if self.room.get("is_game_running") else "waiting",
                    room_rule=self.room.get("room_rule", ""), sub_rule=self.room.get("sub_rule", ""),
                    capacity=len(seats), occupied=sum(uid >= 0 for uid in seats),
                    bots=[uid if 0 <= uid <= 10 else -1 for uid in seats],
                    hands=[self.hand_status(state, i, uid) for i, uid in enumerate(seats)])

    def offer_calls(self, state, packet):
        if not self.alive() or (not self.personal and state.origin_room_instance_id != self.room["instance_id"]):
            return
        if self.board:
            self.call_ready.set()
        action = packet.get("do_action_info")
        if action and not action.get("silent"):
            tick = action.get("action_tick", getattr(state, "server_action_tick", None))
            for word in action.get("action_list", ()):
                self._add_call(state, action.get("action_player"), word, (tick, bool(action.get("is_claim"))))
        hongque = packet.get("hongque_state")
        if hongque and hongque.get("sync_mode") == "events":
            for event in hongque.get("events", ()):
                if event.get("silent") or type(event.get("id")) is not int:
                    continue
                word = event.get("kind") if event.get("type") == "claim_apply" else event.get("type")
                self._add_call(state, event.get("player"), word, ("hongque", event["id"]))

    def _add_call(self, state, actor, word, tick):
        if word not in MELD_WORDS or type(actor) is not int or not 0 <= actor < len(state.player_list):
            return
        key = (state.gamestate_id, state.current_round, tick, actor, word)
        if key in self.seen_calls:
            return
        self.seen_calls.append(key)
        seats = [] if self.board else get_seats(self.room)
        uid = state.player_list[actor].user_id
        seat = seats.index(uid) if uid in seats and seats.count(uid) == 1 else actor
        self.calls.append((time.monotonic(), dict(actor=seat, action=word)))
        self.call_ready.set()

    async def request(self, seat):
        self.snapshot()
        state, now = self.match() if self.board else self.state(), time.monotonic()
        seat_count = len(self.participants(state))
        if type(seat) is not int or not 0 <= seat < seat_count or state is None:
            raise ValueError("平台牌桌尚未开局")
        if seat in self.revealed or now - self.last_request < 2 or any(r.seat == seat for r in self.pending.values()):
            raise ValueError("请勿重复申请公开手牌")
        uid = self.participants(state)[seat]
        if uid in getattr(state, "abandoned_users", ()):
            raise ValueError("玩家已离开对局")
        actor = self.server.user_id_to_connection.get(uid) if uid > 10 else None
        player = self.participant(state, seat, uid) if actor else None
        if player is None or not player.hand_tiles:
            raise ValueError("当前座位没有可申请的在线真人手牌")
        self.last_request = now
        nonce = secrets.token_urlsafe(24)
        entry = Reveal(nonce, uid, actor, seat, state, self.version(state, player), now + 12)
        entry.boundary = hand_key(state)
        self.pending[nonce] = entry
        try:
            await send_bounded(actor.websocket, dict(
                type="room/minecraft_reveal_prompt", success=True, request_id=nonce,
                **({"allow_live": True} if self.board else {})), timeout=1)
        except Exception:
            self.pending.pop(nonce, None)
            raise ValueError("未能送达手牌公开请求") from None

    def volunteer(self, actor, game_id):
        state = self.match()
        if (not self.board or not self.open or not roster(self, state)
                or str(state.gamestate_id) != game_id or not actor or actor.user_id <= 10
                or self.server.user_id_to_connection.get(actor.user_id) is not actor
                or actor.user_id in getattr(state, "abandoned_users", ())):
            return None
        self.snapshot()
        for seat, player in enumerate(state.player_list):
            if player.user_id != actor.user_id:
                continue
            previous = self.revealed.get(seat)
            if previous and previous.live:
                return previous.nonce
            self.pending = {k: v for k, v in self.pending.items() if v.actor is not actor}
            nonce = secrets.token_urlsafe(24)
            self.revealed[seat] = Reveal(nonce, actor.user_id, actor, seat, state, (), float("inf"), live=True)
            self.call_ready.set()
            return nonce
        return None

    def respond(self, actor, nonce, accept, live=False):
        entry = self.pending.get(nonce)
        if entry is None or actor is not entry.actor or type(accept) is not bool:
            return False
        del self.pending[nonce]
        self.call_ready.set()
        now = time.monotonic()
        if live and self.board:
            entry.live = True
            entry.version = ()
        if not self.valid(entry, self.match() if entry.live else self.state(), now):
            return False
        if accept:
            entry.hand = () if entry.live else entry.version[-1]
            entry.deadline = float("inf") if entry.live else now + 15
            self.revealed[entry.seat] = entry
        return True

    @staticmethod
    async def end_notice(actor, nonce):
        try:
            await send_bounded(actor.websocket, dict(type="room/minecraft_reveal_end", success=True,
                                                    request_id=nonce), timeout=1)
        except Exception:
            pass  # The game socket may already have gone away.

    async def stream(self, websocket, *, with_status=False, board=False):
        if self.open or not self.alive():
            await websocket.close(code=1008)
            return
        self.open = True
        self.board = board
        previous_game = None
        revision = 0
        last, heartbeat = object(), time.monotonic()
        game_id = last_status = None
        try:
            await send_bounded(websocket, dict(type="ready"))
            incoming = asyncio.create_task(websocket.receive_json())
            try:
                while self.alive():
                    active_id = None if self.personal else self.room.get("active_gamestate_id")
                    if not board and game_id is not None and active_id != game_id:
                        break
                    if active_id is not None:
                        game_id = active_id
                    elif board and game_id is not None:
                        game_id = None
                        self.until = time.monotonic() + 900
                    elif not self.personal and time.monotonic() >= self.until:
                        break
                    self.call_ready.clear()
                    before = {e.nonce: e.actor for e in self.revealed.values() if e.live}
                    snapshot = self.snapshot()
                    for nonce, actor in before.items():
                        if not any(e.nonce == nonce for e in self.revealed.values()):
                            await self.end_notice(actor, nonce)
                    state = self.match() if board else None
                    if state and state.game_status in {"waiting", "END"}:
                        state = None
                    players = roster(self, state)
                    if players:
                        identities = tuple(p.user_id for p in players)
                        snapshot = public_board(self, state, players)
                        snapshot["display_id"] = self.public_id
                    elif board:
                        snapshot = None
                    if with_status:
                        status = self.status()
                        if board and players:
                            status["hands"] = snapshot["hands"]
                            status["bots"] = snapshot["bots"]
                        if status != last_status:
                            await send_bounded(websocket, status)
                            last_status = status
                    if snapshot != last:
                        if board:
                            key = (str(state.gamestate_id), hand_key(state)) if players else None
                            if previous_game and (not key or previous_game[0] != key[0]):
                                await send_bounded(websocket, dict(type="table_end"))
                            if key:
                                revision += 1
                                await send_bounded(websocket, dict(type="table_snapshot" if previous_game != key else "table_event",
                                                                   revision=revision, projection=snapshot))
                            previous_game = key
                        else:
                            await send_bounded(websocket, dict(type="view", projection=snapshot))
                        last = snapshot
                    elif time.monotonic() - heartbeat >= 3:
                        await send_bounded(websocket, dict(type="heartbeat"))
                        heartbeat = time.monotonic()
                    while self.calls:
                        at, call = self.calls.popleft()
                        if time.monotonic() - at < 1.35:
                            await send_bounded(websocket, dict(type="call", **call))
                    signal = asyncio.create_task(self.call_ready.wait())
                    try:
                        done, _ = await asyncio.wait({incoming, signal}, timeout=.15 if board and players else .2 if self.pending or self.revealed else 1,
                                                     return_when=asyncio.FIRST_COMPLETED)
                    finally:
                        signal.cancel()
                        await asyncio.gather(signal, return_exceptions=True)
                    if incoming in done:
                        message = incoming.result()
                        if board and isinstance(message, dict) and message.get("type") == "request" and (
                                not players or message.get("game") != str(state.gamestate_id)
                                or message.get("hand_serial") != snapshot["hand_serial"]
                                or self.match() is not state or hand_key(state) != key[1]
                                or tuple(p.user_id for p in state.player_list) != identities):
                            await send_bounded(websocket, dict(type="notice", message="当前牌局已变化"))
                            incoming = asyncio.create_task(websocket.receive_json())
                            continue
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
            self.closed = True
            for entry in list(self.revealed.values()):
                if entry.live:
                    await self.end_notice(entry.actor, entry.nonce)
            self.revealed.clear()
            self.calls.clear()
            self.open = False
            self.closed = True


class SeatDisplay(TableDisplay):
    """A seated account anchors the public match. Old channels can only ask that account."""
    def __init__(self, registry, lease):
        super().__init__(registry.server, None)
        self.personal = True
        self.registry = registry
        self.lease = lease
        entry = registry.bindings[lease]
        self.uid, self.actor = entry["uid"], entry["actor"]

    def alive(self):
        return (not self.closed and self.server.user_id_to_connection.get(self.uid) is self.actor
                and (self.open or (self.lease in self.registry.bindings and time.monotonic() < self.until)))

    def seats(self):
        return [self.uid]

    def current(self):
        game = self.server.gamestate_manager.user_id_to_game_state.get(self.uid)
        if (not self.alive() or game is None or getattr(game, "lifecycle_state", "running") != "running"
                or self.uid in getattr(game, "abandoned_users", ())
                or game.game_status in {"finished", "match_end"}):
            return None
        connections = getattr(game, "_player_connections", None)
        if connections is not None and connections.get(self.uid) is not self.actor:
            return None
        return game

    def state(self):
        game = self.current()
        return game if game and game.game_status not in {"waiting", "deal_card", "END"} else None

    def player(self, state, seat, uid):
        if seat != 0 or uid != self.uid:
            return None
        return next((p for p in state.player_list if p.user_id == uid), None)

    def rule(self, state):
        return state.room_rule

    def status(self):
        from ..match.rating_rules import get_ranked_queue
        result = dict(type="table_status", mode="personal", phase="lobby", hands=["none"])
        game = self.current()
        if game:
            queue = get_ranked_queue(getattr(game, "match_queue_type", ""))
            mode = getattr(game, "room_type", "custom")
            size = len(game.player_list)
            result.update(phase="playing", mode=mode if mode in ("match", "custom", "events") else "custom",
                          room_rule=game.room_rule, sub_rule=getattr(game, "sub_rule", ""),
                          tier=queue.tier if queue else getattr(game, "match_tier", "") if mode == "match" else "",
                          occupied=size, capacity=size, hands=[self.hand_status(self.state(), 0, self.uid)])
            return result
        room = self.server.room_manager.rooms.get(getattr(self.actor, "current_room_id", None))
        if room and self.uid in get_seats(room):
            seats = get_seats(room)
            result.update(mode="custom", phase="waiting", room_rule=room.get("room_rule", ""),
                          sub_rule=room.get("sub_rule", ""), capacity=len(seats), occupied=sum(i >= 0 for i in seats))
            return result
        mm = self.server.match_manager
        queues = mm.user_to_queues.get(self.uid, ())
        winner = mm.winning_queues.get(self.uid) if self.uid in mm.committed_users else None
        if queues or winner:
            result.update(mode="match", phase="queue")
            queue = get_ranked_queue(winner or (queues[0] if len(queues) == 1 else ""))
            if queue:
                result.update(room_rule=queue.rule, sub_rule="riichi/sanma" if queue.player_count == 3 else queue.sub_rule,
                              tier=queue.tier, capacity=queue.player_count)
        return result
