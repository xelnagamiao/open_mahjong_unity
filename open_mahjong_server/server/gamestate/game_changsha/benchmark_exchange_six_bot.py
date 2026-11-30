"""固定牌序对照换六张策略。运行：python -m server.gamestate.game_changsha.benchmark_exchange_six_bot。"""
import argparse
import asyncio
from concurrent.futures import ProcessPoolExecutor
from contextlib import ExitStack
import json
import logging
from pathlib import Path
import random
from statistics import mean, pstdev
from time import perf_counter, process_time
from types import SimpleNamespace
from unittest.mock import patch

from .ChangshaGameState import ChangshaGameState
from .exchange_six import EXCHANGE_CHOICE_PHASES, NO_EXCHANGE_ACTION, REPEAT_EXCHANGE_ACTION
from .exchange_six_config import SUB_RULE
from ..public.ai import bot_executor
from ..public.ai.pacing import configure_bot_pacing


async def play_round(seed, seat, mode, exchange_rounds, *, live_executor=False):
    order = list(range(4))
    random.Random(seed).shuffle(order)
    ids = [2] * 4
    if mode != "old":
        ids[order[seat]] = 3

    async def finish(**kwargs):
        pass

    game_server = SimpleNamespace(user_id_to_connection={}, players={},
        gamestate_manager=SimpleNamespace(cleanup_game_state_complete=finish))
    database = SimpleNamespace(store_changsha_game_record=lambda *args: None)
    config = {"player_list": ids, "round_timer": 300, "step_timer": 5, "room_id": "benchmark",
              "tips": False, "game_round": 0.25, "room_rule": "changsha", "room_type": "custom",
              "sub_rule": SUB_RULE, "allow_spectator": False, "claim_protection": False,
              "bot_speed": "instant", "random_seed": seed,
              "first_exchange_wait_seconds": 0 if exchange_rounds else 2}
    game = ChangshaGameState(game_server, config, None, database, f"benchmark-{seed}-{seat}")
    configure_bot_pacing(game, config)
    flow = game.exchange_six
    original = flow.bot_action
    game.broadcast_game_start = game.broadcast_game_end = finish
    flow.wait_for_kong_display = flow.show_deal_dice = finish
    timings = {"exchange": [], "decision": []}
    waits_after_cut = [0] * 4
    rejected = 0
    fallbacks = 0
    original_submit = flow.submit
    original_broadcast = flow.broadcast

    async def submit(*args, **kwargs):
        nonlocal rejected
        result = await original_submit(*args, **kwargs)
        rejected += not result
        return result

    async def broadcast():
        await original_broadcast()
        if flow.phase in EXCHANGE_CHOICE_PHASES and flow.exchange_choice is None:
            repeat = flow.phase == "exchange_repeat_choice"
            action = REPEAT_EXCHANGE_ACTION if repeat and exchange_rounds == 2 else NO_EXCHANGE_ACTION
            if repeat or not exchange_rounds:
                await original_submit(0, action, action_tick=game.server_action_tick)

    async def present(seconds):
        await broadcast()

    async def timed_bot(index, default):
        nonlocal fallbacks
        player = game.player_list[index]
        new = player.user_id == 3
        exchange = flow.phase == "exchange"
        if new and ((mode == "exchange" and not exchange) or (mode == "play" and exchange)):
            player.user_id = 2
        started = perf_counter()
        def measured_default(default_index):
            nonlocal fallbacks
            offered = game.action_dict[default_index]
            if player.user_id == 3 and (exchange or len(offered) > 1 or offered == ["cut"]):
                fallbacks += 1
            return default(default_index)
        try:
            action = await original(index, measured_default)
        finally:
            player.user_id = 3 if new else 2
        if index == seat:
            timings["exchange" if exchange else "decision"].append((perf_counter() - started) * 1000)
        return action

    update_waits = flow.update_waits

    def track_waits(index):
        update_waits(index)
        if game.player_list[index].discard_tiles and game.player_list[index].waiting_tiles:
            waits_after_cut[index] = waits_after_cut[index] or game.xunmu + 1

    async def inline_cpu(_state, function, *args, **kwargs):
        return function(*args, **kwargs)

    flow.submit = submit
    flow.broadcast = broadcast
    flow.present_opening = present
    flow.bot_action = timed_bot
    flow.update_waits = track_waits
    with ExitStack() as context:
        if not live_executor:
            context.enter_context(patch.object(bot_executor, "run_room_bot_cpu", inline_cpu))
            context.enter_context(patch(
                "server.gamestate.game_changsha.exchange_six.EXCHANGE_CHOICE_SECONDS", 0.01))
        await asyncio.wait_for(game.game_loop_changsha(), timeout=30)
    players = sorted(game.player_list, key=lambda player: player.original_player_index)
    counts = [p.record_counter for p in players]
    scores = [p.score for p in players]
    if sum(scores) or game.current_round != 1 or rejected or flow.disqualified:
        raise RuntimeError(f"对局异常 seed={seed} seat={seat} mode={mode} "
                           f"scores={scores} rejected={rejected} disqualified={flow.disqualified}")
    return {"seed": seed, "seat": seat, "scores": scores,
            "ron": [int(flow.payer is not None and i in flow.wins) for i in range(4)],
            "self_draw": [int(flow.payer is None and i in flow.wins) for i in range(4)],
            "four_joy": [len(flow.four_joy_paid[i]) for i in range(4)],
            "deal_in": [int(flow.payer == i) for i in range(4)], "deal_in_cost": [p.fangchong_score for p in counts],
            "first_ready": waits_after_cut, "disqualified": sorted(flow.disqualified),
            "exchanges": flow.completed_exchange_rounds, "blocked": flow.small_hu_forbidden_seat,
            "rejected": rejected, "fallbacks": fallbacks, "timing_ms": timings}


