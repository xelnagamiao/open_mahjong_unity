import asyncio
from unittest.mock import AsyncMock

import pytest

from .test_doubles import CHICKEN, presentation, state
from .test_state import HAND, hand, ticks


@pytest.mark.parametrize("action,tick", [("peng", "p"), ("gang", "g")])
@pytest.mark.parametrize("tactical,reply", [(False, "pass"), (True, "pass"), (True, "hu_first"), (True, "hu_second")])
def test_meld_announcement_and_recheck(action, tick, tactical, reply):
    async def run():
        gs = state(tactical_call=tactical)
        gs.current_player_index = 0
        gs.player_list[0].discard_tiles = [11]
        hand(gs, 1, [11,11,11,12,13,14,15,16,22,23,24,35,35])
        hand(gs, 2, [12,13,14,15,16,22,23,24,36,37,38,41,41])
        hand(gs, 3, [13,13,15,15,17,17,19,21,23,25,27,29,31])
        allowed = gs.check_discard_actions(11)
        assert action in allowed[1] and "hu_first" in allowed[1] and "hu_second" in allowed[2]
        revised = {1: {"action_type": "pass"}, 2: {"action_type": "pass"}}
        responder = 1 if reply == "hu_first" else 2
        revised[responder]["action_type"] = reply
        gs.broadcast_tactical_recheck = AsyncMock()
        gs.collect_action_responses = AsyncMock(return_value=(revised, {}))
        await gs.resolve_discard_responses({1: {"action_type": action}, 2: {"action_type": "pass"}}, allowed)
        assert gs.collect_action_responses.await_count == int(tactical)
        assert not getattr(gs, "_tactical_silent_action", False)
        expected = [(True, False)] if tactical else []
        if reply == "pass":
            expected.append((False, tactical))
        else:
            assert [winner["index"] for winner in gs.pending_winners] == [responder]
            await gs.confirm_wins()
        for conn in gs.game_server.user_id_to_connection.values():
            infos = [p["do_action_info"] for p in conn.websocket.messages
                     if p.get("do_action_info", {}).get("action_list") == [action]]
            assert [(bool(i.get("is_claim")), bool(i.get("silent"))) for i in infos] == expected
            if reply != "pass":
                wins = [p["show_result_info"] for p in conn.websocket.messages if p.get("show_result_info")]
                assert [(w["hepai_player_index"], bool(w.get("silent"))) for w in wins] == [(responder, False)]
        assert [t[0] for t in ticks(gs) if t[0] in ("ca", "p", "g")] == ([tick] if reply == "pass" else ["ca"])
        charges = [{0: -2, 1: 2, 2: 0, 3: 0}] if action == "gang" and reply == "pass" else []
        assert [item["changes"] for item in gs.kong_ledger] == charges
    asyncio.run(run())


@pytest.mark.parametrize("second,expected", [("pass",[1,2]), ("force_pass",[1])])
def test_tactical_equal_priority_wins_and_permanent_pass(second, expected):
    async def run():
        gs=state(tactical_call=True)
        hand(gs,1,CHICKEN)
        hand(gs,2,CHICKEN)
        gs.current_player_index=0
        gs.player_list[0].discard_tiles=[41]
        allowed=gs.check_discard_actions(41)
        for i in (1,2):
            allowed[i].append("force_pass")
        async def recheck(st, **kwargs):
            assert st.action_dict[2]==["hu_second","pass","force_pass"]
            assert kwargs["remaining_time_override"]==5 and kwargs["is_tactical_recheck"]
        gs._broadcast_claim=AsyncMock()
        gs.broadcast_tactical_recheck=recheck
        gs.collect_action_responses=AsyncMock(return_value=({2:{"action_type":"hu_second"}},{}))
        await gs.resolve_discard_responses({1:{"action_type":"hu_first"},2:{"action_type":second}},allowed)
        await gs.confirm_wins()
        assert [i["index"] for i in gs.win_events]==expected
        assert gs.game_status=="deal_card" and gs.player_list[0].discard_origin_tiles==[41]
        assert gs.next_dealer()==1
        assert gs.collect_action_responses.await_count==int(second=="pass")
        if len(expected)==2:
            assert gs.player_list[1].blood_win_multi and gs.player_list[2].blood_win_multi
            p=hand(gs,3,HAND+[45])
            p.last_drawn_tile=45
            gs.current_player_index=3
            gs.accept_self_draw(3)
            await gs.confirm_wins()
            assert gs.game_status=="END" and gs.draw_reason=="three_winners"
    asyncio.run(run())
