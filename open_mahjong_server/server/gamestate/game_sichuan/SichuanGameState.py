"""四川麻将标准血战对局状态机及共用基础设施。

要点：
- 108 张（万/饼/条），庄家 14 张其余 13 张，不允许吃牌。
- 定缺阶段：庄家先摸第 14 张，四家同时选缺门花色。
- 血战到底（可选 blood_battle）：开=和牌后退场续打至三家和或流局；关=一家和牌即结束本盘。
- 一炮多响：逐家等待确认，仅结算实际报和者；过和或超时者继续行牌并受顺和限制。
- 刮风下雨：点杠/摸杠加杠/暗杠即时收分，流局没叫者退税、杠上炮/抢杠退税。
- 流局查大叫：没叫者按有叫者理论最大番支付基本分；花猪均按没叫查叫，分被动（原始出牌全为定缺）/主动（曾打非定缺且手含定缺→没叫 + 额外扣 24 分）。
- 定庄：普通血战上副最先和者为庄；并列最先（一炮多响）则点炮者为庄；流局连庄。SBR 双打每副轮庄。
"""
from ..public.settlement_sync import send_game_packet
import asyncio
import json
import logging
import random
import time
from copy import deepcopy
from typing import Any, Dict, List, Optional, Tuple

from ...database.pool_retry import run_with_pool_retry
from ...database.record_persistence import store_single_table_record
from .action_check import async_refresh_waiting_tiles, check_action_after_peng, check_action_hand_action, refresh_waiting_tiles
from .action_window import collect_tactical_recheck, validate_tactical_queued_action
from .real_time import RealTimeClaimMixin
from .wait_action import wait_action
from .shunhe import clear_shunhe
from .broadcast import (
    broadcast_game_start, broadcast_ask_hand_action, broadcast_ask_other_action,
    broadcast_do_action, broadcast_result, broadcast_game_end,
    broadcast_refresh_player_tag_list, broadcast_ready_status,
    broadcast_dingque_ask, broadcast_dingque_done, reconnected_send_pending_ask,
    send_realtime_spectator_snapshot,
)
from ..public.logic_common import next_current_num, assign_strict_final_ranks
from .init_tiles import init_sichuan_tiles
from .duplicate_wall import can_draw
from ..public.spectator_rules import too_many_ai_for_spectator
from ..public.vote_manager import vote_checkpoint
from ..public.game_record_manager import (
    init_game_record, init_game_round, player_action_record_deal,
    player_action_record_round_end, end_game_record, capture_player_entry_order,
    player_action_record_hu, player_action_record_liuju,
    player_action_record_sichuan_liuju_step, player_action_record_gang_refund,
    remember_local_record_detail,
)
from ..public.round_end_timing import (
    hu_result_ready_wait_seconds,
    shuhewei_ready_wait_seconds,
    sichuan_chajiao_panel_wait_seconds,
    sichuan_settle_hu_panel_wait_seconds,
    ROUND_END_HAND_REVEAL_SEC,
    HU_CONFIRM_COUNTDOWN_SEC,
)
from ..public.ready_phase import run_result_ready_phase, run_sichuan_liuju_final_ready_phase
from ...game_calculation.game_calculation_service import GameCalculationService
from ...database.db_manager import DatabaseManager
from ..public.random_seed_manager import setup_random_seed_system
from ...game_calculation.sichuan.xueliu_rules import (
    validate_sichuan_sub_rule,
)
from ...game_calculation.sichuan.doubles_rules import (
    DOUBLES_RULE_PROFILE, is_doubles, has_missing_suit, classify_flower_pig,
    team_first_two_finished, team_scores, match_result,
)

logger = logging.getLogger(__name__)

# 主动花猪：曾打出非定缺牌但流局时手牌仍含定缺牌，查叫阶段额外自扣（不转付他人）
SICHUAN_ACTIVE_HUAZHU_PENALTY = 24
HUA_ZHU_DISPLAY_STATUS = frozenset({"hua_zhu", "hua_zhu_passive", "hua_zhu_active"})

HU_ORDER_TAGS = ("first_hu", "second_hu", "third_hu")
SICHUAN_MID_HU_ANIM_SECONDS = 1.5


class RecordCounter:
    def __init__(self):
        self.fulu_times = 0
        self.recorded_fans = []
        self.rank_result = 0
        self.zimo_times = 0
        self.dianhe_times = 0
        self.fangchong_times = 0
        self.fangchong_score = 0
        self.win_turn = 0
        self.win_score = 0


class SichuanPlayer:
    def __init__(self, user_id: int, username: str, tiles: list, remaining_time: int):
        self.user_id = user_id
        self.username = username
        self.is_bot = user_id <= 10
        self.hand_tiles = tiles
        self.huapai_list = []
        self.discard_tiles = []
        self.discard_moqie_flags = []
        self.discard_origin_tiles = []
        self.combination_tiles = []
        self.combination_mask = []
        self.score = 0
        self.remaining_time = remaining_time
        self.player_index = 0
        self.original_player_index = 0
        self.tag_list = []
        self.waiting_tiles = set()
        self.record_counter = RecordCounter()
        self.score_history = []
        self.round_number_history = []
        self.title_used = 0
        self.profile_used = 0
        self.character_used = 0
        self.voice_used = 0
        self.has_draw_slot = False
        # 川麻专用
        self.dingque_suit = 0   # 1万 2饼 3条 0未定缺
        self.is_hu = False      # 血战：本盘已和退场
        self.has_won = False    # 血流：曾经和牌，但仍留在牌局中
        self.win_count = 0      # 血流：本盘累计和牌次数
        self.post_hu_lock = False  # 血流：和后仅允许摸切，不能换张
        self.xueliu_throw_tiles = []  # 血流：开局甩掉的三张，仅用于牌谱/重连说明
        self.hu_order = 0       # 和牌顺序（1=最先）
        self.gang_score_records = []  # 刮风下雨记录，用于退税
        self.shunhe_skipped_fan = None     # 顺和：最近一次跳过和牌的番数（待听牌出牌后生效）
        self.shunhe_passed_max_fan = None  # 顺和：已生效跳过番（下次摸牌前不可点和≤该番，自摸不受限）

    def get_tile(self, tiles_list, *, mark_draw_slot: bool = True):
        element = tiles_list.pop_for_player(self) if hasattr(tiles_list, "pop_for_player") else tiles_list.pop(0)
        self.hand_tiles.append(element)
        if mark_draw_slot:
            self.has_draw_slot = True

    def get_gang_tile(self, tiles_list, gamestate):
        # 川麻无死墙/无岭上：杠后补牌与普通摸牌一致，从牌墙头取
        element = tiles_list.pop_for_player(self) if hasattr(tiles_list, "pop_for_player") else tiles_list.pop(0)
        self.hand_tiles.append(element)
        self.has_draw_slot = True


