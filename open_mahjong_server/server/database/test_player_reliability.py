import os
from types import SimpleNamespace
from uuid import uuid4

import psycopg2
import pytest

from .player_reliability import apply_completed_game, ensure_tables


@pytest.fixture
def cursor():
    dsn = os.environ.get("RATING_TEST_DATABASE_URL")
    if not dsn:
        pytest.skip("requires isolated PostgreSQL test connection")
    connection = psycopg2.connect(dsn)
    try:
        with connection.cursor() as cursor:
            schema = "disconnect_test_" + uuid4().hex
            cursor.execute(f"CREATE SCHEMA {schema}")
            cursor.execute(f"SET LOCAL search_path TO {schema}")
            cursor.execute("CREATE TABLE users (user_id BIGINT PRIMARY KEY, is_tourist BOOLEAN)")
            cursor.execute("INSERT INTO users VALUES (101, false), (102, true), (103, false)")
            ensure_tables(cursor)
            ensure_tables(cursor)
            yield cursor
    finally:
        connection.rollback()
        connection.close()


def settle(cursor, game_id, discards):
    players = [SimpleNamespace(user_id=uid, involuntary_discards=discards) for uid in (101, 102, 999, 1)]
    apply_completed_game(cursor, game_id, players)


def balance(cursor):
    cursor.execute("SELECT user_id, score, completed_games, automatic_discards FROM player_reliability_scores")
    return cursor.fetchall()


def test_initial_score_cap_idempotency_and_no_lower_limit(cursor):
    settle(cursor, "a", 0)
    settle(cursor, "a", 70)
    assert balance(cursor) == [(101, 300, 1, 0)]
    settle(cursor, "b", 20)
    assert balance(cursor) == [(101, 200, 2, 20)]
    settle(cursor, "c", 30)
    assert balance(cursor) == [(101, 0, 3, 50)]
    settle(cursor, "d", 60)
    assert balance(cursor) == [(101, -500, 4, 110)]
    settle(cursor, "e", 0)
    assert balance(cursor) == [(101, -400, 5, 110)]
    cursor.execute("SELECT automatic_discards, score_delta FROM player_reliability_games WHERE game_id='b'")
    assert cursor.fetchone() == (20, -100)


def test_monitoring_error_preserves_surrounding_transaction_and_can_retry(cursor):
    cursor.execute("ALTER TABLE player_reliability_scores ADD CHECK (score >= 0)")
    cursor.execute("SET LOCAL lock_timeout = '5s'")
    settle(cursor, "a", 50)
    assert balance(cursor) == []
    cursor.execute("SHOW lock_timeout")
    assert cursor.fetchone() == ("5s",)
    cursor.execute("SELECT COUNT(*) FROM users")
    assert cursor.fetchone() == (3,)
    cursor.execute("SELECT COUNT(*) FROM player_reliability_games")
    assert cursor.fetchone() == (0,)
    settle(cursor, "a", 0)
    assert balance(cursor) == [(101, 300, 1, 0)]
