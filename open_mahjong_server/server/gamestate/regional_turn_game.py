"""Shared turn and replay plumbing for Xiangshan and Four Seas."""
import asyncio
import random

from ..game_calculation.nanque.tiles import ALL_TILES
from .game_zhongyong import action_check, broadcast
from .game_zhongyong.ZhongyongGameState import ZhongyongGameState
from .game_zhongyong.get_action import get_ai_action
from .public.ai.pacing import paced_bot, submit_bot_action
from .public.game_record_manager import capture_player_entry_order, init_game_record
from .public.random_seed_manager import derive_round_seed


class RegionalActionPolicy(action_check.ZhongyongActionPolicy):
    def refresh_waiting_tiles(self, state, index, *, exclude_last_tile=False):
        player = state.player_list[index]
        hand = player.hand_tiles[:-1] if exclude_last_tile else player.hand_tiles
        try:
            player.waiting_tiles = state.rules.waiting_tiles(hand, player.combination_tiles, player_count=getattr(state, "seat_count", 4))
        except TypeError:
            player.waiting_tiles = state.rules.waiting_tiles(hand, player.combination_tiles)
        return player.waiting_tiles

    def check_hand_action(self, state, index, *, is_get_gang_tile=False):
        actions = super().check_hand_action(state, index, is_get_gang_tile=is_get_gang_tile)
        if "hu_self" in actions[index] and state.quote(index, "self_draw", state.player_list[index].hand_tiles[-1]) is None:
            actions[index].remove("hu_self")
        return actions

    def check_after_cut(self, state, tile):
        actions = super().check_after_cut(state, tile)
        if state.room_rule == "kawuxing":
            for options in actions.values():
                options[:] = [action for action in options if not action.startswith("chi")]
        return self._check_claims(state, actions, "discard", tile)

    def check_jiagang(self, state, tile):
        return self._check_claims(state, super().check_jiagang(state, tile), "rob_kong", tile)

    @staticmethod
    def _check_claims(state, actions, source, tile):
        for index, options in actions.items():
            if "hu" in options and state.quote(index, source, tile, state.current_player_index) is None:
                options.remove("hu")
                if options == ["pass"]:
                    options.clear()
        return actions


