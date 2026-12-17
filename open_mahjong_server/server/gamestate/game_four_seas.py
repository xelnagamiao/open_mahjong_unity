from ..game_calculation import four_seas as rules
from .game_zhongyong import broadcast
from .public.game_record_manager import append_action_tick, player_action_record_reset
from .regional_turn_game import RegionalTurnGame


class FourSeasGameState(RegionalTurnGame):
    rules = rules
    rule_version = "four-seas-3.3"
    starting_score = 1000
    transfer_seconds = 2.75

    def __init__(self, game_server=None, room_data=None, calculation_service=None, db_manager=None,
                 gamestate_id="four-seas-test"):
        data = dict(room_data or self._default_room_data(), room_rule="new_chinese", sub_rule=rules.SUB_RULE)
        if room_data is None:
            data["game_round"] = 2
        super().__init__(game_server, data, calculation_service, db_manager, gamestate_id)
        self.high_minimum = self.detailed_config.get("high_minimum", False)
        self.hepai_limit = 40 if self.high_minimum else 20
        self.dead_wall_count = 0 if self.high_minimum else 14
        for player in self.player_list:
            player.score = self.starting_score

    def initialize_round(self):
        self.deal_round()
        self.dead_wall_count = 0 if self.high_minimum else 14
        self.buried = []
        self.revealed_buried = []
        self.revealing_buried = False
        self.transferred = None
        self.kong_stock = self.dead_wall_count
        self.initial_waits = {}

    def begin_round_play(self):
        return dict(status="four_seas_transfer", player=self.dealer_index,
                    actions={i: ["four_seas_transfer", "four_seas_pass"] for i in range(4)})

    def emit_window_payloads(self, window):
        if window.get("status") != "four_seas_transfer":
            return super().emit_window_payloads(window)
        payloads = [broadcast.ask_action_payload(self, seat, actions, action_player_index=seat)
                    for seat, actions in self.action_dict.items()]
        self.outbound_payloads.extend(payloads)
        return payloads

    def build_pending_action_payload(self, index):
        if self.game_status == "four_seas_transfer" and self.action_dict.get(index):
            return broadcast.ask_action_payload(self, index, self.action_dict[index], action_player_index=index)
        return super().build_pending_action_payload(index)

    def _finish_transfer(self, replies):
        choices = {i: action["target_tile"] for i, action in replies.items()
                   if action.get("action_type") == "four_seas_transfer"}
        if len(choices) < 2:
            choices.clear()
        seats = sorted(choices)
        dealer_hand = self.player_list[self.dealer_index].hand_tiles
        dealer_keeps_draw = self.dealer_index in choices and (
            choices[self.dealer_index] != dealer_hand[-1] or choices[self.dealer_index] in dealer_hand[:-1])
        for index, tile in choices.items():
            self.player_list[index].hand_tiles.remove(tile)
        for i, index in enumerate(seats):
            recipient = self.player_list[seats[(i + 1) % len(seats)]]
            if recipient.has_draw_slot and dealer_keeps_draw:
                recipient.hand_tiles.insert(12, choices[index])
            else:
                recipient.hand_tiles.append(choices[index])
        self.transferred = [choices.get(i, 0) for i in range(4)]
        self.initial_waits = {i: rules.waiting_tiles(p.hand_tiles) for i, p in enumerate(self.player_list)
                              if i != self.dealer_index}
        self.emit_visible_action_payloads(dict(action="four_seas_transferred", player=self.dealer_index))
        if choices:
            self.outbound_payloads.append({"_pause": self.transfer_seconds})
        return self.open_action_window(super().begin_round_play())

    def _build_timeout_action(self, index):
        if self.game_status == "four_seas_transfer":
            self.action_dict[index] = []
            self.waiting_players_list.remove(index)
            return dict(player_index=index, action_type="four_seas_pass")
        return super()._build_timeout_action(index)

    async def submit_action(self, player_index, action_type, **fields):
        if action_type in ("four_seas_transfer", "four_seas_bury"):
            tile = fields.get("target_tile")
            if type(tile) is not int or tile not in self.player_list[player_index].hand_tiles:
                raise ValueError("请选择一张手牌")
        if not self.action_queues[player_index].empty():
            raise ValueError("本次操作已提交")
        await super().submit_action(player_index, action_type, **fields)

    def open_action_window(self, window):
        options = (window.get("actions") or {}).get(window.get("player"), [])
        if "cut" in options and not any(i == window["player"] for i, _ in self.buried + self.revealed_buried):
            options.append("four_seas_bury")
        if not self.high_minimum and not self.kong_stock:
            for actions in (window.get("actions") or {}).values():
                actions[:] = [a for a in actions if a not in ("gang", "angang", "jiagang")]
                if actions == ["pass"]:
                    actions.clear()
        return super().open_action_window(window)

    def _draw_supplement_tile(self, player_index):
        if self.kong_stock:
            self.dead_wall_count -= 1
            self.kong_stock -= 1
        return super()._draw_supplement_tile(player_index)

    def begin_only_cut(self, player_index):
        window = super().begin_only_cut(player_index)
        actions = self.action_policy.check_hand_action(self, player_index)[player_index]
        window["actions"][player_index].extend(a for a in actions if a in ("angang", "jiagang"))
        return window

    def draw_after_discard_resolution(self, from_index):
        tile = super().draw_after_discard_resolution(from_index)
        if tile is not None:
            self.player_list[self.current_player_index].discard_win_lockout_tiles.clear()
        return tile

    def clear_lockout_on_discard(self, player_index, discarded_tile):
        wait = self.action_policy.refresh_waiting_tiles(self, player_index)
        if discarded_tile in wait:
            self.player_list[player_index].discard_win_lockout_tiles.add(discarded_tile)

    def can_win_by_discard(self, player_index, tile):
        return tile not in self.player_list[player_index].discard_win_lockout_tiles

    def pass_win(self, index, source, tile, payer):
        if self.quote(index, source, tile, payer) is not None:
            self.add_discard_win_lockout(index, tile)

    def resolve_discard_win_responses(self, discarder_index, tile, responses, settlements=None):
        for index, actions in (self.live_pending_window or {}).get("actions", {}).items():
            if "hu" in actions and responses.get(index) not in ("hu", "pass"):
                self.pass_win(index, "discard", tile, discarder_index)
        return super().resolve_discard_win_responses(discarder_index, tile, responses, settlements)

    def _window_after_draw_result(self, result, reason, extra):
        if self.ended_by == "wall" and self.buried:
            return self.reveal_buried()
        return super()._window_after_draw_result(result, reason, extra)

    def reveal_buried(self):
        if not self.buried:
            return self._end_window()
        payer, tile = self.buried.pop(0)
        self.revealing_buried = True
        self.revealed_buried.append((payer, tile))
        self.game_status = "waiting_action_after_cut"
        self.current_player_index = payer
        self.player_list[payer].discard_tiles.append(tile)
        self.emit_visible_action_payloads(dict(action="four_seas_reveal", player=payer, tile=tile))
        actions = {}
        for index in range(4):
            if index != payer and self.quote(index, "buried", tile, payer) is not None:
                actions[index] = ["hu", "pass"]
        return dict(status="waiting_action_after_cut", player=payer, tile=tile, actions=actions, buried=True)

    def apply_action_results(self, window, action_results, *, settlements=None):
        if window["status"] == "four_seas_transfer":
            return self._finish_transfer(action_results)
        if window.get("buried"):
            payer, tile = window["player"], window["tile"]
            responses = {i: action["action_type"] for i, action in action_results.items()}
            winners = self._resolve_claim_wins(payer, tile, responses, "buried")
            if not winners:
                return self.open_action_window(self.reveal_buried())
            self.player_list[payer].discard_tiles.pop()
            for winner in winners:
                self.emit_visible_action_payloads(dict(action=broadcast._settlement_hu_class(
                    self._latest_hu_settlement_for(winner)), player=winner, tile=tile), reveal_final=True)
            return self.open_action_window(self._end_window())
        index = window.get("player")
        data = action_results.get(index, {})
        if data.get("action_type") == "four_seas_bury":
            player = self.player_list[index]
            tile = data["target_tile"]
            drawn_burial = player.has_draw_slot and tile == player.hand_tiles[-1] and tile not in player.hand_tiles[:-1]
            player.hand_tiles.remove(tile)
            player.has_draw_slot = False
            self.buried.append((index, tile))
            self._mark_opening_action()
            self.emit_visible_action_payloads(dict(action="four_seas_buried", player=index, tile=tile,
                                                    cutClass=drawn_burial))
            drawn = self.draw_after_discard_resolution(index)
            following = self._window_after_draw_result(dict(draw_player=self.current_player_index if drawn else None,
                drawn_tile=drawn), "buried_discard", {})
            if drawn is not None:
                self.emit_visible_action_payloads(dict(action="deal_tile", player=self.current_player_index, tile=drawn))
            return self.open_action_window(following)
        return super().apply_action_results(window, action_results, settlements=settlements)

    def hint_context(self, viewer_index=None):
        window = self.live_pending_window or {}
        pending_claim = self.game_status in ("waiting_action_after_cut", "waiting_action_qianggang")
        return dict(phase="four_seas_reveal" if self.revealing_buried else self.game_status,
                    claim_tile=window.get("tile") if pending_claim else None,
                    payer=window.get("player") if pending_claim else None,
                    opening_action_taken=self.opening_action_taken,
                    natural_draws=[self.natural_draw_count[i] for i in range(4)], dealer=self.dealer_index,
                    after_kong=[bool(self.hand_action_is_gang_draw.get(i)) for i in range(4)],
                    first_waits=sorted(self.initial_waits.get(viewer_index, ())) if viewer_index is not None else None)

    def extra_game_info(self, viewer_index, *, reveal_final=False):
        return dict(hepai_limit=self.hepai_limit, detailed_config=self.detailed_config,
                    regional_turn=dict(self.hint_context(viewer_index),
                        transfer=self.transferred, transfer_seconds=self.transfer_seconds,
                        self_has_draw_slot=(viewer_index is not None and self.player_list[viewer_index].has_draw_slot),
                        buried=[(i, tile if i == viewer_index or reveal_final else 0) for i, tile in self.buried],
                        revealed=self.revealed_buried,
                        passed=sorted(self.player_list[viewer_index].discard_win_lockout_tiles)
                        if viewer_index is not None else None))

    def emit_visible_action_payloads(self, action_info, *, reveal_final=False):
        payloads = super().emit_visible_action_payloads(action_info, reveal_final=reveal_final)
        for index, payload in enumerate(payloads):
            if action_info.get("action") == "angang":
                payload["do_action_info"]["combination_target"] = action_info.get("meld_code")
            elif action_info.get("action") == "four_seas_buried":
                payload["do_action_info"]["cut_tile"] = action_info["tile"] if index == action_info["player"] else 0
                if index != action_info["player"]:
                    payload["tile"] = None
            elif action_info.get("action") == "four_seas_reveal":
                payload["do_action_info"]["cut_tile"] = action_info["tile"]
        return payloads

    def record_visible_action(self, action_info):
        if self._has_active_round_record():
            action = action_info.get("action")
            if action == "four_seas_transferred":
                append_action_tick(self, ["four_seas", "transfer", self.transferred])
                player_action_record_reset(self, self.dealer_index)
                return
            if action in ("four_seas_buried", "four_seas_reveal"):
                append_action_tick(self, ["four_seas", "bury" if action == "four_seas_buried" else "reveal",
                                          action_info["player"], action_info["tile"], bool(action_info.get("cutClass"))])
                return
        super().record_visible_action(action_info)
        if self._has_active_round_record() and action_info.get("action") in {"cut", "deal_tile", "deal_gang_tile", "jiagang"}:
            context = self.hint_context()
            action = action_info.get("action")
            if action in ("cut", "jiagang"):
                context.update(payer=action_info["player"], claim_tile=action_info["tile"])
            append_action_tick(self, ["four_seas", "state", dict(context,
                first_waits_by_player=[sorted(self.initial_waits.get(i, ())) for i in range(4)],
                passed_by_player=[sorted(p.discard_win_lockout_tiles) for p in self.player_list])])

    def spectator_record_tick(self, tick):
        if tick[:2] == ["four_seas", "bury"]:
            return [*tick[:3], 0, *tick[4:]]
        if tick[:2] == ["four_seas", "state"]:
            return [*tick[:2], {"phase": tick[2]["phase"]}]
        return tick

    def declare_concealed_kong(self, index, tile):
        result = super().declare_concealed_kong(index, tile)
        self.player_list[index].combination_mask[-1][:] = [2, tile, 0, tile, 0, tile, 2, tile]
        return result

    def quote(self, index, source, tile, payer=None):
        player = self.player_list[index]
        draw = source == "self_draw"
        if not draw and not self.can_win_by_discard(index, tile):
            return None
        context = []
        early = index != self.dealer_index and not player.combination_tiles
        natural = self.natural_draw_count[index]
        if source == "rob_kong":
            context.append("金鸡夺食")
        if source == "discard" and early and natural == 0 and tile in self.initial_waits.get(index, ()):
            context.append("人和")
        if draw and self.hand_action_is_gang_draw[index]:
            context.append("岭上开花")
        elif draw and early and natural == 1 and tile in self.initial_waits.get(index, ()):
            context.append("地和")
        elif draw and index == self.dealer_index and not self.opening_action_taken:
            context.append("天和")
        if len(self.tiles_list) == self.dead_wall_count and source in ("self_draw", "discard"):
            context.append("海底捞月" if draw else "河底摸鱼")
        hand = player.hand_tiles if draw else player.hand_tiles + [tile]
        quote = rules.score(hand, player.combination_tiles, seat_wind=41 + index, circumstances=context)
        points = rules.points_for_claim(quote, self_draw=draw, high=self.high_minimum, buried=source == "buried")
        if points is None:
            return None
        fans = list(quote.fans)
        if source == "buried":
            fans.append("柳暗花明")
        return dict(points=points, fan_ids=fans, renhe="人和" in context, source=source,
                    score_changes=rules.self_draw_payments(index, points) if draw else None)

    def allocate_claim_points(self, payer, winners):
        ron_claims = {index: quote["points"] for index, quote in winners if not quote["renhe"]}
        portions = rules.ron_payments(payer, ron_claims)
        for index, quote in winners:
            quote["score_changes"] = (rules.self_draw_payments(index, quote["points"])
                                      if quote["renhe"] else portions[index])
