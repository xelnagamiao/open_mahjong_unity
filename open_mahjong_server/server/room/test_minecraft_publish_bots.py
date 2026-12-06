"""Minecraft publish preserves each bot's native type and compass seat before broadcasting."""
import asyncio
from types import SimpleNamespace

import pytest

from . import room_router
from .minecraft_table import TableRegistry, staging
from .test_room_seats import manager
from ..gamestate.test_room_lifecycle import RULES, USERS, make_server, parked_loop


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
    registry.bindings[lease] = dict(table=table, actor=owner, connection="100", uid=100, end=float("inf"))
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
        async def handoff():
            request = dict(op="handoff", table=table, key="k" * 43, seats=seats, owner=lease,
                           config={"type": "room/create_GB_room", "sub_rule": "guobiao/standard", **options})
            first, second = await asyncio.gather(registry.handle(request), registry.handle(dict(request)))
            assert first == second == dict(handed_off=True, room_id="123", instance_id="test")
            assert lease not in registry.bindings
            with pytest.raises(ValueError, match="不一致"):
                await registry.handle(dict(request, seats=list(reversed(seats))))
            return rooms.rooms[first["room_id"]]
        return asyncio.run(handoff())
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
    assert room["seat_list"] == expected
    assert room["host_user_id"] == 100


@pytest.mark.parametrize("op", ["publish", "status", "check", "join", "leave", "transfer"])
def test_retired_mirror_operations_are_rejected(monkeypatch, op):
    _, _, registry, _, _, visible = setup_table(monkeypatch)
    with pytest.raises(ValueError, match="牌桌操作无效"):
        asyncio.run(registry.handle(dict(op=op, table="a" * 32, key="k" * 43)))
    assert not visible


@pytest.mark.parametrize("slot", [{"bot":True}, {"bot":1}, {"bot":5}, {"bot":"2"}, {}, {"bot":0,"uid":123}, 0])
def test_reject_invalid_bot_without_creating_room(monkeypatch, slot):
    publish, rooms, registry, owner, lease, visible = setup_table(monkeypatch)
    with pytest.raises(ValueError):
        publish([slot, lease, None, None])
    assert not rooms.rooms and not registry.receipts and not visible and owner.current_room_id is None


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
    assert not visible and not rooms.rooms and not registry.receipts and owner.current_room_id is None


def test_handoff_lost_response_keeps_one_room_with_all_players(monkeypatch):
    _, rooms, registry, host, host_lease, visible = setup_table(monkeypatch)
    table = "a" * 32
    guest_lease = "g" * 43
    guest = rooms.game_server.players["101"]
    registry.bindings[guest_lease] = dict(
        table=table, actor=guest, connection="101", uid=101, end=float("inf"))
    request = dict(
        op="handoff", table=table, key="k" * 43, owner=host_lease,
        seats=[guest_lease, {"bot": 2}, None, host_lease],
        config={"type": "room/create_GB_room", "sub_rule": "guobiao/standard"})
    broadcast = rooms._broadcast_room_info

    async def lose_response(room_id):
        await broadcast(room_id)
        if not staging.get():
            raise ConnectionError("response lost after commit")

    rooms._broadcast_room_info = lose_response

    async def handoff():
        with pytest.raises(ConnectionError, match="after commit"):
            await registry.handle(request)
        result = await registry.handle(request)
        assert result == dict(handed_off=True, room_id="123", instance_id="test")
        assert list(rooms.rooms) == ["123"]
        assert host.current_room_id == guest.current_room_id == "123"
        assert visible == [[101, 2, -1, 100]]
        for connection in ("100", "101"):
            response = await rooms.sync_my_room(connection)
            assert response.room_info["seat_list"] == [101, 2, -1, 100]
        assert not registry.bindings

    asyncio.run(handoff())


def test_handoff_rejects_a_seat_bound_to_another_table(monkeypatch):
    publish, rooms, registry, host, host_lease, visible = setup_table(monkeypatch)
    guest = rooms.game_server.players["101"]
    guest_lease = "g" * 43
    registry.bindings[guest_lease] = dict(
        table="f" * 32, actor=guest, connection="101", uid=101, end=float("inf"))
    with pytest.raises(ValueError, match="座位登录已失效"):
        publish([host_lease, guest_lease, None, None])
    assert host.current_room_id is guest.current_room_id is None
    assert not rooms.rooms and not registry.receipts and not visible


