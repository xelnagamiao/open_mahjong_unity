"""Allowlisted, seat-ordered Minecraft world view. Never serialize a player's private packet."""
from __future__ import annotations

RULES = frozenset(("guobiao", "riichi", "sichuan", "qingque", "hongque", "classical",
                   "zhongyong", "hongzhong", "nanchang", "beijing", "shanghai", "wuhan"))


def hand_key(game):
    # A riichi repeat can keep current_round unchanged.
    return (game.current_round, getattr(game, "round_index", 0), getattr(game, "honba", 0))


def public_melds(player):
    result = []
    for group in getattr(player, "combination_mask", ()) or ():
        if len(group) not in (4, 6, 8) or not all(type(i) is int for i in group):
            continue
        # Face-down tiles must be redacted before crossing the platform boundary.
        result.append([0 if i % 2 and group[i - 1] == 2 else tile for i, tile in enumerate(group)])
    return result


def rainbow(player):
    from ..gamestate.game_hongque.record import code_to_id, codes_to_ids
    groups = []
    for meld in player.melds:
        claimed = meld.get("claimed_tile")
        group = []
        for code in meld["tiles"]:
            taken = code == claimed
            group.extend([int(taken), code_to_id(code)])
            if taken:
                claimed = None
        groups.append(group)
    return codes_to_ids(player.discards), groups


def roster(display, game):
    if game is None:
        return []
    players = game.player_list
    if len(players) not in (3, 4) or display.rule(game) not in RULES:
        return []
    if display.personal and not any(p.user_id == display.uid for p in players):
        return []
    return players


def public_board(display, game, players):
    rule = display.rule(game)
    rows, actions, bots = [], [], []
    room_seats = [] if display.personal else display.seats()
    retired = {w["winner"]: w for w in getattr(game, "deferred_hu_settlements", ()) or ()
               if rule == "sichuan" and not getattr(game, "is_xueliu", False)}
    for i, player in enumerate(players):
        uid = player.user_id
        bot = uid <= 10
        bots.append(uid if bot else -1)
        actions.append(display.hand_status(game, i, uid))
        nickname = "".join(c for c in str(getattr(player, "username", "")) if c.isprintable() and c != "§")[:24]
        row = dict(player_index=i, username=nickname or f"Player {i + 1}", bot=uid if bot else -1,
                   score=player.score if hasattr(player, "score") else 0,
                   discard_tiles=list(getattr(player, "discard_tiles", ()) or ()),
                   discard_riichi_flags=list(getattr(player, "discard_riichi_flags", ()) or ()),
                   riichi_accepted=bool(getattr(player, "riichi_paid_this_round", False)),
                   combination_mask=public_melds(player),
                   huapai_list=list(getattr(player, "huapai_list", ()) or ()),
                   is_hu=bool(getattr(player, "is_hu", False)))
        if not bot and uid in room_seats:
            row["slot"] = display.original_slots.get(uid, -1)
        if rule == "hongque" and hasattr(player, "discards"):
            row["discard_tiles"], row["combination_mask"] = rainbow(player)
        if rule == "sichuan" and game.game_status != "waiting_dingque":
            row["dingque_suit"] = getattr(player, "dingque_suit", 0) or 0
        count = len(player.hand_tiles)
        if i in retired:
            win = retired[i]
            count = max(0, count - 1)
            row.update(blood_hu_zimo=bool(win["is_zimo"]), blood_hu_tile=0 if win["is_zimo"] else win["hepai_tile"])
        row["hand_count"] = count
        row["has_draw_slot"] = bool(getattr(player, "has_draw_slot", count % 3 == 2)) and i not in retired
        entry = display.revealed.get(i)
        if entry and entry.uid == uid:
            row["hand_tiles"] = list(player.hand_tiles[:count] if entry.live else entry.hand[:count])
        rows.append(row)
    wall = len(getattr(game, "wall" if rule == "hongque" else "tiles_list", ()) or ())
    remaining = max(0, wall - (getattr(game, "dead_wall_count", 0) or 0))
    if rule == "wuhan" and hasattr(game, "playable_wall_count"):
        remaining = game.playable_wall_count()
    result = dict(gamestate_id=str(game.gamestate_id), room_rule=rule,
                  sub_rule=str(getattr(game, "sub_rule", "") or ""), current_round=game.current_round,
                  hand_serial=getattr(game, "round_index", 0) or game.current_round,
                  current_player_index=getattr(game, "current_player_index", 0) or 0,
                  dealer_index=getattr(game, "dealer_index", 0) or 0, tile_count=remaining,
                  wall_count=wall, players_info=rows, hands=actions, bots=bots)
    if rule == "riichi":
        result.update(honba=getattr(game, "honba", 0), riichi_sticks=getattr(game, "riichi_sticks", 0),
                      dora_indicators=list(getattr(game, "dora_indicators", ()) or ()),
                      kan_dora_indicators=list(getattr(game, "kan_dora_indicators", ()) or ()),
                      replacement_draws=getattr(game, "rinshan_count", 0))
    if display.personal:
        result["owner_index"] = next(i for i, p in enumerate(players) if p.user_id == display.uid)
    return result