class SichuanGameState(RealTimeClaimMixin):
    is_xueliu = False
    is_sbr_exchange = False
    is_doubles = False
    is_team_game = False
    is_xueliu_doubles = False
    # 只锁定已经确认的和牌者；碰/杠申请仍可在再问中改选和牌。
    tactical_commit_lock = True

    def _configure_rule(self):
        self.is_doubles = is_doubles(self.sub_rule)
        self.is_team_game = self.is_doubles
        if self.sub_rule != "sichuan/standard" and not self.is_doubles:
            raise ValueError("四川血战状态机不支持此子规则")
        self.xueliu_rule_profile = None

    def _record_rule_profile(self):
        if self.is_doubles:
            self.game_record["game_title"]["doubles_rule_profile"] = dict(DOUBLES_RULE_PROFILE)
            self.game_record["game_title"]["team_by_player_index"] = [p.team_id for p in self.player_list]

    def _shuffle_players(self, rng):
        if not self.is_team_game:
            rng.shuffle(self.player_list)
            return
        groups = [[p for p in self.player_list if p.team_id == team] for team in (0, 1)]
        if any(len(group) != 2 for group in groups):
            raise ValueError("双打需要每队两人")
        rng.shuffle(groups)
        for group in groups:
            rng.shuffle(group)
        self.player_list[:] = [groups[0][0], groups[1][0], groups[0][1], groups[1][1]]

    def _record_team_round(self):
        if not self.is_team_game:
            return
        scores = team_scores(self.player_list)
        summary = {"round": self.current_round, "end_reason": self.doubles_end_reason or self.ended_by,
                   "scores": scores, "score_changes": {t: scores[t] - self.team_scores_before[t] for t in (0, 1)}}
        self.team_round_history.append(summary)
        self.game_record["doubles_rounds"] = list(self.team_round_history)
        self.settled_team_scores = scores

    def _finish_team_match(self):
        self.team_result = match_result(team_scores(self.player_list), self.team_round_history)
        self.game_record["doubles_result"] = self.team_result
        self.game_record["game_title"]["doubles_result"] = self.team_result
        for player in self.player_list:
            winner = self.team_result["winner_team_id"]
            player.record_counter.rank_result = 1 if winner is None or player.team_id == winner else 2

    async def _opening_phase(self):
        if self.is_doubles:
            return
        await self._dingque_phase()
        self._record_dingque()
        await broadcast_dingque_done(self)

    def _record_dingque(self):
        round_data = self.game_record["game_round"][f"round_index_{self.round_index}"]
        suits = {p.player_index: p.dingque_suit for p in self.player_list}
        round_data["dingque_suits"] = suits
        # 延时观战的局头已在定缺前发出，定缺完成时再同步公开结果。
        self.spectator_manager.record_tick(["sichuan_dingque", [suits[seat] for seat in range(4)]])

    async def _after_round_settled(self):
        """Paired-table subclasses settle both tables before advancing."""

    def _base_from_fan(self, fan, names):
        return self.calculation_service.Sichuan_base_from_fan(fan, names)

    def _active_flower_pig_score_changes(self, player_index):
        return {player_index: -SICHUAN_ACTIVE_HUAZHU_PENALTY}

    def __init__(self, game_server, room_data: dict, calculation_service: GameCalculationService,
                 db_manager: DatabaseManager, gamestate_id: str):
        self.game_server = game_server
        self.calculation_service = calculation_service
        self.db_manager = db_manager
        self.gamestate_id = gamestate_id
        self.game_record = {}
        self.game_task: Optional[asyncio.Task] = None
        self.player_list: List[SichuanPlayer] = []
        player_settings = room_data.get("player_settings", {})
        for seat_index, user_id in enumerate(room_data["player_list"]):
            ps = player_settings.get(user_id, {})
            if user_id == 0:
                username = "麻雀罗伯特"
            elif user_id == 2:
                username = "牌效罗伯特"
            elif user_id == 3:
                username = "高性能罗伯特"
            else:
                username = ps.get("username", f"用户{user_id}")
            player = SichuanPlayer(user_id, username, [], room_data["round_timer"])
            player.team_id = room_data.get("team_by_seat", [-1] * 4)[seat_index]
            player.title_used = ps.get("title_id", 1)
            player.profile_used = ps.get("profile_image_id", 1)
            player.character_used = ps.get("character_id", 1)
            player.voice_used = ps.get("voice_id", 1)
            self.player_list.append(player)

        self.room_id = room_data["room_id"]
        self.tips = room_data["tips"]
        self.count_tips = bool(room_data.get("count_tips", False))
        self.pointer_tips = bool(room_data.get("pointer_tips", True))
        self.max_round = room_data["game_round"]
        self.step_time = room_data["step_timer"]
        self.round_time = room_data["round_timer"]
        self.room_rule = room_data["room_rule"]
        self.room_type = room_data["room_type"]
        self.sub_rule = validate_sichuan_sub_rule(room_data.get("sub_rule", "sichuan/standard"))
        self._configure_rule()
        self.match_tier = room_data.get("match_tier")
        self.event_id = room_data.get("event_id")

        self.room_random_seed = room_data.get("random_seed", 0)
        self.open_cuohe = False
        self.hide_moqie = bool(room_data.get("hide_moqie", False)) and self.sub_rule == "sichuan/doubles_duplicate"
        self.show_moqie_hint = False if self.hide_moqie else room_data.get("show_moqie_hint", False)
        self.tactical_call = room_data.get("tactical_call", True)
        from ..public.claim_protection import room_claim_protection_enabled
        self.claim_protection = room_claim_protection_enabled(room_data)
        self.tactical_pre_grace_delay = room_data.get("tactical_pre_grace_delay", 0.5)
        self.tactical_grace_seconds = room_data.get("tactical_grace_seconds", 5.0)
        self.claim_protect_delay = room_data.get("claim_protect_delay", 1.3)
        self.claim_meld_followup_gap = room_data.get("claim_meld_followup_gap", 0.7)
        self.claim_meld_post_gap = room_data.get("claim_meld_post_gap", 0.5)
        self.blood_battle = False if self.is_xueliu else (self.is_sbr_exchange or room_data.get("blood_battle", True))
        self.hepai_limit = room_data.get("hepai_limit", 0)
        if self.is_team_game:
            if sorted(p.team_id for p in self.player_list) != [0, 0, 1, 1]:
                raise ValueError("双打需要 A、B 两队各两名玩家")
            self.blood_battle = not self.is_xueliu
        self.team_round_history = []
        self.settled_team_scores = {0: 0, 1: 0}
        self.team_result = None
        self.tourist_limit = room_data.get("tourist_limit", False)
        self.allow_spectator_config = room_data.get("allow_spectator", True)
        self.isPlayerSetRandomSeed = False

        self.tiles_list = []
        self.current_player_index = 0
        self.dealer_index = 0
        self.xunmu = 1
        self.master_seed = 0
        self.commitment = 0
        self.salt = ""
        self.round_random_seed = 0
        self.game_status = "waiting"
        self.server_action_tick = 0
        self.current_round = 1
        self.round_index = 1
        self.jiagang_tile = None
        self.jiagang_after_gang = False
        self.jiagang_previous_gang = None
        self.last_action_was_gang = False
        self.paofen_watch = None  # (gainer_index, gang_record) 用于杠上炮退税
        self.pending_win = None
        self.sichuan_hu_results: Dict[int, dict] = {}
        self._tactical_hu_claimants: Set[int] = set()
        self.first_win_event = None  # {"winners":[idx...], "discarder": idx_or_None}
        self.hu_order_counter = 0
        self.deferred_hu_settlements: List[dict] = []  # 血战：终局再按和牌顺序结算
        self.ended_by = None  # "win" / "liuju"

        self.action_events: Dict[int, asyncio.Event] = {i: asyncio.Event() for i in range(4)}
        self.action_queues: Dict[int, asyncio.Queue] = {i: asyncio.Queue() for i in range(4)}
        self.initialize_real_time(room_data)
        self.waiting_players_list = []
        self.action_dict: Dict[int, list] = {0: [], 1: [], 2: [], 3: []}
        self.action_priority: Dict[str, int] = {
            "hu_self": 6, "hu": 5,
            "peng": 2, "gang": 2,
            "dingque": 6, "ready": 0,
            "pass": 0, "force_pass": 0, "cut": 0, "angang": 0, "jiagang": 0,
            "deal_tile": 0, "deal_gang_tile": 0,
        }
        self.dead_wall_count = 0  # 四川无死墙
        self.Debug = False

        from ..public.claim_protection import init_claim_protection_state
        init_claim_protection_state(self)

        self.spectator_enabled = self.allow_spectator_config and not too_many_ai_for_spectator(self.player_list)
        from ..game_classical.spectator_manager import SpectatorManager
        self.spectator_manager = SpectatorManager(self, delay=180.0, enabled=self.spectator_enabled)
        self.realtime_spectators = []
        if room_data.get("duplicate_key") and not room_data.get("duplicate_match_id"):
            raise ValueError("川麻复式必须使用成对创建的双打开闭室")

    # ============ 网络/重连/掉线（与古典一致） ============

    async def send_to_realtime_spectators(self, player_index: int, response):
        from ..public.spectator_rules import deliver_realtime_spectator_message
        await deliver_realtime_spectator_message(self, player_index, response)

    async def player_disconnect(self, user_id: int):
        newly_offline = False
        for p in self.player_list:
            if p.user_id == user_id and "offline" not in p.tag_list:
                p.tag_list.append("offline")
                newly_offline = True
                await broadcast_refresh_player_tag_list(self)
                break
        if newly_offline:
            from ..public.offline import schedule_offline_auto_on_disconnect
            schedule_offline_auto_on_disconnect(self, user_id)
        from ..public.lifecycle import close_if_all_humans_offline
        await close_if_all_humans_offline(self)

    async def player_reconnect(self, user_id: int):
        for p in self.player_list:
            if p.user_id != user_id:
                continue
            from ..public.outbound_pipe import drain_viewer
            await drain_viewer(self, p.player_index)
            if "offline" in p.tag_list:
                p.tag_list.remove("offline")
                await broadcast_refresh_player_tag_list(self)
            if user_id in self.game_server.user_id_to_connection:
                from ...response import Response, GameInfo
                from .broadcast import _base_game_info, _build_players_info
                player_conn = self.game_server.user_id_to_connection[user_id]
                game_info = GameInfo(
                    **{**_base_game_info(self), 'players_info': _build_players_info(self, user_id)},
                    self_hand_tiles=None,
                )
                response = Response(type="gamestate/sichuan/game_start", success=True,
                                    message="重连成功，游戏继续", game_info=game_info)
                await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
                await reconnected_send_pending_ask(self, user_id)
            break

    async def cleanup_game_state(self):
        from ..public.outbound_pipe import close_outbound_pipes
        close_outbound_pipes(self)
        await self.spectator_manager.cleanup()
        if self.game_task and self.game_task is not asyncio.current_task() and not self.game_task.done():
            self.game_task.cancel()
            try:
                await self.game_task
            except asyncio.CancelledError:
                logger.info(f"四川游戏循环已取消 room_id={self.room_id}")
            except Exception as e:
                logger.error(f"取消四川游戏循环出错 room_id={self.room_id}: {e}")

    async def add_spectator(self, user_id: int, connection: Any):
        await self.spectator_manager.add_spectator(user_id, connection)

    async def remove_spectator(self, user_id: int):
        await self.spectator_manager.remove_spectator(user_id)

    # ============ 主循环 ============

    async def run_game_loop(self):
        try:
            await self.game_loop_sichuan()
        except asyncio.CancelledError:
            logger.info(f"四川游戏循环被取消 room_id={self.room_id}")
            raise
        except Exception as e:
            logger.error(f"四川游戏循环未捕获异常 room_id={self.room_id}: {e}", exc_info=True)
            try:
                await self.cleanup_game_state()
            except Exception as ce:
                logger.error(f"清理四川游戏状态出错: {ce}", exc_info=True)

    def _next_active_index(self, from_index: int) -> Optional[int]:
        idx = from_index
        for _ in range(4):
            idx = next_current_num(idx)
            if not self.player_list[idx].is_hu and can_draw(self, idx):
                return idx
        return None

    def _distance_from(self, start: int, target: int) -> int:
        d = 0
        idx = start
        while idx != target and d < 4:
            idx = next_current_num(idx)
            d += 1
        return d

    def tactical_action_rank(self, action_type, player_index):
        """和牌同级时按出牌者起算的座次再问；碰与杠仍为相同优先级。"""
        seat_rank = (-self._distance_from(self.current_player_index, player_index)
                     if action_type == "hu" else 0)
        return self.action_priority.get(action_type, -1), seat_rank

    async def game_loop_sichuan(self):
        if not self.Debug:
            user_seed = self.room_random_seed if self.room_random_seed else None
            self.master_seed, self.salt, self.commitment, self.isPlayerSetRandomSeed = setup_random_seed_system(user_seed)
            capture_player_entry_order(self)
            rng = random.Random(self.master_seed)
            self._shuffle_players(rng)
        else:
            self.master_seed, self.salt, self.commitment, self.isPlayerSetRandomSeed = setup_random_seed_system()
            capture_player_entry_order(self)
        for index, player in enumerate(self.player_list):
            player.player_index = index
            player.original_player_index = index

        init_game_record(self)
        self.game_record["game_title"]["sub_rule"] = self.sub_rule
        self._record_rule_profile()
        self.game_record["game_title"]["hepai_limit"] = self.hepai_limit
        if self.match_tier is not None:
            self.game_record["game_title"]["match_tier"] = self.match_tier
        if self.event_id is not None:
            self.game_record["game_title"]["event_id"] = self.event_id
        self.dealer_index = 0

        while self._should_play_round():
            self._reset_round_state()
            init_sichuan_tiles(self)
            # 川麻 c tick 不带座位，牌谱不写 reset。局头快照前指向庄家。
            self.current_player_index = self.dealer_index
            await self.broadcast_game_start()
            init_game_round(self)

            await self._opening_phase()

            self.current_player_index = self.dealer_index
            self.game_status = "waiting_hand_action"
            # 换牌/定缺完成后初始化所有听口，避免闲家首次摸牌前漏掉点和。
            for player in self.player_list:
                await async_refresh_waiting_tiles(self, player.player_index,
                                                  is_first_action=player.player_index == self.dealer_index)
            self.action_dict = check_action_hand_action(self, self.current_player_index, is_first_action=True)
            await self.broadcast_ask_hand_action()
            await self.wait_action()

            while self.game_status != "END":
                await vote_checkpoint(self)
                match self.game_status:
                    case "deal_card":
                        nxt = self._next_active_index(self.current_player_index)
                        if nxt is None or len(self.tiles_list) <= self.dead_wall_count:
                            self.ended_by = "liuju"
                            self.game_status = "END"
                            break
                        self.current_player_index = nxt
                        await async_refresh_waiting_tiles(self, self.current_player_index)
                        draw_player = self.player_list[self.current_player_index]
                        draw_player.get_tile(self.tiles_list)
                        if self.is_sbr_exchange:
                            draw_player.passed_pungs.clear()
                        if clear_shunhe(draw_player):
                            await broadcast_refresh_player_tag_list(self)
                        self.last_action_was_gang = False
                        player_action_record_deal(self, deal_tile=self.player_list[self.current_player_index].hand_tiles[-1], deal_type="d")
                        await self.broadcast_do_action(action_list=["deal_tile"], action_player=self.current_player_index,
                                                       deal_tile=self.player_list[self.current_player_index].hand_tiles[-1])
                        self.action_dict = check_action_hand_action(self, self.current_player_index)
                        self.game_status = "waiting_hand_action"

                    case "deal_card_after_gang":
                        if not can_draw(self, self.current_player_index):
                            self.ended_by = "liuju"
                            self.game_status = "END"
                            break
                        await async_refresh_waiting_tiles(self, self.current_player_index)
                        gang_draw_player = self.player_list[self.current_player_index]
                        gang_draw_player.get_gang_tile(self.tiles_list, self)
                        if self.is_sbr_exchange:
                            gang_draw_player.passed_pungs.clear()
                        if clear_shunhe(gang_draw_player):
                            await broadcast_refresh_player_tag_list(self)
                        player_action_record_deal(self, deal_tile=self.player_list[self.current_player_index].hand_tiles[-1], deal_type="gd")
                        await self.broadcast_do_action(action_list=["deal_gang_tile"], action_player=self.current_player_index,
                                                       deal_tile=self.player_list[self.current_player_index].hand_tiles[-1])
                        self.action_dict = check_action_hand_action(self, self.current_player_index, is_get_gang_tile=True)
                        self.game_status = "waiting_hand_action"

                    case "waiting_hand_action":
                        await self.broadcast_ask_hand_action()
                        await self.wait_action()

                    case "waiting_action_after_cut" | "waiting_action_qianggang":
                        await self.broadcast_ask_other_action()
                        await self.wait_action()

                    case "onlycut_after_action":
                        self.action_dict = check_action_after_peng(self, self.current_player_index)
                        self.game_status = "waiting_hand_action"

                    case "settle_win":
                        await self._settle_win()

                    case _:
                        logger.error(f"四川未匹配的 game_status: {self.game_status}")
                        self.game_status = "END"

            # 流局终局：与血战三家和共用 _settle_liuju（见 ABCD 顺序注释，禁止跳过查叫）
            self.next_status = (
                "match_end"
                if self._is_match_end()
                else "round_end_by_ready"
            )
            if self.ended_by == "liuju":
                await self._settle_liuju()
            self._record_team_round()
            player_action_record_round_end(self)
            await self._after_round_settled()
            self.next_status = "match_end" if self._is_match_end() else "round_end_by_ready"
            if self.next_status != "match_end":
                await self._ready_phase(liuju=self.ended_by == "liuju")

            # 定庄
            self.dealer_index = self._decide_next_dealer()
            self.current_round += 1
            self.round_index += 1

        end_game_record(self)
        self._assign_final_ranks()
        if self.is_team_game:
            self._finish_team_match()

        from .board_settlement import match_summary
        settlement = match_summary(self)
        if settlement is not None:
            self.game_record['game_title']['sichuan_match'] = settlement

        from ...match.settlement import settle_ranked_game
        # The final hand is complete. Keep settlement alive if all players leave while waiting.
        self.finish_round_when_offline = True
        match_type = await run_with_pool_retry(settle_ranked_game, self)
        game_id = await self._store_final_record(match_type)
        self._after_record_saved(game_id)
        await self._wait_for_match_records()
        remember_local_record_detail(self, game_id, match_type)

        await self.broadcast_game_end()
        if hasattr(self, 'spectator_manager'):
            await self.spectator_manager.send_final_record_and_close()

        await self.game_server.gamestate_manager.cleanup_game_state_complete(gamestate_id=self.gamestate_id)
        logger.info(f"四川对局结束清理完成 room_id={self.room_id}")

    async def _store_final_record(self, match_type):
        game_id = None
        try:
            store = getattr(self.db_manager, "store_sichuan_game_record", None)
            if store:
                game_id = await store_single_table_record(store, self.game_record, self.player_list,
                                                          self.room_type, match_type)
        except Exception as e:
            logger.warning(f"四川对局落库跳过/失败: {e}")
        return game_id

    async def _wait_for_match_records(self):
        pass

    def _after_record_saved(self, game_id):
        pass

    def _is_match_end(self):
        return self.current_round >= self.max_round * 4

    def _should_play_round(self):
        return self.current_round <= self.max_round * 4

    def _reset_round_state(self):
        self.pending_kong_reveals = []
        if self.is_team_game:
            self.team_scores_before = team_scores(self.player_list)
            self.doubles_end_reason = None
        for p in self.player_list:
            # 双打跳过定缺，也必须在每副开始时恢复房间配置的局时。
            p.remaining_time = self.round_time
            p.hand_tiles = []
            p.huapai_list = []
            p.discard_tiles = []
            p.discard_moqie_flags = []
            p.discard_origin_tiles = []
            p.combination_tiles = []
            p.combination_mask = []
            p.waiting_tiles = set()
            p.has_draw_slot = False
            p.dingque_suit = 0
            p.is_hu = False
            p.has_won = False
            p.win_count = 0
            p.post_hu_lock = False
            p.xueliu_throw_tiles = []
            p.hu_order = 0
            p.gang_score_records = []
            p.shunhe_skipped_fan = None
            p.shunhe_passed_max_fan = None
        self.xunmu = 1
        self.jiagang_tile = None
        self.jiagang_after_gang = False
        self.jiagang_previous_gang = None
        self.last_action_was_gang = False
        self.paofen_watch = None
        self.pending_win = None
        self.sichuan_hu_results = {}
        self.first_win_event = None
        self.hu_order_counter = 0
        self.deferred_hu_settlements = []
        self._sbr_event_order = 0
        self._sbr_presentation_ms = 0
        self._sbr_presentation_started_at = None
        self.ended_by = None
        self._liuju_endgame_started = False
        for p in self.player_list:
            p.tag_list = [t for t in p.tag_list if t not in HU_ORDER_TAGS and not t.startswith("shunhe_")]

    # ============ 定缺阶段 ============

    async def _dingque_phase(self):
        self.game_status = "waiting_dingque"
        self.server_action_tick += 1
        self.action_dict = {i: ["dingque"] for i in range(4)}
        self.waiting_players_list = [0, 1, 2, 3]
        for p in self.player_list:
            p.remaining_time = self.round_time
        for i in range(4):
            while not self.action_queues[i].empty():
                try:
                    self.action_queues[i].get_nowait()
                except Exception:
                    break
            self.action_events[i].clear()
        self.dingque_deadline = time.time() + max(self.step_time, 10)
        await broadcast_dingque_ask(self)

        deadline = self.dingque_deadline
        pending = set(range(4))
        while pending and time.time() < deadline:
            tasks = [asyncio.create_task(self.action_events[i].wait()) for i in pending]
            try:
                await asyncio.wait(tasks, timeout=1, return_when=asyncio.FIRST_COMPLETED)
            finally:
                for task in tasks:
                    if not task.done():
                        task.cancel()
                await asyncio.gather(*tasks, return_exceptions=True)
            for i in list(pending):
                if self.action_events[i].is_set():
                    try:
                        data = self.action_queues[i].get_nowait()
                    except Exception:
                        data = {}
                    suit = data.get("target_tile", 0)
                    if (data.get('_action_tick', self.server_action_tick) != self.server_action_tick
                            or data.get("action_type") != "dingque" or type(suit) is not int or suit not in (1, 2, 3)):
                        if self.action_queues[i].empty():
                            self.action_events[i].clear()
                        continue
                    self.player_list[i].dingque_suit = suit
                    self.action_dict[i] = []
                    self.action_events[i].clear()
                    if i in self.waiting_players_list:
                        self.waiting_players_list.remove(i)
                    pending.discard(i)
        for i in pending:
            counts = {1: 0, 2: 0, 3: 0}
            for t in self.player_list[i].hand_tiles:
                counts[t // 10] = counts.get(t // 10, 0) + 1
            self.player_list[i].dingque_suit = min(counts, key=lambda s: counts[s])
            self.action_dict[i] = []
            if i in self.waiting_players_list:
                self.waiting_players_list.remove(i)
        logger.info(f"四川定缺完成: {[(p.player_index, p.dingque_suit) for p in self.player_list]}")





    # ============ 刮风下雨记分/退税 ============

    def _record_gang_score(self, gainer: int, tile: int, gtype: str, payer_index: Optional[int]=None) -> Dict[int, int]:
        if getattr(self.player_list[gainer], 'is_hu', False):
            return {p.player_index: 0 for p in self.player_list}
        if self.is_doubles:
            from .doubles_kong_settlement import record_kong
            return record_kong(self, gainer, tile, gtype, payer_index)
        if gtype == 'guafeng':
            payers = {payer_index: 2} if payer_index is not None else {}
        elif gtype == 'xiayu1':
            payers = {p.player_index: 1 for p in self.player_list if p.player_index != gainer and (not p.is_hu)}
        elif gtype == 'xiayu2':
            payers = {p.player_index: 2 for p in self.player_list if p.player_index != gainer and (not p.is_hu)}
        else:
            payers = {}
        changes: Dict[int, int] = {}
        total = 0
        for pidx, amt in payers.items():
            self.player_list[pidx].score -= amt
            changes[pidx] = changes.get(pidx, 0) - amt
            total += amt
        if total:
            self.player_list[gainer].score += total
            changes[gainer] = changes.get(gainer, 0) + total
        record = {'type': gtype, 'tile': tile, 'gainer': gainer, 'payers': dict(payers), 'total': total}
        self.player_list[gainer].gang_score_records.append(record)
        if total > 0:
            self.paofen_watch = (gainer, record)
        return changes

    def _refund_gang_record(self, record: dict) -> Dict[int, int]:
        if self.is_doubles and record.get('deferred'):
            from .doubles_kong_settlement import cancel_kong
            return cancel_kong(self, record)
        changes: Dict[int, int] = {}
        gainer = record["gainer"]
        for pidx, amt in record["payers"].items():
            self.player_list[pidx].score += amt
            changes[pidx] = changes.get(pidx, 0) + amt
        self.player_list[gainer].score -= record["total"]
        changes[gainer] = changes.get(gainer, 0) - record["total"]
        if record in self.player_list[gainer].gang_score_records:
            self.player_list[gainer].gang_score_records.remove(record)
        return changes

    def _refund_last_gang(self, jiagang_player: int, tile: int) -> Dict[int, int]:
        for record in reversed(self.player_list[jiagang_player].gang_score_records):
            if record["tile"] == tile and record["type"] in ("xiayu1", "non_timely"):
                if self.is_doubles and record.get('deferred'):
                    from .doubles_kong_settlement import cancel_kong
                    return cancel_kong(self, record, 'robbed_kong')
                return self._refund_gang_record(record)
        return {}

    async def _broadcast_kong_reveals(self):
        if self.is_doubles:
            from .doubles_kong_settlement import broadcast_reveals
            await broadcast_reveals(self)

    def _clear_paofen_pending(self, player_index: int):
        if self.paofen_watch and self.paofen_watch[0] == player_index:
            self.paofen_watch = None

    # ============ 和牌结算（血战续打） ============

    def _apply_hu_score_changes(self, winner: int, base: int, is_zimo: bool, discarder: Optional[int]=None, fan: Optional[int]=None) -> Dict[int, int]:
        """和牌收支，返回四家分数变更（未参与者显式为 0，便于客户端展示）。"""
        changes: Dict[int, int] = {p.player_index: 0 for p in self.player_list}
        if is_zimo:
            total = 0
            winner_order = self.player_list[winner].hu_order
            for p in self.player_list:
                if p.player_index == winner:
                    continue
                if self.is_doubles and p.team_id == self.player_list[winner].team_id:
                    continue
                if self.blood_battle and p.is_hu and (p.hu_order < winner_order):
                    continue
                pay = base if self.is_sbr_exchange else base + 1
                p.score -= pay
                changes[p.player_index] = -pay
                total += pay
            self.player_list[winner].score += total
            changes[winner] = total
        elif discarder is not None:
            if self.is_doubles and self.player_list[discarder].team_id == self.player_list[winner].team_id:
                return changes
            payer_base = base
            self.player_list[discarder].score -= payer_base
            changes[discarder] = -payer_base
            self.player_list[winner].score += payer_base
            changes[winner] = payer_base
        return changes

    async def _settle_win(self):
        pw = self.pending_win
        self.pending_win = None
        gang_refund_changes: Dict[int, int] = {}
        if pw['type'] == 'ron' and self.paofen_watch and (self.paofen_watch[0] == pw['discarder']):
            gang_refund_changes = self._refund_gang_record(self.paofen_watch[1])
            self.paofen_watch = None
        elif pw.get('gang_refund_changes'):
            gang_refund_changes = pw['gang_refund_changes']
        await self._broadcast_kong_reveals()
        if pw['type'] == 'zimo':
            winners = [self.current_player_index]
        else:
            discarder = pw['discarder']
            winners = sorted(self.sichuan_hu_results.keys(), key=lambda x: self._distance_from(discarder, x))
        if self.blood_battle:
            slots = max(0, 3 - sum((1 for p in self.player_list if p.is_hu)))
            winners = [w for w in winners if not self.player_list[w].is_hu][:slots]
            if not winners:
                logger.warning('四川血战：无有效和牌者（已满三家或结果为空），续打')
                self.sichuan_hu_results = {}
                self.game_status = 'deal_card'
                return
        if self.first_win_event is None:
            self.first_win_event = {'winners': list(winners), 'discarder': pw.get('discarder')}
        has_gang_refund = gang_refund_changes and any((v != 0 for v in gang_refund_changes.values()))
        if has_gang_refund:
            player_action_record_gang_refund(self, gang_refund_changes)
        ron_idx = 0
        for ron_i, w in enumerate(winners):
            info = self.sichuan_hu_results.get(w)
            if not info:
                continue
            fan = info['fan']
            fan_list = info['fan_list']
            base = self._base_from_fan(fan, fan_list)
            is_zimo = pw['type'] == 'zimo'
            if not is_zimo:
                self.player_list[w].hand_tiles.append(pw['hepai_tile'])
            discarder = pw.get('discarder') if not is_zimo else None
            defer_score = self.blood_battle
            if defer_score:
                changes = {p.player_index: 0 for p in self.player_list}
            else:
                changes = self._apply_hu_score_changes(w, base, is_zimo, discarder, fan=fan)
            if is_zimo:
                self.player_list[w].record_counter.zimo_times += 1
            else:
                self.player_list[w].record_counter.dianhe_times += 1
                self.player_list[discarder].record_counter.fangchong_times += 1
                self.player_list[discarder].record_counter.fangchong_score += fan
            self.hu_order_counter += 1
            self.player_list[w].hu_order = self.hu_order_counter
            self.player_list[w].is_hu = True
            self.player_list[w].record_counter.recorded_fans.append(fan_list)
            self.player_list[w].record_counter.win_score += fan
            if defer_score and self.hu_order_counter <= len(HU_ORDER_TAGS):
                hu_tag = HU_ORDER_TAGS[self.hu_order_counter - 1]
                if hu_tag not in self.player_list[w].tag_list:
                    self.player_list[w].tag_list.append(hu_tag)
            hued = sum((1 for p in self.player_list if p.is_hu))
            team_end = self.is_doubles and ron_i == len(winners) - 1 and team_first_two_finished(self.player_list)
            round_over = not self.blood_battle or hued >= 3 or team_end
            round_continues = self.blood_battle and (not round_over)
            hepai_tile = info.get('hepai_tile', 0)
            is_qianggang = pw['type'] == 'qianggang'
            multi_ron = not is_zimo and len(winners) > 1
            recycle_discard = not is_zimo and (not multi_ron or ron_i == len(winners) - 1)
            suppress_hand = self.blood_battle
            hand_payload = None if suppress_hand else self.player_list[w].hand_tiles
            mask_payload = None if suppress_hand else self.player_list[w].combination_mask
            if is_zimo:
                hu_class = 'hu_self'
            else:
                hu_class = ['hu_first', 'hu_second', 'hu_third'][min(ron_idx, 2)]
                ron_idx += 1
            if defer_score:
                deferred = {'winner': w, 'base': base, 'fan': fan, 'fan_list': list(fan_list), 'is_zimo': is_zimo, 'discarder': discarder, 'hepai_tile': hepai_tile, 'multi_ron': multi_ron, 'hu_class': hu_class, 'hu_order': self.hu_order_counter}
                if self.is_doubles:
                    from .board_settlement import event_snapshot
                    deferred['presentation'] = event_snapshot(self, w, win_tile=hepai_tile, hu_order=self.hu_order_counter)
                self.deferred_hu_settlements.append(deferred)
                await broadcast_refresh_player_tag_list(self)
            hu_changes_list = [changes.get(i, 0) for i in range(4)]
            player_action_record_hu(self, statistics_fan=fan, hu_class=hu_class, hu_score=base, hu_fan=fan_list, hepai_player_index=w, score_changes=hu_changes_list, hepai_tile=hepai_tile, multi_ron=multi_ron if not is_zimo else None, ron_discarder_index=discarder if not is_zimo else None, recycle_discard=recycle_discard if not is_zimo else None)
            player_to_score = {p.player_index: p.score for p in self.player_list}
            if defer_score or ron_i < len(winners) - 1:
                next_status = 'round_continue'
            elif self.current_round >= self.max_round * 4:
                next_status = 'match_end'
            else:
                next_status = 'round_end_by_ready'
            self.next_status = next_status
            await broadcast_result(self, hu_class=hu_class, hepai_player_index=w, win_player_index=w, is_zimo=is_zimo, hu_score=base if not defer_score else None, hu_fan=fan_list, hepai_player_hand=hand_payload, hepai_player_combination_mask=mask_payload, hepai_tile=hepai_tile, multi_ron=multi_ron, is_qianggang=is_qianggang if not is_zimo else None, ron_discarder_index=discarder if not is_zimo else None, recycle_discard=recycle_discard if not is_zimo else None, suppress_hand_reveal=suppress_hand, defer_score_settlement=defer_score, player_to_score=player_to_score, score_changes=None if defer_score else changes, gang_refund_changes=gang_refund_changes if has_gang_refund and ron_i == 0 else None, round_continues=round_continues, next_status=next_status)
            if defer_score:
                await asyncio.sleep(SICHUAN_MID_HU_ANIM_SECONDS)
            elif next_status == 'match_end':
                await asyncio.sleep(hu_result_ready_wait_seconds(len(fan_list)) - HU_CONFIRM_COUNTDOWN_SEC)
            elif next_status == 'round_continue':
                await asyncio.sleep(sichuan_settle_hu_panel_wait_seconds(len(fan_list), is_final=False))
            else:
                await asyncio.sleep(hu_result_ready_wait_seconds(len(fan_list)))
        self.sichuan_hu_results = {}
        hued = sum((1 for p in self.player_list if p.is_hu))
        team_end = self.is_doubles and team_first_two_finished(self.player_list)
        if not self.blood_battle or hued >= 3 or team_end:
            if team_end:
                self.doubles_end_reason = 'team_first_two'
            if self.blood_battle and (hued >= 3 or team_end):
                await self._settle_liuju()
            self.ended_by = 'win'
            self.game_status = 'END'
        else:
            self.current_player_index = winners[-1]
            self.game_status = 'deal_card'

    # ============ 终局结算（流局 / 血战三家和 共用，见 _settle_liuju 顶部 ABCD 顺序注释） ============

    def _player_has_dingque_tile(self, hand_tiles: List[int], combination_tiles: List[str], dingque_suit: int) -> bool:
        if dingque_suit not in (1, 2, 3):
            return False
        if any((t // 10) == dingque_suit for t in hand_tiles):
            return True
        for c in combination_tiles:
            if len(c) >= 3 and c[1:].isdigit() and int(c[1:]) // 10 == dingque_suit:
                return True
        return False

    def _original_discards(self, player) -> List[int]:
        """玩家本局实际打出的牌（河牌现存 + 被鸣牌取走），不含副露。"""
        return list(player.discard_tiles) + list(player.discard_origin_tiles)

    def _classify_hua_zhu(
        self,
        hand_tiles: List[int],
        combination_tiles: List[str],
        dingque_suit: int,
        original_discards: List[int],
    ) -> Optional[str]:
        """None=非花猪；passive=被动花猪；active=主动花猪。"""
        if self.is_doubles:
            return classify_flower_pig(hand_tiles, combination_tiles, original_discards)
        if dingque_suit not in (1, 2, 3):
            return None
        if not self._player_has_dingque_tile(hand_tiles, combination_tiles, dingque_suit):
            return None
        if not original_discards:
            return None
        if all((t // 10) == dingque_suit for t in original_discards):
            return "passive"
        if any((t // 10) != dingque_suit for t in original_discards):
            return "active"
        return None

    def _chajiao_fan(self, hand, melds, dingque):
        return self.calculation_service.Sichuan_max_fan_for_chajiao(hand, melds, dingque)

    def _evaluate_liuju_ting(
        self,
        hand_tiles: List[int],
        combination_tiles: List[str],
        dingque_suit: int,
        original_discards: List[int],
    ) -> Tuple[bool, set, int, Optional[str]]:
        """流局听牌判定。返回 (是否听牌, 听牌张集合, 理论最大番, 花猪类型)。

        花猪（passive/active）均按没叫，不再判听；active 查叫阶段按赛制另结算罚分。
        手牌为 14/11/8…（刚摸牌未打出）时，需尝试打掉一张后再判听，避免误判为没叫。
        """
        hua_type = self._classify_hua_zhu(
            hand_tiles, combination_tiles, dingque_suit, original_discards,
        )
        if hua_type in ("passive", "active"):
            return False, set(), 0, hua_type

        eval_hand = list(hand_tiles)
        if self._player_has_dingque_tile(hand_tiles, combination_tiles, dingque_suit):
            return False, set(), 0, None

        hand = list(eval_hand)
        best_waits: set = set()
        best_max_fan = 0

        def _eval_one(test_hand: List[int]):
            nonlocal best_waits, best_max_fan
            waits = self.calculation_service.Sichuan_tingpai_check(test_hand, combination_tiles)
            waits = {w for w in waits if (w // 10) != dingque_suit}
            if self.is_doubles:
                waits = {w for w in waits if has_missing_suit(test_hand + [w], combination_tiles)}
            if not waits:
                return
            if getattr(self, "hepai_limit", 0) > 0:
                # 查叫不计杠上花、抢杠等临时情境番，仅保留达到房间门槛的听口。
                waits = {w for w in waits if self.calculation_service.Sichuan_hepai_check(
                    test_hand + [w], combination_tiles, [], w, dingque_suit,
                )[0] >= self.hepai_limit}
                if not waits:
                    return
            mf, mf_names = self._chajiao_fan(
                test_hand, combination_tiles, dingque_suit,
            )
            best_waits |= waits
            if mf > best_max_fan:
                best_max_fan = mf

        if len(hand) % 3 == 2:
            for tile in set(hand):
                test = list(hand)
                test.remove(tile)
                _eval_one(test)
        else:
            _eval_one(hand)

        return bool(best_waits), best_waits, best_max_fan, hua_type

    def _reveal_hand_payload(self, player) -> List[int]:
        """终局亮牌：和牌者将和牌张置于末位，便于客户端倒牌展示。"""
        tiles = list(player.hand_tiles)
        if not getattr(player, "is_hu", False):
            return tiles
        hepai_tile = None
        for rec in self.deferred_hu_settlements:
            if rec["winner"] == player.player_index:
                hepai_tile = rec.get("hepai_tile")
                break
        if hepai_tile and hepai_tile in tiles:
            tiles.remove(hepai_tile)
            tiles.sort()
            tiles.append(hepai_tile)
        elif hepai_tile and hepai_tile not in tiles:
            tiles.append(hepai_tile)
        return tiles

    # ┌─────────────────────────────────────────────────────────────────────────┐
    # │ 终局查牌演出顺序                                                        │
    # │                                                                         │
    # │ 核心规则：只要本盘结束，就必须按下述顺序看完所有人的手牌。              │
    # │ 先看“和牌玩家”（按和牌先后 hu_order），再看“流局（未和）玩家”。          │
    # │ 查叫顺序：从末家和牌者的下家起，沿行牌方向（index+1 逆时针）逐家检查，   │
    # │ 跳过已和玩家。每家手牌只展示一次面板。                                    │
    # │                                                                         │
    # │ 以四家 A/B/C/D 为例（player_index: A=0,B=1,C=2,D=3；A 先和、C 后和，     │
    # │ B 听牌未和，D 没叫）：                                                    │
    # │   ① reveal_hu    — 四家同时亮完整手牌（3D，无计分面板）                  │
    # │   ② settle_hu×N  — 按 hu_order 逐笔入账并播面板：A(0) → C(2)             │
    # │      中途和牌阶段 defer 不计分，仅在此处逐笔结算；非末步 3s。             │
    # │      若 settle_hu 为末步（三家和跳过查叫）：只等番种/渐显，8s 交给 ④。   │
    # │   ③ chajiao×M  — 从末家和牌者 C 的下家 D 起逆时针查叫：D(3) → B(1)      │
    # │        · 每家仅 1 次面板，合并该家全部查叫收支（禁止同一家连播多次）       │
    # │        · B 听牌未和 → D 向其付 B 的理论最大番（在 B 的面板合并展示）       │
    # │        · 已和玩家不参与查叫收分；三家和时整段跳过查叫（含退税）             │
    # │        · 有叫/没叫/花猪 均须展示，即使分数变动为 0 也不可省略             │
    # │        · 仅没叫/花猪开杠者查叫时并入本副“刮风下雨”退税：标“退税”、+0.5s  │
    # │      非末步 3s；末步 sleep=0，8s 可点确定由 ④ 统一等待。                 │
    # │   ④ waiting_ready — 末步 8s 确认（机器人默认已准备）后进入下一局          │
    # │                                                                         │
    # │ liuju_step 协议：reveal_hu → settle_hu → chajiao（退税并入此步，无独立步）│
    # │ 客户端 RoundEndPresentation.SichuanQueue 与服务端 round_end_timing 对齐。 │
    # └─────────────────────────────────────────────────────────────────────────┘

    def _chajiao_presentation_order(self, non_hu: List) -> List:
        """未和家查叫展示顺序：末家和牌者下家起，沿 index+1 逆时针，跳过已和。"""
        if not non_hu:
            return []
        n = len(self.player_list)
        hu_players = [p for p in self.player_list if p.is_hu]
        if not hu_players:
            return sorted(non_hu, key=lambda p: p.player_index)
        last_hu_idx = max(hu_players, key=lambda p: p.hu_order or 0).player_index
        non_hu_set = {p.player_index for p in non_hu}
        ordered = []
        idx = (last_hu_idx + 1) % n
        for _ in range(n):
            if idx in non_hu_set:
                ordered.append(self.player_list[idx])
            idx = (idx + 1) % n
        return ordered

    async def _settle_liuju(self):
        from .board_settlement import BoardSettlement, publish_board
        non_hu = [p for p in self.player_list if not p.is_hu]
        needs_blood_endgame = self.blood_battle and (self.deferred_hu_settlements or any((p.is_hu for p in self.player_list)))
        if not non_hu and (not needs_blood_endgame):
            return
        board = BoardSettlement(self) if self.is_doubles else None
        self._sichuan_grouped_endgame = board is not None
        self._liuju_final_panel_shown = False
        self._liuju_endgame_started = False
        status: Dict[int, str] = {}
        display_status: Dict[int, str] = {}
        tenpai_max_fan: Dict[int, int] = {}
        tenpai_max_fan_names: Dict[int, List[str]] = {}
        tenpai_tiles_map: Dict[int, List[int]] = {}
        for p in non_hu:
            original_discards = self._original_discards(p)
            is_ting, waits, max_fan, hua_type = self._evaluate_liuju_ting(p.hand_tiles, p.combination_tiles, p.dingque_suit, original_discards)
            if hua_type == 'passive':
                status[p.player_index] = 'no_ting'
                display_status[p.player_index] = 'hua_zhu_passive'
                continue
            if hua_type == 'active':
                status[p.player_index] = 'no_ting'
                display_status[p.player_index] = 'hua_zhu_active'
                continue
            if is_ting:
                status[p.player_index] = 'ting'
                display_status[p.player_index] = 'ting'
                tenpai_max_fan[p.player_index] = max_fan
                tenpai_tiles_map[p.player_index] = sorted(waits)
                _, mf_names = self._chajiao_fan(self._hand_for_chajiao_eval(p.hand_tiles, p.combination_tiles, p.dingque_suit), p.combination_tiles, p.dingque_suit)
                tenpai_max_fan_names[p.player_index] = mf_names or []
            else:
                status[p.player_index] = 'no_ting'
                display_status[p.player_index] = 'no_ting'
        ting_players = [idx for idx, s in status.items() if s == 'ting']
        noting_players = [idx for idx, s in status.items() if s == 'no_ting']
        hu_players = [p for p in self.player_list if p.is_hu]
        skip_chajiao = len(hu_players) >= 3 or (self.is_doubles and team_first_two_finished(self.player_list))
        if self.is_doubles:
            from .doubles_kong_settlement import cancel_kong
            if not skip_chajiao:
                for player in non_hu:
                    if status.get(player.player_index) == 'no_ting':
                        for record in player.gang_score_records:
                            if record.get('deferred'):
                                cancel_kong(self, record, 'no_ting')
            await self._broadcast_kong_reveals()
        if not self.blood_battle:
            player_action_record_liuju(self)
        all_hands = {p.player_index: self._reveal_hand_payload(p) for p in self.player_list}
        player_scores = {p.player_index: p.score for p in self.player_list}
        if self.blood_battle:
            self._liuju_endgame_started = True
            player_action_record_sichuan_liuju_step(self, 'reveal_hu', json.dumps({str(k): v for k, v in all_hands.items()}))
        await broadcast_result(self, hu_class='liuju', liuju_step='reveal_hu', liuju_hu_hands=all_hands, player_to_score=player_scores, round_continues=False)
        await asyncio.sleep(ROUND_END_HAND_REVEAL_SEC)
        if self.is_doubles:
            from .doubles_kong_settlement import settle_kongs
            gang_changes, gang_labels = settle_kongs(self)
            board.kongs(self)
            if gang_labels:
                player_action_record_sichuan_liuju_step(self, 'settle_gang',
                    [gang_changes[i] for i in range(4)], gang_labels)
                await broadcast_result(self, hu_class='liuju', liuju_step='settle_gang',
                    hu_fan=gang_labels, score_changes=gang_changes,
                    player_to_score={p.player_index: p.score for p in self.player_list},
                    round_continues=False, next_status='round_continue')
                if board is None:
                    await asyncio.sleep(sichuan_settle_hu_panel_wait_seconds(len(gang_labels), is_final=False))
        if self.blood_battle and self.deferred_hu_settlements:
            deferred_sorted = sorted(self.deferred_hu_settlements, key=lambda x: (x.get('hu_order', 0), x['winner']))
            for settle_idx, rec in enumerate(deferred_sorted):
                w = rec['winner']
                p = self.player_list[w]
                changes = self._apply_hu_score_changes(w, rec['base'], rec['is_zimo'], rec.get('discarder'))
                if board is not None:
                    points = max((-value for value in changes.values() if value < 0), default=0)
                    board.add('zimo' if rec['is_zimo'] else 'ron', w, changes, source=rec.get('discarder'),
                              fans=rec['fan_list'], fan=rec['fan'], points=points, per_payer=rec['is_zimo'],
                              presentation=rec.get('presentation'))
                player_scores = {p.player_index: p.score for p in self.player_list}
                is_last_settle = settle_idx == len(deferred_sorted) - 1
                is_final_panel = is_last_settle and (not non_hu or skip_chajiao)
                if is_final_panel:
                    self._liuju_final_panel_shown = True
                if self.blood_battle:
                    player_action_record_sichuan_liuju_step(self, 'settle_hu', rec['hu_class'], w, rec['base'], rec['fan_list'], [changes.get(i, 0) for i in range(4)], 1 if is_final_panel else 0)
                if not is_final_panel:
                    next_status = 'round_continue'
                elif self.current_round >= self.max_round * 4:
                    next_status = 'match_end'
                else:
                    next_status = 'round_end_by_ready'
                self.next_status = next_status
                await broadcast_result(self, hu_class=rec['hu_class'], liuju_step='settle_hu', hepai_player_index=w, win_player_index=w, is_zimo=rec['is_zimo'], hu_score=rec['base'], hu_fan=rec['fan_list'], hepai_tile=rec.get('hepai_tile'), multi_ron=rec.get('multi_ron'), hepai_player_hand=self._reveal_hand_payload(p), hepai_player_combination_mask=p.combination_mask, suppress_hand_reveal=True, score_changes=changes, player_to_score=player_scores, liuju_status_final=is_final_panel, round_continues=False, next_status=next_status)
                panel_wait = sichuan_settle_hu_panel_wait_seconds(len(rec['fan_list']), is_final=is_final_panel)
                if board is None:
                    await asyncio.sleep(panel_wait)
        chajiao_targets = [] if skip_chajiao else self._chajiao_presentation_order(non_hu)
        for chajiao_idx, n_p in enumerate(chajiao_targets):
            panel_changes: Dict[int, int] = {i: 0 for i in range(4)}
            p_idx = n_p.player_index
            p_display = display_status.get(p_idx, 'no_ting')
            if p_display == 'hua_zhu_active':
                penalty_changes = self._active_flower_pig_score_changes(p_idx)
                for player_index, change in penalty_changes.items():
                    self.player_list[player_index].score += change
                    panel_changes[player_index] += change
            if status.get(p_idx) == 'ting' and noting_players:
                mf = tenpai_max_fan.get(p_idx, 0)
                mf_names = tenpai_max_fan_names.get(p_idx, [])
                base = self._base_from_fan(mf, mf_names)
                if base > 0:
                    for n_idx in noting_players:
                        self.player_list[n_idx].score -= base
                        panel_changes[n_idx] -= base
                        self.player_list[p_idx].score += base
                        panel_changes[p_idx] += base
            panel_has_refund = False
            if status.get(p_idx) == 'no_ting':
                for record in list(n_p.gang_score_records):
                    rc = self._refund_gang_record(record)
                    for k, v in rc.items():
                        panel_changes[k] = panel_changes.get(k, 0) + v
                    if not self.is_doubles or record.get('void_reason') == 'no_ting':
                        panel_has_refund = True
            if board is not None:
                labels = {'ting': '有叫', 'no_ting': '没叫', 'hua_zhu_active': '主动花猪', 'hua_zhu_passive': '被动花猪'}
                detail = labels[p_display] + (' · 退税' if panel_has_refund else '')
                board.add('penalty' if p_display.startswith('hua_zhu') else 'chajiao', p_idx, panel_changes,
                          detail=detail, phase='check', fan=tenpai_max_fan.get(p_idx),
                          presentation=dict(hand=self._reveal_hand_payload(n_p), melds=deepcopy(n_p.combination_mask)))
            player_scores = {p.player_index: p.score for p in self.player_list}
            is_final_panel = chajiao_idx == len(chajiao_targets) - 1
            if is_final_panel:
                self._liuju_final_panel_shown = True
            liuju_status = {p_idx: p_display}
            liuju_hands = {p_idx: list(n_p.hand_tiles)}
            if self.blood_battle:
                player_action_record_sichuan_liuju_step(self, 'chajiao', p_idx, p_display, json.dumps(liuju_hands[p_idx]), [panel_changes.get(i, 0) for i in range(4)], 1 if is_final_panel else 0)
            if not is_final_panel:
                next_status = 'round_continue'
            elif self.current_round >= self.max_round * 4:
                next_status = 'match_end'
            else:
                next_status = 'round_end_by_ready'
            self.next_status = next_status
            await broadcast_result(self, hu_class='liuju', liuju_step='chajiao', hepai_player_index=p_idx, hepai_player_combination_mask=n_p.combination_mask, liuju_status=liuju_status, liuju_hands=liuju_hands, score_changes=panel_changes, player_to_score=player_scores, liuju_status_final=is_final_panel, liuju_refund=True if panel_has_refund else None, round_continues=False, next_status=next_status)
            if not is_final_panel and board is None:
                await asyncio.sleep(sichuan_chajiao_panel_wait_seconds(is_final=False, has_refund=panel_has_refund))
        if board is not None:
            await publish_board(self, board, display_status, tenpai_max_fan, skip_chajiao)






    def _hand_for_chajiao_eval(
        self, hand_tiles: List[int], combination_tiles: List[str], dingque_suit: int,
    ) -> List[int]:
        """14 张手牌流局时，枚举打掉一张后取理论最大番对应的 13 张（与查大叫规则一致）。"""
        hand = list(hand_tiles)
        if len(hand) % 3 != 2:
            return hand
        best_hand = hand[:]
        if best_hand:
            best_hand = list(best_hand)
            best_hand.remove(best_hand[0])
        best_mf = -1
        for tile in set(hand):
            test = list(hand)
            test.remove(tile)
            mf, _ = self._chajiao_fan(
                test, combination_tiles, dingque_suit,
            )
            if mf > best_mf:
                best_mf = mf
                best_hand = test
        return best_hand

    def _assign_final_ranks(self):
        assign_strict_final_ranks(self.player_list)

    def _decide_next_dealer(self) -> int:
        if self.is_doubles:
            return next_current_num(self.dealer_index)
        if self.first_win_event:
            winners = self.first_win_event["winners"]
            if len(winners) > 1 and self.first_win_event.get("discarder") is not None:
                return self.first_win_event["discarder"]
            return winners[0]
        return self.dealer_index  # 流局连庄

    # ============ 准备阶段 ============

    async def _ready_phase(self, liuju: bool):
        if self.is_doubles and not getattr(self, 'is_xueliu', False):
            from .board_settlement import ready_seconds
            await run_result_ready_phase(self, ready_seconds(self), broadcast_ready_status)
            return
        if getattr(self, "_liuju_final_panel_shown", False):
            await run_sichuan_liuju_final_ready_phase(self, broadcast_ready_status)
            return
        if liuju:
            await self._ready_phase_immediate()
            return
        wait_time = shuhewei_ready_wait_seconds(0.0, True)
        await run_result_ready_phase(self, wait_time, broadcast_ready_status)

    async def _ready_phase_immediate(self):
        """无流局结算面板时：广播准备并等待全员确认（无额外倒计时）。"""
        await run_result_ready_phase(self, 0, broadcast_ready_status)


# 挂载方法
SichuanGameState.wait_action = wait_action
SichuanGameState.collect_tactical_recheck = collect_tactical_recheck
SichuanGameState.validate_tactical_queued_action = validate_tactical_queued_action
SichuanGameState.broadcast_game_start = broadcast_game_start
SichuanGameState.broadcast_ask_hand_action = broadcast_ask_hand_action
SichuanGameState.broadcast_ask_other_action = broadcast_ask_other_action
SichuanGameState.broadcast_do_action = broadcast_do_action
SichuanGameState.broadcast_game_end = broadcast_game_end
SichuanGameState.broadcast_refresh_player_tag_list = broadcast_refresh_player_tag_list
SichuanGameState.reconnected_send_pending_ask = reconnected_send_pending_ask
SichuanGameState.send_realtime_spectator_snapshot = send_realtime_spectator_snapshot
