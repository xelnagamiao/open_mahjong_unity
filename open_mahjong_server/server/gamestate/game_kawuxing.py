"""Card Five turn rules, claims, and score transfers."""
import random

from ..game_calculation import kawuxing as rules
from .public.game_record_manager import append_action_tick
from .regional_turn_game import RegionalActionPolicy, RegionalTurnGame


class KawuxingActionPolicy(RegionalActionPolicy):
    def check_hand_action(self, state, index, *, is_get_gang_tile=False):
        actions = super().check_hand_action(state, index, is_get_gang_tile=is_get_gang_tile)
        options = actions[index]
        if index in state.declared_ready:
            options[:] = [action for action in options if action in ("hu_self", "cut")]
        elif "jiagang" in options and not state.can_add_kong(index, state.player_list[index].hand_tiles[-1]):
            options.remove("jiagang")
        return actions

    def check_after_cut(self, state, tile):
        actions = super().check_after_cut(state, tile)
        for seat, options in actions.items():
            if not options:
                continue
            if seat in state.declared_ready:
                options[:] = [action for action in options if action in ("hu", "pass")]
            elif "gang" in options:
                options.remove("peng")
                if state.last_discard_after_kong:
                    options.remove("gang")
            if options == ["pass"]:
                options.clear()
        return actions


class KawuxingSettlementPolicy:
    def build(self, state, winner_index, source, tile, *, payer_index=None):
        quote = state.quote(winner_index, source, tile, payer_index)
        if quote is None:
            raise ValueError("和牌未成立")
        return quote