class RegionalTurnGame(ZhongyongGameState):
    def __init__(self, game_server, room_data, calculation_service, db_manager, gamestate_id):
        super().__init__(game_server, room_data, calculation_service, db_manager, gamestate_id)
        self.action_policy = RegionalActionPolicy()
        self.winner_limit = 3
        self.detailed_config = room_data.get("detailed_config") or {}
        capture_player_entry_order(self)

    def _derive_round_seed(self):
        return derive_round_seed(self.master_seed, self.round_index)

    def deal_round(self, flowers=()):
        self.reset_round_state()
        player_count = len(self.player_list)
        tile_source = getattr(self.rules, "TILES", None)
        if tile_source is None:
            tile_source = ALL_TILES
        wall = [tile for tile in tile_source for _ in range(4)] + list(flowers)
        random.Random(self.round_random_seed).shuffle(wall)
        cursor = 0
        for _ in range(3):
            for offset in range(player_count):
                player = self.player_list[(self.dealer_index + offset) % player_count]
                player.hand_tiles.extend(wall[cursor:cursor + 4])
                cursor += 4
        for offset in range(player_count):
            self.player_list[(self.dealer_index + offset) % player_count].hand_tiles.append(wall[cursor])
            cursor += 1
        dealer = self.player_list[self.dealer_index]
        dealer.hand_tiles.append(wall[cursor])
        cursor += 1
        dealer.has_draw_slot = True
        self.tiles_list = wall[cursor:]
        self.game_status = "waiting_hand_action"
    def start_game_recording(self):
        init_game_record(self)
        self.spectator_manager.record_game_title()

    def build_record_round_fields(self):
        return dict(regional_turn=self.extra_game_info(None)["regional_turn"])

    def persist_game_record(self):
        if self.db_manager is not None and self.game_record:
            return self.db_manager.store_new_chinese_game_record(
                self.game_record, self.player_list, self.room_type, f"{self.max_round}/4")
        return None

    def _maybe_finish_priority_claim(self, responses):
        if self.game_status in ("waiting_action_after_cut", "waiting_action_qianggang") and any(
                "hu" in self.action_dict.get(seat, ()) for seat in self.waiting_players_list):
            return False
        return super()._maybe_finish_priority_claim(responses)

    def _build_timeout_action(self, index):
        if self.action_dict.get(index) == ["buhua"]:
            self.action_dict[index] = []
            if index in self.waiting_players_list:
                self.waiting_players_list.remove(index)
            self.player_list[index].remaining_time = 0
            return dict(player_index=index, action_type="buhua", is_timeout_action=True)
        return super()._build_timeout_action(index)

    def apply_action_results(self, window, action_results, *, settlements=None):
        index = window.get("player")
        if (hasattr(self, "replace_flower")
                and action_results.get(index, {}).get("action_type") == "buhua"):
            following = (self.begin_hand_action(index, is_get_gang_tile=self.hand_action_is_gang_draw[index])
                         if self.replace_flower(index) else self._end_window())
            return self.open_action_window(following)
        return super().apply_action_results(window, action_results, settlements=settlements)

    def _end_on_win(self):
        self.ended_by = "win"
        self.game_status = "END"

    async def submit_action(self, player_index, action_type, **fields):
        if action_type == "hu_self":
            fields["target_tile"] = None
        await super().submit_action(player_index, action_type, **fields)

    def record_self_draw_win(self, winner_index, tile, settlement=None):
        quote = settlement or self.quote(winner_index, "self_draw", tile)
        if quote is None:
            raise ValueError("和牌未成立")
        super().record_self_draw_win(winner_index, tile, quote)
        self._end_on_win()

    def _resolve_claim_wins(self, payer, tile, responses, source):
        winners = []
        for index in self._response_order_after(payer, responses):
            if responses[index] == "hu":
                quote = self.quote(index, source, tile, payer)
                if quote is None:
                    raise ValueError("和牌未成立")
                winners.append((index, quote))
            elif responses[index] == "pass":
                self.pass_win(index, source, tile, payer)
        if not winners:
            return []
        self.allocate_claim_points(payer, winners)
        for order, (index, quote) in enumerate(winners, 1):
            win_source = "self_draw" if quote.get("renhe") else source
            if quote.get("renhe"):
                self.player_list[index].hand_tiles.append(tile)
                self.player_list[index].has_draw_slot = True
            self.mark_player_hu(index, dict(quote, source=win_source, discarder=payer, tile=tile,
                                          multi_ron=len(winners) > 1, recycle_discard=order == len(winners)))
        self._end_on_win()
        return [index for index, _ in winners]

    def pass_win(self, index, source, tile, payer):
        pass

    def allocate_claim_points(self, payer, winners):
        pass

    def resolve_discard_win_responses(self, discarder_index, tile, responses, settlements=None):
        winners = self._resolve_claim_wins(discarder_index, tile, responses, "discard")
        if winners:
            self.player_list[discarder_index].discard_tiles.pop()
        return dict(winners=winners, ended=bool(winners))

    def resolve_added_kong_responses(self, kong_player_index, tile, responses, settlements=None):
        winners = self._resolve_claim_wins(kong_player_index, tile, responses, "rob_kong")
        if winners:
            self._consume_robbed_added_kong_tile(kong_player_index, tile)
            return dict(robbed=True, winners=winners, ended=True)
        kong = self._finalize_added_kong(kong_player_index, tile)
        drawn = self._draw_supplement_tile(kong_player_index)
        return dict(kong, robbed=False, draw_player=kong_player_index, drawn_tile=drawn)

    def build_pending_action_payload(self, index):
        return broadcast.pending_action_payload(self, index)

    def build_ready_status_payload(self, index):
        return broadcast.ready_status_payload(self, index)

    def schedule_bot_actions(self):
        for index in self.waiting_players_list:
            options = self.action_dict.get(index)
            if not options or not self.player_list[index].is_bot or self.bot_action_ticks.get(index) == self.server_action_tick:
                continue
            task = asyncio.create_task(play_bot(self, index, tuple(options), self.game_status, self.server_action_tick))
            self.bot_action_ticks[index] = self.server_action_tick
            self.bot_tasks.add(task)
            task.add_done_callback(self.bot_tasks.discard)


