"""The same switch reaches both standard table types through public room requests."""
import asyncio
from types import SimpleNamespace
from unittest.mock import AsyncMock

import pytest

from .room_manager import RoomManager
from .room_router import handle_create_GB_room, handle_create_Riichi_room


@pytest.mark.parametrize("kind, router", [
    ("GB", handle_create_GB_room),
    ("Riichi", handle_create_Riichi_room),
])
@pytest.mark.parametrize("fields,expected", [
    ({}, False),
    ({"show_moqie_hint": False}, False),
    ({"show_moqie_hint": True}, True),
])
def test_room_discard_origin_hint(kind, router, fields, expected):
    player = SimpleNamespace(user_id=100001, username="host", current_room_id=None)
    server = SimpleNamespace(
        players={"connection": player},
        match_manager=None,
        gamestate_manager=SimpleNamespace(is_user_in_active_game=lambda _: False),
        db_manager=SimpleNamespace(get_user_settings=lambda _: {"username": "host"}),
    )
    manager = RoomManager(server)
    manager._broadcast_room_info = AsyncMock()
    setattr(server, f"create_{kind}_room", getattr(manager, f"create_{kind}_room"))
    socket = SimpleNamespace(send_json=AsyncMock())
    request = dict(roomname="Test", gameround=1, password="", roundTimerValue=20,
                   stepTimerValue=5, tips=False, open_cuohe=False, **fields)
    asyncio.run(router(server, "connection", request, socket))
    result = socket.send_json.await_args.args[0]
    assert result["success"] is True
    assert result["room_info"]["show_moqie_hint"] is expected
    assert manager.rooms[player.current_room_id]["show_moqie_hint"] is expected
