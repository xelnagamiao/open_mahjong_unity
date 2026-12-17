"""Guangdong Standard action policy on the shared Guangdong turn executor."""

import asyncio
import random
from dataclasses import replace

from ...game_calculation.calc_executor import run_room_calc_cpu
from ...game_calculation.guangdong import standard as book
from ...game_calculation.guangdong.config import TILES
from ...game_calculation.guangdong.settlement import refund_kongs
from ...database.fulu_utils import record_fulu_rounds_for_players
from ..game_guobiao.combination_mask_view import build_revealed_angang_masks
from ..game_taiwan.TaiwanGameState import TaiwanGameState
from ..game_tuidao.result import broadcast_result
from ..public.game_record_manager import append_action_tick, player_action_record_hu, player_action_record_round_end
from ..public.local_hint_context import hint_context
from ..public.random_seed_manager import derive_round_seed
from ..public.round_end_timing import liuju_ready_wait_seconds
from .GuangdongGameState import GuangdongGameState


class GuangdongStandardGameState(GuangdongGameState):
    profile = book.SUB_RULE
    multi_win_mode = "multiple_winners"
    concealed_kongs_public = False
    claims = ("chi_left", "chi_mid", "chi_right")

    @staticmethod
    def normalize_room_config(raw, sub_rule):
        return book.normalize_config(raw)

    def __init__(self, game_server, room_data, calculation_service, db_manager, gamestate_id):
        super().__init__(game_server, {**room_data, "tactical_call": False},
                         calculation_service, db_manager, gamestate_id)
        self.hepai_limit = 0
        self.rules = replace(self.rules, dead_wall_count=book.WALL_RESERVE)
        self.dead_wall_count = book.WALL_RESERVE
        from .standard_bot import standard_bot_action
        self.smart_bot_action = standard_bot_action

    def _reset_taiwan_players(self):
        super()._reset_taiwan_players()
        self.last_wall_drawer = None
        self.opening_dice = []
        self._settled = False
        for player in self.player_list:
            player.passed_win = False

    def _arrange_players(self, rng):
        # Python's stable sort resolves equal rolls in original seating order.
        self.player_list.sort(key=lambda _: rng.randint(1, 6) + rng.randint(1, 6), reverse=True)

    def init_tiles(self):
        self.round_random_seed = derive_round_seed(self.master_seed, self.round_index)
        rng = random.Random(self.round_random_seed)
        wall = book.wall_tiles()
        rng.shuffle(wall)
        self.opening_dice = [rng.randint(1, 6), rng.randint(1, 6)]
        cut = ((sum(self.opening_dice) - 1) % 4 * 17 + min(self.opening_dice)) * 2
        wall = wall[cut:] + wall[:cut]
        head = 0
        for _ in range(3):
            for player in self.player_list:
                player.hand_tiles.extend(wall[head:head + 4])
                head += 4
        self.player_list[0].hand_tiles.extend((wall[head], wall[head + 4]))
        for offset, player in enumerate(self.player_list[1:], 1):
            player.hand_tiles.append(wall[head + offset])
        self.tiles_list = wall[head + 5:]

    def build_concealed_kong_mask(self, tiles):
        return TaiwanGameState.build_concealed_kong_mask(self, tiles)

    def refresh_waits(self, index):
        player = self.player_list[index]
        player.waiting_tiles = book.structural_waits(player.hand_tiles, player.combination_tiles)
        return player.waiting_tiles

    def scoring_context(self, index, source, *, prediction=False):
        player = self.player_list[index]
        self_draw = source == "self_draw"
        first_draw = self_draw and not prediction and not self.table_claim_or_kong
        return book.Context(source=source, last_tile=not self.can_take_normal_tile(),
            kong_flower=self_draw and not prediction and self.last_draw_after_kong,
            heavenly=first_draw and index == 0 and self.opening_dealer_action,
            earthly=first_draw and index != 0 and player.discard_count == 0
                    and player.normal_draw_count == 1 and not self.last_draw_after_kong,
            allow_chicken_discard=self.rules_dict["allow_chicken_discard"],
            disable_discard_win=self.rules_dict["disable_discard_win"])

    def score_candidate(self, index, source, tile=None, *, ignore_pass=False, **_):
        player = self.player_list[index]
        if "peida" in player.tag_list or source != "self_draw" and player.passed_win and not ignore_pass:
            return None
        hand = list(player.hand_tiles)
        if source == "self_draw":
            tile = tile or player.last_drawn_tile or (hand[-1] if hand else None)
        else:
            if tile not in TILES:
                return None
            hand.append(tile)
        key = (tuple(sorted(hand)), tuple(player.combination_tiles), tile, self.scoring_context(index, source))
        if key in self._candidate_cache:
            return self._candidate_cache[key]
        return book.score(hand, player.combination_tiles, winning_tile=tile, context=key[-1])

    async def _prepare_score_candidates(self, queries):
        pending = [key for key in queries if key not in self._candidate_cache]
        if pending:
            results = await run_room_calc_cpu(self, book.evaluate_score_batch, pending)
            if len(self._candidate_cache) + len(pending) > 32:
                self._candidate_cache.clear()
            self._candidate_cache.update(zip(pending, results))

    def _liability_payer_for_win(self, *args):
        return None

    async def _process_drawn_flowers(self, index, origin):
        self.player_list[index].passed_win = False
        if not self.can_take_normal_tile():
            self.last_wall_drawer = index
        return await super()._process_drawn_flowers(index, origin)

    def _clear_passed_wins(self):
        for player in self.player_list:
            player.passed_win = False

    def enter_water(self, index):
        # Only offered wins reach this hook. A shape below the current eligibility
        # gate never sets the flag, and another player's draw does not clear it.
        self.player_list[index].passed_win = True
        return False

    def _finalize_ready_after_discard(self, index, declared):
        pass

    def _remember_claim_liability(self, *args):
        self._clear_passed_wins()

    def _claim_actions(self, tile, source):
        result = super()._claim_actions(tile, source)
        if (source == "discard" and self.can_take_normal_tile()
                and self.rules_dict["allow_chow"] and tile in TILES and tile < 40):
            index = (self.current_player_index + 1) % 4
            player = self.player_list[index]
            if "peida" not in player.tag_list:
                for action in self.claims:
                    _, needed, _ = self._claim_mask(action, tile, "left")
                    if all(t in TILES and t // 10 == tile // 10 and t in player.hand_tiles for t in needed):
                        result[index].insert(0, action)
                if result[index] and "pass" not in result[index]:
                    result[index].append("pass")
        return result

    async def execute_claim(self, index, action):
        river = self.player_list[self.current_player_index].discard_tiles
        if not river or action not in (*self.claims, "peng", "gang"):
            return
        tile = river[-1]
        if action not in self.check_discard_actions(tile)[index]:
            return
        before = len(self.player_list[index].combination_tiles)
        payer = self.current_player_index
        await TaiwanGameState.execute_claim(self, index, action)
        if len(self.player_list[index].combination_tiles) > before:
            if action == "gang":
                await self._pay_kong(index, "direct", tile, payer=payer)

    async def execute_angang(self, index, tile):
        if self.kong_allowed(index, tile, "concealed"):
            self._clear_passed_wins()
            await super().execute_angang(index, tile)

    async def finalize_jiagang(self):
        pending = self._pending_jiagang
        await TaiwanGameState.finalize_jiagang(self)
        if pending:
            self._clear_passed_wins()
            await self._pay_kong(pending["player_index"], "added", pending["normal"])

    def next_dealer(self):
        if len(self.pending_winners) > 1:
            return self.pending_winners[0]["payer"]
        if self.pending_winners:
            return self.pending_winners[0]["index"]
        return self.last_wall_drawer if self.last_wall_drawer is not None else 0

    def public_guangdong_state(self):
        state = super().public_guangdong_state()
        state["edition"] = book.EDITION
        # A concealed kong still contributes public point changes.
        for item in state["kong_ledger"]:
            if item["kind"] == "concealed":
                item["tile"] = None
        return state

    def build_record_round_fields(self):
        return {**super().build_record_round_fields(), "opening_dice": self.opening_dice}

    def local_context(self, index):
        player = self.player_list[index]
        hand = sorted(player.hand_tiles)
        request = hint_context(self.profile, hand, player.combination_tiles,
            allow_chicken_discard=self.rules_dict["allow_chicken_discard"],
            disable_discard_win=self.rules_dict["disable_discard_win"],
            passed_win=player.passed_win, last_tile=not self.can_take_normal_tile(),
            rob_kong=self.game_status == "waiting_action_qianggang",
            kong_flower=index == self.current_player_index and self.last_draw_after_kong)["local_request"]
        return dict(hand=hand, melds=list(player.combination_tiles), local_request=request)

    def claim_clock_fields(self, player, reconnecting=False):
        fields = super().claim_clock_fields(player, reconnecting=reconnecting)
        self.record_local_context(player.player_index)
        return {**fields, **self.build_private_game_info_fields(player.player_index)}

    async def _settle_hand(self, scores_before):
        match_end = self.current_round >= self.max_round * 4
        if self._settled:
            return match_end
        self._settled = True
        next_status = "match_end" if match_end else "round_end_by_ready"
        kongs = refund_kongs(self.kong_ledger)
        masks = build_revealed_angang_masks(self.player_list)
        total = lambda: {p.player_index: p.score - scores_before[p.original_player_index] for p in self.player_list}
        common = {"edition": book.EDITION, "kong_changes": [-kongs[i] for i in range(4)],
                  "next_dealer": self.next_dealer()}
        if self.pending_winners:
            tiles = self.tiles_list[:self.rules_dict["horse_count"]]
            del self.tiles_list[:len(tiles)]
            buyer, hits, payments = book.win_payments(self.pending_winners, tiles,
                discard_multiplier=self.rules_dict["discard_multiplier"], base_unit=book.BASE_UNIT)
            multi = len(self.pending_winners) > 1
            for n, (item, (changes, horse_changes)) in enumerate(zip(self.pending_winners, payments)):
                index, payer, detail = item["index"], item["payer"], item["detail"]
                winner = self.player_list[index]
                self_draw = item["source"] == "self_draw"
                ron = item["source"] == "discard"
                final = n == len(self.pending_winners) - 1
                horses = {"winner": buyer, "tiles": tiles, "hits": hits, "changes": horse_changes, "payer": payer}
                if n == 0 and tiles:
                    append_action_tick(self, ["guangdong", "horses", horses])
                for i, value in enumerate(changes):
                    self.player_list[i].score += value
                result = {**common, **detail, "horses": horses, "win_changes": changes, "round_changes": total()}
                append_action_tick(self, ["guangdong", "settlement", result])
                names = detail["fan_names"]
                counter = winner.record_counter
                counter.recorded_fans.append(names)
                counter.win_score += changes[index]
                counter.win_turn += self.xunmu
                if self_draw:
                    counter.zimo_times += 1
                else:
                    counter.dianhe_times += 1
                    self.player_list[payer].record_counter.fangchong_times += 1
                    self.player_list[payer].record_counter.fangchong_score -= changes[payer]
                player_action_record_hu(self, hu_class=item["hu_class"], hu_score=detail["base_score"],
                    hu_fan=names, hepai_player_index=index, score_changes=changes, hepai_tile=item["tile"],
                    multi_ron=multi, ron_discarder_index=payer if ron else None,
                    recycle_discard=final if ron else None)
                await broadcast_result(self, hepai_player_index=index, hu_score=detail["base_score"],
                    hu_fan=names, hu_class=item["hu_class"], hepai_tile=item["tile"],
                    hepai_player_hand=list(winner.hand_tiles) + ([] if self_draw else [item["tile"]]),
                    hepai_player_huapai=[], hepai_player_combination_mask=winner.combination_mask,
                    player_to_score={p.player_index: p.score for p in self.player_list},
                    score_changes={p.original_player_index: changes[p.player_index] for p in self.player_list},
                    revealed_angang_masks=masks, multi_ron=multi,
                    is_qianggang=item["source"] == "robbing_kong",
                    ron_discarder_index=payer, recycle_discard=final if ron else None,
                    guangdong_result=result, next_status=next_status if final else "round_continue")
                if not (match_end and final):
                    await self.run_hu_result_ready_phase(len(names))
        else:
            if any(kongs.values()):
                for i, value in kongs.items():
                    self.player_list[i].score += value
                append_action_tick(self, ["guangdong", "refund_kongs", [kongs[i] for i in range(4)]])
            self.hu_class = "liuju"
            self._record_liuju(self.draw_reason)
            await broadcast_result(self, hu_class="liuju", score_changes={i: 0 for i in range(4)},
                player_to_score={p.player_index: p.score for p in self.player_list},
                gang_refund_changes={p.original_player_index: kongs[p.player_index] for p in self.player_list},
                revealed_angang_masks=masks, next_status=next_status,
                guangdong_result={**common, "draw": True, "round_changes": total()})
            await asyncio.sleep(liuju_ready_wait_seconds())
        for player in self.player_list:
            change = player.score - scores_before[player.original_player_index]
            player.score_history.append(f"{change:+d}" if change else "0")
            player.round_number_history.append(self.current_round)
            player.record_counter.round_score_total += change
        record_fulu_rounds_for_players(self.player_list)
        player_action_record_round_end(self)
        return match_end
