def standard_score_changes(player_count, winner, fan, discarder=None):
    """Each opponent pays 8; fan is paid by the discarder or every opponent."""
    changes = [0] * player_count
    for seat in range(player_count):
        if seat == winner:
            continue
        payment = 8 + (fan if discarder is None or seat == discarder else 0)
        changes[seat] -= payment
        changes[winner] += payment
    return changes
