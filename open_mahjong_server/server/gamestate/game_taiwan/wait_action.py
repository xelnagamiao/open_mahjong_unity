"""台湾麻将的并发响应收集与动作分发。"""

import asyncio
from ..public.lifecycle import start_owned_task
import logging
import time
from typing import Dict, Optional, Tuple

from ..public.ask_timing import get_ask_elapsed
from ..public.action_window import claim_result_decided, retain_current_tick_actions, timed_claim_events
from .action_check import HU_ACTIONS, is_forced_ready_win
from .broadcast import broadcast_ready_status


logger = logging.getLogger(__name__)


def _claim_response_limit(game_state, index):
    if getattr(game_state, "game_status", None) not in ("waiting_action_after_cut", "waiting_action_qianggang"):
        return None
    hook = getattr(game_state, "claim_response_limit", None)
    return hook(index) if hook else getattr(game_state, "claim_response_seconds", None)


def _ask_elapsed_for_deadline(game_state, player_index: int, now_wall: float) -> float:
    delivered = getattr(game_state, "_ask_delivered_at", None) or {}
    started_at = delivered.get(player_index)
    if started_at is None:
        started_at = getattr(game_state, "_ask_broadcast_time", None)
    if started_at is None:
        return 0.0
    return max(0.0, now_wall - started_at)


def _build_ask_deadlines(
    game_state,
    allowed,
    grace: float,
    started: float,
) -> Dict[int, float]:
    now_wall = time.time()
    allowance = max(0.0, float(grace))
    deadlines = {}
    for index in allowed:
        elapsed = _ask_elapsed_for_deadline(game_state, index, now_wall)
        remaining = max(0.0, float(game_state.player_list[index].remaining_time))
        budget = remaining + allowance
        response_limit = _claim_response_limit(game_state, index)
        if response_limit is not None:
            budget = min(budget, float(response_limit))
        deadlines[index] = started + max(0.0, budget - elapsed)
    return deadlines


def close_superseded_claims(state, responses, pending, allowed):
    """Remove superseded offers so resolvers cannot treat them as missed claims."""
    if getattr(state, "tactical_call", False):
        return False

    def rank(action, seat, response=None):
        # All ron seats can contribute to multi-win and three-winner resolutions.
        if action in HU_ACTIONS:
            return 3
        if action in ("gang", "peng"):
            # Passing a legal win can put this very claimant in water before the
            # resolver selects a meld. Its pong cannot yet supersede another chow.
            if (response is not None and any(
                    a in HU_ACTIONS and state.result_dict.get(a, {}).get("is_win", True)
                    for a in allowed[seat]) and state.rules.missed_win_blocks_claims):
                return None
            return 2
        if action in ("chi_left", "chi_mid", "chi_right"):
            return 1
        if action in ("pass", "force_pass"):
            return 0
        return None

    if not claim_result_decided(state.game_status, responses, pending, allowed, rank):
        return False
    for seat in pending:
        del allowed[seat]
    return True


