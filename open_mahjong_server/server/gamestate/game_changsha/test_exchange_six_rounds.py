"""换六张自定义局数（1-99局）的校验、建房、重连、观战与牌谱回归测试。"""
from types import SimpleNamespace
import unittest
from unittest.mock import AsyncMock, patch

from .broadcast import _build_game_start_payload_for_viewer
from .ChangshaGameState import ChangshaGameState
from .exchange_six_config import (
    SUB_RULE,
    circle_for_hand_count,
    match_type_for_changsha,
    normalize_config,
    resolve_total_hands,
)
from ...database.round_progress import apply_round_progress, round_progress
from ...response import Response
from ...room.room_manager import RoomManager
from ...room.room_router import handle_create_Changsha_room
from ...room.room_validators import ChangshaRoomValidator


def _dummy_server():
    return SimpleNamespace(
        players={"conn": SimpleNamespace(user_id=100001, username="host", current_room_id=None)},
        match_manager=None,
        db_manager=SimpleNamespace(get_user_settings=lambda uid: {"username": "host"}),
        gamestate_manager=SimpleNamespace(is_user_in_active_game=lambda uid: False),
        user_id_to_connection={},
    )


class ExchangeSixCustomRoundsTests(unittest.IsolatedAsyncioTestCase):
    def test_validator_and_helpers_cover_1_to_99_and_legacy_fallback(self):
        base = dict(room_name="自定义局数", game_round=4, round_timer=20, step_timer=5)
        self.assertIsNone(ChangshaRoomValidator(**base).exchange_round_count)
        for rounds in (1, 4, 6, 8, 16, 50, 99):
            validated = ChangshaRoomValidator(**base, exchange_round_count=rounds)
            self.assertEqual(validated.exchange_round_count, rounds)
            self.assertEqual(resolve_total_hands(SUB_RULE, 4, rounds), rounds)
        for invalid in (0, -1, 100, True, False, 1.5, "6"):
            with self.subTest(value=invalid), self.assertRaises(ValueError):
                ChangshaRoomValidator(**base, exchange_round_count=invalid)

        # 未传自定义局数时保持兼容风圈换算；经典双鸟始终按风圈*4。
        self.assertEqual(resolve_total_hands(SUB_RULE, 1, None), 4)
        self.assertEqual(resolve_total_hands(SUB_RULE, 2, None), 8)
        self.assertEqual(resolve_total_hands(SUB_RULE, 4, None), 16)
        self.assertEqual(resolve_total_hands("changsha/classic_double_bird", 2, 7), 8)

        # 统计口径：4/8/16 沿用既有 1/4、2/4、4/4，其余自定义局数用 {n}h/4。
        self.assertEqual(circle_for_hand_count(4), 1)
        self.assertEqual(circle_for_hand_count(8), 2)
        self.assertEqual(circle_for_hand_count(16), 4)
        self.assertEqual(circle_for_hand_count(6), 4)
        self.assertEqual(match_type_for_changsha(SUB_RULE, 1, 4), "1/4")
        self.assertEqual(match_type_for_changsha(SUB_RULE, 2, 8), "2/4")
        self.assertEqual(match_type_for_changsha(SUB_RULE, 4, 16), "4/4")
        self.assertEqual(match_type_for_changsha(SUB_RULE, 4, 6), "6h/4")
        self.assertEqual(match_type_for_changsha(SUB_RULE, 4, None), "4/4")
        self.assertEqual(match_type_for_changsha("changsha/classic_double_bird", 2, 6), "2/4")

        normalized = normalize_config({"game_round": 4, "exchange_round_count": 8}, SUB_RULE)
        self.assertEqual(normalized["game_round"], 2)
        self.assertEqual(normalized["exchange_round_count"], 8)

    async def test_create_changsha_room_supports_custom_rounds_only_for_exchange_six(self):
        for rounds, expected_circle in ((1, 4), (4, 1), (6, 4), (8, 2), (16, 4), (99, 4)):
            server = _dummy_server()
            manager = RoomManager(server)
            manager._broadcast_room_info = AsyncMock()
            result = await manager.create_Changsha_room(
                "conn", "换六张自定义", 4, "", 20, 5, False,
                sub_rule=SUB_RULE, exchange_round_count=rounds,
            )
            self.assertTrue(result.success, result.message)
            self.assertEqual(result.room_info["exchange_round_count"], rounds)
            self.assertEqual(result.room_info["game_round"], expected_circle)

            room = {**result.room_info, "player_list": [100, 101, 102, 103]}
            state = ChangshaGameState(server, room, None, None, f"cs-rounds-{rounds}")
            self.assertEqual(state.exchange_round_count, rounds)
            self.assertEqual(state._total_hands(), rounds)
            self.assertEqual(state.detailed_config["exchange_round_count"], rounds)

        # 旧客户端不传 exchange_round_count 时仍按 4/8/16 兼容。
        server = _dummy_server()
        manager = RoomManager(server)
        manager._broadcast_room_info = AsyncMock()
        legacy = await manager.create_Changsha_room(
            "conn", "换六张旧客户端", 2, "", 20, 5, False, sub_rule=SUB_RULE,
        )
        self.assertTrue(legacy.success, legacy.message)
        self.assertIsNone(legacy.room_info["exchange_round_count"])
        legacy_state = ChangshaGameState(
            server, {**legacy.room_info, "player_list": [100, 101, 102, 103]}, None, None, "cs-legacy"
        )
        self.assertEqual(legacy_state._total_hands(), 8)

        # 经典双鸟忽略 exchange_round_count，保持风圈*4。
        server = _dummy_server()
        manager = RoomManager(server)
        manager._broadcast_room_info = AsyncMock()
        classic = await manager.create_Changsha_room(
            "conn", "经典双鸟", 2, "", 20, 5, False,
            sub_rule="changsha/classic_double_bird", exchange_round_count=6,
        )
        self.assertTrue(classic.success, classic.message)
        self.assertIsNone(classic.room_info["exchange_round_count"])
        classic_state = ChangshaGameState(
            server, {**classic.room_info, "player_list": [100, 101, 102, 103]}, None, None, "cs-classic"
        )
        self.assertEqual(classic_state._total_hands(), 8)

        # 越界自定义局数被拒绝。
        for bad in (0, 100):
            server = _dummy_server()
            manager = RoomManager(server)
            manager._broadcast_room_info = AsyncMock()
            rejected = await manager.create_Changsha_room(
                "conn", "越界", 4, "", 20, 5, False, sub_rule=SUB_RULE, exchange_round_count=bad,
            )
            self.assertFalse(rejected.success)

    async def test_admin_room_and_router_forward_exchange_round_count(self):
        for rounds, expected_ok in ((1, True), (6, True), (99, True), (0, False), (100, False)):
            manager = RoomManager(SimpleNamespace(match_manager=None))
            result = await manager.create_empty_event_room(
                "", "changsha",
                dict(room_name="赛事换六张", sub_rule=SUB_RULE, game_round=4, exchange_round_count=rounds),
                broadcast=False,
            )
            self.assertEqual(result.success, expected_ok, result.message)
            if expected_ok:
                created = next(iter(manager.rooms.values()))
                self.assertEqual(created["exchange_round_count"], rounds)
                self.assertEqual(created["game_round"], circle_for_hand_count(rounds))

        for value in (None, 1, 12, 99):
            server = SimpleNamespace(
                players={},
                create_Changsha_room=AsyncMock(return_value=Response(
                    type="room/create_room_done", success=True, message="created"
                )),
            )
            socket = SimpleNamespace(send_json=AsyncMock())
            message = dict(roomname="路由测试", gameround=4, password="", roundTimerValue=20, stepTimerValue=5, tips=False)
            if value is not None:
                message["exchange_round_count"] = value
            await handle_create_Changsha_room(server, "conn", message, socket)
            self.assertEqual(server.create_Changsha_room.call_args.kwargs["exchange_round_count"], value)

    async def test_broadcast_reconnect_spectator_and_round_progress_report_custom_hands(self):
        sent = []
        server = _dummy_server()
        server.user_id_to_connection = {
            100: SimpleNamespace(websocket=SimpleNamespace(send_json=AsyncMock(side_effect=sent.append))),
        }
        room = {
            "room_id": 100001,
            "room_type": "custom",
            "room_rule": "changsha",
            "sub_rule": SUB_RULE,
            "tips": False,
            "game_round": 4,
            "exchange_round_count": 6,
            "step_timer": 5,
            "round_timer": 20,
            "player_list": [100, 101, 102, 103],
        }
        state = ChangshaGameState(server, room, None, None, "cs-payload")
        state.player_list[0].tag_list.append("offline")
        state.game_server.room_manager = SimpleNamespace(rooms={100001: room})

        payload = _build_game_start_payload_for_viewer(state, 0)
        self.assertEqual(payload["detailed_config"]["exchange_round_count"], 6)

        await state.player_reconnect(100)
        reconnect_game_info = next(
            msg["game_info"] for msg in sent if msg.get("type") == "gamestate/changsha/game_start"
        )
        self.assertEqual(reconnect_game_info["detailed_config"]["exchange_round_count"], 6)

        # build_game_title_data 提前写入 exchange_round_count，确保延迟观战初始标题也含自定义局数。
        from ..public.game_record_manager import build_game_title_data
        self.assertEqual(build_game_title_data(state)["exchange_round_count"], 6)

        # 观战列表总副数显示自定义局数 6（Python 3.14 环境下直接验证 GameStateManager）。
        try:
            from ...gamestate.gamestate_manager import GameStateManager
        except ImportError:
            GameStateManager = None
        if GameStateManager is not None:
            gs_manager = GameStateManager(server)
            gs_manager.gamestate_id_to_game_state["cs-payload"] = state
            spectator_list = gs_manager.get_spectator_list()
            self.assertEqual(len(spectator_list), 1)
            self.assertEqual(spectator_list[0].total_rounds, 6)

        # 牌谱 round_progress 正确识别自定义局数 6 与旧牌谱回退 16。
        custom_record = {
            "game_title": {
                "rule": "changsha",
                "sub_rule": SUB_RULE,
                "max_round": 4,
                "exchange_round_count": 6,
                "p0_uid": 100, "p1_uid": 101, "p2_uid": 102, "p3_uid": 103,
            },
            "game_round": {
                f"round_index_{i}": {"round_index": i, "current_round": i, "action_ticks": [["end"]]}
                for i in range(1, 7)
            },
        }
        progress = round_progress(custom_record, "6h/4")
        self.assertEqual(progress["limit_unit"], "hands")
        self.assertEqual(progress["planned_hands"], 6)
        self.assertEqual(progress["completed_hands"], 6)
        mode = apply_round_progress(custom_record, "6h/4", "custom")
        self.assertEqual(mode, "6h/4")

        legacy_record = {
            "game_title": {
                "rule": "changsha",
                "sub_rule": SUB_RULE,
                "max_round": 4,
                "p0_uid": 100, "p1_uid": 101, "p2_uid": 102, "p3_uid": 103,
            },
            "game_round": {
                f"round_index_{i}": {"round_index": i, "current_round": i, "action_ticks": [["end"]]}
                for i in range(1, 17)
            },
        }
        legacy_progress = round_progress(legacy_record, "4/4")
        self.assertEqual(legacy_progress["limit_unit"], "circles")
        self.assertEqual(legacy_progress["planned_hands"], 16)

    async def test_run_game_loop_stops_after_exact_custom_round_count(self):
        stored = []
        next_statuses = []
        server = _dummy_server()
        server.gamestate_manager = SimpleNamespace(
            is_user_in_active_game=lambda uid: False,
            cleanup_game_state_complete=AsyncMock(),
        )
        db = SimpleNamespace(
            store_changsha_game_record=lambda record, players, room_type, match_type: (
                stored.append((record, room_type, match_type)) or "game3rounds"
            ),
            store_changsha_game_stats=lambda *args, **kwargs: None,
        )
        room = {
            "room_id": "r-loop",
            "room_type": "custom",
            "room_rule": "changsha",
            "sub_rule": SUB_RULE,
            "tips": False,
            "game_round": 4,
            "exchange_round_count": 3,
            "step_timer": 5,
            "round_timer": 20,
            "player_list": [0, 0, 0, 0],
        }
        state = ChangshaGameState(server, room, None, db, "cs-loop-3")
        state.broadcast_game_start = AsyncMock()
        state.broadcast_game_end = AsyncMock()
        state.exchange_six.opening = AsyncMock()

        async def finish_as_draw(first=False):
            state.game_status = "END"
            state.result_dict = {}

        state.exchange_six.hand_action = AsyncMock(side_effect=finish_as_draw)

        async def capture_result(*args, **kwargs):
            next_statuses.append(kwargs.get("next_status"))

        with patch("server.gamestate.game_changsha.ChangshaGameState.broadcast_result", side_effect=capture_result), \
             patch("server.gamestate.game_changsha.ChangshaGameState.liuju_ready_wait_seconds", return_value=0):
            await state.run_game_loop()

        self.assertEqual(len(state.game_record["game_round"]), 3)
        self.assertEqual(next_statuses, ["round_end_by_ready", "round_end_by_ready", "match_end"])
        self.assertEqual(len(stored), 1)
        record, _, match_type = stored[0]
        self.assertEqual(match_type, "3h/4")
        self.assertEqual(record["game_title"]["exchange_round_count"], 3)
        self.assertEqual(round_progress(record, match_type)["planned_hands"], 3)

