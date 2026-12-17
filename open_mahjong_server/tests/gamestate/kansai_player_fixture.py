"""Loopback server for the development player's KansaiPlayerValidation.

Run with python -m tests.gamestate.kansai_player_fixture OUTPUT [--gold] in
open_mahjong_server, then launch the player with --verify-kansai OUTPUT
and the same optional --gold. Use a separate output directory per run.
"""
import argparse
import asyncio
import json
from pathlib import Path
import random
import time
from types import SimpleNamespace
from unittest.mock import AsyncMock, patch

import websockets

from server.game_calculation.riichi.kansai import RULE as SUB_RULE, make_tiles
from server.gamestate.game_riichi.RiichiGameState import RiichiGameState
from server.gamestate.game_riichi.test_double_riichi import make_game
from server.room.room_manager import RoomManager
from server.gamestate.gamestate_router import handle_gamestate_message
from server.gamestate.public.game_record_manager import (
    capture_player_entry_order, end_game_record, init_game_record, init_game_round,
)
from server.room.room_router import handle_room_message
from server.records.format import build_match

USER = 10000101
ROOM = "478236"
BLUE = {"kansai_color": "blue", "kansai_tile": 33}
GOLD = {"kansai_color": "gold", "kansai_tile": 36}


async def main(output, gold):
    output.mkdir(parents=True, exist_ok=True)
    hand = [21, 22, 23, 24, 205, 26, 32, 33 if gold else 7033, 34, 8036 if gold else 36, 37, 43, 43]

    def save(name, value):
        (output / name).write_text(json.dumps(value, ensure_ascii=False, default=str, indent=2), encoding="utf-8")

    done = asyncio.Event()
    errors = []

    async def play(socket):
        game = None
        task = None

        async def send_json(packet):
            print("sent",packet["type"],packet.get("message"),flush=True)
            await socket.send(json.dumps(packet, ensure_ascii=False, default=str))

        transport = SimpleNamespace(send_json=send_json)
        conn = SimpleNamespace(user_id=USER, username="关西验证", current_room_id=None, websocket=transport)
        server = SimpleNamespace(players={"player": conn}, user_id_to_connection={USER: conn},
            db_manager=SimpleNamespace(get_user_settings=lambda uid: {"username": "关西验证"}))
        manager = RoomManager(server)
        manager._reject_room_entry_conflicts = lambda *a:None
        manager._generate_room_id = lambda: ROOM
        manager._broadcast_room_info = AsyncMock()
        server.create_Riichi_room = manager.create_Riichi_room
        server.room_manager = manager
        server.gamestate_manager = SimpleNamespace(get_game_state_by_gamestate_id=lambda gid: game, is_user_in_active_game=lambda uid:False, get_game_state_by_user_id=lambda uid:game)

        def rig(game):
            stock = make_tiles(game.detailed_config)
            for t in hand + [44, 38, 11]:
                stock.remove(t)
            random.Random(17).shuffle(stock)
            game.player_list[0].hand_tiles = hand.copy()
            for p in game.player_list[1:]:
                p.hand_tiles, stock = stock[:13], stock[13:]
            game.tiles_list = [44] + stock[:-8] + [11] + stock[-8:] + [38]
            game.kansai_dice = [3, 4]
            game.rinshan_count = 0
            game.dead_wall_count = 10
            game.dora_indicators = [11]
            game.ura_dora_indicators = [game.tiles_list[-9]]
            game.kan_dora_indicators = []
            game.ura_kan_dora_indicators = []

        async def finish(*args, **kwargs):
            end_game_record(game)
            players = [dict(user_id=p.user_id, username=p.username, score=p.score,
                rank=i+1, original_player_index=p.original_player_index)
                for i,p in enumerate(game.player_list)]
            replay = dict(game_id=ROOM, rule="riichi", sub_rule=SUB_RULE, match_type="2/3",
                          players=players, record=game.game_record)
            replay["record"] = build_match({"main": replay})
            rd = game.game_record["game_round"]["round_index_1"]
            save("replay.json", dict(replay=replay, last_node=len(rd["action_ticks"]) - 1))
            win=next(t for t in rd['action_ticks'] if t[0]=='hu_riichi')
            save("server-result.json", dict(win=win,scores=[p.score for p in game.player_list], sub_rule=game.sub_rule))
            assert win[1] == 0 and win[3:5] == [5,30]
            assert win[6] == [10000, -5000, -5000]
            assert win[15] == ([6, -3, -3] if gold else [4, -2, -2])
            assert ("金宝牌*1" if gold else "蓝宝牌*1") in win[5]
            await done.wait()

        async def run():
            try:
                prefix='server.gamestate.game_riichi.RiichiGameState.'
                with patch(prefix+'init_riichi_tiles',rig),patch(prefix+'run_synced_hu_ready_phase',finish),patch(
                        'server.gamestate.game_riichi.doubles.shuffle_players',lambda *a:None),patch(prefix+'vote_checkpoint',new=AsyncMock()):
                    await game.game_loop_riichi()
            except Exception as exc:
                errors.append(exc)
                done.set()
                raise

        try:
            async for raw in socket:
                request = json.loads(raw)
                kind = request["type"]
                print(kind,flush=True)
                if kind == "ping":
                    await send_json(dict(type="pong", success=True, client_ts=request.get("client_ts", 0),
                                         server_ts=int(time.time() * 1000)))
                elif kind == "room/create_Riichi_room":
                    await handle_room_message(server, "player", request, transport)
                    assert manager.rooms[ROOM]["sub_rule"] == SUB_RULE
                    assert request["detailed_config"] == (GOLD if gold else BLUE)
                    assert request["tips"]
                    save("room.json", request)
                elif kind == "qa/start":
                    room = manager.rooms[ROOM]
                    room["player_list"].extend([0, 0])
                    game=RiichiGameState(server,room,make_game(0)[0].calculation_service,None,ROOM)
                    task = asyncio.create_task(run())
                elif kind in ("gamestate/riichi/send_action","gamestate/GB/send_action"):
                    await handle_gamestate_message(server, "player", request, transport)
                    save("winning-action.json", request)
                elif kind == "qa/done":
                    done.set()
                    return
        except websockets.exceptions.ConnectionClosed:
            if done.is_set():
                return
            raise
        except Exception as exc:
            errors.append(exc)
            done.set()
            raise
        finally:
            if task and not task.done():
                task.cancel()
            if task:
                await asyncio.gather(task, return_exceptions=True)

    async with websockets.serve(play, "127.0.0.1", 0) as ws:
        (output / "endpoint.txt").write_text(f"ws://127.0.0.1:{ws.sockets[0].getsockname()[1]}", encoding="utf-8")
        await asyncio.wait_for(done.wait(), 150)
    if errors:
        raise errors[0]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--gold", action="store_true")
    args = parser.parse_args()
    asyncio.run(main(args.output.resolve(), args.gold))
