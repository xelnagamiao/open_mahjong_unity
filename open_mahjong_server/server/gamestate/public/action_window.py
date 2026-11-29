"""Publish receive permissions before an ask, then consume the same window."""
import asyncio
from collections.abc import Mapping
from itertools import groupby
from operator import itemgetter

from .ask_timing import begin_ask_round, get_ask_elapsed, note_ask_delivered
from .tactical_claim import init_tactical_round_state


def _seat_items(values):
    return values.items() if isinstance(values, Mapping) else enumerate(values)


def timed_claim_events(pending, received, deadlines, now, *, receipts_validated=False):
    """Group valid receipts and elapsed deadlines in server time order."""
    events = [(at, seat, response) for at, seat, response in received
              if seat in pending and (receipts_validated or at < deadlines[seat])]
    events.extend((deadlines[seat], seat, None) for seat in pending if deadlines[seat] <= now)
    for at, group in groupby(sorted(events, key=itemgetter(0)), key=itemgetter(0)):
        yield at, [(seat, response) for _, seat, response in group]


def collect_clocked_responses(state, responses, deadlines, started, now):
    """Consume acknowledged submissions and timeouts from a single wait-loop wakeup."""
    pending = state.waiting_players_list
    ready = state.game_status == "waiting_ready"
    received = [(state._received_at.pop(i, now), i, state.action_queues[i].get_nowait())
                for i in pending if not state.action_queues[i].empty()]
    for at, events in timed_claim_events(pending, received, deadlines, now, receipts_validated=True):
        for seat, response in events:
            if seat not in pending:
                continue
            if response is None:
                response = state._build_timeout_action(seat)
                if response is None:
                    continue
                if not ready:
                    state.player_list[seat].remaining_time = 0
            else:
                pending.remove(seat)
                state.action_dict[seat] = []
                if not ready:
                    state._consume_time_bank(seat, max(0, at - started))
            responses[seat] = response
            state.action_events[seat].clear()
        if state._maybe_finish_priority_claim(responses):
            break


def collect_delivery_clock_responses(state, responses, deadlines, *, ready=False, timeout_error=None, clocks=None):
    """Consume decisions from windows with individual delivery and receipt clocks."""
    clocks = getattr(state, "_action_clocks", {}) if clocks is None else clocks
    pending = list(state.waiting_players_list)
    now = state._timing_now()
    received = {}
    for seat in pending:
        if not state.action_queues[seat].empty():
            data = state.action_queues[seat].get_nowait()
            at = clocks[seat].received_at if not ready and seat in clocks else None
            received[seat] = (now if at is None else at, seat, data)
        state.action_events[seat].clear()

    ordinary_claim = state.game_status in ("waiting_action_after_cut", "waiting_action_qianggang") and not state.tactical_call
    if ordinary_claim:
        batches = timed_claim_events(pending, received.values(), deadlines, now, receipts_validated=True)
    else:
        events = [(seat, received[seat][2] if seat in received else None)
                  for seat in pending if seat in received or now >= deadlines[seat]]
        batches = [(now, events)]

    for _, events in batches:
        for seat, data in events:
            if seat not in state.waiting_players_list:
                continue
            if data is None:
                data = state._build_timeout_action(seat)
                if data is None:
                    if timeout_error is not None:
                        raise RuntimeError(timeout_error)
                    continue
            else:
                state.waiting_players_list.remove(seat)
                state.action_dict[seat] = []
                if not ready and not getattr(state, "_tactical_recheck_active", False) and seat in clocks:
                    clock = clocks[seat]
                    state.player_list[seat].remaining_time = clock.remaining_bank(received[seat][0])
            responses[seat] = data
        if ordinary_claim and state._maybe_finish_priority_claim(responses):
            break


def claim_result_decided(status, responses, pending, allowed, rank):
    """Only strictly lower discard claims may be skipped. Ties go to the rule's resolver."""
    if status not in ("waiting_action_after_cut", "waiting_action_qianggang") or not pending:
        return False
    best = None
    for seat, response in responses.items():
        action = response["action_type"]
        if action in ("pass", "force_pass"):
            continue
        priority = rank(action, seat, response)
        if priority is not None and (best is None or priority > best):
            best = priority
    if best is None:
        return False
    for seat in pending:
        if "pass" not in allowed[seat]:
            return False
        for action in allowed[seat]:
            priority = rank(action, seat)
            if priority is None or priority >= best:
                return False
    return True


