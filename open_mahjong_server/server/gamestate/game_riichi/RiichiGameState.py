from ..public.settlement_sync import send_game_packet
from ...game_calculation.riichi.washizu_tiles import SUB_RULES as WASHIZU_SUB_RULES
"""
立直麻将 GameState：
- player_index 0 恒为亲家；过庄时 back_current_num 轮转座位（与国标一致）
- 连庄：亲家（index 0）和牌 / 荒牌流局听牌 / 途中特殊流局
- 荒牌流局：本场 +1；亲家不听则过庄并继续 +1 本场
- 特殊流局：九种九牌、四风连打、四杠散了、四人立直、三家和流局（配置允许时）
- 本场+场供：自摸 100/家、荣和三麻 200 / 四麻 300 由出铳家一次付清
- 使用 mahjong 库计算番/符/点数
- 荒牌流局听牌结算：默认三麻 2000 / 四麻 3000，在听牌家均分
"""
import random
import asyncio
import logging
from copy import deepcopy
from ...game_calculation.riichi.sanma import honba_total
from ...game_calculation.riichi.win_requirements import meets_win_requirements
from typing import Dict, List, Optional, Any

from .action_check import (
    async_refresh_waiting_tiles,
    check_action_hand_action,
    refresh_waiting_tiles,
    check_jiuzhongjiupai,
)
from .wait_action import wait_action, _accept_pending_riichi
from ..public.spectator_rules import too_many_ai_for_spectator
from ..public.vote_manager import vote_checkpoint
from .init_tiles import init_riichi_tiles
from .broadcast import (
    broadcast_game_start,
    broadcast_ask_hand_action,
    broadcast_ask_other_action,
    broadcast_do_action,
    broadcast_result,
    broadcast_game_end,
    broadcast_switch_seat,
    broadcast_refresh_player_tag_list,
    broadcast_ready_status,
    broadcast_update_dora,
    reconnected_send_pending_ask,
)
from ..public.logic_common import next_current_index, back_current_num, assign_strict_final_ranks
from ..public.round_end_timing import (
    hu_result_ready_pre_panel_seconds,
    liuju_ready_wait_seconds,
    sichuan_settle_hu_panel_wait_seconds,
)
from ..public.ready_phase import run_hu_result_ready_phase as run_synced_hu_ready_phase
from ..public.ready_phase import run_result_ready_phase
from ..public.game_record_manager import (
    capture_player_entry_order,
    init_game_record,
    init_game_round,
    player_action_record_deal,
    player_action_record_round_end,
    player_action_record_liuju,
    player_action_record_ryuukyoku,
    player_action_record_new_dora,
    player_action_record_hu_riichi,
    end_game_record,
    remember_local_record_detail,
)
from ...game_calculation.game_calculation_service import GameCalculationService
from ...database.db_manager import DatabaseManager
from ..public.random_seed_manager import setup_random_seed_system
from ...database.fulu_utils import record_fulu_rounds_for_players

logger = logging.getLogger(__name__)


def _normalize(tile: int) -> int:
    from ...game_calculation.riichi.washizu_tiles import normalize
    return normalize(tile)


def _count_bonus_yaku(names: List[str], base: str) -> int:
    total = sum(1 for y in names if y == base)
    prefix = f"{base}*"
    for y in names:
        if y.startswith(prefix):
            total += int(y.split("*", 1)[1])
    return total


class RiichiRecordCounter:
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


class RiichiPlayer:
    def __init__(self, user_id: int, username: str, tiles: list, remaining_time: int):
        self.user_id = user_id
        self.username = username
        self.is_bot = True if user_id <= 10 else False
        self.hand_tiles = tiles
        self.huapai_list = []
        self.discard_tiles = []
        self.discard_origin_tiles = []  # 理论弃牌：切牌时写入，鸣牌只从 discard_tiles 移除，振听判定仅读此字段
        self.combination_tiles = []
        self.combination_mask = []
        self.score = 25000
        self.remaining_time = remaining_time
        self.player_index = 0
        self.original_player_index = 0
        self.tag_list: List[str] = []

        self.waiting_tiles = set()
        self.record_counter = RiichiRecordCounter()
        self.score_history = []
        self.round_number_history = []

        self.title_used = 0
        self.profile_used = 0
        self.character_used = 0
        self.voice_used = 0

        # 立直相关
        self.pending_riichi = False
        self.pending_daburu = False
        self.riichi_turn: Optional[int] = None
        self.temp_furiten = False  # 同巡振听：按规则在下一次摸牌或摸打完成时解除
        self.temp_furiten_drawn = False  # 吃碰后的打牌不算完成下一次摸打
        self.riichi_furiten = False  # 立直振听：立直状态下放过荣和后永久振听到本局结束
        self.ryuukyoku_declared_tenpai = True  # 荒牌流局时是否按听牌申报，立直家固定视为听牌
        self.riichi_candidate_cuts: Dict[int, List[int]] = {}
        # 吃牌候选：{"chi_left": [[r1, r2], ...], ...}，含赤 5 真实 ID，供客户端展示可选吃法
        self.chi_candidates: Dict[str, List[List[int]]] = {}
        # 食替禁切：吃/碰后到本家切出前，不可丢回的真实牌 ID 列表（包含吃来源 + 两面搭子筋）
        self.kuikae_forbidden_tiles: List[int] = []
        # 河中每张弃牌是否横置（含立直宣告与"立直牌被吃后下一张续横"两种情形），与 discard_tiles 同序
        self.discard_riichi_flags: List[bool] = []
        # 立直家本应横置的下一张弃牌待标记位：宣告立直时置 True；本次切完归 False；
        # 若立直宣告的横置弃牌被他家吃/碰则在 chi/peng/gang 处理处再次置 True，使下一张续横
        self.riichi_marker_pending: bool = False
        # 立直宣告后供托尚未提交时若该张被鸣，提交时不再补一发
        self.skip_ippatsu: bool = False
        self.has_draw_slot = False

    def get_tile(self, tiles_list, *, mark_draw_slot: bool = True):
        element = tiles_list.pop(0)
        self.hand_tiles.append(element)
        if mark_draw_slot:
            self.has_draw_slot = True
            self.temp_furiten_drawn = True

    def get_gang_tile(self, tiles_list, gamestate):
        from ...game_calculation.riichi.sanma import replacement_index
        # 三麻第 5~8 张补牌绕过所有宝牌/里宝指示牌；末尾仍保留 14 张。
        element = tiles_list.pop(0 if gamestate.sub_rule in WASHIZU_SUB_RULES else replacement_index(gamestate.rinshan_count, gamestate.sub_rule == 'riichi/sanma'))
        self.hand_tiles.append(element)
        self.has_draw_slot = True
        if gamestate.sub_rule == 'riichi/kansai':
            gamestate.dead_wall_count -= 1
        else:
            self.temp_furiten_drawn = True
        gamestate.rinshan_count += 1


from .rule_logic import (
    option,
    match_should_end,
    draw_payments,
    apply_pao,
    apply_daiminkan_pao,
    finalize_scores,
    honba_count,
    next_honba,
)