class KawuxingGameState(RegionalTurnGame):
    rules = rules
    rule_version = "platform-composite-2026"

    def __init__(self, game_server=None, room_data=None, calculation_service=None, db_manager=None, gamestate_id="kawuxing-test"):
        data = dict(room_data or self._default_room_data(), room_rule="kawuxing")
        data.setdefault("sub_rule", rules.SUB_RULE)
        super().__init__(game_server, data, calculation_service, db_manager, gamestate_id)
        self.player_count = len(self.player_list)
        self.seat_count = self.player_count
        expected = {rules.SUB_RULE: 4, rules.THREE_PLAYER_SUB_RULE: 3}.get(self.sub_rule)
        if self.player_count != expected:
            raise ValueError("卡五星房间人数与子规则不符")
        self.dead_wall_count = 0
        self.hepai_limit = 1
        self.action_policy = KawuxingActionPolicy()
        self.settlement_policy = KawuxingSettlementPolicy()
        self.declared_ready = {}
        self.passed_fan_by_player = {}
        self.next_dealer = None
        self.kong_chain_index = 0
        self.kong_score_changes = [0] * self.seat_count
        self.last_discard_after_kong = False

    def initialize_round(self):
        if self.round_index == 1:
            self.dealer_index = random.Random(self.master_seed).randrange(self.seat_count)
        self.declared_ready.clear()
        self.passed_fan_by_player.clear()
        self.next_dealer = None
        self.kong_chain_index = 0
        self.kong_score_changes = [0] * self.seat_count
        self.last_discard_after_kong = False
        self.deal_round()

    def deal_round(self, flowers=()):
        self.reset_round_state()
        tile_source = rules.TILES_3 if self.seat_count == 3 else rules.TILES_4
        wall = [tile for tile in tile_source for _ in range(4)]
        rng = random.Random(self.round_random_seed)
        rng.shuffle(wall)
        # Shuffle fixes wall order, then the dealer's two dice fix the cut.
        cut = 2 * (rng.randint(1, 6) + rng.randint(1, 6))
        wall = wall[cut:] + wall[:cut]
        for size in (4, 4, 4, 1):
            for offset in range(self.seat_count):
                player = self.player_list[(self.dealer_index + offset) % self.seat_count]
                player.hand_tiles.extend(wall[:size])
                del wall[:size]
        dealer = self.player_list[self.dealer_index]
        dealer.hand_tiles.append(wall.pop(0))
        dealer.has_draw_slot = True
        self.tiles_list = wall
        self.game_status = "waiting_hand_action"

    def advance_dealer_after_round(self):
        if self.next_dealer is not None:
            self.dealer_index = self.next_dealer
        self.current_round += 1
        self.round_index += 1
        return self.dealer_index

    def can_add_kong(self, index, tile):
        player = self.player_list[index]
        return bool(self.tiles_list and player.has_draw_slot and player.hand_tiles
                    and tile == player.hand_tiles[-1] and f"k{tile}" in player.combination_tiles)

    def begin_hand_action(self, player_index=None, *, is_get_gang_tile=False):
        window = super().begin_hand_action(player_index, is_get_gang_tile=is_get_gang_tile)
        return self._offer_ready(window)

    def begin_only_cut(self, player_index):
        return self._offer_ready(super().begin_only_cut(player_index))

    def _offer_ready(self, window):
        index = window["player"]
        if self.ready_discards(index):
            window["actions"][index].append("kawuxing_liangdao")
        return window

    def _waits_after_discard(self, index, tile):
        player = self.player_list[index]
        if tile not in player.hand_tiles:
            return set()
        hand = list(player.hand_tiles)
        hand.remove(tile)
        return rules.waiting_tiles(hand, player.combination_tiles, player_count=self.seat_count)

    def ready_discards(self, index):
        if index in self.declared_ready or index != self.current_player_index:
            return []
        return sorted(tile for tile in set(self.player_list[index].hand_tiles) if self._waits_after_discard(index, tile))

    async def submit_action(self, index, action_type, **fields):
        player = self.player_list[index]
        if action_type == "kawuxing_liangdao" and fields.get("target_tile") not in self.ready_discards(index):
            raise ValueError("亮倒须打出一张使手牌进入听牌")
        if action_type == "cut" and index in self.declared_ready:
            if not player.has_draw_slot or fields.get("TileId") != player.hand_tiles[-1]:
                raise ValueError("亮倒后只能摸切")
            fields.update(cutClass=True, cutIndex=len(player.hand_tiles) - 1)
        if action_type == "jiagang" and not self.can_add_kong(index, fields.get("target_tile")):
            raise ValueError("只能用当次摸入的牌蓄杠")
        await super().submit_action(index, action_type, **fields)

    def _build_timeout_action(self, index):
        action = super()._build_timeout_action(index)
        if action and action["action_type"] == "cut" and index in self.declared_ready:
            hand = self.player_list[index].hand_tiles
            action.update(TileId=hand[-1], cutIndex=len(hand) - 1, cutClass=True)
        return action

    def apply_action_results(self, window, action_results, *, settlements=None):
        index = window.get("player")
        data = action_results.get(index, {})
        if window["status"] == "waiting_action_after_cut":
            tile = window["tile"]
            for actor, reply in action_results.items():
                if reply["action_type"] in ("peng", "gang") and "hu" in window["actions"][actor]:
                    self.pass_win(actor, "discard", tile, index)
        if data.get("action_type") == "kawuxing_liangdao":
            tile = data["target_tile"]
            waits = self._waits_after_discard(index, tile)
            if not waits or index in self.declared_ready:
                raise ValueError("此时不能亮倒")
            self.declared_ready[index] = sorted(waits)
            hand = list(self.player_list[index].hand_tiles)
            hand.remove(tile)
            if self._has_active_round_record():
                append_action_tick(self, ["kawuxing", "ready", index, sorted(hand), sorted(waits)])
            action_results = {**action_results, index: dict(data, action_type="cut", TileId=tile, cutIndex=-1, cutClass=False)}
        if data.get("action_type") == "jiagang":
            # Base records a tentative added kong. Only a finalized kong is paid.
            if not self.can_add_kong(index, data["target_tile"]):
                raise ValueError("只能用当次摸入的牌蓄杠")
        return super().apply_action_results(window, action_results, settlements=settlements)

    def apply_turn_action(self, index, action, *, tile=None, settlement=None):
        if action == "cut":
            self.last_discard_after_kong = self.hand_action_is_gang_draw.get(index, False)
        return super().apply_turn_action(index, action, tile=tile, settlement=settlement)

    def draw_after_discard_resolution(self, from_index):
        self.kong_chain_index = 0
        drawn = super().draw_after_discard_resolution(from_index)
        if drawn is not None:
            self.passed_fan_by_player.pop(self.current_player_index, None)
        return drawn

    def _draw_supplement_tile(self, index):
        drawn = super()._draw_supplement_tile(index)
        self.passed_fan_by_player.pop(index, None)
        return drawn

    def resolve_discard_claim_responses(self, discarder_index, tile, responses):
        result = super().resolve_discard_claim_responses(discarder_index, tile, responses)
        if result["action"] == "peng":
            self.kong_chain_index = 0
        return result

    def record_self_draw_win(self, winner_index, tile, settlement=None):
        super().record_self_draw_win(winner_index, tile, settlement)
        self.next_dealer = winner_index

    def _resolve_claim_wins(self, payer, tile, responses, source):
        winners = super()._resolve_claim_wins(payer, tile, responses, source)
        if winners:
            self.next_dealer = payer if len(winners) > 1 else winners[0]
        return winners

    def resolve_added_kong_responses(self, index, tile, responses, settlements=None):
        result = super().resolve_added_kong_responses(index, tile, responses, settlements)
        if result["robbed"]:
            self.emit_visible_action_payloads(dict(action="rob_kan", player=index, tile=tile, is_mo_gang=True))
        else:
            self._apply_kong_payment("jiagang", index)
            self.emit_visible_action_payloads(dict(action="jiagang", player=index, tile=tile,
                meld_code=result["previous_meld_code"], combination_mask=result["combination_mask"],
                is_mo_gang=True, finalized=True))
        return result

    def _apply_kong_payment(self, kind, actor, payer=None):
        points = rules.kong_points(kind, kong_index=self.kong_chain_index)
        self.kong_chain_index += 1
        if kind == "gang":
            changes = [0] * self.seat_count
            changes[payer] = -points
            changes[actor] = points
        else:
            changes = rules.self_draw_payments(actor, points, self.seat_count)
        self._apply_transfer("kong", changes, kind, actor, payer)

    def _apply_transfer(self, kind, changes, *details):
        for player, delta in zip(self.player_list, changes):
            player.score += delta
            self.kong_score_changes[player.player_index] += delta
        if self._has_active_round_record():
            append_action_tick(self, ["kawuxing", kind, *details, changes])

    def apply_deferred_score_changes(self):
        if self.deferred_scores_applied:
            return
        if self.ended_by == "wall" and self.declared_ready:
            first = next(iter(self.declared_ready))
            self._apply_transfer("ready_payment", [-n for n in rules.self_draw_payments(first, 1, self.seat_count)])
        super().apply_deferred_score_changes()
        for player in self.player_list:
            total = int(player.score_history[-1]) + self.kong_score_changes[player.player_index]
            player.score_history[-1] = f"{total:+03d}" if total else "0"

    def _score(self, index, source, tile):
        player = self.player_list[index]
        draw = source == "self_draw"
        hand = list(player.hand_tiles) + ([] if draw else [tile])
        after_kong = self.hand_action_is_gang_draw.get(index, False) if draw else (
            source == "discard" and self.last_discard_after_kong)
        return rules.score(hand, player.combination_tiles, winning_tile=tile, self_draw=draw,
            after_kong=after_kong, robbed_kong=source == "rob_kong",
            declared_ready=index in self.declared_ready, player_count=self.seat_count)

    def quote(self, index, source, tile, payer=None):
        result = self._score(index, source, tile)
        if result is None:
            return None
        if source != "self_draw" and result.points <= self.passed_fan_by_player.get(index, 0):
            return None
        changes = (rules.self_draw_payments(index, result.points, self.seat_count) if source == "self_draw"
                   else rules.ron_payments(index, payer, result.points, self.seat_count))
        return dict(is_win=True, points=result.points, fan_ids=list(result.fans), fan_names=list(result.fans),
                    source=source, score_changes=changes, responsible=payer)

    def pass_win(self, index, source, tile, payer):
        quote = self.quote(index, source, tile, payer)
        if quote is not None:
            self.passed_fan_by_player[index] = quote["points"]

    def extra_game_info(self, viewer_index, *, reveal_final=False):
        phase = self.game_status
        claim = phase in ("waiting_action_after_cut", "waiting_action_qianggang")
        window = self.live_pending_window or {}
        return dict(hepai_limit=1, detailed_config=self.detailed_config,
            regional_turn=dict(phase=phase, dealer=self.dealer_index, declared_ready=list(self.declared_ready),
                ready_discards=self.ready_discards(viewer_index) if viewer_index is not None and
                    phase in ("waiting_hand_action", "onlycut_after_action") else [],
                ready_hands={seat: sorted(self.player_list[seat].hand_tiles[:len(self.player_list[seat].hand_tiles)
                    - self.player_list[seat].has_draw_slot]) for seat in self.declared_ready},
                passed_fan_by_player=[self.passed_fan_by_player.get(seat, 0) for seat in range(self.seat_count)],
                payer=window.get("player") if claim else None, claim_tile=window.get("tile") if claim else None,
                after_kong=[self.hand_action_is_gang_draw.get(seat, False) for seat in range(self.seat_count)],
                discard_after_kong=phase == "waiting_action_after_cut" and self.last_discard_after_kong,
                self_has_draw_slot=viewer_index is not None and self.player_list[viewer_index].has_draw_slot))

    def record_visible_action(self, action_info):
        action = action_info.get("action")
        actor = action_info.get("player")
        if action == "angang":
            self._apply_kong_payment(action, actor)
        elif action == "gang":
            self._apply_kong_payment(action, actor, action_info["cut_from_player"])
        elif action == "rob_kan" and self._has_active_round_record():
            append_action_tick(self, ["kawuxing", "rob_kan", actor, action_info["tile"]])
        super().record_visible_action(action_info)

    def emit_visible_action_payloads(self, action_info, *, reveal_final=False):
        if action_info.get("action") == "jiagang" and not action_info.get("finalized"):
            return []
        return super().emit_visible_action_payloads(action_info, reveal_final=reveal_final)

    def persist_game_record(self):
        if self.db_manager is not None and self.game_record:
            return self.db_manager.store_new_chinese_game_record(
                self.game_record, self.player_list, self.room_type, f"{self.max_round}/{self.seat_count}")
