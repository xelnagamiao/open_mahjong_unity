"""复刻 Unity GameRecordManager.ApplyActionToRecordState（跳转推演，无动画）。"""
from __future__ import annotations
from bisect import bisect_left
from ....game_calculation.changchun.wall import supplement_position
from ....game_calculation.riichi.washizu_tiles import SUB_RULES as WASHIZU_SUB_RULES
from ...public.tail_wall import tail_index

import json
import re
from dataclasses import dataclass, field
from typing import Any, Dict, List, Optional, Sequence

from . import meld_codec as codec
from .decoder import (
    hu_fan_contains_cuohe,
    parse_buhua_mo_flag,
    parse_hu_fan_list,
    parse_kan_mo_gang_flag,
    resolve_acting_player,
    resolve_buhua_recipient,
    try_resolve_buhua_transfer,
    validate_kan_mo_gang_tick,
)
from .flags import resolve_record_flags
from .hu_hand import is_flower_win, try_parse_hepai_tile


SKIP_ACTIONS = {"ask_hand", "ask_other", "ca", "wo"}


def stringify_tick(tick: Sequence[Any]) -> List[str]:
    out: List[str] = []
    for item in tick:
        if isinstance(item, (list, dict)):
            out.append(json.dumps(item, ensure_ascii=False, separators=(",", ":")))
        elif item is None:
            out.append("")
        else:
            out.append(str(item))
    return out


def parse_tick_bool(tick: Sequence[str], index: int) -> bool:
    if tick is None or index >= len(tick):
        return False
    return str(tick[index]).strip().upper() in ("T", "TRUE", "1")


def parse_score_changes(tick: Sequence[str], index: int) -> Optional[List[int]]:
    if tick is None or index >= len(tick) or not tick[index]:
        return None
    raw = str(tick[index]).strip()
    if not raw.startswith("["):
        return None
    try:
        parsed = json.loads(raw)
        return [int(x) for x in parsed]
    except (TypeError, ValueError, json.JSONDecodeError):
        inner = raw[1:-1]
        parts = [p.strip() for p in inner.split(",") if p.strip() != ""]
        result = []
        for part in parts:
            try:
                result.append(int(part))
            except ValueError:
                result.append(0)
        return result


def relative_position(self_index: int, other_index: int, player_count: int = 4) -> str:
    if player_count == 3:
        return ("self", "right", "left")[(other_index - self_index) % 3]
    if self_index == other_index:
        return "self"
    mapping = {
        0: {1: "right", 2: "top", 3: "left"},
        1: {0: "left", 2: "right", 3: "top"},
        2: {0: "top", 1: "left", 3: "right"},
        3: {0: "right", 1: "top", 2: "left"},
    }
    return mapping.get(self_index, {}).get(other_index, "self")


def _player_has_suit(player: "RecordPlayer", suit: int) -> bool:
    for tile_id in player.tile_list:
        if tile_id // 10 == suit:
            return True
    for combo in player.combination_tiles:
        if not combo or len(combo) < 2:
            continue
        try:
            tile_id = codec.normalize_tile(int(combo[1:]))
        except ValueError:
            continue
        if tile_id // 10 == suit:
            return True
    return False


def title_str(game_title: dict, key: str, default: str = "") -> str:
    value = (game_title or {}).get(key, default)
    return "" if value is None else str(value)


@dataclass
class RecordPlayer:
    original_player_index: int
    player_index: int
    score: int = 0
    tile_list: List[int] = field(default_factory=list)
    discard_tiles: List[int] = field(default_factory=list)
    discard_is_moqie: List[bool] = field(default_factory=list)
    discard_riichi_flags: List[bool] = field(default_factory=list)
    combination_tiles: List[str] = field(default_factory=list)
    combination_masks: List[List[int]] = field(default_factory=list)
    huapai_list: List[int] = field(default_factory=list)
    show_hand_draw_slot_active: bool = False
    has_ron_winning_tile: bool = False
    is_riichi: bool = False
    is_hu: bool = False
    blood_win: Optional[dict] = None
    pending_riichi_horizontal: bool = False
    ready_qualification: Optional[str] = None
    tag_list: List[str] = field(default_factory=list)
    dingque_suit: int = 0


