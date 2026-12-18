"""长沙换六张局内流程；真人、机器人和超时动作使用同一套校验。"""
import asyncio
from collections import Counter
import logging
import math
import random
import time

from .exchange_six_config import RULE_VERSION, state_total_hands
from ...response import Response, Ask_hand_action_info, Ask_other_action_info
from ...game_calculation.changsha.exchange_six import (
    VALID_TILES, evaluate, waiting_tiles, hand_fans, WAY_FANS,
    base_score, big_weight, group_kong_wins,
)
from ..public.ask_timing import begin_ask_round, note_ask_delivered, get_ask_elapsed, reconnect_clock
from ..public.lifecycle import start_owned_task
from ..public.ai.pacing import bot_delay
from ..public.vote_manager import get_or_create_vote_manager, vote_checkpoint
from ..public.game_record_manager import (
    append_action_tick, player_action_record_deal, player_action_record_cut,
    player_action_record_angang, player_action_record_jiagang, player_action_record_chipenggang,
    build_score_changes_dict,
)
from ..public.hand_slot_utils import clear_draw_slot
from ..public.hand_action_notify import apply_player_cut
from ..public.logic_common import get_index_relative_position
from .broadcast import broadcast_result


logger = logging.getLogger(__name__)
EXCHANGE_ACTION = "changsha_exchange_six"
NO_EXCHANGE_ACTION = "changsha_no_exchange"
REPEAT_EXCHANGE_ACTION = "changsha_exchange_again"
EXCHANGE_CHOICE_PHASES = ("exchange_start_choice", "exchange_repeat_choice")
HAND_ASK_PHASES = (
    "hand", "before_draw", "four_joy", "kong_self_win", "kong_continue",
    "sea_bottom", "sea_self_win", "blind_kong_view", "early_bird_choice",
)
MULTI_ASK_PHASES = (
    "claims", "claims_recheck", "exchange_start_choice", "exchange_repeat_choice",
    "exchange", "declarations",
)
EXCHANGE_CHOICE_SECONDS = 2
DEAL_DICE_SECONDS = 1.9
EXCHANGE_DICE_AND_TRANSFER_SECONDS = 4.25
INCOMING_TILE_LIFT_SECONDS = .75


class RedealApproved(Exception):
    pass


