"""Short lived, single-use grants to view a seat on a Minecraft LAN table."""
import hashlib
import hmac
import re
import secrets
import time

TTL = 60
LIMIT = 4096
HEX = re.compile(r"[0-9a-f]{32}")
TOKEN = re.compile(r"[A-Za-z0-9_-]{43}")
tickets = {}


def issue(server, actor, challenge):
    uid = actor.user_id
    if not uid or actor.is_tourist or server.user_id_to_connection.get(uid) is not actor:
        return None
    if not isinstance(challenge, str) or not HEX.fullmatch(challenge):
        return None
    now = time.monotonic()
    for key, (_, expires, owner) in list(tickets.items()):
        if owner is actor or expires <= now:
            del tickets[key]
    if len(tickets) >= LIMIT:
        return None
    token = secrets.token_urlsafe(32)
    tickets[hashlib.sha256(token.encode()).digest()] = (challenge, now + TTL, actor)
    return token


def consume(server, challenge, token):
    if not isinstance(token, str) or not TOKEN.fullmatch(token):
        return False
    if not isinstance(challenge, str) or not HEX.fullmatch(challenge):
        return False
    key = hashlib.sha256(token.encode()).digest()
    entry = tickets.get(key)
    if entry is None or not hmac.compare_digest(entry[0], challenge):
        return False
    _, expires, actor = tickets.pop(key)
    return (expires > time.monotonic() and actor.user_id and not actor.is_tourist
            and server.user_id_to_connection.get(actor.user_id) is actor)