async def collect_timed_claims(state, allowed, pending, deadlines, now, receipt_time, close, *,
                               revisable=False, clear_answered=True, check_tick=True,
                               notify=None, wait_for_events=None):
    """Resolve a normal claim at its effective receipt/deadline, even after delayed fan-out."""
    responses, received_at = {}, {}
    state.waiting_players_list = sorted(pending)
    try:
        while pending:
            received = []
            for seat in pending:
                queue = state.action_queues[seat]
                while not queue.empty():
                    data = queue.get_nowait()
                    if not isinstance(data, dict) or data.get("action_type") not in allowed[seat]:
                        continue
                    if check_tick and data.get("_action_tick") not in (None, state.server_action_tick):
                        continue
                    at = receipt_time(seat, data)
                    if at is not None:
                        received.append((at, seat, data))
                state.action_events[seat].clear()

            closed = []
            for at, group in timed_claim_events(pending, received, deadlines, now()):
                for seat, data in group:
                    if seat not in pending:
                        continue
                    if data is not None:
                        responses[seat] = data
                        received_at[seat] = at
                        if revisable:
                            continue
                    close(seat, received_at.get(seat, at))
                    pending.discard(seat)
                    if clear_answered:
                        state.action_dict[seat] = []
                    closed.append((seat, False))
                unanswered = pending.difference(responses)
                if (revisable and not unanswered) or close_superseded_claims(state, responses, unanswered, allowed):
                    for seat in tuple(pending):
                        close(seat, received_at.get(seat, at))
                        state.action_dict[seat] = []
                        closed.append((seat, seat in unanswered))
                    pending.clear()
                    break
            state.waiting_players_list = sorted(pending)
            if notify:
                for seat, superseded in closed:
                    await notify(seat, include_player=superseded)
            if pending:
                tasks = [start_owned_task(state, state.action_events[i].wait()) for i in pending]
                try:
                    timeout = min(1.0, max(0.0, min(deadlines[i] for i in pending) - now()))
                    if wait_for_events is None:
                        await asyncio.wait(tasks, timeout=timeout, return_when=asyncio.FIRST_COMPLETED)
                    else:
                        await wait_for_events(tasks, timeout)
                finally:
                    for task in tasks:
                        task.cancel()
                    await asyncio.gather(*tasks, return_exceptions=True)
    finally:
        state.waiting_players_list = []
    return responses, allowed


async def _collect_responses(game_state) -> Tuple[Dict[int, dict], Dict[int, list]]:
    """并行等待仍可能影响结果的操作，包括所有可胡玩家的选择。"""
    allowed = {
        index: list(actions)
        for index, actions in game_state.action_dict.items()
        if actions
    }
    game_state.waiting_players_list = list(allowed)

    # 广播期间已到达的回复属于本窗口；只过滤旧包并恢复对应事件。
    retain_current_tick_actions(game_state)

    if not allowed:
        return {}, allowed

    started = time.monotonic()
    grace = 0 if game_state.game_status == "waiting_ready" else game_state.step_time
    deadlines = _build_ask_deadlines(game_state, allowed, grace, started)
    pending = set(allowed)
    responses: Dict[int, dict] = {}

    while pending:
        now = time.monotonic()
        expired = [index for index in pending if now >= deadlines[index]]
        for index in expired:
            pending.remove(index)
            if _claim_response_limit(game_state, index) is None:
                game_state.player_list[index].remaining_time = 0
            game_state.action_events[index].clear()
            queue = game_state.action_queues[index]
            while not queue.empty():
                try:
                    queue.get_nowait()
                except asyncio.QueueEmpty:
                    break
        if not pending or close_superseded_claims(game_state, responses, pending, allowed):
            break

        tasks = {
            start_owned_task(game_state, game_state.action_events[index].wait()): index
            for index in pending
        }
        timeout = min(1.0, max(0.0, min(deadlines[index] for index in pending) - now))
        done, unfinished = await asyncio.wait(
            tasks,
            timeout=timeout,
            return_when=asyncio.FIRST_COMPLETED,
        )
        for task in unfinished:
            task.cancel()
        if unfinished:
            await asyncio.gather(*unfinished, return_exceptions=True)

        for task in done:
            index = tasks[task]
            game_state.action_events[index].clear()
            if time.monotonic() >= deadlines[index]:
                pending.discard(index)
                if _claim_response_limit(game_state, index) is None:
                    game_state.player_list[index].remaining_time = 0
                queue = game_state.action_queues[index]
                while not queue.empty():
                    try:
                        queue.get_nowait()
                    except asyncio.QueueEmpty:
                        break
                continue
            data = None
            while True:
                try:
                    candidate = game_state.action_queues[index].get_nowait()
                except asyncio.QueueEmpty:
                    break
                if not isinstance(candidate, dict):
                    logger.warning(
                        "台湾麻将丢弃窗口内格式非法的动作 player=%s candidate=%r",
                        index,
                        candidate,
                    )
                    continue
                action_type = candidate.get("action_type")
                if action_type not in allowed[index]:
                    logger.warning(
                        "台湾麻将丢弃窗口内非法动作 player=%s action=%s allowed=%s",
                        index,
                        action_type,
                        allowed[index],
                    )
                    continue
                data = candidate
                break
            if data is None:
                continue
            responses[index] = dict(data)
            pending.discard(index)
            if game_state.game_status != "waiting_ready" and _claim_response_limit(game_state, index) is None:
                elapsed = get_ask_elapsed(game_state, index)
                if elapsed <= 0:
                    elapsed = time.monotonic() - started
                charged = max(0, int(elapsed) - grace)
                if charged:
                    player = game_state.player_list[index]
                    player.remaining_time = max(0, player.remaining_time - charged)

        # 结算确认按座位即时广播，外层会按原截止时间继续等待其余玩家。
        if game_state.game_status == "waiting_ready" and responses:
            break

    game_state.waiting_players_list = []
    return responses, allowed


