"""固定牌山轮换四座，比较一名长沙高性能档对三名牌效档的净得分。"""
import argparse
import asyncio
from concurrent.futures import ProcessPoolExecutor
from contextlib import ExitStack
import json
import logging
from random import Random
from statistics import fmean, mean, stdev
from types import SimpleNamespace
from unittest.mock import patch

from ...game_calculation.game_calculation_service import GameCalculationService
from ..public.ai.pacing import configure_bot_pacing
from .ChangshaGameState import ChangshaGameState


async def noop(*args, **kwargs):
    pass


async def inline_cpu(state, fn, *args):
    return fn(*args)


async def play(seed, rule, entrant, *, live_executor=False):
    ids = [2] * 4
    ids[entrant] = 3
    config = dict(player_list=ids, random_seed=seed, round_timer=60, step_timer=5, room_id=1,
                  tips=False, game_round=.25, room_rule="changsha", room_type="custom",
                  sub_rule=f"changsha/{rule}", allow_spectator=False, claim_protection=False,
                  first_exchange_wait_seconds=0, bot_speed="instant")
    server = SimpleNamespace(user_id_to_connection={}, players={},
                             gamestate_manager=SimpleNamespace(cleanup_game_state_complete=noop))
    db = SimpleNamespace(store_changsha_game_record=lambda *args: None)
    game = ChangshaGameState(server, config, GameCalculationService(), db, "strength")
    configure_bot_pacing(game, config)
    game.broadcast_game_start = game.broadcast_game_end = noop
    if game.exchange_six:
        flow = game.exchange_six
        flow.show_deal_dice = flow.present_opening = flow.wait_for_kong_display = noop
    package = "server.gamestate.game_changsha"
    with ExitStack() as stack:
        if not live_executor:
            for target in ("server.gamestate.public.ai.bot_executor.run_room_bot_cpu", package + ".bot.run_room_bot_cpu"):
                stack.enter_context(patch(target, inline_cpu))
        stack.enter_context(patch(package + ".exchange_six.EXCHANGE_CHOICE_SECONDS", 0))
        for name in ("hu_result_ready_wait_seconds", "liuju_ready_wait_seconds"):
            stack.enter_context(patch(package + ".ChangshaGameState." + name, return_value=0))
        await asyncio.wait_for(game.game_loop_changsha(), 60)
    assert sum(p.score for p in game.player_list) == 0
    assert len(game.game_record["game_round"]) == 1
    player = next(p for p in game.player_list if p.user_id == 3)
    return player.original_player_index, player.score


def run_seed(job):
    seed, rule = job
    logging.disable(logging.WARNING)
    rows = [asyncio.run(play(seed, rule, entrant)) for entrant in range(4)]
    assert sorted(seat for seat, _ in rows) == [0, 1, 2, 3]
    return [score for _, score in sorted(rows)]


def seed_interval(blocks):
    """对子规则内整副牌山重采样，每组保留全部四座。"""
    if len(blocks) < 2:
        return None
    rng = Random(62239)
    samples = sorted(fmean(rng.choices(blocks, k=len(blocks))) for _ in range(3000))
    return samples[75], samples[2924]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rule", choices=("classic_double_bird", "exchange_six"), required=True)
    parser.add_argument("--seeds", type=int, default=16)
    parser.add_argument("--start", type=int, default=8100)
    parser.add_argument("--workers", type=int, default=2)
    args = parser.parse_args()
    if min(args.seeds, args.workers) < 1 or args.start <= 0:
        parser.error("种子、样本数和进程数须大于零")
    jobs = [(args.start + i, args.rule) for i in range(args.seeds)]
    with ProcessPoolExecutor(args.workers) as pool:
        rows = list(pool.map(run_seed, jobs))
    blocks = [mean(row) for row in rows]
    print(json.dumps(dict(rule=args.rule, start=args.start, seeds=len(rows), games=len(rows)*4,
                          net_per_game=mean(blocks), seed_interval_95=seed_interval(blocks), seed_standard_error=(
                              stdev(blocks)/len(blocks)**.5 if len(blocks) > 1 else None),
                          scores_by_seat=rows)))


if __name__ == "__main__":
    main()