class RiichiGameState:
    def __init__(self, game_server, room_data: dict, calculation_service: GameCalculationService, db_manager: DatabaseManager, gamestate_id: str):
        self.game_server = game_server
        if room_data.get('sub_rule') == 'riichi/kansai':
            from ...game_calculation.riichi.kansai import ROOM
            if len(room_data['player_list']) != 3:
                raise ValueError('关西三人麻将需要三位玩家')
            room_data = dict(room_data, **ROOM, starting_scores=None)
        from ...game_calculation.riichi.rule_config import normalize_riichi_config
        self.detailed_config = normalize_riichi_config(room_data.get("detailed_config"), room_data.get("sub_rule"))
        self.calculation_service = calculation_service
        self.db_manager = db_manager
        self.gamestate_id = gamestate_id
        self.game_record: Dict[str, Any] = {}
        self.nagashi_mangan_winners = []
        self.game_task: Optional[asyncio.Task] = None

        self.player_list: List[RiichiPlayer] = []
        player_settings = room_data.get("player_settings", {})
        for user_id in room_data["player_list"]:
            setting = player_settings.get(user_id, {})
            if user_id == 0:
                username = "麻雀罗伯特"
            elif user_id == 2:
                username = "牌效罗伯特"
            elif user_id == 3:
                username = "高性能罗伯特"
            else:
                username = setting.get("username", f"用户{user_id}")
            p = RiichiPlayer(user_id, username, [], room_data["round_timer"])
            p.kansai_chips = p.kansai_tobi = 0
            p.pao_liability = {}
            p.riichi_paid_this_round = False
            p.chombo_result_penalty = 0
            p.title_used = setting.get("title_id", 1)
            p.profile_used = setting.get("profile_image_id", 1)
            p.character_used = setting.get("character_id", 1)
            p.voice_used = setting.get("voice_id", 1)
            self.player_list.append(p)

        self.room_id = room_data["room_id"]
        self.tips = room_data["tips"]
        self.count_tips = bool(room_data.get("count_tips", False))
        self.pointer_tips = bool(room_data.get("pointer_tips", True))
        self.max_round = room_data["game_round"]  # 1=东风 2=半庄 3=东西 4=全庄
        self.step_time = room_data["step_timer"]
        self.round_time = room_data["round_timer"]
        self.room_rule = room_data["room_rule"]
        from ..public.claim_protection import room_claim_protection_enabled
        self.claim_protection = room_claim_protection_enabled(room_data)
        from ..public.claim_protection import init_claim_protection_state
        init_claim_protection_state(self)
        self.room_type = room_data["room_type"]
        self.sub_rule = room_data.get("sub_rule") or "riichi/standard"
        self.match_tier = room_data.get("match_tier")
        self.event_id = room_data.get("event_id")

        self.room_random_seed = room_data.get("random_seed", 0)
        self.open_cuohe = room_data.get("open_cuohe", False)
        self.show_moqie_hint = room_data.get("show_moqie_hint", False)
        self.hepai_limit = room_data.get("hepai_limit", 1)
        self.tourist_limit = room_data.get("tourist_limit", False)
        self.allow_spectator_config = room_data.get("allow_spectator", True)

        # 立直专属配置
        self.dora_tips: bool = bool(room_data.get("dora_tips", True))
        self.red_dora: bool = room_data.get("red_dora", True)
        self.allow_kuikae: bool = room_data.get("allow_kuikae", False)  # 允许食替（吃什么打什么）
        self.hepai_way: str = room_data.get("hepai_way", "multi_ron")  # head_bump / multi_ron / three_ron_abort
        self.open_xiru: bool = room_data.get("open_xiru", True)
        self.open_tobi: bool = room_data.get("open_tobi", True)
        if self.sub_rule in WASHIZU_SUB_RULES:
            if len(self.player_list) != 4:
                raise ValueError('鹫巢麻将需要四位玩家')
            self.red_dora = False
            self.hepai_way = 'head_bump'
            self.open_xiru = False
        # 起手分：未指定时由子规则决定（标准 25000 / 浪涌 50000）；可房间级覆盖或 per-player 设置
        raw_starting = room_data.get("starting_score")
        self.starting_score: Optional[int] = int(raw_starting) if raw_starting is not None else None
        raw_starting_scores = room_data.get("starting_scores")
        if raw_starting_scores and len(raw_starting_scores) == len(self.player_list):
            self.starting_scores: Optional[List[int]] = [int(x) for x in raw_starting_scores]
        else:
            self.starting_scores = None

        from .doubles import configure
        configure(self, room_data)

        self._pending_ron_claims: dict = {}
        self.multi_ron_queue: Optional[list] = None
        self._multi_ron_ready_done: bool = False
        self._multi_ron_any_oya_win: bool = False

        self.isPlayerSetRandomSeed = False

        self.tiles_list = []
        self.current_player_index = 0
        self.xunmu = 1
        self.master_seed: int = 0
        self.commitment: int = 0
        self.salt = ""
        self.round_random_seed = 0
        self.game_status = "waiting"
        self.server_action_tick = 0
        self.player_action_tick = 0
        self.current_round = 1
        self.round_index = 1
        self.result_dict: Dict[str, Any] = {}
        self.hu_class: Optional[str] = None
        self.ron_player_index: Optional[int] = None
        self.jiagang_tile: Optional[int] = None

        self.action_events: Dict[int, asyncio.Event] = {i: asyncio.Event() for i in range(len(self.player_list))}
        self.action_queues: Dict[int, asyncio.Queue] = {i: asyncio.Queue() for i in range(len(self.player_list))}
        self.waiting_players_list: List[int] = []
        self.action_dict: Dict[int, list] = {i: [] for i in range(len(self.player_list))}

        self.action_priority: Dict[str, int] = {
            "hu_self": 6, "hu_first": 5, "hu_second": 4, "hu_third": 3,
            "peng": 2, "gang": 2,
            "chi_left": 1, "chi_mid": 1, "chi_right": 1,
            "jiuzhongjiupai": 6,
            "ready": 0,
            "pass": 0, "cut": 0, "riichi_cut": 0, "angang": 0, "jiagang": 0, "deal_tile": 0, "deal_gang_tile": 0,
        }

        self.backward_tiles_list_type = "single"
        self.dead_wall_count = 14

        # 场况
        self.honba: int = 0
        self.riichi_sticks: int = 0
        self.dora_indicators: List[int] = []
        self.kan_dora_indicators: List[int] = []
        self.ura_dora_indicators: List[int] = []
        self.ura_kan_dora_indicators: List[int] = []
        self.rinshan_count: int = 0

        # 四风连打检测
        self._first_round_discards: List[int] = []
        self._first_round_valid: bool = True
        # 四杠散了检测
        self.total_kans: int = 0
        # 立直规则：明杠/加杠需在打完牌后才翻宝牌指示牌；暗杠立刻翻。该计数记录"已杠但尚未翻开的指示牌数量"。
        self._pending_kan_dora_count: int = 0
        # 刚刚完成的杠的类型："ankan" 立翻；"daiminkan"/"shouminkan" 延后到下张弃牌后翻。
        self._last_kan_type: Optional[str] = None
        # 大明杠来源与古役事件只在紧接着的岭上摸牌/第一张弃牌窗口内有效。
        self._pending_daiminkan_pao_liable: Optional[int] = None
        self._rinshan_daiminkan_liable: Optional[int] = None
        self._post_kan_discard_player: Optional[int] = None
        # 四杠散了：4 杠且由 ≥2 家开出 → 下一张弃牌无人和牌则流局。
        self._pending_four_kan_abort: bool = False
        self._pending_kan = None
        self._pending_cuohe_queue = None
        # 错和：和牌番数低于 hepai_limit 时触发，向其余 3 家各赔 3000（合计 9000）并重打本局
        self._cuohe_triggered: bool = False

        self.Debug = False

        self.spectator_enabled = self.allow_spectator_config and not too_many_ai_for_spectator(self.player_list)
        from .spectator_manager import SpectatorManager
        self.spectator_manager = SpectatorManager(self, delay=180.0, enabled=self.spectator_enabled)
        # 实时观战者（与传统观战独立的低延迟管道，由 FriendManager 维护）
        self.realtime_spectators = []

    def decorate_record_cut_tick(self, tick):
        if self.sub_rule != 'riichi/washizu_realtime':
            return
        key = getattr(self.player_list[self.current_player_index], '_realtime_cut_key', None)
        if key is not None:
            while len(tick) < 4:
                tick.append('')
            tick.extend(['wk', key])

    async def send_to_realtime_spectators(self, player_index: int, response):
        """把同一份 Response 转发给挂在 player_index 座位上的所有实时观战者。"""
        from ..public.spectator_rules import deliver_realtime_spectator_message
        await deliver_realtime_spectator_message(self, player_index, response)

    async def player_disconnect(self, user_id: int):
        newly_offline = False
        for p in self.player_list:
            if p.user_id == user_id:
                if "offline" not in p.tag_list:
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
            if p.user_id == user_id:
                from ..public.outbound_pipe import drain_viewer
                await drain_viewer(self, p.player_index)
                if "offline" in p.tag_list:
                    p.tag_list.remove("offline")
                    await broadcast_refresh_player_tag_list(self)
                if user_id in self.game_server.user_id_to_connection:
                    from ...response import Response, GameInfo
                    from .broadcast import _build_base_game_info, _build_player_info
                    conn = self.game_server.user_id_to_connection[user_id]
                    viewer_pi = next((pp.player_index for pp in self.player_list if pp.user_id == user_id), 0)
                    base = _build_base_game_info(self, viewer_pi)
                    infos = [_build_player_info(pp, user_id, viewer_pi) for pp in self.player_list]
                    from .realtime_hand import layouts_for_viewer
                    game_info = GameInfo(**{**base, "players_info": infos, "self_hand_tiles": None,
                                           "washizu_layouts": layouts_for_viewer(self, viewer_pi)})
                    response = Response(type="gamestate/riichi/game_start", success=True, message="重连成功", game_info=game_info)
                    await send_game_packet(self, conn.websocket, response.model_dump(exclude_none=True))
                    await reconnected_send_pending_ask(self, user_id)
                break

    async def cleanup_game_state(self):
        from ..public.claim_protection import end_claim_protection_interval
        from ..public.outbound_pipe import close_outbound_pipes
        end_claim_protection_interval(self)
        close_outbound_pipes(self)
        await self.spectator_manager.cleanup()
        if self.game_task and self.game_task is not asyncio.current_task() and not self.game_task.done():
            self.game_task.cancel()
            try:
                await self.game_task
            except asyncio.CancelledError:
                pass
            except Exception as e:
                logger.error(f"取消 riichi 游戏循环出错: {e}")

    async def run_game_loop(self):
        try:
            await self.game_loop_riichi()
        except asyncio.CancelledError:
            raise
        except Exception as e:
            logger.error(f"riichi 游戏循环异常: {e}", exc_info=True)
            await self.cleanup_game_state()

    async def game_loop_riichi(self):
        user_seed = self.room_random_seed if self.room_random_seed else None
        self.master_seed, self.salt, self.commitment, self.isPlayerSetRandomSeed = setup_random_seed_system(user_seed)
        capture_player_entry_order(self)
        # 随机座位
        rng = random.Random(self.master_seed)
        from .doubles import shuffle_players
        shuffle_players(self, rng)
        for i, p in enumerate(self.player_list):
            p.player_index = i
            p.original_player_index = i
            p.score = self._player_starting_score(p.original_player_index)
        self.player_list.sort(key=lambda x: x.player_index)

        init_game_record(self)
        self.game_record["game_title"]["sub_rule"] = self.sub_rule
        from .doubles import record_profile
        record_profile(self)
        self.game_record["game_title"]["red_dora"] = self.red_dora
        if self.match_tier is not None:
            self.game_record["game_title"]["match_tier"] = self.match_tier
        if self.event_id is not None:
            self.game_record["game_title"]["event_id"] = self.event_id
        if not self._is_langyong():
            self.game_record["game_title"]["allow_kuikae"] = self.allow_kuikae
        self.game_record["game_title"]["hepai_way"] = self.hepai_way
        self.game_record["game_title"]["open_xiru"] = self.open_xiru
        self.game_record["game_title"]["open_tobi"] = self.open_tobi

        scheduled_rounds = self.max_round * len(self.player_list)
        while True:
            self.honba = honba_count(self)
            if self.current_round > scheduled_rounds:
                if self.max_round >= 4 or not self.open_xiru:
                    break
            # 局差从开局计算，包含本局途中支付的立直供托。
            self._begin_round_score_history()
            init_riichi_tiles(self)
            self.nagashi_mangan_winners = []
            self._first_round_discards = []
            self._first_round_valid = True
            self.total_kans = 0
            self._pending_kan_dora_count = 0
            self._last_kan_type = None
            self._pending_daiminkan_pao_liable = None
            self._rinshan_daiminkan_liable = None
            self._post_kan_discard_player = None
            self._pending_four_kan_abort = False
            self._pending_kan = None
            self._pending_cuohe_queue = None
            self._cuohe_triggered = False

            # 日麻 d/c 不带座位，牌谱不写 reset。局头快照前把指针设到亲家，
            # 避免 start_player_index 吃到上一局残留。
            self.current_player_index = 0
            await self.broadcast_game_start()
            await self._broadcast_langyong_tags_if_changed()
            init_game_round(self)

            self.game_status = "waiting_hand_action"
            self.dihe_possible = True
            self.hu_class = None
            self.result_dict = {}
            self.ron_player_index = None
            self.multi_ron_queue = None
            self._multi_ron_ready_done = False
            self._multi_ron_any_oya_win = False

            # 闲家首次摸牌前即可荣和；先刷新每家的13张配牌听口。
            for player in self.player_list:
                await async_refresh_waiting_tiles(self, player.player_index)
            # 亲家（player_index=0）摸第 14 张
            self.player_list[0].get_tile(self.tiles_list)
            player_action_record_deal(self, deal_tile=self.player_list[0].hand_tiles[-1], deal_type="d")
            await self.broadcast_do_action(
                action_list=["deal_tile"],
                action_player=0,
                deal_tile=self.player_list[0].hand_tiles[-1],
            )

            # 开局先计算常规动作（含天和自摸），再叠加九种九牌选项（若可宣）
            self.action_dict = check_action_hand_action(self, self.current_player_index, is_first_action=True)
            if self._can_declare_kyuushu(0):
                self.action_dict[0].append("jiuzhongjiupai")
            await self.broadcast_ask_hand_action()
            await self.wait_action()

            while self.game_status != "END":
                await vote_checkpoint(self)
                match self.game_status:
                    case "deal_card":
                        if len(self.tiles_list) <= self.dead_wall_count:
                            self.game_status = "END"
                            self.hu_class = "ryuukyoku"
                            break
                        if await self._check_four_wind_abort():
                            self.game_status = "END"
                            self.hu_class = "four_wind_abort"
                            break
                        if await self._check_four_player_riichi_abort():
                            self.game_status = "END"
                            self.hu_class = "four_riichi_abort"
                            break
                        next_current_index(self)
                        if option(self, "furiten_clear") == "draw":
                            self.player_list[self.current_player_index].temp_furiten = False
                            if self.sync_furiten_tags():
                                await self.broadcast_refresh_player_tag_list()
                        await async_refresh_waiting_tiles(self, self.current_player_index)
                        self.player_list[self.current_player_index].get_tile(self.tiles_list)
                        player_action_record_deal(self, deal_tile=self.player_list[self.current_player_index].hand_tiles[-1], deal_type="d")
                        await self.broadcast_do_action(
                            action_list=["deal_tile"],
                            action_player=self.current_player_index,
                            deal_tile=self.player_list[self.current_player_index].hand_tiles[-1],
                        )
                        self.action_dict = check_action_hand_action(self, self.current_player_index)
                        # 九种九牌：首巡且全员无鸣牌、且当前玩家尚未切过牌
                        if self._can_declare_kyuushu(self.current_player_index):
                            self.action_dict[self.current_player_index].append("jiuzhongjiupai")
                        self.game_status = "waiting_hand_action"

                    case "deal_card_after_gang" | "deal_card_after_nuki":
                        is_nuki = self.game_status == 'deal_card_after_nuki'
                        if option(self, "furiten_clear") == "draw":
                            self.player_list[self.current_player_index].temp_furiten = False
                            if self.sync_furiten_tags():
                                await self.broadcast_refresh_player_tag_list()
                        if not is_nuki:
                            self.total_kans += 1
                        # 四杠散了判定：≥2 家合计 4 杠 → 等到本次岭上摸牌并打完后再判定流局
                        kansai = self.sub_rule == 'riichi/kansai'
                        if kansai and not is_nuki:
                            await self._reveal_kan_dora()
                            if self.total_kans == 4:
                                from .kansai_actions import fourth_kan
                                if await fourth_kan(self):
                                    break
                        elif not kansai and self.total_kans >= 4 and option(self, 'four_kan_abort'):
                            players_with_kan = set()
                            for p in self.player_list:
                                for c in p.combination_tiles:
                                    if c and c[0] in ("g", "G"):
                                        players_with_kan.add(p.player_index)
                            if len(players_with_kan) >= 2:
                                self._pending_four_kan_abort = True

                        await async_refresh_waiting_tiles(self, self.current_player_index)
                        self.player_list[self.current_player_index].get_gang_tile(self.tiles_list, self)
                        player_action_record_deal(self, deal_tile=self.player_list[self.current_player_index].hand_tiles[-1], deal_type="nd" if is_nuki else "gd")
                        await self.broadcast_do_action(
                            action_list=["deal_nuki_tile" if is_nuki else "deal_gang_tile"],
                            action_player=self.current_player_index,
                            deal_tile=self.player_list[self.current_player_index].hand_tiles[-1],
                        )
                        # 暗杠：立即翻宝牌指示牌；明杠/加杠：延后到打完牌后翻，此处仅累加待翻数。
                        if kansai:
                            if self._last_kan_type == 'daiminkan':
                                self._rinshan_daiminkan_liable = self._pending_daiminkan_pao_liable
                        elif not is_nuki and (self._last_kan_type == "ankan" or option(self, "kan_dora_timing") == "immediate"):
                            await self._reveal_kan_dora()
                        elif not is_nuki:
                            self._pending_kan_dora_count += 1
                        if kansai:
                            self._post_kan_discard_player = None
                        elif not is_nuki:
                            self._rinshan_daiminkan_liable = (
                                self._pending_daiminkan_pao_liable
                                if self._last_kan_type == "daiminkan" else None
                            )
                            self._post_kan_discard_player = self.current_player_index
                        else:
                            self._rinshan_daiminkan_liable = None
                            self._post_kan_discard_player = None
                        self._pending_daiminkan_pao_liable = None
                        self._last_kan_type = None
                        self.action_dict = check_action_hand_action(self, self.current_player_index,
                            is_get_gang_tile=not is_nuki or option(self, 'nuki_rinshan'), is_nuki_tile=is_nuki)
                        self.game_status = "waiting_hand_action"

                    case "waiting_hand_action":
                        await self.broadcast_ask_hand_action()
                        await self.wait_action()

                    case "waiting_action_after_cut":
                        await self.broadcast_ask_other_action()
                        await self.wait_action()

                    case "waiting_action_qianggang":
                        await self.broadcast_ask_other_action()
                        await self.wait_action()

                    case "onlycut_after_action":
                        self.action_dict = {i: [] for i in range(len(self.player_list))}
                        if self.sub_rule == 'riichi/kansai':
                            from .kansai_actions import restrict_cuts, can_extract
                            p = self.player_list[self.current_player_index]
                            actions = self.action_dict[self.current_player_index]
                            restrict_cuts(p, actions)
                            if can_extract(self, p):
                                actions.append('nuki')
                        else:
                            self.action_dict[self.current_player_index] = ["cut"]
                        self.game_status = "waiting_hand_action"

                    case _:
                        logger.error(f"riichi 未知状态: {self.game_status}")
                        break

            # 结算
            await self._settle_round()

            from .dealer_choice import run as run_dealer_choice, clear as clear_dealer_choice
            dealer_chose = await run_dealer_choice(self)

            record_fulu_rounds_for_players(self.player_list)

            self._append_round_score_history()

            player_action_record_round_end(self)

            # —— 局终：ready / 连庄推进 / 下一局 ——
            # 准备与重连仍属于刚结算的一局，必须保留其局号、本场和座位。
            # 提前推进会使 settlement_id 失效，并将准备状态映射到下一局座位。
            # ready（多响已在 sequence 内 ready 过；整场终场跳过）
            if dealer_chose:
                clear_dealer_choice(self)
            elif self._multi_ron_ready_done:
                self._multi_ron_ready_done = False
            elif self.next_status != "match_end":
                if self.hu_class in ("hu_self", "hu_first", "hu_second", "hu_third"):
                    settle_result = self.result_dict.get(self.hu_class) or {}
                    fan_count = len(settle_result.get("yaku", []))
                    await run_synced_hu_ready_phase(self, fan_count, broadcast_ready_status)
                else:
                    if self.hu_class == "ryuukyoku":
                        tenpai_indexes = [
                            p.player_index for p in self.player_list
                            if self._is_ryuukyoku_tenpai(p)
                        ]
                        noten_indexes = [
                            p.player_index for p in self.player_list
                            if not self._is_ryuukyoku_tenpai(p)
                        ]
                        wait_time = liuju_ready_wait_seconds(
                            include_hand_reveal=bool(tenpai_indexes),
                            has_draw_noten_penalty=bool(tenpai_indexes and noten_indexes),
                        )
                    elif self.hu_class in (
                        "jiuzhongjiupai",
                        "four_wind_abort",
                        "four_kan_abort",
                        "four_riichi_abort",
                        "three_ron_abort",
                    ):
                        wait_time = liuju_ready_wait_seconds()
                    else:
                        wait_time = 8.0

                    await run_result_ready_phase(self, wait_time, broadcast_ready_status)

            # next_status 已在 _settle_round 广播前写好；确认完成后才推进。
            if dealer_chose and self.next_status == 'match_end':
                pass  # Ending does not consume another honba, seat or round id.
            elif self._cuohe_triggered:
                # 错和：亲家不变、本场不增
                self.round_index += 1
            else:
                last_renchan = self._compute_last_renchan()
                self._multi_ron_any_oya_win = False
                self.honba = next_honba(self, last_renchan)
                if last_renchan:
                    self.round_index += 1
                else:
                    self.current_round += 1
                    self.round_index += 1
                    self._rotate_seats()

            if self.next_status == "match_end":
                break

            self.xunmu = 1
            for p in self.player_list:
                p.hand_tiles = []
                p.huapai_list = []
                p.discard_tiles = []
                p.discard_origin_tiles = []
                p.discard_riichi_flags = []
                p.combination_tiles = []
                p.combination_mask = []
                p.waiting_tiles = set()
                p.remaining_time = self.round_time
                p.pending_riichi = False
                p.pending_daburu = False
                p.riichi_turn = None
                p.temp_furiten = False
                p.temp_furiten_drawn = False
                p.riichi_furiten = False
                p.ryuukyoku_declared_tenpai = True
                p.riichi_candidate_cuts = {}
                p.chi_candidates = {}
                p.kuikae_forbidden_tiles = []
                p.riichi_marker_pending = False
                p.pao_liability = {}
                p.riichi_paid_this_round = False
                p.skip_ippatsu = False
                for tag in list(p.tag_list):
                    if tag in ("riichi", "daburu_riichi", "ippatsu", "furiten") or tag.startswith("langyong_"):
                        p.tag_list.remove(tag)

            logger.info(f"进入下一局 current_round={self.current_round} honba={self.honba} riichi_sticks={self.riichi_sticks}")

        self._finalize_scores_and_history()
        end_game_record(self)
        self.game_record['game_title']['riichi_points'] = {
            str(p.original_player_index): p.riichi_points for p in self.player_list}
        self._assign_final_ranks()

        from ...match.settlement import settle_ranked_game
        match_type = settle_ranked_game(self)
        game_id = None
        if hasattr(self.db_manager, "store_riichi_game_record"):
            try:
                game_id = self.db_manager.store_riichi_game_record(self.game_record, self.player_list, self.room_type, match_type)
                has_ai = any(p.user_id <= 10 for p in self.player_list)
                if self.room_type == "events":
                    logger.info(f'比赛场对局，仅保存牌谱，跳过统计数据保存，game_id: {game_id}')
                elif not has_ai and game_id:
                    total_rounds = len(self.game_record.get("game_round", {}))
                    if hasattr(self.db_manager, "store_riichi_game_stats"):
                        self.db_manager.store_riichi_game_stats(game_id, self.player_list, self.room_type, self.max_round, total_rounds)
                    if hasattr(self.db_manager, "store_riichi_fan_stats"):
                        self.db_manager.store_riichi_fan_stats(game_id, self.player_list, self.room_type, self.max_round)
            except Exception as e:
                logger.error(f"riichi 存储牌谱异常: {e}")
        remember_local_record_detail(self, game_id, match_type)

        await self.broadcast_game_end()

        if hasattr(self, "spectator_manager"):
            await self.spectator_manager.send_final_record_and_close()

        await self.game_server.gamestate_manager.cleanup_game_state_complete(gamestate_id=self.gamestate_id)

    def _assign_final_ranks(self):
        if self.is_team_game:
            from .doubles import assign_final_ranks
            assign_final_ranks(self)
            return
        if option(self, 'tie_break') == 'shared':
            # Use the pre-deposit scores: 400/300/300 rounding must not split a tie.
            tie_scores = self._riichi_final_tie_scores
            for player in self.player_list:
                player.record_counter.rank_result = 1 + sum(
                    score > tie_scores[player.original_player_index] for score in tie_scores.values())
            self.player_list.sort(key=lambda p: (p.record_counter.rank_result, p.original_player_index))
        else:
            assign_strict_final_ranks(self.player_list)

    def _begin_round_score_history(self):
        self._round_scores_before = {p.original_player_index: p.score for p in self.player_list}
        # 多家荣和逐次广播时，只在第一条计分板局差中计入已付供托。
        self._score_history_scores_before = dict(self._round_scores_before)

    def _append_round_score_history(self):
        from .doubles import record_round
        record_round(self)
        for p in self.player_list:
            delta = p.score - self._round_scores_before[p.original_player_index]
            p.score_history.append(f"+{delta}" if delta > 0 else str(delta))
            p.round_number_history.append(self.current_round)

    def _finalize_scores_and_history(self):
        before = {p.original_player_index: p.score for p in self.player_list}
        finalize_scores(self)
        # 终局剩余供托按规则分配后，归入最后一行，保持历史累计与最终点数一致。
        for p in self.player_list:
            extra = p.score - before[p.original_player_index]
            if extra and p.score_history:
                delta = int(p.score_history[-1]) + extra
                p.score_history[-1] = f"+{delta}" if delta > 0 else str(delta)

    # ========== 浪涌麻将（riichi/langyong）子规则 ==========

    def _is_langyong(self) -> bool:
        """浪涌麻将：日麻泛用子规则——可食替、吃碰杠累计影响结算倍数、起始 50000。"""
        return self.sub_rule == "riichi/langyong"

    def _kuikae_enabled(self) -> bool:
        """是否启用食替禁切。浪涌由子规则内置可食替；标准日麻由 allow_kuikae 房间项控制。"""
        if self._is_langyong():
            return False
        return not self.allow_kuikae

    def _can_declare_riichi_by_score(self, score: int) -> bool:
        """击飞开启时立直后点数不得 < 0，须 score >= 1000（恰 1000 可立直变 0 分）；关闭击飞时允许负分立直。"""
        if self.open_tobi:
            return score >= 1000
        return True

    def _starting_score(self) -> int:
        if self.starting_score is not None:
            return self.starting_score
        return 35000 if self.sub_rule == "riichi/sanma" else 50000 if self._is_langyong() else 25000

    def _player_starting_score(self, original_index: int) -> int:
        if self.starting_scores is not None:
            return self.starting_scores[original_index]
        return self._starting_score()

    def _langyong_call_count(self, player) -> int:
        """该玩家本局吃/碰/杠（含暗杠）次数；每个副露算一次（加杠由碰升级仍记一次）。"""
        return len(player.combination_tiles)

    def _langyong_surge_active(self) -> bool:
        """浪潮：全场累计吃碰杠次数 ≥ 阈值（日麻 4）时进入，所有人结算倍数再 +1。"""
        total = sum(self._langyong_call_count(p) for p in self.player_list)
        return total >= 4

    def _langyong_multiplier(self, payer_index: int, winner_index: int) -> int:
        """浪涌结算倍数 = 1 + 支付家吃碰杠次数 + 和牌家吃碰杠次数 + 浪潮加成(0/1)。"""
        payer = self.player_list[payer_index]
        winner = self.player_list[winner_index]
        surge = 1 if self._langyong_surge_active() else 0
        return 1 + self._langyong_call_count(payer) + self._langyong_call_count(winner) + surge

    def sync_langyong_tags(self) -> bool:
        """浪涌麻将：同步各玩家鸣牌次数 tag（langyong_N）及浪潮 tag（langyong_wave）。"""
        if not self._is_langyong():
            return False
        changed = False
        surge = self._langyong_surge_active()
        for p in self.player_list:
            count = self._langyong_call_count(p)
            new_count_tag = f"langyong_{count}"
            old_langyong = [t for t in p.tag_list if t.startswith("langyong_")]
            for t in list(old_langyong):
                if t != new_count_tag and t != "langyong_wave":
                    p.tag_list.remove(t)
                    changed = True
            if new_count_tag not in p.tag_list:
                p.tag_list.append(new_count_tag)
                changed = True
            has_wave = "langyong_wave" in p.tag_list
            if surge and not has_wave:
                p.tag_list.append("langyong_wave")
                changed = True
            elif not surge and has_wave:
                p.tag_list.remove("langyong_wave")
                changed = True
        return changed

    async def _broadcast_langyong_tags_if_changed(self) -> None:
        if self.sync_langyong_tags():
            await self.broadcast_refresh_player_tag_list()

    # ========== 对局终了（西入 / 击飞）==========

    def _riichi_match_should_end(self, renchan: bool, current_round: Optional[int] = None) -> bool:
        return match_should_end(self, renchan, self.current_round if current_round is None else current_round)

    def _compute_last_renchan(self) -> bool:
        """Settle 后、局数推进前：本局是否连庄（不修改状态）。"""
        if self._cuohe_triggered:
            return True
        winner_index = self._hu_winner_index()
        oya_win = winner_index == 0 or getattr(self, "_multi_ron_any_oya_win", False)
        oya_tenpai = False
        if self.sub_rule == 'riichi/kansai' and self.hu_class == 'ryuukyoku' and self.nagashi_mangan_winners:
            return 0 in self.nagashi_mangan_winners
        if self.hu_class == "ryuukyoku":
            oya_tenpai = option(self, "tenpai_renchan") and self._is_ryuukyoku_tenpai(self.player_list[0])
        renchan = oya_win or (self.hu_class == "ryuukyoku" and oya_tenpai)
        if self.hu_class in (
            "jiuzhongjiupai",
            "four_wind_abort",
            "four_kan_abort",
            "four_riichi_abort",
            "three_ron_abort",
        ):
            renchan = True
        return renchan

    # ========== 结算 ==========

    def _hu_winner_index(self) -> Optional[int]:
        if self.hu_class == "hu_self":
            return self.current_player_index
        if self.hu_class in ("hu_first", "hu_second", "hu_third"):
            return self.ron_player_index
        return None

    def _rotate_seats(self):
        """过庄：player_index 0 恒为亲家，轮转座位编号。"""
        for p in self.player_list:
            p.player_index = back_current_num(p.player_index, len(self.player_list))
        self.player_list.sort(key=lambda x: x.player_index)

    async def _settle_round(self):
        self.hepai_player_index = None
        self.next_status = "round_end_by_ready"
        multi_queue = getattr(self, "multi_ron_queue", None)
        cuohe_queue = getattr(self, '_pending_cuohe_queue', None)
        if cuohe_queue:
            for index, (pi, action) in enumerate(cuohe_queue):
                self.ron_player_index = pi
                self.hu_class = action
                await self._settle_cuohe()
                if index < len(cuohe_queue) - 1:
                    delay = sichuan_settle_hu_panel_wait_seconds(1, is_final=False)
                    if index == 0:
                        delay += hu_result_ready_pre_panel_seconds()
                    await asyncio.sleep(delay)
            self._pending_cuohe_queue = None
        elif multi_queue and len(multi_queue) > 1:
            await self._settle_multi_ron_sequence(multi_queue)
            self.multi_ron_queue = None
        elif self.hu_class in ("hu_self", "hu_first", "hu_second", "hu_third"):
            result = self.result_dict.get(self.hu_class) or {}
            # 错和：无役、实际役番不足，或含宝牌的闲家荣和等值未达起和线。
            # 两者均仅在开启错和（open_cuohe）时才允许宣告并走错和罚分流程。
            needs_cuohe = not meets_win_requirements(result, self.hepai_limit, self.detailed_config['minimum_win_score'])
            if needs_cuohe and self.open_cuohe:
                await self._settle_cuohe()
            else:
                await self._settle_hu(is_last_settle=True)
        elif self.hu_class in (
            "jiuzhongjiupai",
            "four_wind_abort",
            "four_kan_abort",
            "four_riichi_abort",
            "three_ron_abort",
        ):
            # 分数未变也可预判终场（击飞/西入等）
            renchan = self._compute_last_renchan()
            round_after = self.current_round if renchan else self.current_round + 1
            ending = self._riichi_match_should_end(renchan, current_round=round_after)
            if not ending:
                scheduled = self.max_round * len(self.player_list)
                if round_after > scheduled and (self.max_round >= 4 or not self.open_xiru):
                    ending = True
            self.next_status = "match_end" if ending else "round_end_by_ready"
            await broadcast_result(
                self,
                hu_class=self.hu_class,
                next_status=self.next_status,
            )
            player_action_record_liuju(self)
        else:
            # 荒牌流局：按配置分配罚符；供托立直棒留场，先结算尚未提交的立直供托
            await _accept_pending_riichi(self)
            self.hu_class = "ryuukyoku"
            changes = await self._settle_ryuukyoku()
            tenpai_indexes = [p.player_index for p in self.player_list if self._is_ryuukyoku_tenpai(p)]
            noten_indexes = [p.player_index for p in self.player_list if not self._is_ryuukyoku_tenpai(p)]
            has_penalty = bool(any(changes.values()))
            tenpai_tiles = {p.player_index: sorted(p.waiting_tiles) for p in self.player_list if self._is_ryuukyoku_tenpai(p)}
            tenpai_hands = {p.player_index: list(p.hand_tiles) for p in self.player_list if self._is_ryuukyoku_tenpai(p)}
            renchan = self._compute_last_renchan()
            round_after = self.current_round if renchan else self.current_round + 1
            ending = self._riichi_match_should_end(renchan, current_round=round_after)
            if not ending:
                scheduled = self.max_round * len(self.player_list)
                if round_after > scheduled and (self.max_round >= 4 or not self.open_xiru):
                    ending = True
            self.next_status = "match_end" if ending else "round_end_by_ready"
            await broadcast_result(
                self,
                hu_class="ryuukyoku",
                # player_to_score 按当局座位 player_index 为键，score_changes 按 original_player_index 为键
                # （与国标约定及客户端解析器 TryGetAfterScore/TryGetDelta 的偏好一致），避免过庄后座位错位。
                score_changes={p.original_player_index: changes.get(p.player_index, 0) for p in self.player_list},
                player_to_score={p.player_index: p.score for p in self.player_list},
                tenpai_tiles=tenpai_tiles,
                tenpai_hands=tenpai_hands,
                exhaustive_penalty=has_penalty,
                nagashi_mangan_winners=self.nagashi_mangan_winners,
                next_status=self.next_status,
            )

    async def _settle_multi_ron_sequence(self, queue: list) -> None:
        """多家荣和：一起喊荣后按 hu_first → hu_second → hu_third 顺序依次结算，每家确认后再下一家。"""
        from .broadcast import broadcast_do_action

        self._multi_ron_any_oya_win = any(player_index == 0 for player_index, _ in queue)
        simultaneous_hu_hands = {
            player_index: list(self.player_list[player_index].hand_tiles)
            for player_index, _ in queue
        }

        for index, (winner_index, hu_class) in enumerate(queue):
            self.hu_class = hu_class
            self.ron_player_index = winner_index
            is_first = index == 0
            is_last = index == len(queue) - 1

            await broadcast_do_action(
                self,
                action_list=[hu_class],
                action_player=winner_index,
                silent=True,
            )

            result = self.result_dict.get(hu_class)
            if not result:
                logger.error(f"多家荣和结算缺少结果: {hu_class} winner={winner_index}")
                continue

            fan_count = len(result.get("yaku", []))
            await self._settle_hu(
                apply_honba=is_first,
                apply_riichi_sticks=is_first,
                is_last_settle=is_last,
                simultaneous_hu_hands=simultaneous_hu_hands if is_first else None,
                skip_hand_reveal=not is_first,
            )
            if is_last:
                # 整场终场：最后一家跳过 ready，由 match_end 收尾；否则进入末步确认
                if self.next_status == "match_end":
                    continue
                await run_synced_hu_ready_phase(
                    self, fan_count, broadcast_ready_status, pre_panel_delay_sec=0.0
                )
            else:
                # 中间家：面板自动关闭后进入下一家结算（与川麻终局一致），不再逐家确认
                wait_seconds = sichuan_settle_hu_panel_wait_seconds(fan_count, is_final=False)
                if is_first:
                    wait_seconds += hu_result_ready_pre_panel_seconds()
                await asyncio.sleep(wait_seconds)

        self._multi_ron_ready_done = True

    async def _settle_hu(
        self,
        apply_honba: bool = True,
        apply_riichi_sticks: bool = True,
        is_last_settle: bool = False,
        simultaneous_hu_hands: Optional[dict[int, list[int]]] = None,
        skip_hand_reveal: bool = False,
    ):
        result = self.result_dict.get(self.hu_class)
        if not result:
            logger.error("和牌结算未获得结果")
            return

        han = result["han"]
        fu = result["fu"]
        yaku = result["yaku"]
        aka_count = result.get("aka_count", 0)
        score_info = result.get("cost") or {}

        if self.hu_class == "hu_self":
            winner_index = self.current_player_index
        else:
            winner_index = self.ron_player_index
        self.hepai_player_index = winner_index
        is_dealer_win = (winner_index == 0)

        # 浪涌麻将：吃碰杠累计影响结算倍数，仅作用于和牌基础点（本场棒/立直棒不乘）
        langyong = self._is_langyong()

        def _mult(payer_index: int) -> int:
            return self._langyong_multiplier(payer_index, winner_index) if langyong else 1

        score_changes = {i: 0 for i in range(len(self.player_list))}
        langyong_multiplier = None
        langyong_scored_points = None
        self.honba = honba_count(self)
        kansai = self.sub_rule == 'riichi/kansai'
        if kansai:
            from .kansai_settlement import settle_win
            score_changes = settle_win(self, winner_index, result)
        elif self.hu_class == "hu_self":
            from ...game_calculation.riichi.sanma import tsumo_payments
            for i, base in tsumo_payments(score_info, winner_index, len(self.player_list), option(self, 'sanma_tsumo')).items():
                pay = base * _mult(i) + (self.honba * 100 if apply_honba else 0)
                score_changes[i] -= pay
                score_changes[winner_index] += pay
        else:
            # 荣和：出铳家全额支付；本场棒仅第一家荣和者收取
            loser_index = self.current_player_index
            total = score_info.get("main", 0) * _mult(loser_index)
            honba_bonus = self.honba * honba_total(len(self.player_list)) if apply_honba else 0
            score_changes[loser_index] -= total + honba_bonus
            score_changes[winner_index] += total + honba_bonus

        if langyong:
            scored = 0
            max_mult = 1
            if self.hu_class == "hu_self":
                if is_dealer_win:
                    main_each = score_info.get("main", 0)
                    for i in range(len(self.player_list)):
                        if i == winner_index:
                            continue
                        m = _mult(i)
                        max_mult = max(max_mult, m)
                        scored += main_each * m
                else:
                    main = score_info.get("main", 0)
                    add = score_info.get("additional", 0)
                    for i in range(len(self.player_list)):
                        if i == winner_index:
                            continue
                        base = main if i == 0 else add
                        m = _mult(i)
                        max_mult = max(max_mult, m)
                        scored += base * m
            else:
                loser_index = self.current_player_index
                m = _mult(loser_index)
                max_mult = m
                scored = score_info.get("main", 0) * m
            if max_mult > 1:
                langyong_multiplier = max_mult
                langyong_scored_points = scored

        if not kansai:
            apply_pao(self, score_changes, winner_index, result, apply_honba)
            apply_daiminkan_pao(self, score_changes, winner_index, result)
        pao_liable_player_index = result.get("daiminkan_pao_liable")
        pao_type = "大明杠岭上包付" if pao_liable_player_index is not None else None
        if langyong:
            langyong_scored_points = score_changes[winner_index] - (self.honba * honba_total(len(self.player_list)) if apply_honba else 0)

        # 场供立直棒给予第一家荣和胜者
        collected = self.riichi_sticks if apply_riichi_sticks else 0
        scored_points = result.get("score", 0)
        from ...game_calculation.riichi.aotenjou import is_aotenjou_sub_rule, limit_win_payments
        if is_aotenjou_sub_rule(self.sub_rule):
            before_limit = score_changes[winner_index]
            collected = limit_win_payments(
                {p.player_index: p.score for p in self.player_list}, score_changes, winner_index, collected
            )
            if score_changes[winner_index] < before_limit:
                bonus = self.honba * honba_total(len(self.player_list)) if apply_honba else 0
                scored_points = max(0, score_changes[winner_index] - bonus)
        if apply_riichi_sticks:
            score_changes[winner_index] += collected * 1000
            self.riichi_sticks -= collected
            from .doubles import collected_deposits
            collected_deposits(self)

        if kansai:
            self.player_list[winner_index].score += collected * 1000
        else:
            for p in self.player_list:
                p.score += score_changes[p.player_index]

        if is_last_settle:
            renchan = self._compute_last_renchan()
            round_after = self.current_round if renchan else self.current_round + 1
            ending = self._riichi_match_should_end(renchan, current_round=round_after)
            if not ending:
                scheduled = self.max_round * len(self.player_list)
                if round_after > scheduled and (self.max_round >= 4 or not self.open_xiru):
                    ending = True
            self.next_status = "match_end" if ending else "round_end_by_ready"
        else:
            self.next_status = "round_continue"

        winner = self.player_list[winner_index]
        stats_yaku = [y for y in yaku if y != "错和"]
        winner.record_counter.recorded_fans.append(stats_yaku)
        winner.record_counter.win_score += han
        # 与牌谱摘要相同：按本家历史弃牌数计算待和巡目，鸣走的弃牌仍计数。
        winner.record_counter.win_turn += len(winner.discard_origin_tiles) + 1
        if self.hu_class == "hu_self":
            winner.record_counter.zimo_times += 1
        else:
            winner.record_counter.dianhe_times += 1
            self.player_list[self.current_player_index].record_counter.fangchong_times += 1
            self.player_list[self.current_player_index].record_counter.fangchong_score += han

        # 结算展示与牌谱使用同一份已按规则过滤的指示牌。
        from .rule_logic import win_indicators
        win_dora, win_ura = win_indicators(self, winner)
        # 记录
        player_action_record_hu_riichi(
            self,
            hepai_player_index=winner_index,
            hu_class=self.hu_class,
            han=han,
            fu=fu,
            yaku=yaku,
            score_changes=[score_changes.get(i, 0) for i in range(len(self.player_list))],
            dora_indicators=win_dora,
            ura_dora_indicators=win_ura,
            aka_count=aka_count,
            honba=self.honba,
            riichi_sticks_collected=collected,
            scored_points=scored_points,
            liability_player_index=pao_liable_player_index,
            liability_type=pao_type,
            kansai_chips=result.get("chip_changes"), instant_kan=result.get("instant_kan", False),
        )

        from .dealer_choice import prepare as prepare_dealer_choice
        if is_last_settle:
            prepare_dealer_choice(self, winner_index, len(yaku))

        await broadcast_result(
            self,
            hepai_player_index=winner_index,
            # player_to_score 按当局座位 player_index 为键（与 hepai_player_index / 客户端 indexToPosition 一致）；
            # score_changes 按 original_player_index 为键。与国标 broadcast 约定保持一致，避免过庄后座位错位。
            player_to_score={p.player_index: p.score for p in self.player_list},
            hu_score=scored_points,
            hu_fan=yaku,
            hu_class=self.hu_class,
            hepai_player_hand=self.player_list[winner_index].hand_tiles,
            hepai_player_combination_mask=self.player_list[winner_index].combination_mask,
            han=han,
            fu=fu,
            aka_count=aka_count,
            dora_count=_count_bonus_yaku(yaku, "宝牌"),
            ura_dora_count=_count_bonus_yaku(yaku, "里宝牌"),
            dora_indicators=win_dora,
            ura_dora_indicators=win_ura,
            honba=self.honba,
            riichi_sticks_collected=collected,
            score_changes={p.original_player_index: score_changes[p.player_index] for p in self.player_list},
            langyong_multiplier=langyong_multiplier,
            langyong_scored_points=langyong_scored_points,
            pao_liable_player_index=pao_liable_player_index,
            pao_type=pao_type,
            kansai_chips=result.get("chip_changes"),
            simultaneous_hu_hands=simultaneous_hu_hands,
            skip_hand_reveal=True if skip_hand_reveal else None,
            silent=True,
            next_status=self.next_status,
        )

    async def _settle_cuohe(self):
        """错和：宣告的和牌番数低于起和番数时，先照常展示牌型与番种再附"错和"标签，
        由错和方对其余 3 家各赔 3000 点（合计 9000）；本局重打，亲家与本场棒不变。"""
        result = self.result_dict.get(self.hu_class) or {}
        no_yaku = bool(result.get("no_yaku"))
        # 无役错和：牌型成立但没有任何役，固定显示"错和1番"，其后再列宝牌/赤宝/里宝（库已写入 yaku）。
        han = 1 if no_yaku else int(result.get("han", 0))
        fu = int(result.get("fu", 0))
        yaku = list(result.get("yaku", []))
        aka_count = int(result.get("aka_count", 0))

        offender_index = self._hu_winner_index()
        if offender_index is None:
            logger.error(f"错和结算无法确定和牌方 hu_class={self.hu_class}")
            return
        self.hepai_player_index = offender_index

        score_changes = {i: 0 for i in range(len(self.player_list))}
        penalty = option(self, 'chombo_penalty')
        cuohe_total_penalty = 0
        for i in range(len(self.player_list)):
            if i == offender_index:
                continue
            pay_each = 0 if penalty == 'penalty_20000' else (
                (4000 if offender_index == 0 or i == 0 else 2000) if penalty == 'reverse_mangan' else 3000)
            score_changes[offender_index] -= pay_each
            score_changes[i] += pay_each
            cuohe_total_penalty += pay_each

        if penalty == 'penalty_20000':
            self.player_list[offender_index].chombo_result_penalty += 20
        for p in self.player_list:
            if getattr(p, 'riichi_paid_this_round', False):
                score_changes[p.player_index] += 1000
                self.riichi_sticks -= 1
                from .doubles import refund_current_deposit
                refund_current_deposit(self, p)
                p.riichi_paid_this_round = False

        for p in self.player_list:
            p.score += score_changes[p.player_index]

        # 错和标签：无役错和把"错和"排在最前（其后展示宝牌/红宝），其余情况照旧附在番种末尾。
        if "错和" not in yaku:
            if no_yaku:
                yaku.insert(0, "错和")
            else:
                yaku.append("错和")

        self._cuohe_triggered = True
        if self.is_team_game:
            self.next_status = 'match_end' if self._riichi_match_should_end(True, self.current_round) else 'round_end_by_ready'

        # 错和展示也遵循宝牌开关，与合法和牌和计番保持一致。
        from .rule_logic import win_indicators
        cuohe_dora_indicators, cuohe_ura_indicators = win_indicators(self, self.player_list[offender_index])
        cuohe_dora_count = _count_bonus_yaku(yaku, "宝牌")
        cuohe_ura_count = _count_bonus_yaku(yaku, "里宝牌")

        player_action_record_hu_riichi(
            self,
            hepai_player_index=offender_index,
            hu_class=self.hu_class,
            han=han,
            fu=fu,
            yaku=yaku,
            score_changes=[score_changes.get(i, 0) for i in range(len(self.player_list))],
            dora_indicators=cuohe_dora_indicators,
            ura_dora_indicators=cuohe_ura_indicators,
            aka_count=aka_count,
            honba=self.honba,
            riichi_sticks_collected=0,
            scored_points=cuohe_total_penalty,
        )

        await broadcast_result(
            self,
            hepai_player_index=offender_index,
            # player_to_score 按当局座位 player_index 为键，score_changes 按 original_player_index 为键（与国标约定一致）。
            player_to_score={p.player_index: p.score for p in self.player_list},
            hu_score=cuohe_total_penalty,
            next_status=self.next_status if self.is_team_game else None,
            hu_fan=yaku,
            hu_class=self.hu_class,
            hepai_player_hand=self.player_list[offender_index].hand_tiles,
            hepai_player_combination_mask=self.player_list[offender_index].combination_mask,
            han=han,
            fu=fu,
            aka_count=aka_count,
            dora_count=cuohe_dora_count,
            ura_dora_count=cuohe_ura_count,
            dora_indicators=cuohe_dora_indicators,
            ura_dora_indicators=cuohe_ura_indicators,
            honba=self.honba,
            riichi_sticks_collected=0,
            score_changes={p.original_player_index: score_changes[p.player_index] for p in self.player_list},
            silent=True,
        )

    async def _settle_ryuukyoku(self) -> Dict[int, int]:
        """荒牌流局：按配置在听牌家与未听牌家之间分配罚符。"""
        for p in self.player_list:
            self.refresh_waiting_tiles(p.player_index)
        tenpai_indexes = [p.player_index for p in self.player_list if self._is_ryuukyoku_tenpai(p)]
        noten_indexes = [p.player_index for p in self.player_list if not self._is_ryuukyoku_tenpai(p)]
        if self.sub_rule == 'riichi/kansai':
            from .kansai_settlement import draw
            changes = draw(self, tenpai_indexes)
            if self.nagashi_mangan_winners:
                player_action_record_ryuukyoku(self, [0] * 3, list(changes.values()), 'nagashi_yakuman')
                return changes
        else:
            changes, self.nagashi_mangan_winners = draw_payments(self, tenpai_indexes)
            for p in self.player_list:
                p.score += changes[p.player_index]
        tenpai_flags = [1 if self._is_ryuukyoku_tenpai(p) else 0 for p in self.player_list]
        player_action_record_ryuukyoku(self, tenpai_flags=tenpai_flags, score_changes=[changes.get(i, 0) for i in range(len(self.player_list))], reason="nagashi_mangan" if self.nagashi_mangan_winners else "exhaustive")
        return changes

    def _is_ryuukyoku_tenpai(self, player: RiichiPlayer) -> bool:
        if self.sub_rule == 'riichi/kansai' and self.nagashi_mangan_winners:
            return False
        if not player.waiting_tiles:
            return False
        if "riichi" in player.tag_list or "daburu_riichi" in player.tag_list:
            return True
        return bool(player.ryuukyoku_declared_tenpai)

    # ========== 抽宝牌 ==========

    async def _reveal_kan_dora(self, *, broadcast=True):
        """翻开下一张杠宝牌指示牌以及对应位置的里杠宝。

        王牌布局（init_tiles）：tiles_list[-1..-4] 为 4 张岭上牌；
        宝牌指示牌使用原始牌山倒数 6/8/10/12/14，里宝牌使用倒数 5/7/9/11/13。
        每次岭上摸牌会 pop(-1)，因此当前位置 = 原始位置 + rinshan_count。
        """
        if not option(self, "kan_dora"):
            return
        if self.sub_rule in WASHIZU_SUB_RULES:
            if len(self.kan_dora_indicators) >= 4:
                return
            from .washizu import draw_indicator
            new_ind = draw_indicator(self)
            self.kan_dora_indicators.append(new_ind)
            player_action_record_new_dora(self, tile_id=new_ind)
            if broadcast:
                await broadcast_update_dora(self, new_indicator=new_ind, is_kan_dora=True)
            return new_ind
        next_kan_number = len(self.kan_dora_indicators) + 1
        if next_kan_number > 4:
            return
        if self.sub_rule in ('riichi/sanma', 'riichi/kansai'):
            if self.sub_rule == 'riichi/kansai':
                self.dead_wall_count += 2
            new_ind = self._dora_slots[next_kan_number]
            self.kan_dora_indicators.append(new_ind)
            self.ura_kan_dora_indicators.append(self._ura_slots[next_kan_number])
            player_action_record_new_dora(self, tile_id=new_ind)
            if broadcast:
                await broadcast_update_dora(self, new_indicator=new_ind, is_kan_dora=True)
            return new_ind
        idx = -(6 + 2 * next_kan_number) + self.rinshan_count
        if -idx > self.dead_wall_count or -idx > len(self.tiles_list):
            return
        new_ind = self.tiles_list[idx]
        self.kan_dora_indicators.append(new_ind)

        ura_idx = -(5 + 2 * next_kan_number) + self.rinshan_count
        if -ura_idx <= self.dead_wall_count and -ura_idx <= len(self.tiles_list):
            self.ura_kan_dora_indicators.append(self.tiles_list[ura_idx])

        player_action_record_new_dora(self, tile_id=new_ind)
        if broadcast:
            await broadcast_update_dora(self, new_indicator=new_ind, is_kan_dora=True)
        return new_ind

    # ========== 振听 ==========

    def sync_furiten_tags(self) -> bool:
        """根据 永久振听 / 同巡振听 / 立直振听 三态合并出对应 furiten tag。
        永久振听：自家弃牌中含听牌；同巡振听：本巡放过荣和；立直振听：立直后放过荣和（永久至本局结束）。
        三者中任意一种成立即挂 furiten tag。返回是否发生改动（用于决定是否广播）。"""
        changed = False
        for p in self.player_list:
            permanent = any(_normalize(t) in p.waiting_tiles for t in p.discard_origin_tiles)
            is_furiten = permanent or p.temp_furiten or p.riichi_furiten
            has_tag = "furiten" in p.tag_list
            if is_furiten and not has_tag:
                p.tag_list.append("furiten")
                changed = True
            elif not is_furiten and has_tag:
                p.tag_list.remove("furiten")
                changed = True
        return changed

    # ========== 特殊流局检测 ==========

    async def _check_four_wind_abort(self) -> bool:
        """四风连打：首巡 4 家均切出相同风牌且无鸣牌"""
        if not option(self, "four_winds_abort") or not self._first_round_valid:
            return False
        if any(p.combination_tiles or p.huapai_list for p in self.player_list):
            return False
        first_discards = []
        for p in self.player_list:
            if p.combination_tiles or p.huapai_list:
                return False
            if len(p.discard_origin_tiles) != 1:
                return False
            first_discards.append(_normalize(p.discard_origin_tiles[0]))
        if len(first_discards) == 4 and first_discards[0] in (41, 42, 43, 44) and all(t == first_discards[0] for t in first_discards):
            return True
        return False

    async def _check_four_player_riichi_abort(self) -> bool:
        if option(self, "four_riichi_abort") and sum(1 for p in self.player_list if "riichi" in p.tag_list) >= 4:
            return True
        return False

    def _can_declare_kyuushu(self, player_index: int) -> bool:
        """九种九牌：首巡、全员无鸣牌、当前玩家尚未切过牌，且手牌 14 张含 ≥9 种幺九"""
        if not option(self, "kyuushu_abort"):
            return False
        player = self.player_list[player_index]
        if len(player.discard_origin_tiles) > 0:
            return False
        for p in self.player_list:
            if p.combination_tiles or p.huapai_list:
                return False
        return check_jiuzhongjiupai(player.hand_tiles)

    # ========== 观战 ==========

    def build_record_round_fields(self):
        if self.sub_rule == 'riichi/kansai':
            return {'kansai_dice': self.kansai_dice, 'dora_indicators': list(self.dora_indicators)}
        if self.sub_rule not in WASHIZU_SUB_RULES:
            return {}
        return {'washizu': {
            'version': 1,
            'draw_limit': 70,
            'dora_indicators': list(self.dora_indicators),
            'dead_wall_count': self.dead_wall_count,
        }}

    def complete_spectator_record(self, record):
        # 终局供托分配、实点和顺位点只在结算后写入正式牌谱，不能沿用开局缓存。
        record.setdefault('game_title', {}).update(deepcopy(self.game_record.get('game_title', {})))
        return record

    async def send_realtime_spectator_snapshot(self, spectator_user_id: int, view_player_index: int):
        """实时观战接入：按被观战座位视角补发 game_start 与当前 pending ask，与断线重连一致。"""
        if spectator_user_id not in self.game_server.user_id_to_connection:
            return
        if view_player_index < 0 or view_player_index >= len(self.player_list):
            return
        from ...response import Response, GameInfo
        from .broadcast import _build_base_game_info, _build_player_info, reconnected_send_pending_ask_for_viewer

        from ..public.outbound_pipe import drain_viewer
        await drain_viewer(self, view_player_index)
        viewer = self.player_list[view_player_index]
        conn = self.game_server.user_id_to_connection[spectator_user_id]
        base = _build_base_game_info(self, view_player_index)
        infos = [_build_player_info(p, viewer.user_id, view_player_index) for p in self.player_list]
        from .realtime_hand import layouts_for_viewer
        game_info = GameInfo(**{**base, "players_info": infos, "self_hand_tiles": None, "view_player_index": view_player_index,
                               "washizu_layouts": layouts_for_viewer(self, view_player_index)})
        await send_game_packet(self, conn.websocket, Response(
            type="gamestate/riichi/game_start",
            success=True,
            message="实时观战初始化",
            game_info=game_info,
        ).model_dump(exclude_none=True))
        await reconnected_send_pending_ask_for_viewer(self, spectator_user_id, view_player_index)

    async def add_spectator(self, user_id: int, connection):
        await self.spectator_manager.add_spectator(user_id, connection)

    async def remove_spectator(self, user_id: int):
        await self.spectator_manager.remove_spectator(user_id)


# 挂载方法
RiichiGameState.wait_action = wait_action
RiichiGameState.broadcast_game_start = broadcast_game_start
RiichiGameState.broadcast_ask_hand_action = broadcast_ask_hand_action
RiichiGameState.broadcast_ask_other_action = broadcast_ask_other_action
RiichiGameState.broadcast_do_action = broadcast_do_action
RiichiGameState.broadcast_result = broadcast_result
RiichiGameState.broadcast_game_end = broadcast_game_end
RiichiGameState.broadcast_switch_seat = broadcast_switch_seat
RiichiGameState.broadcast_refresh_player_tag_list = broadcast_refresh_player_tag_list
RiichiGameState.reconnected_send_pending_ask = reconnected_send_pending_ask
RiichiGameState.next_current_index = next_current_index
RiichiGameState.refresh_waiting_tiles = refresh_waiting_tiles