class ExchangeSixFlow:
    def __init__(self, state):
        self.state = state
        self.reset()

    def reset(self):
        self.phase = "playing"
        self.revision = 0
        self.dice = []
        self.source_offset = 0
        self.exchange_round = 0
        self.completed_exchange_rounds = 0
        self.exchange_closed = False
        self.redeal_used = getattr(self, "redeal_round", None) == self.state.current_round
        self.four_joy_credits = []
        self.birds_visible = False
        self.vote_outcome = None
        self.vote_clocks = {}
        self.redeal_open = False
        self.early_birds = None
        self.early_failure = {}
        self.early_continuations = 0
        self.blind_failure_patterns = None
        self.bot_exchange_memory = {}
        self.exchange_choice = None
        self.submissions = {}
        self.disqualified = set()
        self.reported_ready = set()
        self.open_hands = set()
        self.four_joy_paid = {seat: set() for seat in range(4)}
        self.four_joy_revealed = {}
        self.locked_patterns = {}
        self.greedy_pass_patterns = {seat: {} for seat in range(4)}
        self.observed_waits = {}
        self.targets = {seat: {} for seat in range(4)}
        self.claim_tiles = []
        self.claim_is_rob = False
        self.opening_done = False
        self.actual_draw_counts = {seat: 0 for seat in range(4)}
        self.first_draw_pending = set()
        self.reported_ready_pass_base = {seat: 0 for seat in range(4)}
        self.deal_dice = []
        self.small_hu_forbidden_seat = None
        self.dealer_report_pending = False
        self.hidden_draw = None
        self.private_reveal_pending = None
        self.public_kong_tiles = []
        self.pending_kong = None
        self.kong_sequence = 0
        self.blind_kong = False
        self.wins = {}
        self.payer = None
        self.birds = None
        self.next_dealer = None
        self.sea_tile = None
        self.settlements = []
        self.kong_dice = []
        self.kong_positions = []
        self.recheck_deadline = None
        self.round_scores_before = {p.original_player_index: p.score for p in self.state.player_list}

    def waits(self, seat, hand=None, melds=None, *, for_report=False):
        player = self.state.player_list[seat]
        if seat in self.disqualified:
            return set()
        hand = list(player.hand_tiles if hand is None else hand)
        melds = list(player.combination_tiles if melds is None else melds)
        waits = waiting_tiles(hand, melds, reported_ready=for_report or seat in self.reported_ready)
        if seat in self.locked_patterns:
            waits &= self.locked_patterns[seat].keys()
        return waits

    def result(self, seat, tile, *, hand=None, ways=(), ignore_small_hu_ban=False):
        player = self.state.player_list[seat]
        if seat in self.disqualified or "peida" in player.tag_list:
            return 0, []
        hand = list(player.hand_tiles + [tile] if hand is None else hand)
        score, fans = evaluate(hand, player.combination_tiles, ways, reported_ready=seat in self.reported_ready)
        if not score:
            return 0, []
        if seat in self.locked_patterns:
            if tile not in self.locked_patterns[seat]:
                return 0, []
            # 每张听牌沿用开杠前对应的牌型，不能靠新副露再增加手牌大胡。
            fans = list(self.locked_patterns[seat][tile]) + [fan for fan in fans if fan in WAY_FANS]
            if not fans:
                fans = ["小胡"]
        if seat in self.reported_ready:
            fans = [fan for fan in fans if fan != "小胡"] + ["报听"]
        if seat in self.open_hands:
            fans = [fan for fan in fans if fan != "小胡"] + ["明牌"]
        if not ignore_small_hu_ban and seat == self.small_hu_forbidden_seat and big_weight(fans) == 0:
            return 0, []
        return base_score(big_weight(fans)), fans

    def report_discards(self, seat):
        """只推演哪些切牌能听牌，不替庄家预选首切，也不实际移牌。"""
        hand = self.state.player_list[seat].hand_tiles
        return [tile for tile in sorted(set(hand))
                if self.waits(seat, hand[:hand.index(tile)] + hand[hand.index(tile) + 1:], for_report=True)]

    def legal_cut_tiles(self, seat):
        player = self.state.player_list[seat]
        if seat == 0 and self.dealer_report_pending:
            return self.report_discards(seat)
        if player.open_kong_locked or seat in self.reported_ready:
            return player.hand_tiles[-1:]
        return sorted(set(player.hand_tiles))

    def prepare_deal(self):
        """开局抓牌骰子与换牌骰子分开记录，座位0始终为本局庄家。"""
        rng = random.Random(f"{self.state.round_random_seed}:deal_dice")
        self.deal_dice = [rng.randint(1, 6), rng.randint(1, 6)]
        self.small_hu_forbidden_seat = (sum(self.deal_dice) - 1) % 4

    def note_actual_draw(self, seat):
        self.actual_draw_counts[seat] += 1
        if self.actual_draw_counts[seat] == 1:
            self.first_draw_pending.add(seat)
        else:
            self.first_draw_pending.discard(seat)
        append_action_tick(self.state, ["changsha_actual_draw", seat, self.actual_draw_counts[seat]])

    def lock_patterns(self, seat):
        if seat in self.locked_patterns:
            return
        player = self.state.player_list[seat]
        self.locked_patterns[seat] = {
            tile: hand_fans(player.hand_tiles + [tile], player.combination_tiles)
            for tile in self.waits(seat)
        }
        append_action_tick(self.state, ["changsha_lock_patterns", seat, self.locked_patterns[seat]])

    def validate_selection(self, seat, tiles):
        if not isinstance(tiles, (list, tuple)) or len(tiles) != 6:
            return None
        if any(type(tile) is not int or tile not in VALID_TILES for tile in tiles):
            return None
        hand = Counter(self.state.player_list[seat].hand_tiles)
        selected = Counter(tiles)
        if any(hand[tile] < count for tile, count in selected.items()):
            return None
        return list(tiles)

    def exchange_choice_seconds(self):
        # 只调首轮不换窗口；第一轮换完后是否再换仍使用原有时长。
        return self.state.first_exchange_wait_seconds if self.phase == "exchange_start_choice" else EXCHANGE_CHOICE_SECONDS

    def default_selection(self, seat):
        hand = sorted(self.state.player_list[seat].hand_tiles)
        # 先尝试从张数最多的一门以外选六张；不够时，改从张数最多的两门里选。
        counts = Counter(tile // 10 for tile in hand)
        retained = max(counts, key=lambda suit: (counts[suit], -suit))
        candidates = [tile for tile in hand if tile // 10 != retained]
        if len(candidates) >= 6:
            return candidates[:6]
        allowed = set(sorted(counts, key=lambda suit: (-counts[suit], suit))[:2])
        return [tile for tile in hand if tile // 10 in allowed][:6]

    async def close_redeal(self):
        if self.redeal_open:
            self.redeal_open = False
            await self.broadcast_event("redeal_window", {"available": False})

    def can_redeal(self):
        return (self.redeal_open and not self.redeal_used and bool(self.state.waiting_players_list)
                and self.phase in ("four_joy", "declarations", "hand", "before_draw")
                and all(self.state.action_queues[i].empty() for i in range(4)))

    async def submit(self, seat, action, *, action_tick, selected_tiles=None, target_tile=None, tile_id=None):
        state = self.state
        if self.vote_outcome is not None:
            return False
        if action_tick != state.server_action_tick or seat not in state.waiting_players_list:
            return False
        if action not in state.action_dict.get(seat, []):
            return False
        if self.phase == "claims_recheck" and (self.recheck_deadline is None or time.time() >= self.recheck_deadline):
            return False
        if self.phase in EXCHANGE_CHOICE_PHASES:
            if self.exchange_choice is not None or get_ask_elapsed(state, seat) >= self.exchange_choice_seconds():
                return False
            # 在首次await之前锁定赢家，不能让轮询座位的先后覆盖真实收件顺序。
            self.exchange_choice = {"seat": seat, "action": action, "round": self.completed_exchange_rounds}
        if action == EXCHANGE_ACTION:
            if get_ask_elapsed(state, seat) >= state.exchange_selection_seconds:
                return False
            chosen = self.validate_selection(seat, selected_tiles)
            if chosen is None:
                return False
            data = {"action_type": action, "selected_tiles": chosen, "_action_tick": action_tick}
        else:
            targets = self.targets[seat].get(action)
            if targets:
                target_tile = targets[0] if not target_tile else target_tile
                if target_tile not in targets:
                    return False
            if self.phase == "declarations":
                target_tile = 0
            if action == "cut":
                if tile_id not in self.legal_cut_tiles(seat):
                    return False
            data = {"action_type": action, "target_tile": target_tile, "TileId": tile_id, "_action_tick": action_tick}
        data["_received_elapsed"] = get_ask_elapsed(state, seat)
        if self.phase in ("claims", "claims_recheck"):
            if self.phase == "claims" and data["_received_elapsed"] >= state.step_time + max(0, state.player_list[seat].remaining_time):
                state.action_events[seat].set()
                return False
            # 先锁定本次选择，广播期间也不能接收迟到的低优先级申请。
            state.action_dict[seat] = []
            if action != "pass":
                await self.announce_claim(seat, action, target_tile, action_tick)
        await state.action_queues[seat].put(data)
        state.action_events[seat].set()
        return True

    def _visible_open_hand(self, seat):
        tiles = self.state.player_list[seat].hand_tiles
        return list(tiles[:-1] if seat == self.private_reveal_pending else tiles)

    def _stage_clock(self, seat):
        state = self.state
        choice_locked = self.phase in EXCHANGE_CHOICE_PHASES and self.exchange_choice is not None
        if self.vote_outcome is not None and seat in self.vote_clocks:
            return self.vote_clocks[seat]
        bank, step = reconnect_clock(state, state.player_list[seat])
        if self.phase in ("deal_dice", "exchange_dice", "early_hands", "early_birds"):
            return 0, 0
        if self.phase == "exchange" or self.phase in EXCHANGE_CHOICE_PHASES:
            budget = self.exchange_choice_seconds() if self.phase in EXCHANGE_CHOICE_PHASES else state.exchange_selection_seconds
            bank = math.ceil(max(0, budget - get_ask_elapsed(state, seat))) if seat in state.waiting_players_list and not choice_locked else 0
            return bank, 0
        if self.phase == "claims_recheck":
            bank = math.ceil(max(0, (self.recheck_deadline or 0) - time.time())) if seat in state.waiting_players_list else 0
            return bank, 0
        return bank, step

    def restore_payload(self, seat, *, private_notices=True):
        """仅在 game_start / 重连 / 实时观战时随 GameInfo 下发一次持久态，不再每步广播。"""
        state = self.state
        cut_tiles = []
        if "cut" in state.action_dict.get(seat, []) and seat in state.waiting_players_list:
            cut_tiles = self.legal_cut_tiles(seat)
        return {
            "deal_id": self.state.round_index,
            **({"big_hu_points": [p.big_hu_points for p in state.player_list]} if state.big_hu_points_enabled else {}),
            "can_redeal": bool(private_notices and self.can_redeal()),
            "rule_version": RULE_VERSION,
            "phase": self.phase,
            "deal_dice": list(self.deal_dice),
            "small_hu_forbidden_seat": self.small_hu_forbidden_seat,
            "dice": list(self.dice),
            "source_offset": self.source_offset,
            "exchange_round": self.exchange_round,
            "completed_exchange_rounds": self.completed_exchange_rounds,
            "exchange_selection_seconds": state.exchange_selection_seconds,
            "exchange_choice_seconds": self.exchange_choice_seconds(),
            "exchange_choice": dict(self.exchange_choice) if self.exchange_choice is not None else None,
            "submitted_seats": sorted(self.submissions),
            "selected_tiles": list(self.submissions.get(seat, [])) if private_notices else [],
            **({"received_tiles": list(self.submissions[(seat + self.source_offset) % 4])}
               if private_notices and self.phase == "exchange_repeat_choice" and not self.exchange_choice
               and (seat + self.source_offset) % 4 in self.submissions else {}),
            "disqualified_seats": sorted(self.disqualified),
            "reported_ready_seats": sorted(self.reported_ready),
            "open_hand_seats": sorted(self.open_hands),
            "open_hands": {str(index): self._visible_open_hand(index)
                           for index in (range(4) if self.early_birds else self.open_hands)},
            "early_birds": self.early_birds if self.birds_visible else None,
            "four_joy_revealed": {str(index): list(tiles) for index, tiles in self.four_joy_revealed.items()},
            "claim_tiles": list(self.claim_tiles),
            "kong_tiles": list(self.public_kong_tiles),
            "pending_kong": dict(self.pending_kong) if self.pending_kong is not None else None,
            "blind_kong": self.blind_kong,
            "kong_dice": list(self.kong_dice) if self.public_kong_tiles else [],
            "kong_positions": list(self.kong_positions) if self.public_kong_tiles else [],
            "hidden_draw_pending": self.hidden_draw is not None or self.private_reveal_pending is not None,
            "local_hint_context": self.client_context(seat, cut_tiles),
            "open_hand_pass_hint": private_notices and bool(self.greedy_pass_patterns[seat]) and seat in self.open_hands,
        }

    def stage_packet(self, seat, *, private_notices=True):
        """构建当前阶段的标准增量询问包（broadcast_hand_action 或 ask_other_action）。"""
        state = self.state
        choice_locked = self.phase in EXCHANGE_CHOICE_PHASES and self.exchange_choice is not None
        bank, step = self._stage_clock(seat)
        actions = list(state.action_dict.get(seat, [])) if seat in state.waiting_players_list and not choice_locked else []
        cut_tiles = self.legal_cut_tiles(seat) if "cut" in actions else []
        player = state.player_list[seat]
        info = {
            "phase": self.phase,
            "targets": dict(self.targets[seat]),
            "cut_tiles": cut_tiles,
            "local_hint_context": self.client_context(seat, cut_tiles),
            "open_hand_pass_hint": private_notices and bool(self.greedy_pass_patterns[seat]) and seat in self.open_hands,
        }
        if self.phase in MULTI_ASK_PHASES:
            info.update({
                "claim_tiles": list(self.claim_tiles),
                "is_rob_kong": self.claim_is_rob,
                "exchange_round": self.exchange_round,
                "exchange_selection_seconds": state.exchange_selection_seconds,
                "exchange_choice_seconds": self.exchange_choice_seconds(),
                "exchange_choice": dict(self.exchange_choice) if self.exchange_choice is not None else None,
                "submitted_seats": sorted(self.submissions),
                "selected_tiles": list(self.submissions.get(seat, [])) if private_notices else [],
            })
            return Response(
                type="gamestate/changsha/ask_other_action",
                success=True,
                message="换六张操作询问",
                gamestate_id=state.gamestate_id,
                ask_other_action_info=Ask_other_action_info(
                    remaining_time=bank,
                    step_remaining=step,
                    action_list=actions,
                    cut_tile=self.claim_tiles[0] if self.claim_tiles else 0,
                    action_tick=state.server_action_tick,
                    player_index=seat,
                    is_tactical_recheck=(self.phase == "claims_recheck"),
                    exchange_six_info=info,
                ),
            )
        forced_cuts = cut_tiles if cut_tiles and len(cut_tiles) < len(player.hand_tiles) else None
        return Response(
            type="gamestate/changsha/broadcast_hand_action",
            success=True,
            message="换六张手牌操作询问",
            gamestate_id=state.gamestate_id,
            ask_hand_action_info=Ask_hand_action_info(
                remaining_time=bank,
                step_remaining=step,
                player_index=state.current_player_index,
                remain_tiles=len(state.tiles_list),
                action_list=actions,
                action_tick=state.server_action_tick,
                forced_cut_tiles=forced_cuts,
                exchange_six_info=info,
            ),
        )

    def event_packet(self, event_name, payload):
        return Response(
            type="gamestate/changsha/exchange_six_event",
            success=True,
            message=f"换六张事件:{event_name}",
            gamestate_id=self.state.gamestate_id,
            exchange_six_event={"event": event_name, "revision": self.revision, **payload},
        )

    def client_context(self, seat, cut_tiles):
        """Own-hand rule state only; clients enumerate waits and future scores."""
        from ..public.local_hint_context import hint_context
        player = self.state.player_list[seat]
        return hint_context("changsha_exchange_six", player.hand_tiles, player.combination_tiles,
            cuts=cut_tiles, reported_ready=seat in self.reported_ready,
            open_hand=seat in self.open_hands,
            blocked=seat in self.disqualified or "peida" in player.tag_list,
            small_hu_forbidden=seat == self.small_hu_forbidden_seat,
            locked_patterns=self.locked_patterns.get(seat))["local_request"]

    async def _send_response(self, connection_user_id, response):
        connection = self.state.game_server.user_id_to_connection.get(connection_user_id)
        if connection is None:
            return
        try:
            await connection.websocket.send_json(response.model_dump(exclude_none=True))
        except Exception:
            logger.warning("换六张消息发送失败 user=%s", connection_user_id, exc_info=True)

    async def send_pending_ask(self, connection_user_id, view_seat):
        """断线重连 / 实时观战补发当前挂起的标准操作窗口（仅在 waiting_changsha_exchange_six 时调用）。"""
        private_notices = connection_user_id == self.state.player_list[view_seat].user_id
        if self.phase in HAND_ASK_PHASES or self.phase in MULTI_ASK_PHASES:
            await self._send_response(connection_user_id, self.stage_packet(view_seat, private_notices=private_notices))

    async def broadcast_stage(self):
        self.revision += 1
        # 同时冻结四家的决定窗口；首家在发送途中抢答，也不能让后几家收不到按钮。
        frozen = {p.player_index: self.stage_packet(p.player_index) for p in self.state.player_list} if self.phase in EXCHANGE_CHOICE_PHASES else {}
        for player in self.state.player_list:
            pkt = frozen.get(player.player_index) or self.stage_packet(player.player_index)
            await self._send_response(player.user_id, pkt)
            if self.phase in EXCHANGE_CHOICE_PHASES and player.player_index in self.state.waiting_players_list:
                note_ask_delivered(self.state, player.player_index)
            await self.state.send_to_realtime_spectators(player.player_index, self.stage_packet(player.player_index, private_notices=False))

    async def broadcast_event(self, event_name, payload=None, *, per_seat=None):
        self.revision += 1
        for player in self.state.player_list:
            seat = player.player_index
            seat_payload = per_seat(seat, True) if per_seat is not None else dict(payload or {})
            await self._send_response(player.user_id, self.event_packet(event_name, seat_payload))
            spec_payload = per_seat(seat, False) if per_seat is not None else dict(payload or {})
            await self.state.send_to_realtime_spectators(seat, self.event_packet(event_name, spec_payload))

    async def broadcast_open_hand_if_needed(self, seat):
        if seat in self.open_hands or self.early_birds:
            await self.broadcast_event("open_hand_sync", {"seat": seat, "hand_tiles": self._visible_open_hand(seat)})

    async def broadcast_phase_idle(self):
        await self.broadcast_event("phase_idle", per_seat=lambda seat, private_notices: {
            "current_player_index": self.state.current_player_index,
            "remaining_tiles": len(self.state.tiles_list),
            "local_hint_context": self.client_context(seat, []),
            "open_hand_pass_hint": private_notices and bool(self.greedy_pass_patterns[seat]) and seat in self.open_hands,
        })

    async def bot_action(self, seat, default_action):
        from ..public.ai.auto_cut_policy import is_auto_cut_bot, choose_auto_cut_action
        from ..public.ai.bot_executor import run_room_bot_cpu
        from ..public.ai.smart_bot_logic import count_visible_tiles
        from .exchange_six_bot import choose_action

        state = self.state
        player = state.player_list[seat]
        actions = tuple(state.action_dict[seat])
        if player.user_id == 3:
            from .heuristic_bot import decide
            cuts = self.legal_cut_tiles(seat) if "cut" in actions else ()
            if self.phase == "declarations" and seat == 0:
                cuts = self.report_discards(seat)
            return await decide(state, seat, self.phase, actions, cuts, self.targets[seat], default_action(seat), self)
        if self.phase in ("exchange", "blind_kong_view"):
            return default_action(seat)
        forced_cut = (self.legal_cut_tiles(seat)[-1] if seat == 0 and self.dealer_report_pending and "cut" in actions
                      else player.hand_tiles[-1] if player.open_kong_locked or seat in self.reported_ready else None)
        if is_auto_cut_bot(player):
            return choose_auto_cut_action(player, actions, [forced_cut] if forced_cut is not None else None)
        bot_phase = "claims" if self.phase == "claims_recheck" else self.phase
        return await run_room_bot_cpu(state, choose_action, bot_phase, tuple(player.hand_tiles),
            tuple(player.combination_tiles), tuple(count_visible_tiles(state)), actions,
            # 战术重开只允许更高优先级动作，不能把上一轮已排除的吃碰目标交给机器人。
            {a: tuple(t) for a, t in self.targets[seat].items() if a in actions}, seat in self.reported_ready, forced_cut)

    async def run_stage(self, phase, actions, default_action):
        """选牌和全桌决定独立计时，暂停及重连不重置预算。"""
        state = self.state
        self.phase = phase
        if phase == "claims_recheck":
            self.recheck_deadline = time.time() + 5
        choice_phase = phase in EXCHANGE_CHOICE_PHASES
        if choice_phase:
            self.exchange_choice = None
        state.game_status = "waiting_changsha_exchange_six"
        state.server_action_tick += 1
        state.action_dict = {seat: list(actions.get(seat, [])) for seat in range(4)}
        state.waiting_players_list = [seat for seat, choices in state.action_dict.items() if choices]
        for seat in range(4):
            while not state.action_queues[seat].empty():
                state.action_queues[seat].get_nowait()
            state.action_events[seat].clear()
        begin_ask_round(state)
        await self.broadcast_stage()
        for seat in state.waiting_players_list:
            note_ask_delivered(state, seat)
        answers = {}
        try:
            while state.waiting_players_list:
                if self.vote_outcome is not None:
                    passed = await self.vote_outcome
                    self.vote_outcome = None
                    if passed:
                        for player in state.player_list:
                            player.score = self.round_scores_before[player.original_player_index]
                        for counter, total in reversed(self.four_joy_credits):
                            counter.zimo_times -= 1
                            counter.win_score -= total
                            counter.recorded_fans.pop()
                        append_action_tick(state, ["changsha_redeal", self.round_scores_before])
                        raise RedealApproved
                    resumed = time.time()
                    for index in state.waiting_players_list:
                        state.action_events[index].clear()
                        sent = state._ask_delivered_at[index]
                        state._ask_delivered_at[index] = resumed - max(0, self.vote_started - sent)
                    await self.broadcast_stage()
                before_pause = time.time()
                await vote_checkpoint(state)
                pause_seconds = time.time() - before_pause
                if pause_seconds > 0.1:
                    for seat in state.waiting_players_list:
                        state._ask_delivered_at[seat] += pause_seconds
                    if self.recheck_deadline is not None:
                        self.recheck_deadline += pause_seconds
                if choice_phase:
                    if self.exchange_choice is not None:
                        answers[self.exchange_choice["seat"]] = {"action_type": self.exchange_choice["action"]}
                        await self.broadcast_event("exchange_choice_decided", dict(self.exchange_choice))
                        break
                    remaining = max(self.exchange_choice_seconds() - get_ask_elapsed(state, seat) for seat in state.waiting_players_list)
                    if remaining <= 0:
                        break
                    # 自愿决定只等真人点击；机器人和离线玩家不自动替全桌抢答。
                    tasks = [start_owned_task(state, state.action_events[seat].wait()) for seat in state.waiting_players_list]
                    try:
                        await asyncio.wait(tasks, timeout=min(remaining, 1), return_when=asyncio.FIRST_COMPLETED)
                    finally:
                        for task in tasks:
                            if not task.done():
                                task.cancel()
                        await asyncio.gather(*tasks, return_exceptions=True)
                    continue
                for seat in list(state.waiting_players_list):
                    if self.vote_outcome is not None:
                        break
                    player = state.player_list[seat]
                    elapsed = get_ask_elapsed(state, seat)
                    budget = state.exchange_selection_seconds if phase == "exchange" else max(0, player.remaining_time) + state.step_time
                    expired = elapsed >= budget
                    if phase == "claims_recheck":
                        expired = time.time() >= self.recheck_deadline
                    if player.is_bot and not expired and state.action_queues[seat].empty() and elapsed < bot_delay(state):
                        continue
                    queue = state.action_queues[seat]
                    if phase in ("claims", "claims_recheck") and not state.action_dict[seat] and queue.empty():
                        continue
                    if expired and phase not in ("exchange", "claims_recheck"):
                        # 同桌机器人在计算时，以真人动作到达时刻判定时限。
                        for _ in range(queue.qsize()):
                            entry = queue.get_nowait()
                            if entry.get("_received_elapsed", budget) < budget:
                                queue.put_nowait(entry)
                    if queue.empty() and (player.is_bot or "offline" in player.tag_list or expired):
                        tick = state.server_action_tick
                        data = ({"action_type": "pass"} if phase == "claims_recheck" and expired else
                                await self.bot_action(seat, default_action) if player.is_bot and not expired else default_action(seat))
                        if tick != state.server_action_tick or seat not in state.waiting_players_list:
                            continue
                        if player.user_id == 3 and not expired:
                            expired = (time.time() >= self.recheck_deadline if phase == "claims_recheck"
                                       else get_ask_elapsed(state, seat) >= budget)
                            if expired:
                                data = {"action_type": "pass"} if phase == "claims_recheck" else default_action(seat)
                        if expired and phase == "exchange":
                            # 晚到客户端请求被拒绝；服务器默认选牌仍走下方的牌归属校验。
                            await state.action_queues[seat].put({**data, "_action_tick": state.server_action_tick})
                        elif phase in ("claims", "claims_recheck") and expired:
                            await state.action_queues[seat].put({**data, "_action_tick": state.server_action_tick})
                        else:
                            await self.submit(seat, data["action_type"], action_tick=state.server_action_tick,
                                              selected_tiles=data.get("selected_tiles"), target_tile=data.get("target_tile"),
                                              tile_id=data.get("TileId"))
                    while not state.action_queues[seat].empty():
                        data = state.action_queues[seat].get_nowait()
                        if data.get("_action_tick") != state.server_action_tick:
                            continue
                        if data["action_type"] == EXCHANGE_ACTION:
                            chosen = self.validate_selection(seat, data.get("selected_tiles"))
                            if chosen is None:
                                continue
                            self.submissions[seat] = chosen
                        if phase == "declarations":
                            # 声明一经确认就生效并广播，不能等其他玩家选完才公开手牌。
                            if data["action_type"] in ("changsha_open_hand", "changsha_open_hand_ready"):
                                self.open_hands.add(seat)
                            if data["action_type"] in ("changsha_report_ready", "changsha_open_hand_ready"):
                                self.reported_ready.add(seat)
                                if seat == 0:
                                    self.dealer_report_pending = True
                            append_action_tick(state, ["changsha_declaration", seat, data["action_type"], data.get("target_tile")])
                        answers[seat] = data
                        if phase not in ("exchange", "claims_recheck"):
                            spent = data.get("_received_elapsed", elapsed)
                            player.remaining_time = max(0, player.remaining_time - max(0, int(spent - state.step_time)))
                        state.waiting_players_list.remove(seat)
                        state.action_dict[seat] = []
                        state.action_events[seat].clear()
                        if phase == "exchange" and state.waiting_players_list:
                            await self.broadcast_event("exchange_submitted", per_seat=lambda viewer, private_notices: {
                                "seat": seat,
                                "submitted_seats": sorted(self.submissions),
                                **({"selected_tiles": list(self.submissions[viewer])} if private_notices and viewer in self.submissions else {}),
                            })
                        elif phase == "declarations":
                            await self.broadcast_event("declaration_applied", {
                                "seat": seat,
                                "action": data["action_type"],
                                "reported_ready_seats": sorted(self.reported_ready),
                                "open_hand_seats": sorted(self.open_hands),
                                **({"open_hand": self._visible_open_hand(seat)} if seat in self.open_hands else {}),
                            })
                        break
                if not state.waiting_players_list:
                    break
                tasks = [start_owned_task(state, state.action_events[seat].wait()) for seat in state.waiting_players_list]
                try:
                    bot_remaining = [max(0, bot_delay(state) - get_ask_elapsed(state, seat))
                                     for seat in state.waiting_players_list if state.player_list[seat].is_bot]
                    timeout = min([1, *bot_remaining]) if bot_remaining else 1
                    await asyncio.wait(tasks, timeout=timeout, return_when=asyncio.FIRST_COMPLETED)
                finally:
                    for task in tasks:
                        if not task.done():
                            task.cancel()
                    await asyncio.gather(*tasks, return_exceptions=True)
            return answers
        finally:
            if phase == "claims_recheck":
                self.recheck_deadline = None
            state.waiting_players_list = []
            state.action_dict = {seat: [] for seat in range(4)}
            for seat in range(4):
                state.action_events[seat].clear()
                while not state.action_queues[seat].empty():
                    state.action_queues[seat].get_nowait()

    def apply_exchange(self):
        if set(self.submissions) != set(range(4)):
            raise ValueError("换六张必须收齐四家提交")
        outgoing = {seat: self.validate_selection(seat, tiles) for seat, tiles in self.submissions.items()}
        if any(tiles is None for tiles in outgoing.values()):
            raise ValueError("换六张提交已不属于起手牌")
        new_hands = []
        for seat, player in enumerate(self.state.player_list):
            hand = list(player.hand_tiles)
            for tile in outgoing[seat]:
                hand.remove(tile)
            hand.extend(outgoing[(seat + self.source_offset) % 4])
            new_hands.append(hand)
        # 全部算好后才更新手牌，禁止出现仅一两家已经换完的中间状态。
        self.bot_exchange_memory = {
            seat: ((seat - self.source_offset) % 4, tuple(tiles))
            for seat, tiles in outgoing.items() if self.state.player_list[seat].user_id == 3
        }
        for seat, hand in enumerate(new_hands):
            self.state.player_list[seat].hand_tiles = hand
            if len({tile // 10 for tile in outgoing[seat]}) == 3:
                self.disqualified.add(seat)

    def second_exchange_dice(self):
        """第二轮另掷双骰，方向仍按同一张点数表决定。"""
        rng = random.Random(f"{self.state.round_random_seed}:exchange_six:2")
        return [rng.randint(1, 6), rng.randint(1, 6)]

    async def choose_exchange(self, *, after_first=False):
        phase = "exchange_repeat_choice" if after_first else "exchange_start_choice"
        choices = [REPEAT_EXCHANGE_ACTION, NO_EXCHANGE_ACTION] if after_first else [NO_EXCHANGE_ACTION]
        seconds = EXCHANGE_CHOICE_SECONDS if after_first else self.state.first_exchange_wait_seconds
        self.exchange_choice = None
        append_action_tick(self.state, ["changsha_exchange_choice_start", self.completed_exchange_rounds, seconds])
        # 0秒直接进入选六张，不能广播一帧已过期按钮或增加一次操作窗口。
        if seconds:
            await self.run_stage(phase, {seat: list(choices) for seat in range(4)}, lambda seat: {"action_type": "pass"})
        if self.exchange_choice is None:
            self.exchange_choice = {"seat": None, "action": NO_EXCHANGE_ACTION if after_first else "changsha_begin_exchange",
                                    "round": self.completed_exchange_rounds}
        choice = self.exchange_choice
        append_action_tick(self.state, ["changsha_exchange_decision", choice["round"],
                                       choice["seat"] if choice["seat"] is not None else -1, choice["action"]])
        return choice["action"] == REPEAT_EXCHANGE_ACTION if after_first else choice["action"] != NO_EXCHANGE_ACTION

    async def present_opening_sleep(self, seconds):
        await vote_checkpoint(self.state)
        await asyncio.sleep(seconds)
        await vote_checkpoint(self.state)

    async def exchange(self, *, dice=None):
        if self.exchange_closed or self.completed_exchange_rounds >= 2:
            raise ValueError("换牌仅限开局，最多两轮")
        if self.exchange_round != self.completed_exchange_rounds:
            raise ValueError("上一轮换牌尚未完成")
        if dice is None:
            if self.completed_exchange_rounds:
                raise ValueError("第二轮需由服务端条件入口明确提供骰子")
            rng = random.Random(f"{self.state.round_random_seed}:exchange_six")
            dice = [rng.randint(1, 6), rng.randint(1, 6)]
        if not isinstance(dice, (list, tuple)) or len(dice) != 2 or any(type(die) is not int or not 1 <= die <= 6 for die in dice):
            raise ValueError("换牌骰子必须为两个1至6的整数")
        # 每轮重新收齐提交，第一轮相公保留；第二轮始终以换完后的当前手牌为准。
        self.submissions = {}
        self.exchange_round += 1
        self.dice = []
        self.source_offset = 0
        append_action_tick(self.state, ["changsha_exchange_start", self.exchange_round, [], 0])
        await self.run_stage("exchange", {seat: [EXCHANGE_ACTION] for seat in range(4)},
                             lambda seat: {"action_type": EXCHANGE_ACTION, "selected_tiles": self.default_selection(seat)})
        # 四家都选定后才公开骰子，客户端收到 exchange_roll 播骰子+传牌，再收到 exchange_commit 展示换后的手牌。
        self.dice = list(dice)
        total = sum(self.dice)
        self.source_offset = 2 if total % 2 else 3 if total % 4 == 0 else 1
        self.phase = "exchange_dice"
        append_action_tick(self.state, ["changsha_exchange_roll", self.exchange_round, list(self.dice), self.source_offset])
        await self.broadcast_event("exchange_roll", {
            "exchange_round": self.exchange_round,
            "dice": list(self.dice),
            "source_offset": self.source_offset,
        })
        await self.present_opening_sleep(EXCHANGE_DICE_AND_TRANSFER_SECONDS)
        self.apply_exchange()
        self.completed_exchange_rounds = self.exchange_round
        append_action_tick(self.state, ["changsha_exchange_six", list(self.dice), self.source_offset,
                                       [self.submissions[seat] for seat in range(4)], sorted(self.disqualified), self.exchange_round])
        await self.broadcast_event("exchange_commit", per_seat=lambda seat, private_notices: {
            "exchange_round": self.exchange_round,
            "completed_exchange_rounds": self.completed_exchange_rounds,
            "dice": list(self.dice),
            "source_offset": self.source_offset,
            "disqualified_seats": sorted(self.disqualified),
            "hand_tiles": list(self.state.player_list[seat].hand_tiles),
            "has_draw_slot": self.state.player_list[seat].has_draw_slot,
            "local_hint_context": self.client_context(seat, []),
            **({"received_tiles": list(self.submissions[(seat + self.source_offset) % 4])}
               if private_notices and (seat + self.source_offset) % 4 in self.submissions else {}),
        })
        await self.present_opening_sleep(INCOMING_TILE_LIFT_SECONDS)

    def ways(self, seat, *, first=False, self_draw=False, kong=False, rob=False, sea=False):
        ways = []
        if first and seat == 0:
            ways.append("天胡")
        elif seat != 0 and (self.actual_draw_counts[seat] == 0
                           or self_draw and seat in self.first_draw_pending):
            ways.append("地胡")
        if kong:
            ways.append("杠上开花" if seat == self.state.current_player_index else "杠上炮")
        if rob:
            ways.append("抢杠胡")
        if sea:
            ways.append("海底")
        return ways

    async def four_joy(self, seat, quad_tiles):
        state = self.state
        player = state.player_list[seat]
        if seat in self.disqualified:
            return
        pending = [tile for tile in sorted(set(quad_tiles)) if player.hand_tiles.count(tile) == 4
                   and tile not in self.four_joy_paid[seat]]
        while pending:
            self.targets[seat] = {"changsha_four_joy": pending}
            answers = await self.run_stage("four_joy", {seat: ["changsha_four_joy", "pass"]},
                lambda index: {"action_type": "changsha_four_joy" if state.player_list[index].is_bot else "pass"})
            data = answers[seat]
            if data["action_type"] == "pass":
                break
            tile = data["target_tile"]
            self.four_joy_paid[seat].add(tile)
            pending.remove(tile)
            rng = random.Random(f"{state.round_random_seed}:four_joy:{seat}:{tile}")
            dice = [rng.randint(1, 6), rng.randint(1, 6)]
            bird_seats = [(seat + die - 1) % 4 for die in dice]
            before = {p.original_player_index: p.score for p in state.player_list}
            details = []
            for payer in range(4):
                if payer == seat:
                    continue
                hits = sum(position in (seat, payer) for position in bird_seats)
                payment = 2 * 2 ** hits
                player.score += payment
                state.player_list[payer].score -= payment
                details.append({"payer": payer, "base": 2, "hit_count": hits, "multiplier": 2 ** hits, "payment": payment})
            self.four_joy_revealed.setdefault(seat, []).extend([tile] * 4)
            changes = build_score_changes_dict(state.player_list, before)
            append_action_tick(state, ["changsha_four_joy", seat, tile, dice, changes])
            player.record_counter.zimo_times += 1
            player.record_counter.recorded_fans.append(["四喜"])
            total = sum(detail["payment"] for detail in details)
            player.record_counter.win_score += total
            self.four_joy_credits.append((player.record_counter, total))
            await broadcast_result(state, hepai_player_index=seat,
                player_to_score={p.player_index: p.score for p in state.player_list}, hu_score=total,
                hu_fan=["四喜"], hu_class="initial_hu", hepai_player_hand=[tile] * 4,
                hepai_player_huapai=[], hepai_player_combination_mask=player.combination_mask,
                score_changes=changes, initial_hu_dice=dice, initial_hu_bird_seats=bird_seats,
                initial_hu_payer_details=details, round_continues=True)
            await self.broadcast_event("four_joy_revealed", {"seat": seat, "tiles": list(self.four_joy_revealed[seat])})
        self.targets[seat] = {}

    async def opening(self):
        self.round_scores_before = {p.original_player_index: p.score for p in self.state.player_list}
        append_action_tick(self.state, ["changsha_deal_dice", list(self.deal_dice), self.small_hu_forbidden_seat])
        await self.show_deal_dice()
        if await self.choose_exchange():
            await self.exchange()
            if await self.choose_exchange(after_first=True):
                await self.exchange(dice=self.second_exchange_dice())
        self.exchange_closed = True
        self.redeal_open = self.state.room_type == "custom"
        await self.broadcast_event("redeal_window", {"available": self.redeal_open and not self.redeal_used, "deal_id": self.state.round_index})
        for seat, player in enumerate(self.state.player_list):
            await self.four_joy(seat, [tile for tile, count in Counter(player.hand_tiles).items() if count == 4])
        # 四家各选一次，组合声明原子生效，不再选完一项后重新问一轮。
        actions = {}
        for seat in range(4):
            choices = ["changsha_open_hand", "pass"]
            self.targets[seat] = {}
            if seat not in self.disqualified:
                can_report = bool(self.report_discards(seat)) if seat == 0 else bool(self.waits(seat, for_report=True))
                if can_report:
                    choices = ["changsha_open_hand_ready", "changsha_open_hand", "changsha_report_ready", "pass"]
            actions[seat] = choices
        await self.run_stage("declarations", actions, lambda seat: {"action_type": "pass"})
        self.targets = {seat: {} for seat in range(4)}
        self.opening_done = True
        self.state.current_player_index = 0
        self.phase = "playing"

    async def show_deal_dice(self):
        # 禁小胡骰子先展示，再建立选六张窗口，动画不占选牌时间。
        self.phase = "deal_dice"
        self.state.waiting_players_list = []
        self.state.action_dict = {seat: [] for seat in range(4)}
        await self.broadcast_event("deal_dice", {
            "deal_dice": list(self.deal_dice),
            "small_hu_forbidden_seat": self.small_hu_forbidden_seat,
        })
        await self.present_opening_sleep(DEAL_DICE_SECONDS)

    def update_waits(self, seat):
        waits = self.waits(seat)
        if seat in self.observed_waits and waits != self.observed_waits[seat]:
            self.greedy_pass_patterns[seat].clear()
        self.observed_waits[seat] = set(waits)
        self.state.player_list[seat].waiting_tiles = waits

    @staticmethod
    def hand_pattern(fans):
        return tuple(sorted(fan for fan in fans if fan not in WAY_FANS and fan not in ("报听", "明牌", "小胡", "闷杠")))

    @staticmethod
    def claim_rank(action, seat, opener):
        priority = (4 if action.startswith("hu_") else 3 if action == "gang"
                    else 2 if action in ("peng", "buzhang") else 1 if action.startswith("chi_") else 0)
        return priority, -((seat - opener) % 4)

    async def announce_claim(self, seat, action, tile, tick):
        state = self.state
        opener = state.current_player_index
        rank = self.claim_rank(action, seat, opener)
        changed = []
        for other in state.waiting_players_list:
            choices = state.action_dict[other]
            if not choices:
                continue
            higher = [word for word in choices if word.startswith("hu_")
                      or self.claim_rank(word, other, opener) > rank]
            if len(higher) == len(choices) - 1:
                continue
            state.action_dict[other] = higher + ["pass"] if higher else []
            if not higher:
                state.action_queues[other].put_nowait({"action_type": "pass", "_action_tick": tick,
                                                       "_received_elapsed": 0})
                state.action_events[other].set()
            changed.append(other)
        await state.broadcast_do_action(action_list=[action], action_player=seat,
            cut_tile=tile or self.claim_tiles[0], cut_from_player=opener, is_claim=True)
        for other in changed:
            await self._send_response(state.player_list[other].user_id, self.stage_packet(other))
            await state.send_to_realtime_spectators(other, self.stage_packet(other, private_notices=False))

    async def tactical_claims(self, actions, answers, opener):
        """只重开本张原本合法的高优先级选择；胡牌保留全部赢家，不恢复前张过胡资格。"""
        state = self.state
        while True:
            accepted = [(seat, data) for seat, data in answers.items() if data["action_type"] != "pass"]
            if not accepted:
                return answers
            current_seat, current = max(accepted, key=lambda item: self.claim_rank(item[1]["action_type"], item[0], opener))
            rank = self.claim_rank(current["action_type"], current_seat, opener)
            winners = {seat for seat, data in accepted if data["action_type"].startswith("hu_")}
            recheck = {}
            for seat, original in actions.items():
                if seat in winners or seat == current_seat:
                    continue
                higher = [action for action in original if action != "pass" and (
                    self.claim_rank(action, seat, opener) > rank or winners and action.startswith("hu_"))]
                if higher:
                    recheck[seat] = higher + ["pass"]
            if not recheck:
                return answers
            def default(seat):
                return {"action_type": recheck[seat][0] if state.player_list[seat].is_bot
                        and recheck[seat][0].startswith("hu_") else "pass"}
            updates = await self.run_stage("claims_recheck", recheck, default)
            changed = False
            for seat, data in updates.items():
                if data["action_type"] != "pass":
                    answers[seat] = data
                    changed = True
            if not changed:
                return answers

    async def claims(self, tiles, *, kong=False, rob=False, only_thirteen=False, allow_meld=True, sea=False, suppress_hu=False):
        """保留每张公开牌的全部赢家；没人胡时按动作优先级及座位距离选一次副露。"""
        state = self.state
        opener = state.current_player_index
        self.claim_tiles = list(tiles)
        self.claim_is_rob = rob
        results = {}
        actions = {}
        self.targets = {seat: {} for seat in range(4)}
        for distance in (1, 2, 3):
            seat = (opener + distance) % 4
            player = state.player_list[seat]
            self.update_waits(seat)
            valid = []
            for tile in tiles:
                if suppress_hu:
                    continue
                # 付款者的声明会让这一笔升大胡，禁小胡不能在升番之前拦截。
                payer_declared = opener in self.open_hands or opener in self.reported_ready
                score, fans = self.result(seat, tile, ways=self.ways(seat, kong=kong, rob=rob, sea=sea),
                                          ignore_small_hu_ban=payer_declared)
                if only_thirteen and not set(fans).intersection(("十三将", "无对十三将")):
                    continue
                if score:
                    valid.append((tile, fans))
            groups = (group_kong_wins(valid, "杠上炮") if kong else
                      [{"patterns": list(fans), "fans": list(fans), "tiles": [tile]} for tile, fans in valid])
            if kong and self.blind_kong:
                for group in groups:
                    group["fans"].append("闷杠")
            # 先按完整牌型分组算总分，再判断是否比上次过胡高；逐张比会漏掉累计升番。
            if seat in self.open_hands:
                groups = [group for group in groups if base_score(big_weight(group["fans"])) >
                          self.greedy_pass_patterns[seat].get(self.hand_pattern(group["fans"]), 0)]
            passed = max(state.player_passed_hu_base.get(seat, 0), self.reported_ready_pass_base[seat])
            if sum(base_score(big_weight(group["fans"])) for group in groups) <= passed:
                groups = []
            results[seat] = groups
            choices = [f"hu_{('first', 'second', 'third')[distance - 1]}"] if groups else []
            if groups:
                self.targets[seat][choices[0]] = list(dict.fromkeys(tile for group in groups for tile in group["tiles"]))
            if (allow_meld and len(state.tiles_list) > 1 and "peida" not in player.tag_list
                    and (seat not in self.reported_ready or player.open_kong_locked)):
                for tile in tiles:
                    if player.hand_tiles.count(tile) >= 3:
                        remaining = list(player.hand_tiles)
                        for _ in range(3):
                            remaining.remove(tile)
                        melds_after_kong = player.combination_tiles + [f"g{tile}"]
                        # 锁手后仍可接第四张直杠；只要求杠后听牌，允许牌型变化。
                        waits_after_kong = (waiting_tiles(remaining, melds_after_kong,
                                                         reported_ready=seat in self.reported_ready)
                                            if player.open_kong_locked else self.waits(seat, remaining, melds_after_kong))
                        if waits_after_kong:
                            self.targets[seat].setdefault("gang", []).append(tile)
                        if not player.open_kong_locked:
                            self.targets[seat].setdefault("buzhang", []).append(tile)
                    if player.open_kong_locked:
                        continue
                    if player.hand_tiles.count(tile) >= 2:
                        self.targets[seat].setdefault("peng", []).append(tile)
                    if distance == 1:
                        for action, needed in (("chi_left", [tile - 2, tile - 1]), ("chi_mid", [tile - 1, tile + 1]), ("chi_right", [tile + 1, tile + 2])):
                            if all(value in VALID_TILES and value // 10 == tile // 10 for value in needed):
                                if all(player.hand_tiles.count(value) >= needed.count(value) for value in needed):
                                    self.targets[seat].setdefault(action, []).append(tile)
                choices.extend(action for action in self.targets[seat] if action not in choices)
            if choices:
                actions[seat] = choices + ["pass"]
        if not actions:
            self.claim_tiles = []
            if not rob:
                state.game_status = "END" if not state.tiles_list else "deal_card"
            return False
        def default(seat):
            if state.player_list[seat].is_bot and results[seat]:
                return {"action_type": actions[seat][0]}
            return {"action_type": "pass"}
        answers = await self.run_stage("claims", actions, default)
        answers = await self.tactical_claims(actions, answers, opener)
        winners = sorted((seat for seat, data in answers.items() if data["action_type"].startswith("hu_")),
                         key=lambda seat: (seat - opener) % 4)
        if winners:
            self.wins = {}
            for seat in sorted(winners, key=lambda index: (index - opener) % 4):
                groups = results[seat]
                for group in groups:
                    group["hand"] = list(state.player_list[seat].hand_tiles) + [group["tiles"][0]]
                self.wins[seat] = groups
            self.payer = opener
            state.hu_class = f"hu_{('first', 'second', 'third')[(winners[0] - opener) % 4 - 1]}"
            state.game_status = "END"
            self.claim_tiles = []
            return True
        for seat, groups in results.items():
            if groups:
                passed_base = sum(base_score(big_weight(group["fans"])) for group in groups)
                state.player_passed_hu_base[seat] = max(state.player_passed_hu_base.get(seat, 0),
                                                     passed_base)
                if seat in self.reported_ready:
                    self.reported_ready_pass_base[seat] = max(self.reported_ready_pass_base[seat],
                                                             passed_base)
                if seat in self.open_hands:
                    for group in groups:
                        fans = group["fans"]
                        pattern = self.hand_pattern(fans)
                        self.greedy_pass_patterns[seat][pattern] = max(self.greedy_pass_patterns[seat].get(pattern, 0),
                                                                      base_score(big_weight(fans)))
        melds = []
        for seat, data in answers.items():
            action = data["action_type"]
            priority = 3 if action == "gang" else 2 if action in ("buzhang", "peng") else 1 if action.startswith("chi_") else 0
            if priority:
                melds.append((-priority, (seat - opener) % 4, tiles.index(data["target_tile"]), seat, data))
        self.claim_tiles = []
        if any(results.values()) or any("gang" in choices for choices in actions.values()):
            # 直杠响应完成后也同步清空其他玩家的旧按钮，避免开杠动画复用上一轮操作。
            # 过胡限制在收齐回应后才成立，立即刷新本人的提示，不能等下一次询问。
            await self.broadcast_phase_idle()
        if melds:
            _, _, _, seat, data = min(melds, key=lambda item: item[:3])
            if suppress_hu:
                await state.broadcast_do_action(action_list=["changsha_batch_claim"], action_player=seat,
                                                cut_tile=data["target_tile"], cut_from_player=opener)
            await self.meld(seat, data["action_type"], data["target_tile"], opener, silent=True)
        elif not rob:
            state.game_status = "END" if not state.tiles_list else "deal_card"
        self.phase = "playing"
        return False

    async def meld(self, seat, action, tile, discarder, *, silent=False):
        state = self.state
        if action in ("gang", "buzhang"):
            await self.declare_kong(seat, tile, formal=action == "gang", claimed_from=discarder, silent=silent)
            return
        player = state.player_list[seat]
        needed = {"peng": [tile, tile], "chi_left": [tile - 2, tile - 1],
                  "chi_mid": [tile - 1, tile + 1], "chi_right": [tile + 1, tile + 2]}[action]
        for value in needed:
            player.hand_tiles.remove(value)
        center = tile - 1 if action == "chi_left" else tile + 1 if action == "chi_right" else tile
        combination = f"k{tile}" if action == "peng" else f"s{center}"
        relative = get_index_relative_position(seat, discarder)
        tiles = [tile] * 3 if action == "peng" else sorted(needed + [tile])
        claimed_position = 0 if action != "peng" or relative == "left" else 1 if relative == "top" else 2
        if action != "peng":
            tiles.remove(tile)
            tiles.insert(0, tile)
        mask = [value for index, value in enumerate(tiles) for value in (1 if index == claimed_position else 0, value)]
        player.combination_tiles.append(combination)
        player.combination_mask.append(mask)
        river = state.player_list[discarder].discard_tiles
        river.pop(len(river) - 1 - river[::-1].index(tile))
        state.player_list[discarder].discard_origin_tiles.append(tile)
        clear_draw_slot(player)
        state.current_player_index = seat
        state.current_claim_cut_tile = None
        player_action_record_chipenggang(state, action_type=action, mingpai_tile=tile, action_player=seat, combination_mask=mask)
        await state.broadcast_do_action(action_list=[action], action_player=seat, combination_mask=mask,
                                        combination_target=combination, cut_from_player=discarder, cut_tile=tile, silent=silent)
        await self.broadcast_open_hand_if_needed(seat)
        state.game_status = "waiting_hand_action"

    async def declare_kong(self, seat, tile, *, formal, claimed_from=None, defer_lock=False, silent=False):
        state = self.state
        player = state.player_list[seat]
        is_mo_gang = bool(player.has_draw_slot and player.hand_tiles and player.hand_tiles[-1] == tile)
        added_index = next((index for index, meld in enumerate(player.combination_tiles) if meld == f"k{tile}"), None)
        concealed = claimed_from is None and added_index is None
        state.current_player_index = seat
        if formal or added_index is not None:
            # 抢胡检查发生在移牌前。大明杠由准备开杠者承担付款，取消后不取补牌。
            if await self.claims([tile], rob=formal, only_thirteen=concealed, allow_meld=False):
                return
        if claimed_from is not None:
            for _ in range(3):
                player.hand_tiles.remove(tile)
            relative = get_index_relative_position(seat, claimed_from)
            claimed_position = {"left": 0, "top": 1, "right": 3}[relative]
            mask = [value for index in range(4) for value in (1 if index == claimed_position else 0, tile)]
            player.combination_tiles.append(f"g{tile}")
            player.combination_mask.append(mask)
            river = state.player_list[claimed_from].discard_tiles
            river.pop(len(river) - 1 - river[::-1].index(tile))
            state.player_list[claimed_from].discard_origin_tiles.append(tile)
            player_action_record_chipenggang(state, action_type="gang", mingpai_tile=tile, action_player=seat, combination_mask=mask)
            await state.broadcast_do_action(action_list=["gang"], action_player=seat, combination_mask=mask,
                                            combination_target=f"g{tile}", cut_from_player=claimed_from, cut_tile=tile, silent=silent)
        elif added_index is not None:
            player.hand_tiles.remove(tile)
            player.combination_tiles[added_index] = f"g{tile}"
            mask = player.combination_mask[added_index]
            sideways = mask.index(1)
            mask[sideways:sideways] = [3, tile]
            player_action_record_jiagang(state, jiagang_tile=tile, is_mo_gang=is_mo_gang)
            await state.broadcast_do_action(action_list=["jiagang" if formal else "buzhang"], action_player=seat,
                                            combination_mask=mask, combination_target=f"k{tile}",
                                            is_mo_gang=is_mo_gang)
        else:
            for _ in range(4):
                player.hand_tiles.remove(tile)
            mask = [0, tile] * 4
            player.combination_tiles.append(f"G{tile}")
            player.combination_mask.append(mask)
            player_action_record_angang(state, angang_tile=tile, is_mo_gang=is_mo_gang, combination_mask=mask)
            await state.broadcast_do_action(action_list=["angang" if formal else "buzhang"], action_player=seat,
                                            combination_mask=mask, combination_target=f"G{tile}",
                                            is_mo_gang=is_mo_gang)
        clear_draw_slot(player)
        await self.broadcast_open_hand_if_needed(seat)
        if seat == 0:
            self.dealer_report_pending = False
        if formal:
            if not defer_lock:
                refresh_patterns = claimed_from is not None and player.open_kong_locked
                if refresh_patterns:
                    # 直杠成功后重新锁定当前牌型；被抢杠时尚未移牌，保留原记录。
                    self.locked_patterns.pop(seat, None)
                self.lock_patterns(seat)
                if refresh_patterns:
                    self.update_waits(seat)
            player.open_kong_locked = True
        state.prepare_gang_replacement(4 if formal else 1, formal)
        state.current_claim_cut_tile = None
        state.game_status = "deal_card_after_gang"

    def take_single_replacement(self):
        state = self.state
        position = -1 if len(state.tiles_list) <= 1 or state.backward_tiles_list_type == "single" else -2
        tile = state.tiles_list.pop(position)
        state.backward_tiles_list_type = "single" if state.backward_tiles_list_type == "double" else "double"
        return tile

    def take_open_kong_tiles(self):
        """骰子和定位，起始不存在才退小骰子；全取时留末次所取墩的下层作海底。"""
        state = self.state
        self.kong_sequence += 1
        rng = random.Random(f"{state.round_random_seed}:{state.current_round}:open_kong:{self.kong_sequence}")
        self.kong_dice = [rng.randint(1, 6), rng.randint(1, 6)]
        stacks = []
        end = len(state.tiles_list)
        if state.backward_tiles_list_type == "single" and end:
            stacks.append([end - 1])
            end -= 1
        while end > 0:
            stacks.append(list(range(max(0, end - 2), end)))
            end -= 2
        start = sum(self.kong_dice)
        if start > len(stacks):
            start = min(self.kong_dice)
        selected = stacks[start - 1:start + 1] if start <= len(stacks) else []
        positions = [position for stack in selected for position in stack]
        if positions and len(positions) == len(state.tiles_list):
            # 每墩按墙索引升序为下层、上层。海底来自末次所取墩，不能固定排除墙尾。
            positions.remove(selected[-1][0])
        self.kong_positions = list(positions)
        tiles = [state.tiles_list[position] for position in positions]
        if state.backward_tiles_list_type == "double" and len(state.tiles_list) - 2 in positions:
            state.backward_tiles_list_type = "single"
        for position in sorted(positions, reverse=True):
            state.tiles_list.pop(position)
        return tiles

    async def prepare_kong_batch(self, seat):
        tiles = self.take_open_kong_tiles()
        if tiles and not self.early_birds:
            await self.offer_early_birds(seat)
        append_action_tick(self.state, ["changsha_open_kong", seat, list(self.kong_dice),
                                       list(self.kong_positions), tiles])
        self.begin_kong_presentation(tiles)

    async def before_draw(self, source):
        state = self.state
        seat = state.current_player_index
        self.public_kong_tiles = []
        self.pending_kong = None
        self.four_joy_revealed.pop(seat, None)
        self.update_waits(seat)
        candidates = {tile: action for tile, (action, ready) in self.kong_candidates(seat, blind=True).items() if ready}
        if not candidates:
            return False
        self.targets[seat] = {"changsha_blind_kong": sorted(candidates)}
        answers = await self.run_stage("before_draw", {seat: ["changsha_blind_kong", "pass"]}, lambda index: {"action_type": "pass"})
        data = answers[seat]
        self.targets[seat] = {}
        self.phase = "playing"
        if data["action_type"] == "pass":
            return False
        await self.close_redeal()
        self.blind_kong = True
        await self.declare_kong(seat, data["target_tile"], formal=True, defer_lock=True)
        if state.game_status == "END":
            return True
        self.phase = "blind_kong_declared"
        await self.broadcast_event("kong_public", {
            "phase": "blind_kong_declared",
            "player_index": seat,
            "blind_kong": True,
            "hidden_draw_pending": False,
            "remaining_tiles": len(state.tiles_list),
        })
        # 声明先公开，隐藏摸牌先从墙移出，再按新牌墙定位四张杠牌。
        self.hidden_draw = state.tiles_list.pop(0) if source == "normal" else self.take_single_replacement()
        append_action_tick(state, ["changsha_hidden_draw", seat, source, self.hidden_draw])
        await self.prepare_kong_batch(seat)
        self.phase = "blind_kong_public"
        await self.broadcast_event("kong_public", {
            "phase": "blind_kong_public",
            "player_index": seat,
            "kong_tiles": list(self.public_kong_tiles),
            "kong_dice": list(self.kong_dice),
            "kong_positions": list(self.kong_positions),
            "pending_kong": dict(self.pending_kong) if self.pending_kong is not None else None,
            "blind_kong": True,
            "hidden_draw_pending": True,
            "remaining_tiles": len(state.tiles_list),
        })
        player = state.player_list[seat]
        if self.early_birds:
            await self.present_opening_sleep(.75)
        player.hand_tiles.append(self.hidden_draw)
        player.has_draw_slot = True
        self.note_actual_draw(seat)
        hidden = self.hidden_draw
        self.hidden_draw = None
        # 广播本身会让出执行权，先遮住已入手的暗摸牌，再接受重连。
        self.private_reveal_pending = seat
        await state.broadcast_do_action(action_list=["deal_gang_tile"], action_player=seat, deal_tile=hidden)
        if seat in self.open_hands and not self.early_birds:
            # 明牌者也先私下查看；确认或超时前，公开手牌仍裁掉新摸牌，重连沿同一裁剪。
            await self.run_stage("blind_kong_view", {seat: ["changsha_blind_reveal"]},
                                 lambda index: {"action_type": "changsha_blind_reveal"})
        self.private_reveal_pending = None
        self.phase = "blind_kong_revealed"
        append_action_tick(state, ["changsha_hidden_reveal", seat])
        await self.broadcast_event("blind_kong_revealed", {
            "seat": seat,
            "hidden_draw_pending": False,
            **({"open_hand": self._visible_open_hand(seat)} if seat in self.open_hands or self.early_birds else {}),
        })
        await self.four_joy(seat, [hidden])
        self.lock_patterns(seat)
        await self.resolve_kong_batch(self.public_kong_tiles)
        return True

    async def after_normal_draw(self, tile):
        seat = self.state.current_player_index
        self.note_actual_draw(seat)
        await self.four_joy(seat, [tile])
        await self.broadcast_open_hand_if_needed(seat)
        self.state.game_status = "waiting_hand_action"
        self.phase = "playing"
        await self.broadcast_phase_idle()

    async def offer_early_birds(self, seat):
        state = self.state
        player = state.player_list[seat]
        if (not state.early_birds_enabled or self.early_birds is not None or len(state.tiles_list) < 3 or player.is_bot
                or state.room_type != "custom" or "offline" in player.tag_list or seat in self.disqualified
                or "peida" in player.tag_list or not (self.blind_kong or self.waits(seat))):
            return
        manager = get_or_create_vote_manager(state)
        if manager.is_busy():
            return
        previous = state.game_status
        self.targets[seat] = {}
        answers = await self.run_stage("early_bird_choice", {seat: ["changsha_early_birds", "pass"]},
                                       lambda _: {"action_type": "pass"})
        state.game_status = previous
        if answers[seat]["action_type"] != "changsha_early_birds" or manager.is_busy():
            return
        vote = await manager.start_exchange_vote(player.user_id, "early_birds")
        approved = await vote
        self.vote_outcome = None
        if not approved:
            return
        if self.blind_kong:
            # 杠已成立，暗摸牌尚未入手。只锁定此时已成的面子，续杠不重算。
            self.blind_failure_patterns = []
            melds = player.combination_tiles
            if len(melds) == 4 and all(m[0] in ("s", "k", "g", "G") for m in melds):
                self.blind_failure_patterns.append("全求人")
            counts = Counter(player.hand_tiles)
            if (len(melds) + len(counts) == 4 and all(n == 3 for n in counts.values())
                    and all(m[0] in ("k", "K", "g", "G") for m in melds)):
                self.blind_failure_patterns.append("碰碰胡")
        self.early_birds = state.tiles_list[:3]
        del state.tiles_list[:3]
        hands = {str(i): list(p.hand_tiles) for i, p in enumerate(state.player_list)}
        self.phase = "early_hands"
        append_action_tick(state, ["changsha_early_hands", seat])
        await self.broadcast_event("early_hands", {"open_hands": hands})
        await self.present_opening_sleep(.6)
        self.birds_visible = True
        self.phase = "early_birds"
        append_action_tick(state, ["changsha_early_birds", seat, self.early_birds])
        await self.broadcast_event("early_birds", {"birds": self.early_birds, "seat": seat})
        await self.present_opening_sleep(1.5)

    async def draw_after_kong(self):
        state = self.state
        seat = state.current_player_index
        self.blind_kong = False
        if not state.pending_gang_forced_discard:
            if len(state.tiles_list) <= 1:
                await self.sea_bottom(start=seat)
                return
            if await self.before_draw("buzhang"):
                return
            tile = self.take_single_replacement()
            player = state.player_list[seat]
            player.hand_tiles.append(tile)
            player.has_draw_slot = True
            state.pending_gang_replacement_count = 0
            player_action_record_deal(state, deal_tile=tile, deal_type="gd")
            await state.broadcast_do_action(action_list=["deal_gang_tile"], action_player=seat, deal_tile=tile)
            await self.after_normal_draw(tile)
            return
        await self.prepare_kong_batch(seat)
        if self.public_kong_tiles:
            # 一次公开杠牌批次算一次实际取牌，不能让后续续杠仍冒充首摸地胡。
            self.note_actual_draw(seat)
        self.phase = "open_kong_public"
        await self.broadcast_event("kong_public", {
            "phase": "open_kong_public",
            "player_index": seat,
            "kong_tiles": list(self.public_kong_tiles),
            "kong_dice": list(self.kong_dice),
            "kong_positions": list(self.kong_positions),
            "pending_kong": dict(self.pending_kong) if self.pending_kong is not None else None,
            "blind_kong": False,
            "hidden_draw_pending": False,
            "remaining_tiles": len(state.tiles_list),
        })
        await self.resolve_kong_batch(self.public_kong_tiles)

    def begin_kong_presentation(self, tiles):
        self.public_kong_tiles = list(tiles)
        seat = self.state.current_player_index
        self.pending_kong = ({"player_index": seat, "river_start": len(self.state.player_list[seat].discard_tiles),
                              "discarded": False} if tiles else None)

    async def discard_batch(self, tiles, *, clear_pass=True):
        state = self.state
        seat = state.current_player_index
        for tile in tiles:
            state.player_list[seat].discard_tiles.append(tile)
        if self.pending_kong is not None and self.pending_kong["player_index"] == seat and list(tiles) == self.public_kong_tiles:
            self.pending_kong["discarded"] = True
        if tiles:
            self.first_draw_pending.discard(seat)
            append_action_tick(state, ["changsha_batch_discard", seat, list(tiles)])
            await state.broadcast_do_action(action_list=["cut"], action_player=seat,
                cut_tile=tiles[-1], cut_tiles=list(tiles), cut_class=True)
            if clear_pass:
                state.clear_hu_pass_after_own_discard(seat)

    async def wait_for_kong_display(self):
        # 纯展示时间不占玩家操作预算；恢复后再开他家胡窗，避免看牌时间被倒计时吃掉。
        await vote_checkpoint(self.state)
        await asyncio.sleep(1.2)
        await vote_checkpoint(self.state)

    async def resolve_kong_batch(self, tiles):
        try:
            await self.resolve_pending_kong_batch(tiles)
        finally:
            # 全桌都以这份权威状态收起待鸣牌标记，过牌、续杠、被吃碰和胡牌共用清理。
            self.pending_kong = None
            self.public_kong_tiles = []
            if self.state.game_status != "END":
                await self.broadcast_event("kong_clear", {"remaining_tiles": len(self.state.tiles_list)})

    def fail_early_birds(self, seat):
        player = self.state.player_list[seat]
        ways = self.ways(seat, self_draw=True, kong=True)
        if self.blind_failure_patterns is not None:
            # 空列表也表示闷杠。赔一份，不虚构胡张，不使用揭晓后的听口。
            patterns = list(self.blind_failure_patterns)
            if seat in self.reported_ready:
                patterns.append("报听")
            if seat in self.open_hands:
                patterns.append("明牌")
            group = {"patterns": patterns, "tiles": [], "fans": patterns + ways + ["闷杠"],
                     "context": [way for way in ways if way != "杠上开花"]}
        else:
            options = []
            for tile in sorted(self.waits(seat)):
                score, fans = self.result(seat, tile, ways=ways)
                if score:
                    options.append((tile, fans))
            best = max(options, key=lambda row: big_weight(row[1]))
            group = group_kong_wins([best], "杠上开花")[0]
        group["fans"].extend(["杠上开花"] * self.early_continuations)
        group["hand"] = list(player.hand_tiles)
        self.early_failure = {seat: [group]}
        self.payer = None
        self.state.hu_class = "liuju"
        self.state.game_status = "END"

    async def resolve_pending_kong_batch(self, tiles):
        state = self.state
        seat = state.current_player_index
        player = state.player_list[seat]
        state.pending_gang_replacement_count = 0
        state.pending_gang_forced_discard = False
        if not tiles and self.early_birds:
            self.fail_early_birds(seat)
            return
        if not tiles:
            state.game_status = "deal_card"
            self.phase = "playing"
            return
        rows = []
        for tile in tiles:
            score, fans = self.result(seat, tile, ways=self.ways(seat, self_draw=True, kong=True))
            if score:
                rows.append((tile, fans))
        if rows:
            self.targets[seat] = {"hu_self": list(dict.fromkeys(tile for tile, _ in rows))}
            try:
                if self.early_birds:
                    await self.wait_for_kong_display()
                    accept = True
                else:
                    answers = await self.run_stage("kong_self_win", {seat: ["hu_self", "pass"]},
                        lambda index: {"action_type": "hu_self" if player.is_bot else "pass"})
                    accept = answers[seat]["action_type"] == "hu_self"
            finally:
                self.targets[seat] = {}
            if accept:
                groups = group_kong_wins(rows, "杠上开花")
                for group in groups:
                    if self.blind_kong or self.blind_failure_patterns is not None:
                        group["fans"].append("闷杠")
                    group["fans"].extend(["杠上开花"] * self.early_continuations)
                    group["hand"] = list(player.hand_tiles) + [group["tiles"][0]]
                self.wins = {seat: groups}
                self.payer = None
                state.hu_class = "hu_self"
                state.game_status = "END"
                return
        await self.wait_for_kong_display()
        await self.discard_batch(tiles, clear_pass=False)
        if not self.early_birds and await self.claims(tiles, kong=True, allow_meld=False):
            return
        # 胡窗口全部结束后才提供续杠；每个候选只可使用一张补牌，不能改原手。
        continuation = {}
        for tile in tiles:
            for target, (action, ready) in self.kong_candidates(seat, player.hand_tiles + [tile]).items():
                if ready:
                    continuation.setdefault(target, (tile, action))
        if continuation and (not self.early_birds or len(state.tiles_list) > 1):
            self.targets[seat] = {} if self.early_birds else {"buzhang": sorted(continuation)}
            for target, (_, action) in sorted(continuation.items()):
                self.targets[seat].setdefault(action, []).append(target)
            answers = await self.run_stage("kong_continue", {seat: list(self.targets[seat]) + ["pass"]}, lambda index: {"action_type": "pass"})
            data = answers[seat]
            if data["action_type"] in self.targets[seat]:
                target = data["target_tile"]
                used_tile, _ = continuation[target]
                river = player.discard_tiles
                river.pop(len(river) - 1 - river[::-1].index(used_tile))
                player.hand_tiles.append(used_tile)
                player.has_draw_slot = True
                append_action_tick(state, ["changsha_kong_continue", seat, target, used_tile])
                await state.broadcast_do_action(action_list=["changsha_kong_continue"], action_player=seat,
                                                cut_tile=used_tile, cut_from_player=seat)
                if len(tiles) > 1:
                    state.clear_hu_pass_after_own_discard(seat)
                self.blind_kong = False
                if self.early_birds:
                    self.early_continuations += 1
                await self.declare_kong(seat, target, formal=data["action_type"] != "buzhang")
                return
        if self.early_birds:
            self.fail_early_birds(seat)
            return
        # 鸣牌阶段不再开启胡窗；按杠、碰、吃优先只执行一个副露。
        state.clear_hu_pass_after_own_discard(seat)
        await self.claims(tiles, allow_meld=True, suppress_hu=True)
        self.phase = "playing"
        await self.broadcast_phase_idle()

    async def sea_bottom(self, *, start):
        state = self.state
        if not state.tiles_list:
            state.game_status = "END"
            return
        # 记录原定摸海底者与首位听牌选过者，与经典双鸟统一流局定庄口径。
        state.sea_bottom_default_player_index = start
        state.sea_bottom_first_pass_player_index = None
        for offset in range(4):
            seat = (start + offset) % 4
            if not self.waits(seat):
                continue
            state.current_player_index = seat
            answers = await self.run_stage("sea_bottom", {seat: ["sea_bottom", "pass"]}, lambda index: {"action_type": "pass"})
            if answers[seat]["action_type"] != "sea_bottom":
                if state.sea_bottom_first_pass_player_index is None:
                    state.sea_bottom_first_pass_player_index = seat
                continue
            tile = state.tiles_list.pop(0)
            self.four_joy_revealed.pop(seat, None)
            self.sea_tile = tile
            state.sea_bottom_player_index = seat
            player = state.player_list[seat]
            self.note_actual_draw(seat)
            score, fans = self.result(seat, tile, ways=self.ways(seat, self_draw=True, sea=True))
            append_action_tick(state, ["changsha_sea_draw", seat, tile])
            player.hand_tiles.append(tile)
            player.has_draw_slot = True
            await state.broadcast_do_action(action_list=["deal_tile"], action_player=seat, deal_tile=tile)
            # 海底也是实际摸入手牌，凑齐第四张时先处理四喜，再决定终局胡牌。
            await self.four_joy(seat, [tile])
            if score:
                answers = await self.run_stage("sea_self_win", {seat: ["hu_self", "pass"]},
                    lambda index: {"action_type": "hu_self" if player.is_bot else "pass"})
                if answers[seat]["action_type"] == "hu_self":
                    self.wins = {seat: [{"patterns": fans, "fans": fans, "tiles": [tile], "hand": list(player.hand_tiles)}]}
                    self.payer = None
                    state.hu_class = "hu_self"
                    state.game_status = "END"
                    return
            player.hand_tiles.pop()
            clear_draw_slot(player)
            append_action_tick(state, ["changsha_sea_release", seat, tile])
            await self.discard_batch([tile])
            await self.claims([tile], allow_meld=False, sea=True)
            state.game_status = "END"
            return
        state.game_status = "END"

    async def settle(self):
        state = self.state
        results = self.early_failure or self.wins
        winners = list(results)
        self.next_dealer = winners[0] if len(winners) == 1 else self.payer
        birds = self.early_birds or state._draw_changsha_birds(2)
        if len(birds) == 1:
            birds *= 2
        elif not birds and self.sea_tile is not None:
            birds = [self.sea_tile, self.sea_tile]
        self.birds = birds
        origin = winners[0] if len(winners) == 1 else self.payer
        bird_seats = [state._changsha_bird_seat(tile, origin) for tile in birds]
        settlements = []
        for winner, groups in results.items():
            points = 0
            payers = [seat for seat in range(4) if seat != winner] if self.payer is None else [self.payer]
            details = []
            total = 0
            for payer in payers:
                # 付款者自己的报听、明牌只增加这一笔，不能让另外两家也一起升番。
                payer_weight = int(payer in self.reported_ready) + int(payer in self.open_hands)
                weights = [big_weight(group["fans"]) + payer_weight for group in groups]
                bases = [base_score(weight) for weight in weights]
                if state.big_hu_points_enabled and not self.early_failure:
                    points += sum(weights)
                base = sum(bases)
                hits = sum(position in (winner, payer) for position in bird_seats)
                payment = base * 2 ** hits
                if self.early_failure:
                    payment = -payment
                state.player_list[winner].score += payment
                state.player_list[payer].score -= payment
                details.append({"payer": payer, "group_bases": bases, "base": base, "hit_count": hits, "payment": payment})
                total += payment
            fans = [" + ".join(group["fans"]) for group in groups]
            if not self.early_failure:
                counter = state.player_list[winner].record_counter
                if self.payer is None:
                    counter.zimo_times += 1
                else:
                    counter.dianhe_times += 1
                    state.player_list[self.payer].record_counter.fangchong_times += 1
                    state.player_list[self.payer].record_counter.fangchong_score += total
                counter.recorded_fans.append(fans)
                counter.win_score += total
                counter.win_turn += state.xunmu
            settlements.append({"winner": winner, "groups": groups, "payer_details": details, "payment": total,
                                "combination_masks": [list(mask) for mask in state.player_list[winner].combination_mask]})
            if state.big_hu_points_enabled:
                state.player_list[winner].big_hu_points += points
                settlements[-1]["big_hu_gain"] = points
        append_action_tick(state, ["changsha_early_failure" if self.early_failure else "changsha_exchange_six_win", settlements, birds, origin, self.next_dealer])
        winner = winners[0]
        fan_display = []
        for item in settlements:
            if state.big_hu_points_enabled and not self.early_failure:
                fan_display.append(f"玩家{item['winner'] + 1} 大胡积分 +{item['big_hu_gain']}")
            if self.early_failure:
                break
            for group_index, group in enumerate(item["groups"], start=1):
                fan_display.append(f"玩家{item['winner'] + 1} 第{group_index}组: " + " + ".join(group["fans"]))
            for detail in item["payer_details"]:
                bases = " + ".join(str(value) for value in detail["group_bases"])
                fan_display.append(f"玩家{detail['payer'] + 1}付给玩家{item['winner'] + 1}: "
                    f"{bases} = {detail['base']}分，{detail['hit_count']}鸟乘{2 ** detail['hit_count']} = {detail['payment']}分")
        if self.early_failure:
            fan_display = [f"提前看鸟未开，赔付 {-settlements[0]['payment']} 分",
                           " + ".join(results[winner][0]["fans"])]
            for detail in settlements[0]["payer_details"]:
                fan_display.append(f"玩家{winner + 1}赔给玩家{detail['payer'] + 1} {-detail['payment']}分")
        await broadcast_result(state, hepai_player_index=None if self.early_failure else winner,
            player_to_score={p.player_index: p.score for p in state.player_list},
            hu_score=sum(item["payment"] for item in settlements),
            hu_fan=fan_display,
            hu_class=state.hu_class, hepai_player_hand=results[winner][0]["hand"],
            hepai_player_huapai=[], hepai_player_combination_mask=state.player_list[winner].combination_mask,
            score_changes=build_score_changes_dict(state.player_list, self.round_scores_before), bird_tiles=birds,
            hepai_tile=None if self.early_failure else results[winner][0]["tiles"][0], multi_ron=len(winners) > 1,
            simultaneous_hu_hands={index: groups[0]["hand"] for index, groups in self.wins.items()} if len(winners) > 1 else None,
            ron_discarder_index=self.payer,
            # 接炮已在战术申请阶段逐家报胡，结算不重复播放；自摸仍正常演出。
            silent=self.payer is not None or bool(self.early_failure),
            next_status="match_end" if state.current_round >= state_total_hands(state) else "round_end_by_ready")
        self.phase = "settlement"
        self.settlements = settlements
        return winners[0], sum(item["payment"] for item in settlements), fan_display, birds

    def kong_candidates(self, seat, hand=None, *, blind=False):
        player = self.state.player_list[seat]
        hand = list(player.hand_tiles if hand is None else hand)
        candidates = set(tile for tile, count in Counter(hand).items() if count == 4)
        candidates.update(int(meld[1:]) for meld in player.combination_tiles
                          if meld.startswith("k") and int(meld[1:]) in hand)
        result = {}
        for tile in sorted(candidates):
            remaining = list(hand)
            melds = list(player.combination_tiles)
            added = next((index for index, meld in enumerate(melds) if meld == f"k{tile}"), None)
            if added is not None:
                remaining.remove(tile)
                melds[added] = f"g{tile}"
                action = "jiagang"
            else:
                for _ in range(4):
                    remaining.remove(tile)
                melds.append(f"G{tile}")
                action = "angang"
            if blind:
                ready = any(self.waits(seat, remaining + [draw], melds) for draw in VALID_TILES
                            if Counter(remaining)[draw] < 4)
            else:
                ready = bool(self.waits(seat, remaining, melds))
            result[tile] = (action, ready)
        return result

    async def hand_action(self, *, first=False):
        state = self.state
        seat = state.current_player_index
        player = state.player_list[seat]
        self.targets[seat] = {}
        actions = ["cut"]
        # 自摸由三家付款；任一家声明使其付款升大胡，即可满足禁小胡家的胡牌资格。
        # 不把付款方声明加进赢家番型，结算仍逐家算分，未声明者保持小胡底分。
        payer_declared = any(payer != seat for payer in self.open_hands | self.reported_ready)
        result = (self.result(seat, player.hand_tiles[-1], hand=player.hand_tiles,
                             ways=self.ways(seat, first=first, self_draw=True),
                             ignore_small_hu_ban=payer_declared)
                  if first or player.has_draw_slot else (0, []))
        if result[0]:
            actions.insert(0, "hu_self")
        if len(state.tiles_list) > 1:
            for tile, (action, ready) in self.kong_candidates(seat).items():
                if ready:
                    self.targets[seat].setdefault(action, []).append(tile)
                if (not player.open_kong_locked and seat not in self.reported_ready
                        or player.open_kong_locked and ready):
                    self.targets[seat].setdefault("buzhang", []).append(tile)
        actions.extend(self.targets[seat])
        def default(index):
            if player.is_bot and "hu_self" in actions:
                return {"action_type": "hu_self"}
            discard = self.legal_cut_tiles(seat)[-1] if seat == 0 and self.dealer_report_pending else player.hand_tiles[-1]
            return {"action_type": "cut", "TileId": discard}
        answers = await self.run_stage("hand", {seat: actions}, default)
        data = answers[seat]
        if data["action_type"] != "buzhang":
            await self.close_redeal()
        if data["action_type"] == "hu_self":
            self.wins = {seat: [{"patterns": list(result[1]), "fans": list(result[1]), "tiles": [player.hand_tiles[-1]], "hand": list(player.hand_tiles)}]}
            self.payer = None
            state.hu_class = "hu_self"
            state.game_status = "END"
            self.dealer_report_pending = False
        elif data["action_type"] in ("angang", "jiagang", "buzhang"):
            await self.declare_kong(seat, data["target_tile"], formal=data["action_type"] != "buzhang")
        else:
            tile = data["TileId"]
            cut_data = {"TileId": tile, "cutClass": tile == player.hand_tiles[-1] and player.has_draw_slot,
                        "cutIndex": player.hand_tiles.index(tile)}
            cut = await apply_player_cut(state, seat, cut_data)
            if cut is None:
                raise ValueError("服务器已验证的换六张出牌无法执行")
            tile, is_draw_cut, cut_index = cut
            player.discard_tiles.append(tile)
            player_action_record_cut(state, cut_tile=tile, is_moqie=is_draw_cut)
            state.clear_hu_pass_after_own_discard(seat)
            self.update_waits(seat)
            self.first_draw_pending.discard(seat)
            if seat == 0:
                self.dealer_report_pending = False
                state.xunmu += 1
            await state.broadcast_do_action(action_list=["cut"], action_player=seat, cut_tile=tile,
                                            cut_class=is_draw_cut, cut_tile_index=cut_index)
            state.current_claim_cut_tile = tile
            state.game_status = "waiting_action_after_cut"
        self.targets[seat] = {}
        await self.broadcast_open_hand_if_needed(seat)
        self.phase = "playing"
        await self.broadcast_phase_idle()
