"""Private counters for completed ranked games, keyed by the seated player."""


def track_automatic_discard(state, player):
    if getattr(state, "room_type", None) == "match" and player.user_id > 10:
        count = getattr(player, "involuntary_discards", 0)
        player.involuntary_discards = count + 1
