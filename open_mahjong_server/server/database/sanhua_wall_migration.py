"""One-time removal of replays recorded with an incorrect first tail supplement."""


def remove_incorrect_sanhua_replays(cursor):
    return _remove_incorrect_replays(cursor, "sanhua_tail_upper_first", ["new_chinese/sanhua"],
                                     "rule_version", ["", "sanhua-2026-11"])


def remove_incorrect_guangdong_replays(cursor):
    return _remove_incorrect_replays(cursor, "guangdong_mil_tail_upper_first",
                                     ["guangdong/mil2023", "guangdong/mil2023-doubles"], "tail_draw_order", [""])


def _claim_migration(cursor, migration):
    # The startup transaction owns both the claim and the deletion. A failed
    # startup rolls both back; concurrent initializers can claim it only once.
    cursor.execute("""
        CREATE TABLE IF NOT EXISTS replay_data_migrations (
            name TEXT PRIMARY KEY, applied_at TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP
        )
    """)
    cursor.execute("""
        INSERT INTO replay_data_migrations(name) VALUES (%s)
        ON CONFLICT DO NOTHING RETURNING name
    """, (migration,))
    return cursor.fetchone() is not None


def _remove_incorrect_replays(cursor, migration, sub_rules, title_key, obsolete_values, supplements=("gd",)):
    if not _claim_migration(cursor, migration):
        return 0

    cursor.execute("""
        DELETE FROM game_replays r
        WHERE r.record #>> '{tables,main,payload,game_title,sub_rule}' = ANY(%s)
          AND COALESCE((r.record #> '{tables,main,payload,game_title}') ->> %s, '') = ANY(%s)
          AND EXISTS (
              SELECT 1
              FROM jsonb_each(r.record #> '{tables,main,payload,game_round}') AS rd(round_id, body)
              WHERE EXISTS (
                  SELECT 1 FROM (
                      SELECT tick->>0 AS action, row_number() OVER (ORDER BY ord) AS draw_number
                      FROM jsonb_array_elements(rd.body->'action_ticks') WITH ORDINALITY AS t(tick, ord)
                      WHERE tick->>0 = ANY(%s)
                  ) draws
                  WHERE action = ANY(%s) AND draw_number < jsonb_array_length(rd.body->'tiles_list')
              )
          )
    """, (sub_rules, title_key, obsolete_values, ["d", *supplements], list(supplements)))
    return cursor.rowcount


def remove_incorrect_regional_replays(cursor):
    from ..game_calculation.hongkong.models import SUPPORTED_PROFILES
    return _remove_incorrect_replays(cursor, "regional_tail_upper_first",
                                     ["fuzhou/standard", "zhongyong/standard", *SUPPORTED_PROFILES],
                                     "tail_draw_order", [""], ("gd", "bd"))


def remove_incorrect_last_tile_replays(cursor):
    from ..gamestate.public.tail_wall import PREVIOUSLY_LAST_TILE
    return _remove_incorrect_replays(cursor, "remaining_rules_tail_upper_first",
                                     [*PREVIOUSLY_LAST_TILE, "taiwan/16"], "tail_draw_order", [""], ("gd", "bd"))


def _incorrect_changchun_round(body):
    from ..game_calculation.changchun.wall import bao_candidates, supplement_position
    from bisect import insort

    size = len(body.get("tiles_list") or [])
    slots = list(range(size))
    used = set()
    indicator = None
    for tick in body.get("action_ticks") or []:
        if tick[0] == "d" and slots:
            slots.pop(0)
        elif tick[0] == "gd" and slots:
            old = -1 if len(slots) % 2 else -2
            if slots[old] != slots[supplement_position(slots, size)]:
                return True
            slots.pop(old)
        elif tick[0] == "cc" and tick[1].get("kind") in {"bao_reveal", "bao_change", "bao_exhausted"}:
            event = tick[1]
            if indicator is not None:
                insort(slots, indicator)
            candidates = dict(bao_candidates(slots, size, used))
            indicator = event.get("slot")
            if indicator is None:
                if candidates:
                    return True
            else:
                position = candidates.get(event.get("dice"))
                if position is None or slots[position] != indicator:
                    return True
                used.add(slots.pop(position))
    return False


def remove_incorrect_changchun_replays(cursor):
    if not _claim_migration(cursor, "changchun_physical_tail"):
        return 0
    last_id = ""
    removed = 0
    while True:
        cursor.execute("""
            SELECT game_id, record #> '{tables,main,payload,game_round}' FROM game_replays
            WHERE game_id > %s
              AND record #>> '{tables,main,payload,game_title,sub_rule}' = 'changchun/mil2024'
              AND record #>> '{tables,main,payload,game_title,tail_draw_order}' IS NULL
            ORDER BY game_id LIMIT 64
        """, (last_id,))
        rows = cursor.fetchall()
        if not rows:
            return removed
        obsolete = [gid for gid, rounds in rows if any(_incorrect_changchun_round(body)
                                                       for body in (rounds or {}).values())]
        if obsolete:
            cursor.execute("DELETE FROM game_replays WHERE game_id = ANY(%s)", (obsolete,))
            removed += cursor.rowcount
        last_id = rows[-1][0]
