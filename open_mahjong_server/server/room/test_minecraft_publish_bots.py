"""Minecraft publish preserves each bot's native type and compass seat before broadcasting."""
import asyncio
import pytest

from . import room_router
from .minecraft_table import TableRegistry, staging
from .test_room_seats import manager


def setup_table(monkeypatch):
    rooms = manager()
    server = rooms.game_server
    server.room_manager = rooms
    rooms.room_passwords = {}
    owner = server.players["100"]
    owner.current_room_id = None
    room = rooms.rooms.pop("123")
    registry = TableRegistry(server)
    table = "a" * 32
    lease = "b" * 43
    registry.bindings[lease] = dict(table=table, actor=owner, connection="100", uid=100)
    visible = []

    async def create(server, connection, config, reply):
        rooms.rooms["123"] = room
        owner.current_room_id = "123"
        await reply.send_json(dict(success=True, room_info=dict(room_id="123")))

    async def broadcast(rid):
        if not staging.get():
            visible.append(list(rooms.rooms[rid]["seat_list"]))

    monkeypatch.setattr(room_router, "_dispatch_room_message", create)
    monkeypatch.setattr(room_router, "_reject_room_entry", lambda server, actor: None)
    rooms._broadcast_room_info = broadcast

    def publish(seats, **options):
        return asyncio.run(registry.publish(table, "k" * 43, dict(
            seats=seats, owner=lease, config={"type":"room/create_GB_room","sub_rule":"guobiao/standard",**options})))
    return publish, rooms, registry, owner, lease, visible


@pytest.mark.parametrize("slots,expected", [
    ([{"bot":0}, "owner", {"bot":2}, {"bot":3}], [0,100,2,3]),
    ([{"bot":2}, None, {"bot":2}, "owner"], [2,-1,2,100]),
    ([None, None, "owner", None], [-1,-1,100,-1]),
])
def test_publish_preserves_four_seats(monkeypatch, slots, expected):
    publish, rooms, registry, owner, lease, visible = setup_table(monkeypatch)
    room = publish([lease if x=="owner" else x for x in slots])
    assert visible == [expected]
    assert sorted(room["player_list"]) == sorted(uid for uid in expected if uid >= 0)
    snapshot = registry.snapshot(room)
    assert [s["uid"] if s else -1 for s in snapshot["seats"]] == expected
    assert all(s["name"] for s in snapshot["seats"] if s)
    assert room["host_user_id"] == 100


@pytest.mark.parametrize("slot", [{"bot":True}, {"bot":1}, {"bot":5}, {"bot":"2"}, {}, {"bot":0,"uid":123}, 0])
def test_reject_invalid_bot_without_creating_room(monkeypatch, slot):
    publish, rooms, registry, owner, lease, visible = setup_table(monkeypatch)
    with pytest.raises(ValueError):
        publish([slot, lease, None, None])
    assert not rooms.rooms and not registry.tables and not visible and owner.current_room_id is None


def test_rejected_native_bot_rolls_back_every_seat(monkeypatch):
    publish, rooms, registry, owner, lease, visible = setup_table(monkeypatch)
    old = rooms._add_room_bot
    async def fail_on_second(cid,rid,kind,seat):
        if seat==3:
            from ..response import Response
            return Response(type="tips",success=False,message="unsupported")
        return await old(cid,rid,kind,seat)
    rooms._add_room_bot = fail_on_second
    with pytest.raises(ValueError, match="unsupported"):
        publish([None, lease, {"bot":0}, {"bot":3}])
    assert not visible and not rooms.rooms and not registry.tables and owner.current_room_id is None

@pytest.mark.parametrize("speed,expected", [
    ("instant","instant"), ("fast","fast"), ("medium","medium"), ("slow","slow"),
    ("standard","fast"), ("unknown","fast"),
])
def test_published_bot_speed_uses_native_pacing(monkeypatch,speed,expected):
    publish, _, _, _, lease, _ = setup_table(monkeypatch)
    room = publish([{"bot":0},lease,None,None],bot_speed=speed)
    assert room["bot_speed"]==expected
