"""实时统计、结构初始化和子规则隔离：仅操作独立 PostgreSQL 测试 schema。"""
import os
import uuid
from types import SimpleNamespace

import psycopg2
import pytest
from psycopg2.extras import Json

from server.database.statistics_catalog import RULES, resolve_statistics_identity, resolve_record_statistics_identity
from server.database.statistics_schema import ensure_statistics_schema
from server.database.riichi.record_stats import BASE_KEYS
from server.database.scene_stats import record_game_metrics


def test_catalog_has_one_entry_per_subrule_and_no_free_statistics():
    assert len(RULES) == len({r['key'] for r in RULES}) == len({r['sub_rule'] for r in RULES})
    assert all(r['basic_stats'] == (r['rule'] != 'free') for r in RULES)
    nanchang = {r['sub_rule']: r['fan_stats'] for r in RULES if r['rule'] == 'nanchang'}
    assert nanchang == {'nanchang/mil2026': False, 'nanchang/standard': True, 'nanchang/new': True}
    assert resolve_statistics_identity('nanchang', 'nanchang/new') == ('nanchang', 'nanchang/new')
    doubles = next(r for r in RULES if r['sub_rule'] == 'guangdong/mil2023-doubles')
    assert doubles['basic_stats'] and doubles['fan_key'] == 'guangdong_doubles'
    assert doubles['custom_modes'] == ['2/4', '4/4'] and not doubles['matchmaking']
    captain = next(r for r in RULES if r['sub_rule'] == 'riichi/washizu_doubles')
    assert captain['basic_stats'] and not captain['fan_stats'] and not captain['matchmaking']
    assert resolve_statistics_identity('riichi', captain['sub_rule']) == ('riichi', captain['sub_rule'])
    four_jokers = next(r for r in RULES if r['sub_rule'] == 'guobiao/four_jokers')
    assert four_jokers['fan_stats'] and four_jokers['fan_key'] == 'guobiao'
    assert resolve_statistics_identity('riichi', 'riichi/washizu_realtime') == ('riichi', 'riichi/washizu_realtime')
    realtime = next(r for r in RULES if r['sub_rule'] == 'riichi/washizu_realtime')
    assert realtime['basic_stats'] and not realtime['fan_stats'] and realtime['fan_key'] is None
    assert resolve_statistics_identity('guobiao', 'guobiao/transparent_realtime') == ('guobiao', 'guobiao/transparent_realtime')
    mcr_realtime = next(r for r in RULES if r['sub_rule'] == 'guobiao/transparent_realtime')
    assert mcr_realtime['basic_stats'] and not mcr_realtime['fan_stats'] and mcr_realtime['fan_key'] is None
    fuzhou_entry = next(r for r in RULES if r['sub_rule'] == 'fuzhou/standard')
    assert fuzhou_entry['basic_stats'] and not fuzhou_entry['fan_stats'] and fuzhou_entry['fan_key'] is None
    assert resolve_statistics_identity('fuzhou', 'fuzhou/standard') == ('fuzhou', 'fuzhou/standard')
    sixteen_entry = next(r for r in RULES if r['sub_rule'] == 'guobiao/sixteen')
    assert sixteen_entry['basic_stats'] and sixteen_entry['fan_stats'] and sixteen_entry['fan_key'] == 'guobiao'
    from server.match.rating_rules import QUEUES
    from server.database.statistics_catalog import DEFAULTS
    queue_subrules = {queue.sub_rule or (queue.rule + '/sanma' if queue.player_count == 3 else DEFAULTS[queue.rule])
                     for queue in QUEUES.values()}
    assert {r['sub_rule'] for r in RULES if r['matchmaking']} == queue_subrules
    assert resolve_statistics_identity('hongkong', 'hongkong/new13', {'detailed_config': {'new13_version':'lianhuise'}}) == ('hongkong','hongkong/new13_lianhuise')
    assert resolve_statistics_identity('riichi', None, {}, '1/3') == ('riichi','riichi/sanma')


