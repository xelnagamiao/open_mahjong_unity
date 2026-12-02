import asyncio

from test_subrule_statistics import db

from server.database.taiwan.store_taiwan import store_taiwan_game_record
from server.database.player_recent_records import ensure_schema
from server.gamestate.game_nanchang.NanchangGameState import NanchangGameState
from server.gamestate.game_nanchang.state_machine import Phase
from server.gamestate.game_nanchang.test_state import NORMAL
from server.gamestate.game_nanchang.test_tactical import (
    CHOW_OR_WIN, DISCARD, PONG, UNRELATED, discard_window, recheck, socket_action,
)
from server.records.format import restore_source


def test_nanchang_profiles_store_and_rebuild_separately(db):
    with db._get_connection().cursor() as cursor:
        ensure_schema(cursor)
    db._get_connection().commit()
    for sub in ["nanchang/mil2026", "nanchang/standard"]:
        room=NanchangGameState._default_room_data()
        room.update(sub_rule=sub, game_round=4, player_list=list(range(10000101,10000105)))
        s=NanchangGameState(room_data=room,calculation_service=object(),gamestate_id="test-"+sub.split("/")[1])
        s.initialize_round()
        s.indicator=45
        s.machine.transition(Phase.TURN)
        s.start_game_recording()
        s.start_round_recording()
        s.domain_events=[{"action":"test"}]
        s.current_player_index=1
        p=s.player_list[1]
        p.hand_tiles=NORMAL.copy()
        p.has_draw_slot=True
        s.settle_win(1,"self_draw",41)
        s.finalize_round_recording()
        s.finalize_game_recording()
        store_taiwan_game_record(db,s.game_record,s.player_list,"custom","4/4")
        rows=db.sql("SELECT total_fan_score,fan_stats FROM game_player_metrics WHERE user_id=%s AND sub_rule=%s",
                    (p.user_id,sub))
        score=s.round_settlement["score"]
        if sub=="nanchang/standard":
            assert rows==[(score["fan"],{name:1 for name in score["fan_names"]})]
        else:
            assert rows==[(score["points"],None)]
    assert db.sql("SELECT sub_rule,count(*) FROM game_player_records GROUP BY sub_rule ORDER BY sub_rule")==[
        ("nanchang/mil2026",4),("nanchang/standard",4)]


def test_store_actual_chow_pong_ron_revisions_in_both_nanchang_profiles(db):
    async def play(sub_rule):
        def make_game():
            room = NanchangGameState._default_room_data()
            room.update(sub_rule=sub_rule, game_round=4, tactical_call=True,
                        player_list=list(range(10000101, 10000105)))
            game = NanchangGameState(room_data=room, calculation_service=object(), db_manager=db,
                                     gamestate_id="tactical-" + sub_rule.split("/")[1])
            game.initialize_round()
            game.machine.transition(Phase.TURN)
            return game

        game = discard_window(make_game, (CHOW_OR_WIN, PONG, UNRELATED), record=True)
        tick = game.server_action_tick
        assert not await socket_action(game, 1, "chi_left", tick)
        resolving = asyncio.create_task(game.resolve_action_window())
        pong = await recheck(game, resolving, tick, 2, "peng")
        assert not await socket_action(game, 2, "peng", pong["action_tick"])
        ron = await recheck(game, resolving, pong["action_tick"], 1, "hu")
        assert not await socket_action(game, 1, "hu", ron["action_tick"])
        await asyncio.wait_for(resolving, 2)
        game.finalize_round_recording()
        game.finalize_game_recording()
        return game

    # The schema-only fixture provides the same publication adapter as DatabaseManager.
    db.store_nanchang_game_record = store_taiwan_game_record.__get__(db)
    with db._get_connection().cursor() as cursor:
        ensure_schema(cursor)
    db._get_connection().commit()
    for sub_rule in ("nanchang/mil2026", "nanchang/standard"):
        game = asyncio.run(play(sub_rule))
        game_id = game.persist_game_record()
        assert game_id
        [(container,)] = db.sql("SELECT record FROM game_replays WHERE game_id=%s", (game_id,))
        record = restore_source(container["tables"]["main"])
        assert record["game_title"]["sub_rule"] == sub_rule
        assert record["game_title"]["tactical_call"] is True
        ticks = record["game_round"]["round_index_1"]["action_ticks"]
        assert [t for t in ticks if t[0] == "ca"] == [["ca", 1, "cl", DISCARD], ["ca", 2, "p", DISCARD]]
        assert not any(t[0] in ("cl", "p") for t in ticks)
        score = game.round_settlement["score"]
        expected_fans = {name: 1 for name in score["fan_names"]}
        assert expected_fans
        for seat, player in enumerate(game.player_list):
            [(original, rounds, wins, draws, deals_in, melds, value, fans)] = db.sql("""
                SELECT p.original_player_index,m.total_rounds,m.win_count,m.self_draw_count,m.deal_in_count,
                       m.fulu_round_count,m.total_fan_score,m.fan_stats
                FROM game_player_records p JOIN game_player_metrics m USING (game_id,user_id,sub_rule)
                WHERE p.game_id=%s AND p.user_id=%s AND p.sub_rule=%s""", (game_id, player.user_id, sub_rule))
            assert (original, rounds, wins, draws, deals_in, melds) == (
                player.original_player_index, 1, int(seat == 1), 0, int(seat == 0), 0)
            if sub_rule == "nanchang/standard":
                assert value == (score["fan"] if seat == 1 else 0)
                assert fans == (expected_fans if seat == 1 else {})
            else:
                assert value == (score["points"] if seat == 1 else 0) and fans is None
    assert db.sql("""
        SELECT sub_rule, count(DISTINCT game_id), count(DISTINCT user_id), sum(win_count), sum(deal_in_count)
        FROM game_player_metrics GROUP BY sub_rule ORDER BY sub_rule""") == [
        ("nanchang/mil2026", 1, 4, 1, 1), ("nanchang/standard", 1, 4, 1, 1)]
