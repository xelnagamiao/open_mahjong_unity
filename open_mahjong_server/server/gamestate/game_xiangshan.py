import random

from ..game_calculation import xiangshan as rules
from .public.game_record_manager import (append_action_tick, player_action_record_angang,
                                         player_action_record_buhua, player_action_record_deal, player_action_record_reset)
from .regional_turn_game import RegionalTurnGame


class XiangshanGameState(RegionalTurnGame):
    rules = rules
    rule_version = rules.RULE_VERSION
    use_flowers = True

    def __init__(self, game_server=None, room_data=None, calculation_service=None, db_manager=None,
                 gamestate_id="xiangshan-test"):
        data = dict(room_data or self._default_room_data(), room_rule="xiangshan", sub_rule=rules.SUB_RULE, game_round=4)
        data["detailed_config"] = {"rule_version": self.rule_version}
        super().__init__(game_server, data, calculation_service, db_manager, gamestate_id)
        self.dead_wall_count = 0
        self.hepai_limit = 1
        rng = random.Random(self.master_seed)
        dice = [(rng.randint(1, 6) + rng.randint(1, 6), rng.random(), player) for player in self.player_list]
        self.player_list = [item[2] for item in sorted(dice, reverse=True)]
        for index, player in enumerate(self.player_list):
            player.player_index = player.original_player_index = index

    def initialize_round(self):
        self.deal_round(rules.FLOWERS)
        self.dealings = [[0] * 4 for _ in range(4)]
        self.open_kong_source = None
        self.discard_after_kong = None
        self.reveal_next_kong = False
        self.recent_kong_reveals = []
        for player in self.player_list:
            player.huapai_list = []

    def is_match_finished(self):
        return super().is_match_finished() and self.dealer_passes()

    def dealer_passes(self):
        return not self.player_list[self.dealer_index].is_hu

    def advance_dealer_after_round(self):
        if self.dealer_passes():
            return super().advance_dealer_after_round()
        self.round_index += 1
        return self.dealer_index

    def begin_round_play(self):
        for player in self.player_list:
            while any(tile in rules.FLOWERS for tile in player.hand_tiles):
                if not self.replace_flower(player.player_index):
                    return self._end_window()
        player_action_record_reset(self, self.dealer_index)
        return super().begin_round_play()

    def begin_hand_action(self, player_index=None, *, is_get_gang_tile=False):
        index = self.current_player_index if player_index is None else player_index
        player = self.player_list[index]
        if player.hand_tiles and player.hand_tiles[-1] in rules.FLOWERS:
            self.current_player_index = index
            self.hand_action_is_gang_draw[index] = is_get_gang_tile
            return dict(status="waiting_hand_action", player=index, actions={index: ["buhua"]})
        window = super().begin_hand_action(index, is_get_gang_tile=is_get_gang_tile)
        if "angang" in window["actions"][index] and all(code.startswith("G") for code in player.combination_tiles):
            window["actions"][index].append("xiangshan_visible_kong")
        return window

    def replace_flower(self, index):
        player = self.player_list[index]
        slot = next(i for i, tile in enumerate(player.hand_tiles) if tile in rules.FLOWERS)
        drawn = player.has_draw_slot and slot == len(player.hand_tiles) - 1
        flower = player.hand_tiles.pop(slot)
        player.huapai_list.append(flower)
        self.emit_visible_action_payloads(dict(action="buhua", player=index, tile=flower, is_mo_buhua=drawn))
        if not self.tiles_list:
            self.ended_by = "wall"
            self.game_status = "END"
            return False
        tile = self._pop_tail_upper_first()
        if player.has_draw_slot and not drawn:
            player.hand_tiles.insert(len(player.hand_tiles) - 1, tile)
        else:
            player.hand_tiles.append(tile)
        self.emit_visible_action_payloads(dict(action="deal_buhua_tile", player=index, tile=tile))
        return True

    async def submit_action(self, player_index, action_type, **fields):
        if action_type == "xiangshan_visible_kong":
            tile = fields.get("target_tile")
            if type(tile) is not int or self.player_list[player_index].hand_tiles.count(tile) != 4:
                raise ValueError("请选择四张相同的手牌")
        await super().submit_action(player_index, action_type, **fields)

    def apply_action_results(self, window, action_results, *, settlements=None):
        index = window.get("player")
        data = action_results.get(index, {})
        if data.get("action_type") == "xiangshan_visible_kong":
            self.reveal_next_kong = True
            try:
                return super().apply_action_results(window, {index: dict(data, action_type="angang")},
                                                    settlements=settlements)
            finally:
                self.reveal_next_kong = False
        return super().apply_action_results(window, action_results, settlements=settlements)

    def record_visible_action(self, action_info):
        action, index, tile = (action_info.get(key) for key in ("action", "player", "tile"))
        if self._has_active_round_record() and action == "buhua":
            player_action_record_buhua(self, tile, index, action_info.get("is_mo_buhua", False))
        elif self._has_active_round_record() and action == "deal_buhua_tile":
            player_action_record_deal(self, tile, "bd", index)
        else:
            mask = action_info.get("combination_mask")
            if self._has_active_round_record() and action == "angang" and mask and mask[::2] == [2, 0, 0, 2]:
                player_action_record_angang(self, tile, action_info.get("is_mo_gang", False), mask, visible=True)
            else:
                super().record_visible_action(action_info)
            if self._has_active_round_record() and action in {
                "cut", "chi_left", "chi_mid", "chi_right", "peng", "gang", "angang", "jiagang", "deal_tile", "deal_gang_tile"
            }:
                context = self.extra_game_info(None)["regional_turn"]
                if action in ("cut", "jiagang"):
                    context.update(payer=index, claim_tile=tile)
                append_action_tick(self, ["xiangshan", "state", context])
                if action in {"chi_left", "chi_mid", "chi_right", "peng", "gang"} and self.recent_kong_reveals:
                    append_action_tick(self, ["xiangshan", "reveal_kongs", index, self.recent_kong_reveals.copy()])

    def emit_visible_action_payloads(self, action_info, *, reveal_final=False):
        payloads = super().emit_visible_action_payloads(action_info, reveal_final=reveal_final)
        if action_info.get("action") in {"chi_left", "chi_mid", "chi_right", "peng", "gang"}:
            self.recent_kong_reveals.clear()
        return payloads

    def declare_concealed_kong(self, index, tile):
        result = super().declare_concealed_kong(index, tile)
        player = self.player_list[index]
        if self.reveal_next_kong or any(not code.startswith("G") for code in player.combination_tiles):
            player.combination_mask[-1][:] = [2, tile, 0, tile, 0, tile, 2, tile]
        return result

    def _apply_discard_claim(self, player, tile, action):
        payer = self.current_player_index
        result = super()._apply_discard_claim(player, tile, action)
        self.dealings[player.player_index][payer] += 1
        self.open_kong_source = (player.player_index, payer) if action == "gang" else None
        for i, (code, mask) in enumerate(zip(player.combination_tiles, player.combination_mask)):
            if code.startswith("G") and all(flag == 2 for flag in mask[::2]):
                hidden = int(code[1:])
                mask[:] = [2, hidden, 0, hidden, 0, hidden, 2, hidden]
                self.recent_kong_reveals.append((i, hidden))
        return result

    def record_discard(self, index, tile):
        self.discard_after_kong, self.open_kong_source = self.open_kong_source, None
        return super().record_discard(index, tile)

    def extra_game_info(self, viewer_index, *, reveal_final=False):
        window = self.live_pending_window or {}
        pending_claim = self.game_status in ("waiting_action_after_cut", "waiting_action_qianggang")
        return dict(use_flowers=True, hepai_limit=1, detailed_config=self.detailed_config,
            regional_turn=dict(dealings=[row.copy() for row in self.dealings],
            self_has_draw_slot=(viewer_index is not None and self.player_list[viewer_index].has_draw_slot),
            after_kong=[bool(self.hand_action_is_gang_draw.get(i)) for i in range(4)],
            payer=window.get("player") if pending_claim else None,
            claim_tile=window.get("tile") if pending_claim else None,
            phase=self.game_status, sent_kong=self.discard_after_kong,
            kong_reveals=self.recent_kong_reveals.copy()))

    def quote(self, index, source, tile, payer=None):
        player = self.player_list[index]
        draw = source == "self_draw"
        rob_kong = source == "rob_kong"
        hand = player.hand_tiles if draw else player.hand_tiles + [tile]
        result = rules.score(hand, player.combination_tiles, tile, seat_wind=41 + index,
                             round_wind=41 + (self.current_round - 1) // 4, flowers=player.huapai_list,
                             self_draw=draw, last_tile=not self.tiles_list and not rob_kong,
                             after_kong=self.hand_action_is_gang_draw[index], rob_kong=rob_kong)
        if result is None or not result.fan:
            return None
        sent_kong = source == "discard" and self.discard_after_kong == (payer, index)
        return dict(points=result.fan, fan_ids=list(result.fans), source=source,
                    score_changes=rules.payments(
            index, result.fan, self.dealings, payer=payer, rob_kong=rob_kong, sent_kong=sent_kong))