@pytest.fixture
def db():
    dsn = os.environ.get('SUBRULE_TEST_DATABASE_URL')
    if not dsn:
        pytest.skip('requires local PostgreSQL test connection')
    schema = 'subrule_test_' + uuid.uuid4().hex
    admin = psycopg2.connect(dsn)
    admin.autocommit = True
    with admin.cursor() as cur:
        cur.execute('CREATE SCHEMA ' + schema)
    conn = psycopg2.connect(dsn, options='-c search_path=' + schema)
    model = SimpleNamespace(_get_connection=lambda: conn, _put_connection=lambda _: None)
    def execute(query, args=None):
        with conn.cursor() as cur:
            cur.execute(query, args)
            rows = cur.fetchall() if cur.description else None
        conn.commit()
        return rows
    model.sql = execute
    metric_fields = [k for k in BASE_KEYS if k != 'total_games']
    execute(f"""CREATE TABLE game_player_records(game_id varchar(16),user_id bigint,username text,rule varchar(10),sub_rule varchar(96),
            room_type text,match_tier text,event_id text,match_type text,score int,rank int,original_player_index int,
            title_used int,character_used int,profile_used int,voice_used int,avatar_frame_used int,pt_change int,
            PRIMARY KEY(game_id,user_id));
        CREATE TABLE game_player_metrics(id bigserial PRIMARY KEY,game_id varchar(16),user_id bigint,username text,
            rule varchar(10),sub_rule varchar(32),room_type text,match_tier text,event_id text,game_type text,
            match_type text,score int,rank int,{','.join(k+' int DEFAULT 0' for k in metric_fields)},created_at timestamptz DEFAULT NOW());
        CREATE TABLE scene_daily_stats(id bigserial PRIMARY KEY,stat_date date,room_type text,match_tier text,event_id text,
            rule text,game_type text,{','.join(k+' int DEFAULT 0' for k in BASE_KEYS)},
            UNIQUE(stat_date,room_type,match_tier,event_id,rule,game_type));
        CREATE TABLE scene_tier_fan_daily(stat_date date,match_tier text,rule text,fan_field text,fan_count int,
            PRIMARY KEY(stat_date,match_tier,rule,fan_field));
        CREATE TABLE riichi_player_game_stats(game_id varchar(16),user_id bigint,version int,stats jsonb,PRIMARY KEY(game_id,user_id));
        CREATE TABLE app_meta(meta_key varchar(100) PRIMARY KEY,meta_value text,updated_at timestamp DEFAULT NOW());
        INSERT INTO app_meta(meta_key,meta_value) VALUES('stats_catchup_through','2099-12-31');
        CREATE TABLE guobiao_history_stats(user_id bigint,rule varchar(10),mode text,{','.join(k+' int DEFAULT 0' for k in BASE_KEYS)},PRIMARY KEY(user_id,rule,mode));
        CREATE TABLE guobiao_fan_stats(user_id bigint,rule varchar(10),mode text,pinghe int DEFAULT 0,PRIMARY KEY(user_id,rule,mode));
    """)
    try:
        execute('''CREATE TABLE users(user_id bigint PRIMARY KEY,is_tourist boolean NOT NULL DEFAULT FALSE);
            CREATE TABLE user_settings(user_id bigint PRIMARY KEY REFERENCES users,profile_image_id int DEFAULT 1);
            INSERT INTO users(user_id) VALUES(10000101),(10000102),(10000103),(10000104);''')
        from server.database.inventory import ensure_inventory_tables
        with conn.cursor() as cur:
            ensure_statistics_schema(cur)
            ensure_inventory_tables(cur)
            from server.records.store import ensure_tables as ensure_match_records
            ensure_match_records(cur)
        conn.commit()
        yield model
    finally:
        conn.close()
        with admin.cursor() as cur:
            cur.execute('DROP SCHEMA ' + schema + ' CASCADE')
        admin.close()