@pytest.mark.parametrize("host_leaves", [False, True])
def test_handoff_enters_normal_room_and_uses_standard_room_lifecycle(monkeypatch, host_leaves):
    async def scenario():
        host, guest = USERS[:2]
        server = make_server([host, guest])
        server.db_manager.get_user_settings.side_effect = lambda uid: {"username": f"test-{uid}"}
        rooms, games = server.room_manager, server.gamestate_manager
        server.create_GB_room = rooms.create_GB_room
        server.set_player_ready = rooms.set_player_ready
        server.start_game = games.start_game
        registry = TableRegistry(server)
        table = "a" * 32
        grants = []
        for uid, challenge in [(host, "b" * 32), (guest, "c" * 32)]:
            server.players[str(uid)].current_room_id = None
            ticket = registry.issue(str(uid), dict(table=table, challenge=challenge))["ticket"]
            grants.append((await registry.handle(dict(
                op="bind", table=table, challenge=challenge, ticket=ticket)))["lease"])
        host_grant, guest_grant = grants
        result = await registry.handle(dict(
            op="handoff", table=table, key="k" * 43, owner=host_grant,
            seats=[host_grant, {"bot": 2}, guest_grant, {"bot": 0}],
            config=dict(type="room/create_GB_room", sub_rule="guobiao/standard", roomname="Minecraft",
                        gameround=4, password="test-room", roundTimerValue=30, stepTimerValue=5, tips=False,
                        open_cuohe=False, bot_speed="slow")))
        room_id = result["room_id"]
        room = rooms.rooms[room_id]
        assert room["room_type"] == "custom" and room["host_user_id"] == host
        assert room["seat_list"] == [host, 2, guest, 0]
        assert not {"minecraft_table", "minecraft_host", "roster_revision"} & room.keys()
        assert room["tourist_limit"] is False
        assert room["bot_speed"] == "slow" and rooms.room_passwords[room_id] == "test-room"
        for uid in (host, guest):
            player = server.players[str(uid)]
            args = player.websocket.send_json.await_args.args
            assert args[0]["room_info"]["instance_id"] == result["instance_id"]
        host_ws = server.players[str(host)].websocket
        for retired in ("room/minecraft_transfer_host", "room/minecraft_move_seat"):
            await room_router.handle_room_message(server, str(host), dict(
                type=retired, room_id=room_id, instance_id=result["instance_id"],
                roster_revision=0, source_seat=0, target_seat=2, target_user_id=guest), host_ws)
            assert room["host_user_id"] == host and room["seat_list"] == [host, 2, guest, 0]
        if host_leaves:
            assert (await rooms.leave_room(str(host), room_id)).success
            assert room["host_user_id"] == guest and room["seat_list"] == [-1, 2, guest, 0]
            return
        try:
            for uid, op in ((guest, "room/set_ready"), (host, "room/start_game")):
                await room_router.handle_room_message(
                    server, str(uid), dict(type=op, room_id=room_id),
                    server.players[str(uid)].websocket)
            game = games.get_game_state_by_room_id(room_id)
            assert game is not None and room["is_game_running"]
            assert {p.user_id for p in game.player_list} == {host, 2, guest, 0}
        finally:
            for gid in list(games.gamestate_id_to_game_state):
                await games.cleanup_game_state_complete(gamestate_id=gid)

    monkeypatch.setattr(RULES["guobiao"], "run_game_loop", parked_loop)
    asyncio.run(scenario())


def test_seat_ticket_is_scoped_single_use_and_expires(monkeypatch):
    from . import minecraft_table
    _, _, registry, owner, _, _ = setup_table(monkeypatch)
    owner.is_tourist = False
    table, challenge = "a" * 32, "b" * 32
    clock = [0]
    monkeypatch.setattr(minecraft_table, "time", SimpleNamespace(monotonic=lambda: clock[0]))

    async def exercise():
        ticket = registry.issue("100", dict(table=table, challenge=challenge))["ticket"]
        request = dict(op="bind", table=table, challenge=challenge, ticket=ticket)
        with pytest.raises(ValueError, match="座位验证已过期"):
            await registry.handle(dict(request, challenge="c" * 32))
        with pytest.raises(ValueError, match="座位验证已过期"):
            await registry.handle(dict(request, table="c" * 32))
        assert (await registry.handle(request))["uid"] == owner.user_id
        with pytest.raises(ValueError, match="座位验证已过期"):
            await registry.handle(request)
        request["ticket"] = registry.issue("100", dict(table=table, challenge=challenge))["ticket"]
        clock[0] = 60
        with pytest.raises(ValueError, match="座位验证已过期"):
            await registry.handle(request)

    asyncio.run(exercise())

@pytest.mark.parametrize("speed,expected", [
    ("instant","instant"), ("fast","fast"), ("medium","medium"), ("slow","slow"),
    ("standard","fast"), ("unknown","fast"),
])
def test_published_bot_speed_uses_native_pacing(monkeypatch,speed,expected):
    publish, _, _, _, lease, _ = setup_table(monkeypatch)
    room = publish([{"bot":0},lease,None,None],bot_speed=speed)
    assert room["bot_speed"]==expected