def run_block(args):
    seed, mode, exchange_rounds = args
    logging.disable(logging.CRITICAL)
    async def run():
        old = await play_round(seed, 0, "old", exchange_rounds)
        candidates = []
        if mode != "old":
            for seat in range(4):
                candidates.append(await play_round(seed, seat, mode, exchange_rounds))
        return {"old": old, "candidates": candidates}
    return asyncio.run(run())


def percentiles(numbers):
    values = sorted(numbers)
    return {f"p{p}": values[(len(values) * p + 99) // 100 - 1] for p in (50, 95, 99)}


def timed_decision(function, observation):
    started = perf_counter()
    cpu_started = process_time()
    result = function(observation)
    return started, perf_counter(), process_time() - cpu_started, result


async def probe_latency(rooms):
    cpu = bot_executor.run_room_bot_cpu
    measurements = {"exchange": [], "decision": []}
    cancelled = {"exchange": 0, "decision": 0}

    async def record_cpu(game, function, *args, **kwargs):
        if len(args) != 1:
            return await cpu(game, function, *args, **kwargs)
        observation = args[0]
        phase = "exchange" if observation.phase == "exchange" else "decision"
        queued = perf_counter()
        try:
            started, finished, cpu_seconds, result = await cpu(game, timed_decision, function, observation)
        except asyncio.CancelledError:
            cancelled[phase] += 1
            raise
        returned = perf_counter()
        measurements[phase].append(((started - queued) * 1000, (finished - started) * 1000,
                                    (returned - queued) * 1000, cpu_seconds * 1000))
        return result

    try:
        with patch.object(bot_executor, "run_room_bot_cpu", record_cpu), patch(
                "server.gamestate.game_changsha.exchange_six.EXCHANGE_CHOICE_SECONDS", 0.01):
            await play_round(800000, 0, "new", 1, live_executor=True)
            cold_ms = measurements["exchange"][0][2] if measurements["exchange"] else None
            for phase in measurements:
                measurements[phase].clear()
                cancelled[phase] = 0
            await bot_executor.warm_bot_executor()
            rounds = []
            for wave in range(8):
                rounds.extend(await asyncio.gather(*(
                    play_round(800001 + 8 * wave + i, (i + wave) % 4, "new", 2, live_executor=True)
                    for i in range(rooms))))
    finally:
        await bot_executor.shutdown_bot_executor()
    result = {"rooms": rooms, "cold_exchange_wall_ms": cold_ms,
              "fallbacks": sum(row["fallbacks"] for row in rounds),
              "rejected": sum(row["rejected"] for row in rounds)}
    for phase, rows in measurements.items():
        result[phase] = {field: percentiles(row[index] for row in rows)
                         for index, field in enumerate(("queue_ms", "compute_ms", "wall_ms", "cpu_ms"))} if rows else {}
        result[phase]["samples"] = len(rows)
        result[phase]["cancelled"] = cancelled[phase]
    return result


def summarize(blocks, mode):
    old = [block["old"] for block in blocks]
    new = [row for block in blocks for row in block["candidates"]]
    players = [(row, row["seat"]) for row in new] if new else [(row, seat) for row in old for seat in range(4)]
    summary = {"mode": mode, "seeds": len(blocks), "rounds": len(old) + len(new),
               "rejected": sum(row["rejected"] for row in old + new),
               "fallbacks": sum(row["fallbacks"] for row in old + new),
               "baseline": {metric: mean(value for row in old for value in row[metric])
                            for metric in ("scores", "ron", "self_draw", "deal_in", "deal_in_cost", "four_joy")},
               "baseline_ready_rate": mean(bool(value) for row in old for value in row["first_ready"])}
    for metric in ("scores", "ron", "self_draw", "deal_in", "deal_in_cost", "four_joy"):
        summary[metric] = mean(row[metric][seat] for row, seat in players)
    reached = [row["first_ready"][seat] for row, seat in players if row["first_ready"][seat]]
    summary["score_sd"] = pstdev(row["scores"][seat] for row, seat in players)
    summary["baseline_score_sd"] = pstdev(value for row in old for value in row["scores"])
    summary["ready_rate"] = len(reached) / len(players)
    summary["ready_turn"] = mean(reached) if reached else None
    summary["timing_ms"] = {}
    for phase in ("exchange", "decision"):
        values = sorted(value for row in (new or old) for value in row["timing_ms"][phase])
        if values:
            summary["timing_ms"][phase] = percentiles(values)
    summary["mean_timed_ms_per_seat_round"] = mean(
        sum(sum(values) for values in row["timing_ms"].values()) for row in (new or old))
    if new:
        differences = [mean(row["scores"][row["seat"]] - block["old"]["scores"][row["seat"]]
                            for row in block["candidates"]) for block in blocks]
        rng = random.Random(0)
        replicates = sorted(mean(rng.choices(differences, k=len(differences))) for _ in range(2000))
        paired = [(row, block["old"]) for block in blocks for row in block["candidates"]]
        summary["score_delta"] = mean(differences)
        summary["score_delta_95ci"] = [replicates[50], replicates[1950]]
        summary["delta_blocked"] = mean(row["scores"][row["seat"]] - old_row["scores"][row["seat"]]
                                        for row, old_row in paired if row["blocked"] == row["seat"])
        summary["delta_unblocked"] = mean(row["scores"][row["seat"]] - old_row["scores"][row["seat"]]
                                          for row, old_row in paired if row["blocked"] != row["seat"])
    return summary


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--mode", choices=("old", "new", "exchange", "play"), default="new")
    parser.add_argument("--seed-start", type=int, default=1000)
    parser.add_argument("--seeds", type=int, default=8)
    parser.add_argument("--exchange-rounds", type=int, choices=(0, 1, 2), default=1)
    parser.add_argument("--workers", type=int, default=1)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--latency-rooms", type=int, choices=(1, 4, 8))
    args = parser.parse_args()
    if args.latency_rooms:
        result = asyncio.run(probe_latency(args.latency_rooms))
        if args.output:
            args.output.write_text(json.dumps(result, indent=2), encoding="utf-8")
        print(json.dumps(result, indent=2))
        return
    if args.seeds < 1 or args.workers < 1:
        parser.error("--seeds 和 --workers 必须为正整数")
    jobs = [(seed, args.mode, args.exchange_rounds) for seed in range(args.seed_start, args.seed_start + args.seeds)]
    if args.workers == 1:
        blocks = list(map(run_block, jobs))
    else:
        with ProcessPoolExecutor(args.workers) as executor:
            blocks = list(executor.map(run_block, jobs, chunksize=4))
    summary = summarize(blocks, args.mode)
    if args.output:
        args.output.write_text(json.dumps({"summary": summary, "blocks": blocks}, ensure_ascii=False), encoding="utf-8")
    print(json.dumps(summary, indent=2))


if __name__ == "__main__":
    main()