def seed(db, sub, suffix='', created='2020-01-01', wins=0):
    rule = sub.split('/')[0]
    gid = 'g' + str(RULES.index(next(r for r in RULES if r['sub_rule'] == sub))) + suffix
    record = {'game_title': {'rule':rule,'sub_rule':sub,'room_type':'custom','p0_uid':10000101}, 'game_round': {'round_index_1': {'seats':[0,1,2] if sub.endswith('/sanma') else [0,1,2,3], 'action_ticks':[['end']]}}}
    if wins:
        record['game_round'] = {'round_index_1': {'seats':[0,1,2,3], 'start_player_index':0,
            'action_ticks': [['reset',0], *([['hu_self',0,8,['平和'],[24,-8,-8,-8]]] * wins), ['end']]}}
    from server.records.format import PAIRED_RULES
    from server.records.store import publish_table
    if sub in PAIRED_RULES:
        record["game_title"].update(duplicate_match_id="test-" + gid, duplicate_table="open")
        record["game_round"]["round_index_1"].update(round_index=1, current_round=1)
    conn = db._get_connection()
    with conn, conn.cursor() as cursor:
        publish_table(cursor, gid, record, [])
        cursor.execute("UPDATE game_record_tables SET created_at=%s WHERE game_id=%s RETURNING replay_id", (created, gid))
        cursor.execute("UPDATE game_replays SET created_at=%s WHERE game_id=%s", (created, cursor.fetchone()[0]))
    db.sql("INSERT INTO game_player_records(game_id,user_id,username,rule,sub_rule,room_type,match_tier,event_id,match_type,score,rank,original_player_index) VALUES(%s,10000101,'test',%s,%s,'custom',NULL,NULL,'1/4',24,1,0)", (gid,rule,sub))
    return gid, record


@pytest.mark.parametrize("subrule", ["hongque/v1.6", "hongque/w-v1.0"])
def test_live_writes_and_retries_do_not_double_count(db, subrule):
    _, record = seed(db,subrule,wins=1)
    player = SimpleNamespace(user_id=10000101,username='test',score=24,original_player_index=0,
                             record_counter=SimpleNamespace(rank_result=1))
    scene = dict(rule='hongque',sub_rule=subrule,room_type='custom',match_type='1/4')
    record_game_metrics(db,'live',record,[player],scene)
    record_game_metrics(db,'live',record,[player],scene)
    assert db.sql("SELECT COUNT(*),SUM(win_count) FROM game_player_metrics WHERE game_id='live'") == [(1,1)]
    assert db.sql("SELECT fan_stats FROM game_player_metrics WHERE game_id='live'") == [({'平和': 1},)]


def test_guangdong_standard_statistics_write_read_and_retry(db):
    from server.database.shared_record_metrics import analyze_shared_record_for_player
    from server.database.subrule_fans import collect_subrule_fans
    standard = "guangdong/standard"
    game_id, record = seed(db, standard)
    record["game_round"]["round_index_1"]["action_ticks"] = [
        ["reset", 0], ["guangdong", "kong_score", [6, -2, -2, -2], "concealed", None, 12],
        ["hu_self", 0, 12, ["GD|kong_flower|8|杠上开花", "GD|concealed|4|门清"], [36, -12, -12, -12], 25],
        ["end"],
    ]
    assert analyze_shared_record_for_player(record, 0)["total_round_score"] == 42
    assert collect_subrule_fans(record, 0, standard) == {"杠上开花": 1, "门清": 1}
    player = SimpleNamespace(user_id=10000101, username="test", score=42, original_player_index=0,
                             record_counter=SimpleNamespace(rank_result=1))
    scene = dict(rule="guangdong", sub_rule=standard, room_type="custom", match_type="1/4")
    record_game_metrics(db, game_id, record, [player], scene)
    record_game_metrics(db, game_id, record, [player], scene)
    assert db.sql("SELECT sub_rule, win_count, total_round_score, fan_stats FROM game_player_metrics WHERE game_id=%s",
                  (game_id,)) == [(standard, 1, 42, {"杠上开花": 1, "门清": 1})]
    assert db.sql("SELECT count(*) FROM game_player_metrics WHERE rule='guangdong' AND sub_rule<>%s",
                  (standard,)) == [(0,)]