class RecordSim:
    """对应 GameRecordManager 跳转推演状态。"""

    def __init__(self, record: dict):
        self.record = record
        self.game_title = record.get("game_title") or {}
        from ...public.player_count import player_count_for_sub_rule
        self.player_count = player_count_for_sub_rule(self.game_title.get("sub_rule"))
        self.flags = resolve_record_flags(self.game_title)
        self.players: Dict[int, RecordPlayer] = {}
        self.current_player_index = 0
        self.last_discard_player_index = -1
        self.last_discard_tile_id = -1
        self.last_winnable_tile_id = -1
        self.last_jiagang_player_index = -1
        self.current_tiles_list: List[int] = []
        self.backward_tiles_type = "double"
        self.replacement_draw_count = 0
        self.record_dead_wall_count = 0
        self.record_dead_wall_mode = ""
        self.record_taiwan_ron_blocked: set[int] = set()
        self.record_riichi_sticks = 0
        self.round_data: dict = {}

    def is_sichuan(self) -> bool:
        return self.flags.rule_id == "sichuan"

    def is_sichuan_blood(self) -> bool:
        if not self.is_sichuan() or self.is_xueliu():
            return False
        return title_str(self.game_title, "blood_battle", "true").lower() != "false"

    def is_xueliu(self) -> bool:
        return title_str(self.game_title, "sub_rule") in {"sichuan/xueliu", "sichuan/xueliu_exchange", "sichuan/xueliu_doubles", "sichuan/xueliu_doubles_duplicate"}

    def _next_player(self, source):
        for offset in range(1, self.player_count + 1):
            seat = (source + offset) % self.player_count
            if not (self.is_sichuan_blood() or self.is_concealed_blood()) or not self.players[seat].is_hu:
                return seat
        return source

    def is_taiwan(self) -> bool:
        return self.flags.rule_id == "taiwan"

    def is_concealed_blood(self) -> bool:
        sub = title_str(self.game_title, "sub_rule")
        return sub in {"zhongyong/nanque", "guobiao/blood_battle", "guangdong/mil2023-doubles"}

    def rule_key(self) -> str:
        return self.flags.rule_id or title_str(self.game_title, "rule").lower()

    def load_round(self, round_key: str) -> None:
        rounds = (self.record.get("game_round") or {})
        round_data = rounds[round_key]
        self.round_data = round_data
        self.is_last_round = round_key == max(rounds, key=lambda key: int(key.rsplit('_', 1)[-1]))
        self.current_player_index = int(round_data.get("start_player_index") or 0)
        self.last_discard_player_index = -1
        self.last_discard_tile_id = -1
        self.last_winnable_tile_id = -1
        self.last_jiagang_player_index = -1
        self.current_tiles_list = list(round_data.get("tiles_list") or [])
        if self.flags.rule_id == "changchun":
            self.cc_wall_size = len(self.current_tiles_list)
            self.cc_slots = list(range(self.cc_wall_size))
            self.cc_indicator = None
            self.cc_final_draws = None
        self.duplicate_walls = [list(part) for part in round_data.get("duplicate_walls", [])]
        self.duplicate_tail_draws = [0] * len(self.duplicate_walls)
        if round_data.get("duplicate_wall_layout") == "xueliu":
            self.duplicate_walls.append(list(round_data.get("duplicate_common_wall", [])))
        self.backward_tiles_type = "double"
        self.replacement_draw_count = 0
        self.record_dead_wall_count = 16 if self.is_taiwan() else 0
        if self.flags.rule_id == "riichi":
            self.record_dead_wall_count = 14
            if title_str(self.game_title, "sub_rule") in WASHIZU_SUB_RULES:
                self.record_dead_wall_count = int((round_data.get("washizu") or {}).get("dead_wall_count", 13))
        if title_str(self.game_title, "sub_rule") == "zhongyong/standard":
            self.record_dead_wall_count = 14
        if self.flags.rule_id == "fuzhou":
            self.record_dead_wall_count = int((round_data.get("fuzhou") or {}).get("reserved_tiles", 18))
        if self.flags.rule_id == "changchun":
            self.record_dead_wall_count = 14 + len(self.cc_slots) % 2
        if self.flags.rule_id == "wuhan":
            self.record_dead_wall_count = 10
        self.record_dead_wall_mode = ""
        if self.is_taiwan():
            config = self.game_title.get("detailed_config") or {}
            self.record_dead_wall_count = int(config.get("dead_wall_count", 16))
            self.record_dead_wall_mode = config.get("dead_wall_mode", "fixed_tail_16")
        self.record_taiwan_ron_blocked = set()
        riichi = round_data.get("riichi") or {}
        self.record_riichi_sticks = int(riichi.get("riichi_sticks") or 0)
        if self.flags.rule_id == "singapore":
            self.record_dead_wall_count = 15
        if self.flags.rule_id == "wenzhou":
            self.record_dead_wall_count = 4
        if title_str(self.game_title, "sub_rule") == "guangdong/tuidao_mil2024":
            self.record_dead_wall_count = 13
        if self.flags.rule_id == "vietnamese":
            self.record_dead_wall_count = 26
        self.players = {}
        seats = round_data.get("seats") or list(range(self.player_count))
        if sorted(seats) != list(range(self.player_count)):
            seats = list(range(self.player_count))
        for seat in range(self.player_count):
            tiles = list(round_data.get(f"p{seat}_tiles") or [])
            self.players[seat] = RecordPlayer(
                original_player_index=seats.index(seat),
                player_index=seat,
                tile_list=tiles,
                score=int((round_data.get("start_scores") or [0]*4)[seat]) if self.flags.rule_id in {"filipino", "vietnamese"} else 0,
                show_hand_draw_slot_active=len(tiles) % 3 == 2 if self.flags.rule_id in {"filipino", "vietnamese"} else False,
                dingque_suit=int((round_data.get("dingque_suits") or {}).get(str(seat),
                    (round_data.get("dingque_suits") or {}).get(seat, 0))),
            )

    def snapshot(self) -> dict:
        return {
            "current_player_index": self.current_player_index,
            "remain_tiles": max(0, len(self.current_tiles_list) - self.record_dead_wall_count),
            "last_discard_tile_id": self.last_discard_tile_id,
            "players": {
                str(index): {
                    "tile_list": list(player.tile_list),
                    "discard_tiles": list(player.discard_tiles),
                    "combination_tiles": list(player.combination_tiles),
                    "combination_masks": [list(mask) for mask in player.combination_masks],
                    "huapai_list": list(player.huapai_list),
                    "score": player.score,
                    "is_riichi": player.is_riichi,
                    "is_hu": player.is_hu,
                    "blood_win": dict(player.blood_win) if player.blood_win else None,
                    "show_hand_draw_slot_active": player.show_hand_draw_slot_active,
                    "has_ron_winning_tile": player.has_ron_winning_tile,
                    "ready_qualification": player.ready_qualification,
                    "tag_list": list(player.tag_list),
                    "dingque_suit": player.dingque_suit,
                }
                for index, player in self.players.items()
            },
        }

    def apply_all(self, round_key: str) -> List[dict]:
        self.load_round(round_key)
        frames = [self.snapshot()]
        for raw in self.round_data.get("action_ticks") or []:
            tick = stringify_tick(raw)
            validate_kan_mo_gang_tick(tick, round_key)
            self.apply_tick(tick)
            frames.append(self.snapshot())
        return frames

    def goto_action(self, round_key: str, action_index: int) -> dict:
        self.load_round(round_key)
        ticks = self.round_data.get("action_ticks") or []
        safe = max(0, min(action_index, len(ticks)))
        for raw in ticks[:safe]:
            tick = stringify_tick(raw)
            validate_kan_mo_gang_tick(tick, round_key)
            self.apply_tick(tick)
        return self.snapshot()

    def _apply_variant_tick(self, tick):
        kind = tick[1]
        if kind == 'score':
            self._apply_score_array(parse_score_changes(tick, 4))
        elif kind == 'state':
            for seat, score in enumerate(json.loads(tick[3])):
                self.players[seat].score = score
        elif kind == 'opening_complete':
            hands, slots = json.loads(tick[2]), json.loads(tick[3])
            for seat, player in self.players.items():
                player.tile_list = list(hands[seat])
                player.show_hand_draw_slot_active = slots[seat]
            self.current_player_index = 0
        elif kind == 'meld_face':
            player = self.players[int(tick[2])]
            at = int(tick[3])
            player.combination_tiles[at] = tick[4]
            player.combination_masks[at] = json.loads(tick[5])
        elif kind == 'bounce':
            player = self.players[int(tick[2])]
            player.tile_list.pop()
            player.huapai_list.append(int(tick[4]))
            player.combination_masks[int(tick[5])] = json.loads(tick[6])
            player.show_hand_draw_slot_active = False
        elif kind == 'win_source':
            winner, payer, tile = int(tick[2]), int(tick[3]), int(tick[5])
            self.players[winner].show_hand_draw_slot_active = False
            self.last_winnable_tile_id = tile
            self.last_jiagang_player_index = payer if tick[4] == 'rob_kong' else -1
            if payer >= 0:
                source = self.players[payer]
                if tick[4] == 'rob_kong':
                    source.tile_list.pop()
                    source.show_hand_draw_slot_active = False
                else:
                    self.last_discard_player_index = payer
                    self._remove_claimed_discard(tile)

    def _consume_wall(self, action: str, tick, acting: int) -> None:
        if self.flags.rule_id == "changchun" and self.cc_slots:
            if action == "d" and self.cc_final_draws is None and len(self.cc_slots) // 2 <= 9:
                self.cc_final_draws = 4
            position = 0 if action == "d" else supplement_position(self.cc_slots, self.cc_wall_size)
            self.cc_slots.pop(position)
            self.current_tiles_list.pop(position)
            if self.cc_final_draws is not None and action == "d":
                self.cc_final_draws -= 1
            self._update_cc_reserve()
            return
        if self.duplicate_walls:
            explicit_source = len(tick) >= 6 and tick[2] == "dw"
            seat = int(tick[3]) if explicit_source else self.players[acting].original_player_index
            if seat == -1 and len(self.duplicate_walls) == 5:
                seat = 4
            wall = self.duplicate_walls[seat]
            position = 0
            if (not explicit_source and self.flags.rule_id == "guobiao" and action in ("gd", "bd")
                    and int(self.game_title.get("duplicate_rules_version") or 1) >= 2):
                position = len(wall) - min(2 - self.duplicate_tail_draws[seat] % 2, len(wall))
                self.duplicate_tail_draws[seat] += 1
            if not wall or wall[position] != int(tick[1]):
                raise ValueError("复式牌谱摸牌与来源牌墙不一致")
            offset = sum(len(part) for part in self.duplicate_walls[:seat])
            wall.pop(position)
            self.current_tiles_list.pop(offset + position)
            return
        if title_str(self.game_title, "sub_rule") in WASHIZU_SUB_RULES:
            if self.current_tiles_list:
                self.current_tiles_list.pop(0)
            return
        if self.flags.replacement_from_tail_end:
            if not self.current_tiles_list:
                return
            if action == "d":
                self.current_tiles_list.pop(0)
                return
            if action in ("gd", "bd", "nd"):
                from ....game_calculation.riichi.sanma import replacement_index
                index = -1 if self.game_title.get('sub_rule') == 'riichi/kansai' else replacement_index(
                    self.replacement_draw_count, self.player_count == 3)
                self.current_tiles_list.pop(index)
                self.replacement_draw_count += 1
            return
        if not self.current_tiles_list:
            return
        draw_from_front = action == "d" or (
            action == "gd" and self.flags.kong_replacement_from_front
        )
        if not draw_from_front and action in ("gd", "bd"):
            remove_pos = tail_index(len(self.current_tiles_list), self.backward_tiles_type == "double")
            self.current_tiles_list.pop(remove_pos)
            if self.record_dead_wall_mode == "fixed_replacement_wall_16":
                self.record_dead_wall_count = min(self.record_dead_wall_count, len(self.current_tiles_list))
            self.backward_tiles_type = "single" if self.backward_tiles_type == "double" else "double"
        else:
            self.current_tiles_list.pop(0)

    def _update_cc_reserve(self):
        count = len(self.cc_slots)
        self.record_dead_wall_count = 14 + count % 2 if self.cc_final_draws is None else count - self.cc_final_draws

    def _apply_cc_indicator(self, event):
        if event.get("kind") not in {"bao_reveal", "bao_change", "bao_exhausted"}:
            return
        if self.cc_indicator is not None:
            slot, tile = self.cc_indicator
            position = bisect_left(self.cc_slots, slot)
            self.cc_slots.insert(position, slot)
            self.current_tiles_list.insert(position, tile)
            self.cc_indicator = None
        if event.get("slot") in self.cc_slots:
            position = self.cc_slots.index(event["slot"])
            self.cc_indicator = self.cc_slots.pop(position), self.current_tiles_list.pop(position)
        self._update_cc_reserve()

    def _apply_score_array(self, changes: Optional[List[int]]) -> None:
        if not changes or len(changes) < self.player_count:
            return
        for player in self.players.values():
            player.score += int(changes[player.player_index])

    def _build_jiagang_mask(self, player: RecordPlayer, jiagang_tile: int, actual_jia: int) -> None:
        idx = codec.find_combination_index(player.combination_tiles, f"k{codec.normalize_tile(jiagang_tile)}")
        if idx >= 0:
            player.combination_tiles[idx] = f"g{codec.normalize_tile(jiagang_tile)}"
            mask = list(player.combination_masks[idx])
            for j, value in enumerate(mask):
                if value == 1:
                    mask.insert(j, actual_jia)
                    mask.insert(j, 3)
                    break
            player.combination_masks[idx] = mask
            return
        player.combination_tiles.append(f"g{jiagang_tile}")
        player.combination_masks.append([0, jiagang_tile, 3, actual_jia, 1, jiagang_tile, 0, jiagang_tile])

    def _remove_claimed_discard(self, claimed_tile: int, source: Optional[int] = None) -> None:
        owner = self.players.get(self.last_discard_player_index if source is None else source)
        if owner is None or not owner.discard_tiles:
            return
        river = owner.discard_tiles
        last = len(river) - 1
        index = last
        if claimed_tile >= 10 and river[last] != claimed_tile:
            index = next((i for i in range(last - 1, -1, -1) if river[i] == claimed_tile), last)
        river.pop(index)
        # History seeks and ron collection both pass capturePendingRiichiHorizontal=false.
        for flags in (owner.discard_is_moqie, owner.discard_riichi_flags):
            if index < len(flags):
                flags.pop(index)

    def _capture_blood_win(self, tick, winner, self_draw):
        tile = codec.parse_tick_int(tick, 5)
        if tile < 10:
            if not self_draw and self.last_winnable_tile_id >= 10:
                tile = self.last_winnable_tile_id
            elif winner.tile_list:
                tile = winner.tile_list[-1]
        source = codec.parse_tick_int(tick, 7) if len(tick) > 7 else -1
        if source not in self.players:
            source = self.last_jiagang_player_index if self.last_jiagang_player_index >= 0 else self.last_discard_player_index
        multi = codec.parse_tick_int(tick, 6) != 0
        winner.blood_win = {"tile": tile, "self_draw": self_draw, "multi": multi,
                            "source": None if self_draw else source}
        if winner.tile_list and winner.tile_list[-1] == tile:
            winner.tile_list.pop()
        winner.show_hand_draw_slot_active = winner.has_ron_winning_tile = False
        fans = parse_hu_fan_list(tick, 3)
        if title_str(self.game_title, "sub_rule") == "guangdong/mil2023-doubles":
            tag = "gd_chicken" if any(f == "鸡和" or f.startswith("GD|chicken|") for f in fans) else "gd_non_chicken"
            if tag not in winner.tag_list:
                winner.tag_list.append(tag)
        robbed = any(f in {"抢杠", "抢杠和", "chankan"} or f.startswith(("抢杠（", "抢杠胡（"))
                     or f.startswith("GD|") and f.endswith("|抢杠") for f in fans)
        if robbed and source in self.players:
            owner = self.players[source]
            for i, (name, mask) in enumerate(zip(owner.combination_tiles, owner.combination_masks)):
                if name == f"g{tile}" and 3 in mask[::2]:
                    start = 2 * mask[::2].index(3)
                    del mask[start:start + 2]
                    owner.combination_tiles[i] = f"k{tile}"
        elif not self_draw and (not multi or codec.parse_tick_int(tick, 8) != 0):
            self._remove_claimed_discard(tile, source)

    def _maybe_infer_dingque(self, player: RecordPlayer) -> None:
        if not self.flags.infers_dingque_from_discards or player.dingque_suit != 0:
            return
        missing_suit = 0
        missing_count = 0
        for suit in (1, 2, 3):
            if not _player_has_suit(player, suit):
                missing_count += 1
                missing_suit = suit
        if missing_count == 1:
            player.dingque_suit = missing_suit

    def apply_tick(self, tick: Sequence[str]) -> None:
        if not tick:
            return
        action = tick[0]
        if action == self.flags.rule_id and action in {"filipino", "vietnamese"}:
            self._apply_variant_tick(tick)
            return
        if action == "lajihe_eight_flowers" and len(tick) >= 5:
            self._apply_score_array(parse_score_changes(tick, 4))
            return
        if action == "reset":
            self.current_player_index = codec.parse_tick_int(tick, 1)
            if self.flags.rule_id == "guobiao":
                for seat, player in self.players.items():
                    player.show_hand_draw_slot_active &= seat == self.current_player_index
            return
        if self.flags.rule_id == "changchun" and action == "cc":
            self._apply_cc_indicator(json.loads(tick[1]))
            return
        if self.flags.rule_id == "fuzhou" and action == "fuzhou":
            if tick[1] == "state" and len(tick) >= 3:
                info = json.loads(tick[2])
                self.record_dead_wall_count = int(info.get("reserved_tiles", self.record_dead_wall_count))
            elif tick[1] in {"kaijin", "kaijin_flower"} and self.current_tiles_list:
                from ....game_calculation.fuzhou.rules import VERSION
                info = json.loads(tick[4]) if len(tick) > 4 and tick[4] else {}
                round_info = self.round_data.get("fuzhou") or {}
                version = info.get("rule_version") or round_info.get("rule_version") or self.game_title.get("rule_version")
                self.current_tiles_list.pop(0 if version == VERSION else -1)
                self.record_dead_wall_count = int(info.get("reserved_tiles", self.record_dead_wall_count))
            return
        if action in SKIP_ACTIONS:
            return
        if action == "wuhan" and self.flags.rule_id == "wuhan" and len(tick) >= 3:
            if tick[1] == "indicator" and self.current_tiles_list:
                self.current_tiles_list.pop(0)
            elif tick[1] == "sea":
                self.record_dead_wall_count = max(0, int(tick[2]) - 4)
            return
        if self.is_taiwan():
            self._apply_taiwan_wall_action(action)
        if (self.flags.supports_robbed_added_kong_source or self.is_taiwan()
                or self.is_xueliu() or self.flags.rule_id in {"zhongyong"}):
            self._restore_taiwan_robbed_jiagang(tick)
        acting = resolve_acting_player(tick, action, self.current_player_index)
        if action == "d" and self.flags.rule_id == "shanghai" and self.last_discard_player_index >= 0:
            acting = self._next_player(self.last_discard_player_index)
        player = self.players[acting]
        next_player = self.current_player_index

        if title_str(self.game_title, "sub_rule") == "shanghai/lajihe" and action == "state" and len(tick) >= 4 and tick[1] == "lajihe_passed_win":
            player.tag_list = [tag for tag in player.tag_list if tag != "lajihe_passed_win"]
            if tick[3] == "T":
                player.tag_list.append("lajihe_passed_win")
            return

        if self.is_taiwan() and action == "state":
            if len(tick) >= 4 and tick[1] == "ready" and len(tick) >= 5:
                qualification = tick[3]
                player.ready_qualification = None if qualification == "none" else qualification
                declared = str(tick[4]).upper() == "T"
                if declared and "declared_ready" not in player.tag_list:
                    player.tag_list.append("declared_ready")
                elif not declared and "declared_ready" in player.tag_list:
                    player.tag_list.remove("declared_ready")
            elif len(tick) >= 4 and tick[1] == "water":
                blocked = str(tick[3]).upper() == "T"
                if blocked:
                    self.record_taiwan_ron_blocked.add(acting)
                else:
                    self.record_taiwan_ron_blocked.discard(acting)
            self.current_player_index = next_player
            return

        if action in ("d", "gd", "bd", "nd"):
            player.tile_list.append(codec.parse_tick_int(tick, 1))
            player.show_hand_draw_slot_active = len(player.tile_list) % 3 == 2 if self.flags.rule_id in {"filipino", "vietnamese", "shanghai"} else True
            self._consume_wall(action, tick, acting)
            if self.flags.rule_id == "wuhan" and action == "gd":
                self.record_dead_wall_count = 9 if self.backward_tiles_type == "single" else 10
            next_player = acting
        elif action == "c":
            cut_tile = codec.parse_tick_int(tick, 1)
            is_moqie = parse_tick_bool(tick, 2)
            is_horizontal = len(tick) > 3 and tick[3] == "H"
            if is_moqie and player.tile_list and player.tile_list[-1] == cut_tile:
                player.tile_list.pop()
            elif cut_tile in player.tile_list:
                player.tile_list.remove(cut_tile)
            player.show_hand_draw_slot_active = False
            player.discard_tiles.append(cut_tile)
            player.discard_is_moqie.append(is_moqie)
            player.discard_riichi_flags.append(is_horizontal)
            self.last_discard_player_index = acting
            self.last_discard_tile_id = cut_tile
            self.last_winnable_tile_id = cut_tile
            self.last_jiagang_player_index = -1
            next_player = self._next_player(acting)
            self._maybe_infer_dingque(player)
        elif action in ("bh", "nuki"):
            buhua_tile = codec.parse_tick_int(tick, 2 if action == "nuki" else 1)
            is_mo = parse_buhua_mo_flag(tick)
            if is_mo and player.tile_list and player.tile_list[-1] == buhua_tile:
                player.tile_list.pop()
                player.show_hand_draw_slot_active = False
            elif buhua_tile in player.tile_list:
                player.tile_list.remove(buhua_tile)
            if action == "nuki":
                player.huapai_list.append(buhua_tile)
                player.show_hand_draw_slot_active = False
            else:
                self._apply_buhua_ownership(tick, acting, buhua_tile)
            next_player = acting
        elif action == "ag":
            angang_tile = codec.parse_tick_int(tick, 1)
            is_mo = parse_kan_mo_gang_flag(tick)
            removed = codec.resolve_angang_removed_tiles(tick, player.tile_list, angang_tile, is_mo)
            player.combination_tiles.append(f"G{angang_tile}")
            player.combination_masks.append(
                codec.build_angang_mask_from_removed(removed, title_str(self.game_title, "sub_rule", self.rule_key()))
            )
            if is_mo:
                player.show_hand_draw_slot_active = False
            self._apply_gang_score(tick)
            next_player = acting
        elif action == "rk":
            tile = codec.parse_tick_int(tick, 2)
            from_draw = codec.parse_tick_int(tick, 3) != 0
            codec.remove_n_by_normalized(player.tile_list, tile, 1, prefer_draw_slot_first=from_draw)
            self.last_winnable_tile_id = tile
            self.last_jiagang_player_index = acting
            if from_draw:
                player.show_hand_draw_slot_active = False
            next_player = acting
        elif action == "jg":
            jiagang_tile = codec.parse_tick_int(tick, 1)
            is_mo = parse_kan_mo_gang_flag(tick)
            if self.flags.record_kong_has_meld_index:
                codec.extend_hongque_meld(player.tile_list, player.combination_tiles, player.combination_masks,
                                          tick, title_str(self.game_title, "sub_rule"))
                actual = jiagang_tile
            else:
                removed = codec.remove_n_by_normalized(player.tile_list, jiagang_tile, 1, prefer_draw_slot_first=is_mo)
                actual = removed[0] if removed else jiagang_tile
                self._build_jiagang_mask(player, jiagang_tile, actual)
            self.last_winnable_tile_id = actual
            self.last_jiagang_player_index = acting
            if is_mo:
                player.show_hand_draw_slot_active = False
            self._apply_gang_score(tick)
            next_player = acting
        elif action in ("cl", "cm", "cr", "p", "g"):
            ming = codec.parse_tick_int(tick, 1)
            removed = codec.resolve_hand_tiles(tick, action, ming)
            for tile_id in removed:
                if tile_id in player.tile_list:
                    player.tile_list.remove(tile_id)
            self.last_winnable_tile_id = -1
            self.last_jiagang_player_index = -1
            self._remove_claimed_discard(ming)
            discarder = self.last_discard_player_index if self.last_discard_player_index >= 0 else self.current_player_index
            relative = relative_position(acting, discarder, self.player_count)
            player.combination_tiles.append(codec.build_combination_target(action, ming))
            player.combination_masks.append(codec.build_mingpai_mask(action, ming, removed, relative))
            player.show_hand_draw_slot_active = False
            if action == "g":
                self._apply_gang_score(tick)
            next_player = acting
        elif action in ("hu_self", "hu_first", "hu_second", "hu_third"):
            hepai = codec.parse_tick_int(tick, 1)
            if self.is_xueliu():
                winner = self.players[hepai]
                tile = try_parse_hepai_tile(tick, self.rule_key())
                if action == "hu_self" and len(winner.tile_list) % 3 == 2:
                    winner.tile_list.pop()
                winner.show_hand_draw_slot_active = False
                winner.huapai_list.append(tile)
                winner.is_hu = False
                robbed = self.last_jiagang_player_index >= 0 and (len(tick) > 7 and self.last_jiagang_player_index == codec.parse_tick_int(tick, 7))
                if action != "hu_self" and not robbed and (parse_tick_bool(tick, 8) or not parse_tick_bool(tick, 6)):
                    self._remove_claimed_discard(tile)
                self._apply_score_array(parse_score_changes(tick, 4))
                self.current_player_index = self._next_player(hepai)
                return
            wrong_win = hu_fan_contains_cuohe(tick)
            winner = self.players[hepai]
            if self.flags.rule_id == "guobiao" and wrong_win:
                if "peida" not in winner.tag_list:
                    winner.tag_list.append("peida")
            else:
                winner.is_hu = True
            if action != "hu_self" and not wrong_win and not is_flower_win(tick, self.rule_key()):
                win_tile = try_parse_hepai_tile(tick, self.rule_key())
                if win_tile < 10:
                    win_tile = self.last_winnable_tile_id
                hu_player = self.players[hepai]
                if hu_player.show_hand_draw_slot_active and hu_player.tile_list:
                    hu_player.tile_list.pop()
                    hu_player.show_hand_draw_slot_active = False
                if win_tile >= 10:
                    if self.flags.rule_id == "changsha":
                        if hu_player.has_ron_winning_tile and hu_player.tile_list:
                            hu_player.tile_list.pop()
                        if len(hu_player.tile_list) % 3 == 1:
                            hu_player.tile_list.append(win_tile)
                        hu_player.has_ron_winning_tile = len(hu_player.tile_list) % 3 == 2
                    elif self.flags.rule_id != "qingque" and not hu_player.has_ron_winning_tile:
                        hu_player.tile_list.append(win_tile)
                        hu_player.has_ron_winning_tile = True
            self._apply_score_array(parse_score_changes(tick, 4))
            if self.is_sichuan() or title_str(self.game_title, "sub_rule") == "guangdong/mil2023-doubles":
                next_player = self._next_player(hepai)
            if self.is_sichuan_blood() or self.is_concealed_blood():
                self._capture_blood_win(tick, self.players[hepai], action == "hu_self")
        elif action == "hu_riichi":
            hepai = codec.parse_tick_int(tick, 1)
            winner = self.players[hepai]
            cuohe = "错和" in parse_hu_fan_list(tick, 5)
            winner.is_hu = not cuohe
            instant = len(tick) > 16 and tick[16] == "1"
            if not cuohe and not instant and tick[2] in ("hu_first", "hu_second", "hu_third"):
                if self.last_winnable_tile_id >= 10 and not winner.has_ron_winning_tile:
                    winner.tile_list.append(self.last_winnable_tile_id)
                    winner.has_ron_winning_tile = True
            self._apply_score_array(parse_score_changes(tick, 6) if len(tick) > 6 else None)
            collected = codec.parse_tick_int(tick, 11) if len(tick) > 11 else 0
            if cuohe:
                self.record_riichi_sticks = int((self.round_data.get("riichi") or {}).get("riichi_sticks") or 0)
            elif collected > 0:
                self.record_riichi_sticks = 0
        elif action == "ryuukyoku":
            self._apply_score_array(parse_score_changes(tick, 2))
        elif action == "shuhewei":
            changes = parse_score_changes(tick, 2)
            if changes and len(changes) >= 4:
                for player in self.players.values():
                    player.score += int(changes[player.original_player_index])
        elif action == "riichi":
            riichi_player = codec.parse_tick_int(tick, 1)
            self.players[riichi_player].is_riichi = True
            self.players[riichi_player].score -= 1000
            self.record_riichi_sticks += 1
        elif action == "dora":
            if title_str(self.game_title, "sub_rule") in WASHIZU_SUB_RULES and self.current_tiles_list:
                self.current_tiles_list.pop()
                self.record_dead_wall_count -= 1
        elif action == "sichuan_kong_reveal":
            seat, tile = codec.parse_tick_int(tick, 1), codec.parse_tick_int(tick, 2)
            player = self.players[seat]
            for index, mask in enumerate(player.combination_masks):
                if len(mask) == 8 and all(int(mask[i]) == tile for i in (1, 3, 5, 7)):
                    player.combination_masks[index] = [0, tile] * 4
                    break
        elif action == "gr":
            if len(tick) >= 6 and tick[1] == "gs":
                arr = [codec.parse_tick_int(tick, 2 + i) for i in range(4)]
                self._apply_score_array(arr)
        elif action == "guangdong" and len(tick) > 2 and tick[1] == "horses":
            horses = json.loads(tick[2]).get("tiles", [])
            del self.current_tiles_list[:len(horses)]
        elif action == "guangdong" and title_str(self.game_title, "sub_rule") == "guangdong/mil2023-doubles":
            if len(tick) > 2 and tick[1] in ("kong_score", "penalty"):
                self._apply_score_array(parse_score_changes(tick, 2))
        elif action in {"liuju", "blood"}:
            if len(tick) >= 2 and (self.is_sichuan_blood() or self.is_xueliu() or self.is_concealed_blood()):
                step = tick[1]
                if step == "reveal_hu":
                    for seat, tiles in json.loads(tick[2]).items():
                        self.players[int(seat)].tile_list = list(tiles)
                elif step == "settle_hu":
                    self._apply_score_array(parse_score_changes(tick, 6))
                elif step == "chajiao":
                    self._apply_score_array(parse_score_changes(tick, 5))
                elif step in ("cha_refund", "settle_gang"):
                    self._apply_score_array(parse_score_changes(tick, 2))
                elif step == "final" and len(tick) >= 3:
                    scores = parse_score_changes(tick, 2)
                    if scores:
                        for i, value in enumerate(scores[:4]):
                            self.players[i].score = int(value)
        elif action == "end":
            scores = self.game_title.get("riichi_final_scores")
            if self.is_last_round and isinstance(scores, list) and len(scores) == self.player_count:
                for player in self.players.values():
                    player.score = int(scores[player.original_player_index])
                self.record_riichi_sticks = int(self.game_title.get("riichi_final_sticks", self.record_riichi_sticks))
        elif action == "jiuzhongjiupai":
            pass

        self.current_player_index = next_player

    def _apply_gang_score(self, tick: Sequence[str]) -> None:
        if not (self.is_sichuan_blood() or self.is_xueliu()):
            return
        text = list(tick)
        try:
            gs_index = len(text) - 1 - text[::-1].index("gs")
        except ValueError:
            return
        if gs_index + 4 >= len(text):
            return
        arr = [codec.parse_tick_int(text, gs_index + 1 + i) for i in range(4)]
        if any(arr):
            self._apply_score_array(arr)

    def _apply_buhua_ownership(self, tick: Sequence[str], action_player: int, published_tile: int) -> None:
        recipient = resolve_buhua_recipient(tick, action_player)
        transfer = try_resolve_buhua_transfer(tick)
        transfers_published = (
            transfer is not None
            and transfer[0] == action_player
            and transfer[1] == published_tile
        )
        initial = action_player if transfers_published else recipient
        self.players[initial].huapai_list.append(published_tile)
        if transfer is None:
            return
        from_player, transfer_tile = transfer
        if transfer_tile in self.players[from_player].huapai_list:
            self.players[from_player].huapai_list.remove(transfer_tile)
        self.players[recipient].huapai_list.append(transfer_tile)

    def _apply_taiwan_wall_action(self, action: str) -> None:
        if self.record_dead_wall_mode != "kong_expands_tail":
            return
        if action == "gd" and self.last_jiagang_player_index >= 0:
            self.record_dead_wall_count += 1
            self.last_jiagang_player_index = -1
            return
        if action not in ("ag", "g"):
            return
        established = sum(
            1
            for player in self.players.values()
            for code in player.combination_tiles
            if code and code[0] in ("g", "G")
        )
        if (self.game_title.get("detailed_config") or {}).get("four_kongs_abort") and established >= 3:
            return
        self.record_dead_wall_count += 1

    def _restore_taiwan_robbed_jiagang(self, tick: Sequence[str]) -> None:
        if not tick or tick[0] not in ("hu_first", "hu_second", "hu_third"):
            return
        if self.last_jiagang_player_index < 0 or self.last_winnable_tile_id < 10:
            return
        fans = parse_hu_fan_list(tick, 3)
        if "错和" in fans or not ({"抢杠", "抢杠和", "chankan"}.intersection(fans) or any(f.startswith("抢杠（") for f in fans)):
            return
        source = self.players[self.last_jiagang_player_index]
        key = f"g{codec.normalize_tile(self.last_winnable_tile_id)}"
        idx = codec.find_combination_index(source.combination_tiles, key)
        if idx < 0 or idx >= len(source.combination_masks) or not source.combination_masks[idx]:
            return
        mask = list(source.combination_masks[idx])
        robbed = codec.normalize_tile(self.last_winnable_tile_id)
        added = -1
        for i in range(0, len(mask) - 1, 2):
            if mask[i] == 3 and codec.normalize_tile(mask[i + 1]) == robbed:
                added = i
                break
        if added < 0:
            return
        del mask[added:added + 2]
        source.combination_tiles[idx] = f"k{codec.normalize_tile(self.last_winnable_tile_id)}"
        source.combination_masks[idx] = mask


_COMMENT_LINE = re.compile(r"//.*?$")


def load_jsonc(path) -> dict:
    text = path.read_text(encoding="utf-8")
    cleaned = []
    in_string = False
    escape = False
    for line in text.splitlines():
        out = []
        i = 0
        in_string = False
        escape = False
        while i < len(line):
            ch = line[i]
            if in_string:
                out.append(ch)
                if escape:
                    escape = False
                elif ch == "\\":
                    escape = True
                elif ch == '"':
                    in_string = False
                i += 1
                continue
            if ch == '"':
                in_string = True
                out.append(ch)
                i += 1
                continue
            if ch == "/" and i + 1 < len(line) and line[i + 1] == "/":
                break
            out.append(ch)
            i += 1
        cleaned.append("".join(out))
    return json.loads("\n".join(cleaned))
