import unittest
import uuid
from types import SimpleNamespace as NS
from unittest.mock import AsyncMock

from server.friend.friend_manager import FriendManager
from server.friend.minecraft_relay import dispatch


class LocalSeatSharing(unittest.IsolatedAsyncioTestCase):
    def setUp(self):
        self.actor = NS(user_id=101,username="Owner",is_tourist=False,
                        version_declaration="Salasasa for Minecraft (test)",websocket=NS(send_json=AsyncMock()))
        self.viewer = NS(user_id=201,username="Friend",websocket=NS(send_json=AsyncMock()))
        self.server = NS(user_id_to_connection={101:self.actor,201:self.viewer},
                         db_manager=NS(are_mutual_friends=lambda a,b: (a,b)==(201,101)),
                         match_manager=NS(blocks_spectator=lambda uid:False),
                         gamestate_manager=NS(gamestate_id_to_game_state={},is_user_in_active_game=lambda uid:False,
                            get_game_state_by_user_id=lambda uid:None,get_game_state_by_gamestate_id=lambda gid:None))
        self.manager = self.server.friend_manager = FriendManager(self.server)
        self.gid = str(uuid.uuid4())

    async def send(self,op,**kw):
        return await dispatch(self.server,self.actor,dict(op=op,source=self.gid,**kw))

    def snapshot(self):
        rows = [dict(user_id=101+i,username=str(i),hand_tiles_count=13,hand_tiles=[11+i]*13,
            discard_tiles=[],combination_tiles=[],huapai_list=[],remaining_time=30,
            player_index=i,original_player_index=i,score=0) for i in range(4)]
        return dict(type="gamestate/guobiao/game_start",success=True,message="",game_info=dict(
            room_id=1,gamestate_id=self.gid,tips=True,current_player_index=2,action_tick=1,max_round=4,
            tile_count=70,current_round=1,step_time=5,round_time=30,room_type="custom",room_rule="guobiao",
            sub_rule="guobiao/standard",view_player_index=2,players_info=rows))

    def delivered(self):
        return [a.args[0] for a in self.viewer.websocket.send_json.await_args_list]

    async def test_two_step_consent_snapshot_deltas_exit(self):
        self.assertTrue((await self.send("open"))["success"])
        self.assertEqual(self.manager._compute_state(101)["state"],"online")
        self.assertIsNone(await self.send("frame",packet=self.snapshot()))
        self.assertEqual(self.manager._compute_state(101)["state"],"in_game")
        req = await self.manager.request_realtime(201,"Friend",101)
        self.assertTrue(req.success)
        self.assertFalse(self.delivered())
        accepted=await self.manager.respond_request(101,req.realtime_request_id,True)
        self.assertTrue(accepted.success)
        self.assertIn("friend/realtime_started",[p["type"] for p in self.delivered()])
        delta=dict(type="gamestate/riichi/update_dora",success=True,message="",dora_indicators=[26])
        await self.send("frame",packet=delta)
        self.assertNotIn(delta["type"],[p["type"] for p in self.delivered()])
        await self.send("frame",packet=self.snapshot())
        payload=self.delivered()[-1]["game_info"]
        self.assertNotEqual(payload["gamestate_id"],self.gid)
        self.assertEqual([row.get("hand_tiles") for row in payload["players_info"]],[None,None,[13]*13,None])
        self.assertEqual(payload["players_info"][2]["user_id"],101)
        await self.send("frame",packet=delta)
        self.assertEqual(self.delivered()[-1]["dora_indicators"],[26])
        await self.manager.exit_realtime(201)
        n=len(self.delivered()); await self.send("frame",packet=delta)
        self.assertEqual(n,len(self.delivered()))

    async def test_refuse_cleanup_and_forged_issuer(self):
        await self.send("open");await self.send("frame",packet=self.snapshot())
        self.assertFalse((await self.manager.request_realtime(202,"Stranger",101)).success)
        req=await self.manager.request_realtime(201,"Friend",101)
        self.assertTrue((await self.manager.respond_request(101,req.realtime_request_id,False)).success)
        self.assertEqual(self.manager.minecraft_relays[101].realtime_spectators,[])
        impostor=NS(**vars(self.actor))
        self.assertFalse((await dispatch(self.server,impostor,dict(op="close",source=self.gid)))["success"])
        await self.manager.on_player_disconnect(101)
        self.assertFalse(self.manager.minecraft_relays)

    async def test_rule_and_identity_scope(self):
        await self.send("open")
        invalid=self.snapshot();invalid["game_info"]["sub_rule"]="sichuan/doubles_duplicate"
        self.assertFalse((await self.send("frame",packet=invalid))["success"])
        self.assertFalse(self.manager.minecraft_relays)
        await self.send("open");await self.send("frame",packet=self.snapshot())
        other=self.snapshot();other["game_info"]["view_player_index"]=1
        self.assertFalse((await self.send("frame",packet=other))["success"])
        self.assertFalse(self.manager.minecraft_relays)
