"""Credit balances and one settlement receipt per ranked game and player."""

import logging

from psycopg2 import Error

logger = logging.getLogger(__name__)

MAX_SCORE = 300
COMPLETION_POINTS = 100
DISCARD_PENALTY = 10


def ensure_tables(cursor):
    cursor.execute("""
        CREATE TABLE IF NOT EXISTS player_reliability_scores (
            user_id BIGINT PRIMARY KEY REFERENCES users(user_id) ON DELETE CASCADE,
            score BIGINT NOT NULL CHECK (score <= 300),
            completed_games BIGINT NOT NULL,
            automatic_discards BIGINT NOT NULL,
            updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
        )
    """)
    cursor.execute("""
        CREATE TABLE IF NOT EXISTS player_reliability_games (
            game_id VARCHAR(16) NOT NULL,
            user_id BIGINT NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
            automatic_discards BIGINT NOT NULL,
            score_delta BIGINT NOT NULL,
            PRIMARY KEY (game_id, user_id)
        )
    """)
    cursor.execute("""
        CREATE INDEX IF NOT EXISTS idx_player_reliability_negative
        ON player_reliability_scores (score, user_id) WHERE score < 0
    """)


def apply_completed_game(cursor, game_id, players):
    """In the replay transaction, roll back just the monitoring write on error."""
    counts = {p.user_id: getattr(p, "involuntary_discards", 0) for p in players if p.user_id > 10}
    if not counts:
        return

    cursor.execute("SAVEPOINT player_reliability")
    try:
        cursor.execute("SELECT current_setting('lock_timeout')")
        previous_timeout = cursor.fetchone()[0]
        cursor.execute("SET LOCAL lock_timeout = '250ms'")
        for user_id, discards in sorted(counts.items()):
            delta = COMPLETION_POINTS - DISCARD_PENALTY * discards
            cursor.execute("""
                WITH receipt AS (
                    INSERT INTO player_reliability_games (game_id, user_id, automatic_discards, score_delta)
                    SELECT %s, user_id, %s, %s
                    FROM users WHERE user_id=%s AND is_tourist IS NOT TRUE
                    ON CONFLICT (game_id, user_id) DO NOTHING
                    RETURNING user_id, automatic_discards, score_delta
                )
                INSERT INTO player_reliability_scores AS balance
                    (user_id, score, completed_games, automatic_discards)
                SELECT user_id, LEAST(%s, %s + score_delta), 1, automatic_discards FROM receipt
                ON CONFLICT (user_id) DO UPDATE SET
                    score=LEAST(%s, balance.score + %s),
                    completed_games=balance.completed_games + 1,
                    automatic_discards=balance.automatic_discards + EXCLUDED.automatic_discards,
                    updated_at=NOW()
            """, (game_id, discards, delta, user_id, MAX_SCORE, MAX_SCORE, MAX_SCORE, delta))
        cursor.execute("SELECT set_config('lock_timeout', %s, true)", (previous_timeout,))
    except Error:
        cursor.execute("ROLLBACK TO SAVEPOINT player_reliability")
        logger.exception("记录掉线信用分失败 game_id=%s", game_id)
    finally:
        cursor.execute("RELEASE SAVEPOINT player_reliability")
