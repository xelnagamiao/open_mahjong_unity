import asyncio
from types import SimpleNamespace as NS
from .test_minecraft_display import personal_fixture
from .minecraft_table import TableRegistry

async def exercise_live_board():
    view, owner, first, state = personal_fixture()
    view.server.gamestate_manager.user_id_to_game_state[11]=state
    owner.user_id = 11
    guest=view.server.user_id_to_connection[12]
    guest.user_id=12
    registry=TableRegistry(view.server)
    registry.displays["test"]=view
    view.server.players={"owner":owner,"guest":guest}
    f,t=asyncio.Queue(),asyncio.Queue()
    task=asyncio.create_task(view.stream(NS(receive_json=f.get,send_json=t.put),with_status=True,board=True))
    async def packet(kind):
        while True:
            p=await asyncio.wait_for(t.get(),2)
            if p["type"]==kind:return p.get("projection",p)
    first.combination_mask=[[2,11,0,11,0,11,2,11]]
    first.discard_tiles=[12]
    state.honba=0
    try:
        start=await packet("table_snapshot")
        assert start["owner_index"]==0
        assert all("hand_tiles" not in p for p in start["players_info"])
        assert start["players_info"][0]["combination_mask"]==[[2,0,0,11,0,11,2,0]]
        await f.put(dict(type="request",game="stale",hand_serial=1,seat=0))
        assert "message" in await packet("notice")
        await f.put(dict(type="request",game=state.gamestate_id,hand_serial=1,seat=0))
        await packet("table_event")
        msg=guest.websocket.send_json.await_args
        assert not msg
        nonce=owner.websocket.send_json.await_args.args[0]["request_id"]
        assert registry.respond_display("owner",dict(accept=True,live=True,request_id=nonce))
        assert (await packet("table_event"))["players_info"][0]["hand_tiles"]==first.hand_tiles
        first.hand_tiles.append(34)
        assert (await packet("table_event"))["players_info"][0]["hand_tiles"][-1]==34
        state.honba=1
        assert (await packet("table_snapshot"))["players_info"][0]["hand_tiles"][-1]==34
        state.game_status="END"
        await packet("table_end")
        state.player_list.reverse()
        state.current_round+=1
        state.game_status="waiting_hand_action"
        moved=await packet("table_snapshot")
        assert moved["owner_index"]==2 and "hand_tiles" not in moved["players_info"][0]
        assert moved["players_info"][2]["hand_tiles"][-1]==34
        other=view.volunteer(guest,state.gamestate_id)
        assert other
        assert (await packet("table_event"))["hands"]==["none","shown","shown"]
        assert registry.respond_display("owner",dict(revoke=True,request_id=nonce))
        assert (await packet("table_event"))["hands"]==["none","shown","ask"]
        state.game_status="match_end"
        await packet("table_end")
        assert not view.revealed
        assert guest.websocket.send_json.await_args.args[0]["type"]=="room/minecraft_reveal_end"
    finally:
        task.cancel()
        await asyncio.gather(task,return_exceptions=True)


def test_live_board_tracks_consent_across_draws_honba_and_seat_changes():
    asyncio.run(exercise_live_board())