@paced_bot()
async def play_bot(state, index, options, phase, tick):
    if state.server_action_tick != tick or index not in state.waiting_players_list:
        return
    player = state.player_list[index]
    if "four_seas_transfer" in options:
        if player.user_id in (2, 3):
            from .public.ai.smart_bot_logic import count_visible_tiles, find_best_cut
            tile, _ = find_best_cut(player.hand_tiles, 0, count_visible_tiles(state, index))
            await submit_bot_action(get_ai_action, state, index, "four_seas_transfer", target_tile=tile)
        else:
            await submit_bot_action(get_ai_action, state, index, "four_seas_pass")
        return
    strong = player.user_id in (2, 3)
    for word in ("hu_self", "hu", "buhua", "ready", "four_seas_pass"):
        if word in options:
            await submit_bot_action(get_ai_action, state, index, word)
            return
    if "pass" in options:
        await submit_bot_action(get_ai_action, state, index, "pass")
        return
    if state.room_rule == "kawuxing" and strong:
        hand = player.hand_tiles
        if "angang" in options:
            tile = next(tile for tile in hand if hand.count(tile) == 4)
            await submit_bot_action(get_ai_action, state, index, "angang", target_tile=tile)
            return
        if "jiagang" in options:
            await submit_bot_action(get_ai_action, state, index, "jiagang", target_tile=hand[-1])
            return
    if "cut" in options:
        hand = player.hand_tiles
        tile, offset = hand[-1], len(hand) - 1
        if strong and index not in getattr(state, "declared_ready", ()):
            from .public.ai.smart_bot_logic import count_visible_tiles, find_best_cut
            tile, offset = find_best_cut(hand, len(player.combination_tiles), count_visible_tiles(state, index))
        await submit_bot_action(get_ai_action, state, index, "cut", TileId=tile, cutIndex=offset,
                                cutClass=player.has_draw_slot and offset == len(hand) - 1)


async def handle_action(server, connection_id, message, websocket, expected_rule):
    state = server.gamestate_manager.get_game_state_by_gamestate_id(message.get("gamestate_id"))
    connection = server.players.get(connection_id)
    if not connection or not isinstance(state, RegionalTurnGame) or state.room_rule != expected_rule:
        return
    index = next((i for i, p in enumerate(state.player_list) if p.user_id == connection.user_id), None)
    if index is None:
        return
    if type(message.get("action_tick")) is not int or message["action_tick"] != state.server_action_tick:
        payload = state.build_ready_status_payload(index) if state.game_status == "waiting_ready" else state.build_pending_action_payload(index)
        if payload:
            await websocket.send_json(payload)
        return
    action = "cut" if message.get("type", "").endswith("/cut_tile") else message.get("action")
    if not isinstance(action, str):
        return
    try:
        if action in ("four_seas_pass", "four_seas_transfer", "four_seas_bury"):
            await state.submit_action(index, action, target_tile=message.get("targetTile"))
        else:
            await get_ai_action(state, index, action, TileId=message.get("TileId"), cutClass=message.get("cutClass"),
                                cutIndex=message.get("cutIndex", -1), target_tile=message.get("targetTile"))
    except (TypeError, ValueError):
        await websocket.send_json(dict(type="tips", success=False, message="此操作已失效或不符合规则"))