def test_regional_records_store_independent_points_and_fans(db):
    player = SimpleNamespace(user_id=10000101, username="test", score=24, original_player_index=0,
                             record_counter=SimpleNamespace(rank_result=1))
    profiles = [
        ("xiangshan/standard", "1/4", "正花", 3, 9),
        ("new_chinese/four_seas", "2/4", "七对", 60, 360),
        ("new_chinese/sanhua", "1/4", "花牌", 3, 9),
    ]
    for index, (sub_rule, match_type, fan, basic_points, income) in enumerate(profiles):
        gid, record = seed(db, sub_rule)
        round_data = record["game_round"]["round_index_1"]
        prior = [["four_seas", "bury", 0, 43, False]] if index == 1 else []
        round_data["action_ticks"] = [["reset", 0], *prior,
            ["hu_self", 0, basic_points, [fan], [income, -income // 3, -income // 3, -income // 3], 27], ["end"]]
        scene = dict(rule=sub_rule.split("/")[0], sub_rule=sub_rule, room_type="custom", match_type=match_type)
        record_game_metrics(db, gid, record, [player], scene)
    assert db.sql("""SELECT sub_rule, win_count, total_win_turn, fan_stats FROM game_player_metrics
                     WHERE sub_rule IN ('xiangshan/standard', 'new_chinese/four_seas')
                     ORDER BY sub_rule""") == [
        ("new_chinese/four_seas", 1, 2, {"七对": 1}),
        ("xiangshan/standard", 1, 1, {"正花": 1}),
    ]


@pytest.mark.parametrize(("sub_rule", "seats"), [("kawuxing/standard", 4), ("kawuxing/three_player", 3)])
def test_kawuxing_publishes_replay_and_statistics(db, sub_rule, seats):
    from server.gamestate.game_kawuxing import KawuxingGameState
    from server.database.taiwan.store_taiwan import store_taiwan_game_record
    from server.gamestate.public.logic_common import assign_strict_final_ranks
    from server.database.player_recent_records import ensure_schema

    conn = db._get_connection()
    with conn, conn.cursor() as cursor:
        ensure_schema(cursor)

    data = dict(KawuxingGameState._default_room_data(), sub_rule=sub_rule,
                player_list=list(range(10000101, 10000101 + seats)))
    state = KawuxingGameState(room_data=data, calculation_service=object())
    state.initialize_round()
    state.player_list[0].hand_tiles = [21,22,23,24,26,27,28,29,31,32,33,45,45,25]
    state.start_round_recording()
    state._apply_kong_payment("angang", 0)
    state.record_self_draw_win(0, 25)
    state.record_visible_action(dict(action="hu_self", player=0, tile=25))
    state.finalize_round_recording()
    state.finalize_game_recording()
    assign_strict_final_ranks(state.player_list)
    game_id = store_taiwan_game_record(db, state.game_record, state.player_list, "custom", f"1/{seats}")
    assert game_id
    assert db.sql("SELECT win_count, total_fan_score, total_round_score, fan_stats FROM game_player_metrics "
                  "WHERE game_id=%s AND user_id=10000101", (game_id,)) == [(1, 2, 4 * (seats - 1), {"卡五星": 1})]
    assert db.sql("SELECT COUNT(*) FROM game_record_tables WHERE game_id=%s", (game_id,)) == [(1,)]


def test_legacy_accumulators_keep_same_mode_variants_separate(db):
    from server.database.legacy_statistics import refresh_legacy_statistics
    player = SimpleNamespace(user_id=10000101, username='test', score=24, original_player_index=0,
                             record_counter=SimpleNamespace(rank_result=1))
    for sub in ('guobiao/standard','guobiao/transparent','guobiao/transparent_realtime','guobiao/xiaolin'):
        gid, record = seed(db,sub,wins=1)
        scene = dict(rule='guobiao',sub_rule=sub,room_type='custom',match_type='1/4')
        record_game_metrics(db,gid,record,[player],scene)
        refresh_legacy_statistics(db,gid,'guobiao')
    assert db.sql('SELECT rule,total_games FROM guobiao_history_stats ORDER BY rule') == [
        ('guobiao/standard',1),('guobiao/transparent',1),('guobiao/transparent_realtime',1),('guobiao/xiaolin',1)]
    assert db.sql('SELECT rule,pinghe FROM guobiao_fan_stats ORDER BY rule') == [
        ('guobiao/standard',1),('guobiao/transparent',1)]
    refresh_legacy_statistics(db,'g1','guobiao')
    refresh_legacy_statistics(db,'g1','guobiao')
    assert db.sql('SELECT SUM(total_games) FROM guobiao_history_stats') == [(4,)]


@pytest.mark.parametrize('title,index,expected', [
    ({'rule': 'guobiao', 'sub_rule': 'guobiao/transparent'}, ('guobiao', 'guobiao/standard', '1/4'), ('guobiao', 'guobiao/transparent')),
    ({'sub_rule': 'hongque/v1.6'}, ('guobiao', 'guobiao/standard', '1/4'), ('hongque', 'hongque/v1.6')),
    ({'rule': 'hongkong', 'sub_rule': 'hongkong/new13', 'detailed_config': {'new13_version': 'lianhuise'}}, ('hongkong', 'hongkong/standard', '1/4'), ('hongkong', 'hongkong/new13_lianhuise')),
    ({'rule': 'zhongyong', 'sub_rule': 'zhongyong/nanque'}, ('guobiao', 'guobiao/standard', '1/4'), ('zhongyong', 'zhongyong/nanque')),
    ({'rule': 'guobiao', 'sub_rule': 'guobiao/unknown'}, ('guobiao', 'guobiao/standard', '1/4'), ('guobiao', 'guobiao/unknown')),
    ({'rule': 'riichi', 'match_type': '1/3'}, ('guobiao', 'guobiao/standard', '1/4'), ('riichi', 'riichi/sanma')),
    ({'rule': 'riichi', 'match_type': '1/3'}, ('riichi', 'riichi/standard', '1/4'), ('riichi', 'riichi/sanma')),
    ({'rule': 'guobiao'}, ('guobiao', 'riichi/standard', '1/4'), ('guobiao', 'guobiao/standard')),
    ({'rule': 'guobiao'}, ('guobiao', 'guobiao/transparent', '1/4'), ('guobiao', 'guobiao/transparent')),
    ({}, ('riichi', None, '1/3'), ('riichi', 'riichi/sanma')),
])
def test_replay_identity_preserves_explicit_subrules_and_legacy_evidence(title, index, expected):
    assert resolve_record_statistics_identity({'game_title': title}, *index) == expected


def test_schema_initialization_is_idempotent_and_preserves_data(db):
    gid, record = seed(db, 'guobiao/transparent', wins=1)
    player = SimpleNamespace(user_id=10000101, username='test', score=24, original_player_index=0,
                             record_counter=SimpleNamespace(rank_result=1))
    record_game_metrics(db, gid, record, [player],
                        dict(rule='guobiao', sub_rule='guobiao/transparent', room_type='custom', match_type='1/4'))
    db.sql("INSERT INTO guobiao_history_stats(user_id,rule,mode,total_games) VALUES(10000999,'guobiao','1/4',99)")
    db.sql("INSERT INTO scene_daily_stats(stat_date,rule,total_games) VALUES('2020-01-01','guobiao',99)")
    db.sql("INSERT INTO scene_tier_fan_daily VALUES('2020-01-01','beginner','guobiao','pinghe',99,'guobiao/standard')")
    tables = ('game_replays', 'game_player_records', 'game_player_metrics', 'scene_daily_stats',
              'scene_tier_fan_daily', 'guobiao_history_stats', 'guobiao_fan_stats', 'app_meta')
    before = {table: db.sql(f'SELECT * FROM {table}') for table in tables}
    for _ in range(2):
        with db._get_connection().cursor() as cur:
            ensure_statistics_schema(cur)
        db._get_connection().commit()
    assert {table: db.sql(f'SELECT * FROM {table}') for table in tables} == before
    assert db.sql("""SELECT table_name,character_maximum_length FROM information_schema.columns
        WHERE table_schema=current_schema() AND (table_name,column_name) IN
        (('game_player_metrics','sub_rule'),('game_player_records','sub_rule'),
         ('guobiao_history_stats','rule'),('guobiao_fan_stats','rule')) ORDER BY table_name""") == [
            ('game_player_metrics',96), ('game_player_records',96),
            ('guobiao_fan_stats',96), ('guobiao_history_stats',96)]
    indexes = {r[0] for r in db.sql("SELECT indexname FROM pg_indexes WHERE schemaname=current_schema()")}
    assert {'game_player_metrics_game_user_key', 'game_player_metrics_subrule_user',
            'scene_daily_subrule_key', 'scene_fan_subrule_key'} <= indexes


def test_legacy_refresh_only_touches_current_players(db):
    from server.database.legacy_statistics import refresh_legacy_statistics
    test_live_writes_and_retries_do_not_double_count(db, "hongque/v1.6")
    db.sql("INSERT INTO guobiao_history_stats(user_id,rule,mode,total_games) VALUES(10000999,'guobiao','1/4',99)")
    refresh_legacy_statistics(db, 'live', 'guobiao')
    assert db.sql("SELECT total_games FROM guobiao_history_stats WHERE user_id=10000999") == [(99,)]


@pytest.mark.parametrize('family,game_id', [('guobiao',None), ('guobiao',''), (None,'game'), ('unknown','game')])
def test_legacy_refresh_requires_explicit_scope(family, game_id):
    from unittest.mock import Mock
    from server.database.legacy_statistics import _refresh_legacy_statistics
    cursor = Mock()
    with pytest.raises(ValueError):
        _refresh_legacy_statistics(cursor, family, game_id)
    cursor.execute.assert_not_called()

def test_long_rules_preserve_existing_rows_during_schema_upgrade(db):
    db.sql("""INSERT INTO game_player_records(game_id,user_id,username,rule,sub_rule,room_type,match_type,score,rank,original_player_index)
              VALUES ('existing',10000101,'test','beijing','beijing/chipengti','custom','1/4',0,1,0)""")
    db.sql('ALTER TABLE game_player_records ALTER COLUMN rule TYPE VARCHAR(10)')
    connection = db._get_connection()
    with connection.cursor() as cursor:
        ensure_statistics_schema(cursor)
        ensure_statistics_schema(cursor)
    connection.commit()
    assert db.sql("SELECT rule,sub_rule FROM game_player_records WHERE game_id='existing'") == [('beijing','beijing/chipengti')]
    db.sql("""INSERT INTO game_player_records(game_id,user_id,username,rule,sub_rule,room_type,match_type,score,rank,original_player_index)
              VALUES ('newgame',10000102,'test','new_chinese','new_chinese/standard','custom','4/4',0,1,0)""")
    assert db.sql("SELECT rule FROM game_player_records WHERE game_id='newgame'") == [('new_chinese',)]
