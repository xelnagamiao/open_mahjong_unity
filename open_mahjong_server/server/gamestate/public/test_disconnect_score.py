import asyncio
from types import SimpleNamespace

from .ai.get_action import get_ai_action
from .hand_action_notify import apply_player_cut


def test_only_executed_server_takeover_counts_and_custom_play_is_excluded():
    async def exercise():
        player = SimpleNamespace(user_id=101, hand_tiles=[11, 12, 13, 14], has_draw_slot=True, tag_list=["offline"])
        state = SimpleNamespace(
            room_type="match", game_status="waiting_hand_action", current_player_index=0,
            waiting_players_list=[0], action_dict={0: ["cut"]}, player_list=[player],
            action_queues={0: asyncio.Queue()}, action_events={0: asyncio.Event()},
        )
        await get_ai_action(state, 0, "cut", True, 14, 3, None)
        queued = state.action_queues[0].get_nowait()
        assert not hasattr(player, "involuntary_discards")
        player.tag_list.clear()
        assert await apply_player_cut(state, 0, queued) == (14, True, 3)
        assert player.involuntary_discards == 1
        assert await apply_player_cut(state, 0, {"TileId": 13, "cutClass": False}) == (13, False, None)
        assert player.involuntary_discards == 1

        state.room_type = "custom"
        await get_ai_action(state, 0, "cut", False, 12, 1, None)
        queued = state.action_queues[0].get_nowait()
        assert await apply_player_cut(state, 0, queued) == (12, False, 1)
        assert player.involuntary_discards == 1

    asyncio.run(exercise())