async def wait_action(game_state) -> Optional[bool]:
    collector = getattr(game_state, "collect_action_responses", None)
    responses, allowed = await collector() if callable(collector) else await _collect_responses(game_state)

    if game_state.game_status == "waiting_ready":
        for index in responses:
            game_state.action_dict[index] = []
        await broadcast_ready_status(game_state)
        return bool(responses)

    if game_state.game_status == "waiting_buhua_round":
        index = game_state.current_player_index
        data = responses.get(index)
        return bool(data and data.get("action_type") == "buhua")

    if game_state.game_status == "waiting_flower_choice":
        index = game_state.current_player_index
        data = responses.get(index)
        return bool(data and data.get("action_type") == "hu_flower")

    if game_state.game_status == "waiting_hand_action":
        index = game_state.current_player_index
        data = responses.get(index)
        action_type = data.get("action_type") if data else None
        hu_detail = getattr(game_state, "result_dict", {}).get("hu_self")
        if (
            "hu_self" in allowed.get(index, ())
            and (hu_detail is None or hu_detail.get("is_win", True))
            and is_forced_ready_win(game_state, index)
        ):
            # 禁止拒胡窗口即使没有收到回复（断线或超时）也必须落为胡牌。
            action_type = "hu_self"
        had_normal_hu = game_state.has_normal_self_draw(index)

        if action_type != "hu_self" and had_normal_hu:
            if game_state.enter_water(index):
                await game_state.broadcast_refresh_player_tag_list()
        if game_state.player_list[index].pending_eight_flowers and action_type != "hu_self":
            game_state.decline_eight_flowers(index)

        if action_type == "hu_self":
            game_state.accept_self_draw(index)
        elif action_type == "angang":
            await game_state.execute_angang(index, data.get("target_tile"))
        elif action_type == "jiagang":
            await game_state.execute_jiagang(index, data.get("target_tile"))
        elif action_type == "buhua":
            await game_state.execute_buhua(index)
        elif action_type in ("cut", "riichi_cut"):
            await game_state.execute_cut(index, data, declare_ready=action_type == "riichi_cut")
        elif action_type is None:
            if "buhua" in allowed.get(index, ()):
                await game_state.execute_buhua(index)
            else:
                await game_state.execute_timeout_cut(index)
        else:
            logger.error("台湾麻将摸牌阶段收到未知动作: %s", action_type)
        return True

    if game_state.game_status == "waiting_action_after_cut":
        await game_state.resolve_discard_responses(responses, allowed)
        return True

    if game_state.game_status == "waiting_action_qianggang":
        await game_state.resolve_rob_kong_responses(responses, allowed)
        return True

    logger.error("台湾麻将 wait_action 遇到未知状态: %s", game_state.game_status)
    return False
