"""Loopback peer for Unity's SeatStreamTableValidation.RunBatch.

Run from open_mahjong_server with python -m server.gamestate.public.seat_stream_fixture.
Pass its printed address to the Unity editor as --seat-stream-ws.
"""
import argparse
import asyncio
import json
from pathlib import Path
from types import SimpleNamespace

import websockets

from .seat_stream import SeatSocket


GAME = "seat-validation"


def packet(name, **fields):
    return dict(type=f"gamestate/guobiao/{name}", gamestate_id=GAME, success=True, **fields)


def opening():
    players = []
    for seat in range(4):
        players.append(dict(user_id=101 + seat, username=f"Seat {seat}", player_index=seat,
                            original_player_index=seat, hand_tiles_count=14 if seat == 0 else 13,
                            discard_tiles=[], discard_origin_tiles=[], combination_tiles=[], combination_mask=[],
                            huapai_list=[], remaining_time=20, score=0, score_history=[],
                            round_number_history=[], tag_list=[], has_draw_slot=seat == 0))
    players[1]["hand_tiles"] = [11, 12, 13, 21, 22, 23, 24, 31, 32, 34, 35, 41, 43]
    return packet("game_start", game_info=dict(
        gamestate_id=GAME, room_id=1, room_type="custom", room_rule="guobiao", sub_rule="guobiao/standard",
        use_flowers=True, current_round=1, max_round=4, step_time=5, round_time=20, tile_count=91,
        current_player_index=0, dealer_index=0, action_tick=0, players_info=players,
        player_entry_order=[101, 102, 103, 104]))


def question(seat, tick, tiles, **fields):
    return packet("broadcast_hand_action", ask_hand_action_info=dict(
        remaining_time=20, player_index=seat, remain_tiles=tiles, dealer_index=0, action_tick=tick,
        action_list=["cut"] if seat == 1 else [], **fields))


def action(seat, tick, actions, **fields):
    return packet("do_action", do_action_info=dict(action_player=seat, action_list=actions,
                                                  action_tick=tick, **fields))


class Wire:
    def __init__(self, ws):
        self.ws = ws
        self.omit = None

    async def send_json(self, data):
        if self.omit and data.get("table_seq") == self.omit and data["type"].startswith("gamestate/"):
            raise TimeoutError
        await self.ws.send(json.dumps(data, separators=(",", ":")))


async def run_client(ws, *_):
    wire = Wire(ws)
    stream = SeatSocket(wire)
    stream.enabled = True
    player = SimpleNamespace(user_id=102)
    state = SimpleNamespace(gamestate_id=GAME)

    async def restore(uid, *, connection, expected_game_id):
        assert uid == player.user_id and connection is player and expected_game_id == GAME
        await stream.send_json(opening())
        await asyncio.sleep(0.08)
        return True

    async def lose_packet(seq, data):
        wire.omit = seq
        try:
            await stream.send_json(data)
        except TimeoutError:
            pass
        finally:
            wire.omit = None

    manager = SimpleNamespace(get_game_state_by_user_id=lambda uid: state, player_reconnect=restore,
                              game_server=SimpleNamespace(user_id_to_connection={102: player}))
    async for raw in ws:
        req = json.loads(raw)
        kind = req["type"]
        if kind == "verify/start":
            await stream.send_json(opening())
            await stream.send_json(question(2, 1, 91))
            await stream.send_json(action(2, 2, ["buhua", "deal_buhua_tile"], buhua_tile=56, is_mo_buhua=False))
            await stream.send_json(question(0, 3, 90, opening_buhua_complete=True))
        elif kind == "verify/burst":
            for _ in range(25):
                await stream.send_json(dict(type="gamestate/get_spectator_list", success=True, spectator_list=[]))
            await stream.send_json(action(0, 4, ["cut"], cut_tile=41, cut_class=True, cut_tile_index=13))
            await stream.send_json(action(1, 5, ["deal_tile"], deal_tile=26))
            await wire.send_json(json.loads(stream.history[-2][1]))
        elif kind == "verify/gap":
            await lose_packet(7, question(1, 6, 89, deal_tile_type="deal_tile"))
            await stream.send_json(action(1, 7, ["cut"], cut_tile=26, cut_class=True, cut_tile_index=13))
        elif kind == "verify/missing-opening":
            stream.reset(None)
            await lose_packet(1, opening())
            await stream.send_json(dict(type="pong", client_ts=0))
        elif kind == "resync_gamestate":
            await stream.recover(manager, player, req)
        elif kind == "ping":
            await stream.send_json(dict(type="pong", client_ts=req["client_ts"]))


async def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--port-file", type=Path)
    args = parser.parse_args()
    async with websockets.serve(run_client, "127.0.0.1", 0) as server:
        port = server.sockets[0].getsockname()[1]
        print(f"ws://127.0.0.1:{port}", flush=True)
        if args.port_file:
            args.port_file.write_text(str(port), encoding="ascii")
        await asyncio.Future()


if __name__ == "__main__":
    asyncio.run(main())