def test_bind_returns_server_capabilities(monkeypatch):
    _, _, registry, owner, _, _ = setup_table(monkeypatch)
    owner.is_tourist = False
    table, challenge = "a" * 32, "b" * 32
    ticket = registry.issue("100", dict(table=table, challenge=challenge))["ticket"]
    reply = asyncio.run(registry.handle(dict(op="bind", table=table, challenge=challenge, ticket=ticket)))
    caps = reply["capabilities"]
    assert caps["protocol"] == 2
    assert set(["room/create_GB_room", "room/create_Riichi_room", "room/create_Sichuan_room",
                "room/create_Qingque_room", "room/create_Hongque_room"]).issubset(set(caps["create_types"]))
    assert "riichi/washizu_doubles" in caps["blocked_sub_rules"]
    assert caps["seat_counts"] == [2, 3, 4]


@pytest.mark.parametrize("create_type,sub_rule", [
    ("room/create_Qingque_room", "qingque/standard"),
    ("room/create_Hongque_room", "hongque/standard"),
    ("room/create_Changsha_room", "changsha/standard"),
])
def test_handoff_accepts_any_standard_create_route(monkeypatch, create_type, sub_rule):
    _, rooms, registry, owner, lease, visible = setup_table(monkeypatch)
    request = dict(
        op="handoff", table="a" * 32, key="k" * 43, owner=lease,
        seats=[lease, {"bot": 0}, None, {"bot": 3}],
        config={"type": create_type, "sub_rule": sub_rule},
    )
    result = asyncio.run(registry.handle(request))
    assert result["handed_off"] is True
    assert rooms.rooms[result["room_id"]]["seat_list"] == [100, 0, -1, 3]
    assert visible == [[100, 0, -1, 3]]


@pytest.mark.parametrize("bad_config", [
    {"type": "room/join_room"},
    {"type": "room/create_GB_room", "sub_rule": "guobiao/standard", "event_id": 7},
    {"type": "room/create_GB_room", "sub_rule": "guobiao/standard", "duplicate_key": "abc"},
    {"type": "room/create_Riichi_room", "sub_rule": "riichi/washizu_doubles"},
])
def test_handoff_blocks_non_create_event_duplicate_and_blocked_sub_rules(monkeypatch, bad_config):
    _, rooms, registry, owner, lease, visible = setup_table(monkeypatch)
    request = dict(
        op="handoff", table="a" * 32, key="k" * 43, owner=lease,
        seats=[lease, None, None, None], config=bad_config,
    )
    with pytest.raises(ValueError, match="牌桌暂不支持此规则"):
        asyncio.run(registry.handle(request))
    assert not rooms.rooms and not visible and owner.current_room_id is None


@pytest.mark.parametrize("slots,expected", [
    (["owner", {"bot": 0}, None], [100, 0, -1]),
    (["owner", {"bot": 2}, {"bot": 3}, None], [100, 2, 3]),
    ([None, "owner", {"bot": 2}, {"bot": 3}], [100, 2, 3]),
])
def test_handoff_supports_three_seat_rules(monkeypatch, slots, expected):
    _, rooms, registry, owner, lease, visible = setup_table(monkeypatch)
    room_3 = dict(
        room_id="300", instance_id="sanma", room_rule="riichi", max_player=3,
        host_user_id=100, player_list=[100], seat_list=[100, -1, -1],
        players_ready={100: False}, bot_speed="fast",
    )

    async def create_three(server, connection, config, reply):
        rooms.rooms["300"] = room_3
        owner.current_room_id = "300"
        await reply.send_json(dict(success=True, room_info=dict(room_id="300")))

    monkeypatch.setattr(room_router, "_dispatch_room_message", create_three)
    request = dict(
        op="handoff", table="a" * 32, key="k" * 43, owner=lease,
        seats=[lease if x == "owner" else x for x in slots],
        config={"type": "room/create_Riichi_room", "sub_rule": "riichi/sanma", "max_player": 3},
    )
    result = asyncio.run(registry.handle(request))
    assert result["room_id"] == "300"
    assert room_3["seat_list"] == expected
    assert visible == [expected]


def test_handoff_rolls_back_when_four_occupants_exceed_three_seat_rule(monkeypatch):
    _, rooms, registry, owner, lease, visible = setup_table(monkeypatch)
    room_3 = dict(
        room_id="301", instance_id="sanma", room_rule="riichi", max_player=3,
        host_user_id=100, player_list=[100], seat_list=[100, -1, -1],
        players_ready={100: False}, bot_speed="fast",
    )

    async def create_three(server, connection, config, reply):
        rooms.rooms["301"] = room_3
        owner.current_room_id = "301"
        await reply.send_json(dict(success=True, room_info=dict(room_id="301")))

    monkeypatch.setattr(room_router, "_dispatch_room_message", create_three)
    request = dict(
        op="handoff", table="a" * 32, key="k" * 43, owner=lease,
        seats=[lease, {"bot": 0}, {"bot": 2}, {"bot": 3}],
        config={"type": "room/create_Riichi_room", "sub_rule": "riichi/sanma", "max_player": 3},
    )
    with pytest.raises(ValueError, match="最多支持 3 个座位"):
        asyncio.run(registry.handle(request))
    assert not rooms.rooms and not visible and owner.current_room_id is None