def expire_optional_claims(state, timeout_responses=None):
    """Finish each expired ordinary claim before comparing the remaining priorities."""
    if state.game_status not in ("waiting_action_after_cut", "waiting_action_qianggang"):
        return
    for seat in list(state.waiting_players_list):
        if "pass" not in state.action_dict[seat] or not state.action_queues[seat].empty():
            continue
        player = state.player_list[seat]
        if get_ask_elapsed(state, seat) >= player.remaining_time + state.step_time:
            player.remaining_time = 0
            state.action_dict[seat] = []
            state.waiting_players_list.remove(seat)
            if timeout_responses is not None:
                timeout_responses[seat] = "pass"


def highest_action_decided(state, best, collect=()):
    """Rank the strongest submission against live offers, allowing rule-specific multiple wins."""
    return best is not None and not any(
        action in collect or state.action_priority[action] > state.action_priority[best]
        for seat in state.waiting_players_list for action in state.action_dict[seat]
    )


def retain_current_tick_actions(state):
    """Discard stale replies without losing a current reply or its wake-up."""
    tick = getattr(state, "server_action_tick", None)
    for seat, queue in _seat_items(getattr(state, "action_queues", {})):
        retained = []
        while not queue.empty():
            try:
                data = queue.get_nowait()
            except asyncio.QueueEmpty:
                break
            if isinstance(data, dict) and data.get("_action_tick") in (None, tick):
                retained.append(data)
        for data in retained:
            queue.put_nowait(data)
        event = state.action_events[seat]
        if retained:
            event.set()
        else:
            event.clear()


def prepare_action_window(state, *, new_ask=False, is_tactical_recheck=False,
                          tactical=True):
    """Synchronously open ingress; only a new, unpublished ask may clear queues.

    Call after advancing the tick and before the first await in a broadcaster.
    Calling again in a waiter preserves replies received during broadcasting.
    A tactical recheck keeps the opening snapshot and explicit force-pass state.
    """
    window = (state.game_status, getattr(state, "server_action_tick", None))
    if new_ask:
        for _, queue in _seat_items(getattr(state, "action_queues", {})):
            while not queue.empty():
                try:
                    queue.get_nowait()
                except asyncio.QueueEmpty:
                    break
    else:
        retain_current_tick_actions(state)
    if tactical and not is_tactical_recheck and (
        new_ask or getattr(state, "_prepared_action_window", None) != window
    ):
        init_tactical_round_state(state)
    state._prepared_action_window = window
    open_action_ingress(state)


def open_action_ingress(state):
    """Publish eligibility without replacing a rule's existing window or clock."""
    state._waiting_action_tick = getattr(state, "server_action_tick", None)
    state.waiting_players_list = [seat for seat, actions in state.action_dict.items() if actions]
    for seat, event in _seat_items(getattr(state, "action_events", {})):
        if seat in state.waiting_players_list and not state.action_queues[seat].empty():
            event.set()
        else:
            event.clear()


def start_waiting_clocks(state):
    """Start fallback clocks only for seats without a pending online delivery."""
    pending = getattr(state, "_ask_pending_delivery", {})
    connections = getattr(getattr(state, "game_server", None), "user_id_to_connection", {})
    for seat in state.waiting_players_list:
        if (state.game_status == "waiting_ready" or seat not in pending
                or pending[seat] != getattr(state, "server_action_tick", None)):
            note_ask_delivered(state, seat)
            continue
        player = state.player_list[seat]
        conn = connections.get(player.user_id)
        if player.user_id < 10 or "offline" in player.tag_list or conn is None:
            note_ask_delivered(state, seat)


def prepare_ready_window(state):
    """Ready broadcasts also accept replies immediately and use a fresh clock."""
    if state.game_status != "waiting_ready":
        return
    window = (state.game_status, getattr(state, "server_action_tick", None))
    if getattr(state, "_prepared_action_window", None) != window:
        prepare_action_window(state, new_ask=True, tactical=False)
        begin_ask_round(state)
    else:
        open_action_ingress(state)
