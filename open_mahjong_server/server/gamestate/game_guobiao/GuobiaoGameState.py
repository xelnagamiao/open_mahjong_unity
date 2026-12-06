from ..public.settlement_sync import send_game_packet
from .four_jokers_runtime import evaluate_actions
from ...game_calculation import guobiao_jinluo as jinluo
from ...game_calculation import guobiao_sixteen as sixteen
from ..public.duplicate_wall import DuplicateFinished, finish_duplicate_game, draw_tile_for_player, duplicate_remaining_tile_counts, duplicate_match_complete
from . import blood_battle, transparent
from ...game_calculation import guobiao_four_jokers as four_jokers
from ...game_calculation import guobiao_huahun as huahun
from .duplicate_rules import duplicate_rules_for
import random
import asyncio
import time
from ..public.ai.pacing import is_bot
from ..public.outbound_pipe import drain_viewer
from typing import Any, Dict, List, Optional
import logging
from .action_check import check_action_after_cut, check_action_buhua, check_action_hand_action, refresh_waiting_tiles
from .wait_action import wait_action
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
    reconnected_send_pending_ask,
    send_realtime_spectator_snapshot,
)
from ..public.logic_common import player_index_go_to, player_index_next, next_current_num, assign_competition_final_ranks
from .init_tiles import init_guobiao_tiles
from ..game_riichi import realtime_hand
from ..public.next_game_round import next_game_round_guobiao_switchseat
from ..public.round_end_timing import (
    liuju_ready_wait_seconds,
)
from ..public.ready_phase import run_hu_result_ready_phase as run_synced_hu_ready_phase
from ..public.spectator_rules import too_many_ai_for_spectator
from ..public.hand_slot_utils import (
    mark_draw_slot as mark_player_draw_slot,
    retain_opening_first_player_draw_slot,
)
from ..public.vote_manager import vote_checkpoint
from .guobiao_debug import (
    GUOBIAO_DEBUG_SCENARIO,
    apply_debug_player_seating,
    get_debug_buhua_start_index,
)
from .lanshi_scoring import calculate_lanshi_score_changes
from .sanma import SUB_RULE as SANMA_SUB_RULE, standard_score_changes, cuohe_payments
from .buhua_broadcast import HAND_SETTLE_GAP_SEC, OpeningFlowerTiming, perform_buhua_and_broadcast
from ..public.game_record_manager import init_game_record, init_game_round, player_action_record_deal, player_action_record_hu, player_action_record_liuju, player_action_record_round_end, end_game_record, build_score_changes_by_seat, build_score_changes_dict, capture_player_entry_order, player_action_record_reset, remember_local_record_detail
from ...game_calculation.game_calculation_service import GameCalculationService
from ...database.db_manager import DatabaseManager
from ...database.pool_retry import run_with_pool_retry
from ...database.record_persistence import store_single_table_record
from ..public.random_seed_manager import setup_random_seed_system
from ...database.fulu_utils import record_fulu_rounds_for_players

logger = logging.getLogger(__name__)


# 牌谱记录类
class RecordCounter:
    def __init__(self):
        self.fulu_times = 0 # 副露次数
        self.recorded_fans = [] # 和了的番种列表
        self.rank_result = 0 # 最终排名
        self.zimo_times = 0 # 自摸次数
        self.dianhe_times = 0 # 点和次数
        self.fangchong_times = 0 # 放铳次数
        self.fangchong_score = 0 # 总放铳番数
        self.cuohe_times = 0 # 错和次数
        self.win_turn = 0 # 总和牌巡目
        self.win_score = 0 # 总和牌番数
        self.round_score_total = 0 # 各小局净得分累计（局均点分子）

# 玩家类
class GuobiaoPlayer:
    def __init__(self, user_id: int, username: str, tiles: list, remaining_time: int):
        self.user_id = user_id                        # 用户UID
        self.username = username                      # 玩家名（用于显示）
        self.is_bot = True if user_id <= 10 else False # 是否是机器人
        self.hand_tiles = tiles                       # 手牌
        self.huapai_list = []                         # 花牌列表
        self.discard_tiles = []                       # 弃牌
        self.discard_origin_tiles = []                # 理论弃牌
        self.combination_tiles = []                   # 组合牌 g明杠 k明刻 s吃顺 G暗杠
        # combination_mask组合牌掩码 0代表竖 1代表横 2代表暗面 3代表上侧(加杠) 4代表空 因为普通的存储方式会造成掉线以后吃牌形状丢失 所以使用掩码存储
        # [1,13,0,11,0,12] = 吃上家 312m s12
        # [0,17,1,17,0,17] = 碰对家 777m k17
        # [1,22,1,22,0,22,0,22] = 加杠 2222p g22
        # [2,17,2,17,2,17,2,17] = 暗杠 7777m G17 (国标中17应使用0代替 避免暗杠信息泄露)
        self.combination_mask = []                    
        self.score = 0                                # 分数
        self.remaining_time = remaining_time          # 剩余时间 （局时）
        self.player_index = 0                         # 玩家索引 东南西北 0 1 2 3
        self.original_player_index = 0                # 原始玩家索引 东南西北 0 1 2 3
        self.tag_list = []                                  # peida,diaoxiang 存储玩家tag
        
        self.waiting_tiles = set[int]()               # 听牌
        self.record_counter = RecordCounter()          # 创建独立的记录计数器实例
        self.score_history = []                        # 分数历史变化列表，每局记录 +？、-？ 或 0
        self.round_number_history = []                 # 每行分数对应的局号(current_round)，与日麻对齐：错和会出现同一局号多行

        self.title_used = 0 # 使用的称号ID
        self.profile_used = 0 # 使用的头像ID
        self.character_used = 0 # 使用的角色ID
        self.voice_used = 0 # 使用的音色ID
        self.has_draw_slot = False  # 本巡是否刚摸入一张（吃碰杠后为 False）
        self.last_drawn_tile = None  # 明确摸牌来源，供摸切校验和超时出牌使用
        self.guobiao_rank = "10级"  # 牌桌侧栏显示用段位
        self.guobiao_score = 0.0  # 牌桌侧栏显示用 PT

    def get_tile(self, tiles_list, *, mark_draw_slot: bool = True):
        element = draw_tile_for_player(self, tiles_list, 0) # 从牌堆中获取第一张牌
        self.hand_tiles.append(element)
        if mark_draw_slot:
            mark_player_draw_slot(self, element)

    def get_gang_tile(self, tiles_list, gamestate):
        if getattr(gamestate, "duplicate_key", None):
            element = draw_tile_for_player(self, tiles_list, -1)
            self.hand_tiles.append(element)
            mark_player_draw_slot(self, element)
            return
        if len(tiles_list) <= 1 or gamestate.backward_tiles_list_type == "single":
            element = draw_tile_for_player(self, tiles_list, -1) # 从牌堆中获取倒数第一张牌
        else:
            element = draw_tile_for_player(self, tiles_list, -2) # 从牌堆中获取倒数第二张牌
        self.hand_tiles.append(element)
        mark_player_draw_slot(self, element)
        # 切换倒序摸牌状态
        gamestate.backward_tiles_list_type = "single" if gamestate.backward_tiles_list_type == "double" else "double"

    # 游戏进程类
class GuobiaoGameState:
    # GuobiaoGameState负责一个国标麻将对局进程，init属性包含游戏房间状态 player_list 包含玩家数据
    def __init__(self, game_server, room_data: dict, calculation_service: GameCalculationService, db_manager: DatabaseManager, gamestate_id: str):
        # 传入游戏服务器
        self.game_server = game_server # 游戏服务器
        # 传入全局计算服务
        self.calculation_service = calculation_service
        # 传入数据库管理器 用于存储牌谱
        self.db_manager = db_manager
        # gamestate_id（游戏状态唯一标识）
        self.gamestate_id = gamestate_id
        # 创建牌谱管理器 用于存储牌谱
        self.game_record = {}
        # game_loop_chinese循环任务引用
        self.game_task: Optional[asyncio.Task] = None 
        # 创建玩家列表 包含GuobiaoPlayer类
        self.player_list: List[GuobiaoPlayer] = []
        player_settings = room_data.get("player_settings", {})
        for user_id in room_data["player_list"]:
            player_setting = player_settings.get(user_id, {})
            if user_id == 0:
                username = "麻雀罗伯特"
            elif user_id == 2:
                username = "牌效罗伯特"
            elif user_id == 3:
                username = "高性能罗伯特"
            else:
                username = player_setting.get("username", f"用户{user_id}")
            player = GuobiaoPlayer(user_id, username, [], room_data["round_timer"])
            # 初始化玩家使用的设置数据
            player.title_used = player_setting.get("title_id", 1)
            player.profile_used = player_setting.get("profile_image_id", 1)
            player.character_used = player_setting.get("character_id", 1)
            player.voice_used = player_setting.get("voice_id", 1)
            if user_id > 10:
                rank_data = self.db_manager.get_rank_data(user_id)
                if rank_data:
                    player.guobiao_rank = rank_data.get("guobiao_rank", "10级")
                    player.guobiao_score = float(rank_data.get("guobiao_score", 0) or 0)
            self.player_list.append(player)

        # 初始化房间配置
        self.room_id = room_data["room_id"] # 房间ID
        self.tips = room_data["tips"] # 是否提示
        self.count_tips = bool(room_data.get("count_tips", False))
        self.pointer_tips = bool(room_data.get("pointer_tips", True))
        self.max_round = room_data["game_round"] # 最大局数
        self.step_time = room_data["step_timer"] # 步时
        self.round_time = room_data["round_timer"] # 局时
        # room_rule 表示具体规则（guobiao等），room_type 表示房间类型（custom/match等） sub_rule 表示子规则（guobiao/standard等）
        self.room_rule = room_data["room_rule"]
        self.room_type = room_data["room_type"]
        self.sub_rule = room_data.get("sub_rule", "guobiao/standard") # 子规则
        self.jinluo_mode = bool(room_data.get("jinluo_mode", False))
        self.jinluo_weather = room_data.get("jinluo_weather", jinluo.DEFAULT_WEATHER)
        jinluo.validate_room_config(self.sub_rule, self.jinluo_mode, self.jinluo_weather)
        self.joker_multi_wait = four_jokers.enabled(self) and bool(room_data.get("joker_multi_wait", False))
        self.no_joker_bonus = room_data.get("no_joker_bonus", "add8") if huahun.enabled(self) else "add8"
        self.black_flower_progressive = bool(room_data.get("black_flower_progressive", True))
        self.use_flowers = huahun.enabled(self) or (self.sub_rule != "guobiao/lanshi" and bool(room_data.get("use_flowers", True)))
        self.tian_di_ren_he = self.sub_rule in ("guobiao/standard", SANMA_SUB_RULE, "guobiao/blood_battle", transparent.SUB_RULE, four_jokers.SUB_RULE, huahun.SUB_RULE, sixteen.SUB_RULE) and bool(room_data.get("tian_di_ren_he", False))
        # 排位场次等级(beginner/intermediate/advanced/mcrpl)与比赛场 event_id，默认 None
        self.match_tier = room_data.get("match_tier")
        self.event_id = room_data.get("event_id")

        self.room_random_seed = room_data.get("random_seed", 0) # 随机种子（默认为0）
        self.open_cuohe = room_data.get("open_cuohe", False) # 是否开启错和（默认为False）
        self.cuohe_type = room_data.get("cuohe_type", 0) # 错和形式：0=-30/+10，1=-40/+0
        self.show_moqie_hint = room_data.get("show_moqie_hint", False) # 是否显示手摸切灰显（默认为False）
        self.hepai_limit = 8 if huahun.enabled(self) else room_data.get("hepai_limit", 8) # 起和番限制（默认8）
        if self.jinluo_mode:
            self.open_cuohe, self.hepai_limit = True, 8
            self.tian_di_ren_he = True
        if self.sub_rule == "guobiao/lanshi":
            # 蓝十改固定为 5 分起和；错和者单独扣 40 分并停和续局。
            self.hepai_limit = 5
            self.open_cuohe = True
            self.cuohe_type = 1
        self.tactical_call = room_data.get("tactical_call", False) # 战术鸣牌：吃牌固定申请-打断；碰/和/杠/加杠仅在有更高优先级竞争者时询问
        self.tactical_commit_lock = self.tactical_call # 国标：选定鸣牌后不可改选（川麻等规则不启用）
        from ..public.claim_protection import room_claim_protection_enabled
        self.claim_protection = room_claim_protection_enabled(room_data)
        # 战术鸣牌 / 鸣牌保护的时间参数（暂在此写死，后续接入外部设置）：
        self.tactical_pre_grace_delay = room_data.get("tactical_pre_grace_delay", 0.5) # 战术鸣牌：申请广播后、进入打断窗口前的固定停顿（秒）
        self.tactical_grace_seconds = room_data.get("tactical_grace_seconds", 5.0)     # 战术鸣牌：每次申请后的打断窗口时长（秒）
        self.claim_protect_delay = room_data.get("claim_protect_delay", 1.3)           # 鸣牌保护：受保护观众看到出牌的最大延迟（秒）
        self.claim_meld_followup_gap = room_data.get("claim_meld_followup_gap", 0.7)   # 鸣牌保护：出牌与紧随其后的鸣牌之间的第一追赶（秒）
        self.claim_meld_post_gap = room_data.get("claim_meld_post_gap", 0.5)           # 鸣牌保护：鸣牌与下一手出牌之间的第二追赶（秒）
        self.allow_spectator_config = room_data.get("allow_spectator", True) # 允许观战配置
        self.match_queue_type = room_data.get("match_queue_type", None) # 排位匹配队列类型
        
        self.isPlayerSetRandomSeed = False # 是否玩家设置了随机种子

        # 初始化游戏状态
        self.tiles_list = [] # 牌堆
        self.current_player_index = 0 # 目前轮到的玩家
        self.dealer_index = 0 # 国标每局换位后庄家始终是逻辑座位 0
        self._opening_buhua_complete_pending = False
        self.xunmu = 1 # 巡目
        self.action_history = [] # 历史操作玩家
        self.master_seed: int = 0  # 主种子
        self.commitment: int = 0 # 承诺值
        self.salt = "" # 盐字符串
        self.round_random_seed = 0 # 局内随机种子
        self.game_status = "waiting"  # waiting, playing, finished
        self.server_action_tick = 0 # 操作帧
        self.player_action_tick = 0 # 玩家操作帧
        self.current_round = 1 # 游戏进程小局号(可能连庄)
        self.round_index = 1 ###### 实际局数索引(连续递增，用于日麻连庄情况等的内部计算 国标不使用)
        self.result_dict = {} # 结算结果 {hu_first:(int,list[str]),hu_second:(int,list[str]),hu_third:(int,list[str])}
        self.hu_class = None # 和牌玩家索引
        self.jiagang_tile = None # 抢杠牌 每次加杠时存储 waiting_jiagang_action 以后删除
        self.qianggang_action_dict = {} # 本次抢杠的候选，跨错和 ready 保留
        self.qianggang_responses = {} # 已回复的和牌/放弃；未回复者错和后继续询问

        # 用于玩家操作的事件和队列
        self.action_events:Dict[int,asyncio.Event] = {i: asyncio.Event() for i in range(len(self.player_list))}  # 玩家索引 -> Event
        self.action_queues:Dict[int,asyncio.Queue] = {i: asyncio.Queue() for i in range(len(self.player_list))}  # 玩家索引 -> Queue
        self.waiting_players_list = [] # 等待操作的玩家列表
        
        # 所有check方法都返回action_dict字典
        self.action_dict:Dict[int,list] = {i: [] for i in range(len(self.player_list))} # 玩家索引 -> 操作列表
        # 行为 -> 优先级 用于在多人共通等待行为时判断是否需要等待更高优先级玩家的操作或直接结束更低优先级玩家的等待
        self.action_priority:Dict[str,int] = {
        "hu_self": 6, "hu_first": 5, "hu_second": 4, "hu_third": 3,  # 和牌优先级 三种优先级对应多人和牌时的优先权
        "peng": 2, "gang": 2,  # 碰杠优先级 次高优先级
        "chi_left": 1, "chi_mid": 1, "chi_right": 1,  # 吃牌优先级 次低优先级
        "ready": 0,  # 准备操作优先级 最低优先级
        "pass": 0,"force_pass":0,"buhua":0,"cut":0,"angang":0,"jiagang":0,"deal_tile":0,"deal_gang_tile":0,"deal_buhua_tile":0 # 其他优先级 最低优先级
        }

        
        if blood_battle.enabled(self):
            if self.room_type == "match" or room_data.get("duplicate_key"):
                raise ValueError("国标血战暂不支持排位或复式牌墙")
            self.open_cuohe = False
            self.hepai_limit = 8
            self.tactical_call = False
            self.tactical_commit_lock = False
            for action in blood_battle.RON_ACTIONS:
                self.action_priority[action] = 5
            blood_battle.reset_round(self)

        self.backward_tiles_list_type = "double"

        from ..public.claim_protection import init_claim_protection_state
        init_claim_protection_state(self)

        # 如果您在管理自己规则内的分支，请不要将Debug = True 的配置上传到公共代码仓库 这一项单元配置不会得到review和测试
        # debug_scenario 见 guobiao_debug.py：
        # qi_dui_tenpai_1m（东亲七对听1万）| chi_peng_protect | tactical_claim | buhua_8flowers
        self.Debug = False
        self.debug_scenario = GUOBIAO_DEBUG_SCENARIO
        self.pending_kan_hand_settle_delay = False
        if self.Debug:
            # 调试牌例番数较低，便于验证荣和按钮
            self.hepai_limit = 1
            # 战术鸣牌 / 鸣牌保护一律遵循房间配置，调试不再强制开启；
            # 关闭战术鸣牌时走「等待最高优先级操作执行完成」的原始流程。
            # 如需在调试中强制开启，取消下面对应注释即可：
            # self.tactical_call = True
            # self.claim_protection = True

        # 观战系统相关：含 3 个及以上 AI(uid<=10) 或配置禁用的对局禁用观战
        self.spectator_enabled = self.allow_spectator_config and not too_many_ai_for_spectator(self.player_list)
        from .spectator_manager import SpectatorManager
        self.spectator_manager = SpectatorManager(self, delay=180.0, enabled=self.spectator_enabled)
        # 实时观战者（由 FriendManager 维护，结构: List[RealtimeSpectator]）
        self.realtime_spectators = []

    async def send_to_realtime_spectators(self, player_index: int, response):
        from ..public.spectator_rules import deliver_realtime_spectator_message
        await deliver_realtime_spectator_message(self, player_index, response)

    async def player_disconnect(self, user_id: int):
        """玩家掉线：增加 offline 标签并广播，如果所有非AI玩家都offline则销毁gamestate"""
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

    def decorate_record_cut_tick(self, tick):
        if self.sub_rule != transparent.REALTIME_SUB_RULE:
            return
        key = getattr(self.player_list[self.current_player_index], '_realtime_cut_key', None)
        if key is not None:
            while len(tick) < 4:
                tick.append('')
            tick.extend(['wk', key])

    async def player_reconnect(self, user_id: int):
        """玩家重连：移除 offline 标签并广播，然后向该玩家发送游戏状态"""
        for p in self.player_list:
            if p.user_id == user_id:
                from ..public.claim_protection import claim_protection_enabled
                if claim_protection_enabled(self):
                    from ..public.outbound_pipe import drain_viewer
                    await drain_viewer(self, p.player_index)
                if "offline" in p.tag_list:
                    p.tag_list.remove("offline")
                    await broadcast_refresh_player_tag_list(self)

                # 向重连的玩家单独发送游戏开始信息
                if user_id in self.game_server.user_id_to_connection:
                    from ...response import Response, GameInfo
                    player_conn = self.game_server.user_id_to_connection[user_id]

                    # 构建游戏信息
                    base_game_info = {
                        'room_id': self.room_id,
                        'gamestate_id': self.gamestate_id,
                        'tips': self.tips,
                        "count_tips": self.count_tips,
            "pointer_tips": self.pointer_tips,
                        'current_player_index': self.current_player_index,
                        'dealer_index': self.dealer_index,
                        "action_tick": self.server_action_tick,
                        'max_round': self.max_round,
                        'tile_count': len(self.tiles_list),
                        'washizu_hands': transparent.public_hands(self),
                        'washizu_layouts': realtime_hand.layouts_for_viewer(self, p.player_index),
                        'use_flowers': self.use_flowers,
                        'tian_di_ren_he': self.tian_di_ren_he,
                        'joker_multi_wait': self.joker_multi_wait,
                        'no_joker_bonus': getattr(self, 'no_joker_bonus', 'add8'),
                        'black_flower_progressive': getattr(self, 'black_flower_progressive', True),
                        'duplicate_remaining_tiles': duplicate_remaining_tile_counts(self),
                        'commitment': self.commitment,  # 承诺值
                        'salt': self.salt,  # 盐字符串
                        'current_round': self.current_round,
                        'step_time': self.step_time,
                        'round_time': self.round_time,
                        'room_type': self.room_type,
                        'room_rule': self.room_rule,
                        'sub_rule': self.sub_rule,
                        'hepai_limit': self.hepai_limit,
                        'jinluo_mode': self.jinluo_mode,
                        'jinluo_weather': self.jinluo_weather,
                        'open_cuohe': self.open_cuohe,
                        'show_moqie_hint': self.show_moqie_hint,
                        'tactical_call': getattr(self, 'tactical_call', False),
                        'claim_protection': getattr(self, 'claim_protection', False),
                        'isPlayerSetRandomSeed': self.isPlayerSetRandomSeed,
                        'players_info': []
                    }
                    from ..public.game_record_manager import build_player_entry_order_fields
                    base_game_info.update(build_player_entry_order_fields(self))

                    # 构建玩家信息列表
                    from .combination_mask_view import get_combination_fields_for_viewer
                    reconnect_player_index = p.player_index
                    for player in self.player_list:
                        combo_tiles, combo_masks = get_combination_fields_for_viewer(player, reconnect_player_index)
                        player_info = {
                            'user_id': player.user_id,
                            'username': player.username,
                            'hand_tiles_count': len(player.hand_tiles),
                            'hand_tiles': player.hand_tiles if player.user_id == user_id else None,  # 只有自己可见手牌
                            'discard_tiles': player.discard_tiles,
                            'discard_origin_tiles': player.discard_origin_tiles,
                            'combination_tiles': combo_tiles,
                            'combination_mask': combo_masks,
                            "huapai_list": player.huapai_list,
                            'remaining_time': player.remaining_time,
                            'player_index': player.player_index,
                            'original_player_index': player.original_player_index,
                            'score': player.score,
                            'guobiao_rank': player.guobiao_rank,
                            'guobiao_score': player.guobiao_score,
                            'has_draw_slot': player.has_draw_slot,
                            "title_used": player.title_used,
                            'profile_used': player.profile_used,
                            "avatar_frame_used": getattr(player, "avatar_frame_used", 0),
                            'character_used': player.character_used,
                            'voice_used': player.voice_used,
                            'score_history': player.score_history,
                            'round_number_history': player.round_number_history,
                            'tag_list': player.tag_list,
                        }
                        base_game_info['players_info'].append(player_info)

                    # 与 broadcast_game_start 保持一致：手牌通过 players_info[].hand_tiles 传递
                    game_info = GameInfo(
                        **base_game_info,
                        self_hand_tiles=None
                    )

                    if blood_battle.enabled(self):
                        from .broadcast import _build_game_start_payload_for_viewer
                        game_info = GameInfo(**_build_game_start_payload_for_viewer(self, p.player_index))

                    response = Response(
                        type="gamestate/guobiao/game_start",
                        success=True,
                        message="重连成功，游戏继续",
                        game_info=game_info
                    )

                    await send_game_packet(self, player_conn.websocket, response.model_dump(exclude_none=True))
                    logger.info(f"已向重连玩家 {p.username} 发送游戏状态信息")
                    await reconnected_send_pending_ask(self, user_id)
                break

    async def cleanup_game_state(self):
        """清理游戏状态协程：取消游戏循环任务（映射关系由 gamestate_manager 统一清理）"""
        from ..public.outbound_pipe import close_outbound_pipes
        close_outbound_pipes(self)
        # 清理观战管理器
        await self.spectator_manager.cleanup()
        
        # 取消游戏循环任务
        if self.game_task and self.game_task is not asyncio.current_task() and not self.game_task.done():
            self.game_task.cancel()
            try:
                await self.game_task
            except asyncio.CancelledError:
                logger.info(f"已取消游戏循环任务，room_id: {self.room_id}")
            except Exception as e:
                logger.error(f"取消游戏循环任务时出错，room_id: {self.room_id}, 错误: {e}")

    async def run_game_loop(self):
        """
        顶层游戏循环包装：
        - 负责运行实际的 game_loop_chinese
        - 捕获未处理异常并进行统一日志和清理
        """
        try:
            await self.game_loop_chinese()
        except asyncio.CancelledError:
            # 任务被外部正常取消（例如对局统一回收），不视为错误
            logger.info(f"游戏循环被取消，room_id: {self.room_id}, gamestate_id: {self.gamestate_id}")
            raise
        except DuplicateFinished as completed:
            await finish_duplicate_game(self, completed)
        except Exception as e:
            # 捕获所有未处理异常，避免任务静默失败
            logger.error(
                f"游戏循环发生未捕获异常，room_id: {self.room_id}, gamestate_id: {self.gamestate_id}, 错误: {e}",
                exc_info=True
            )
            try:
                # 出错时尝试执行清理逻辑
                await self.game_server.gamestate_manager.cleanup_game_state_complete(
                    gamestate_id=self.gamestate_id, reason="runtime_error"
                )
            except Exception as cleanup_err:
                logger.error(
                    f"清理游戏状态时出错，room_id: {self.room_id}, gamestate_id: {self.gamestate_id}, 错误: {cleanup_err}",
                    exc_info=True
                )

    async def game_loop_chinese(self):

        if not self.Debug:
            user_seed = self.room_random_seed if self.room_random_seed else None

            self.master_seed, self.salt, self.commitment, self.isPlayerSetRandomSeed = setup_random_seed_system(user_seed)

            capture_player_entry_order(self)
            # 房间初始化 打乱玩家顺序（基于主种子）
            # 测试时不打乱玩家顺序
            # 使用随机种子创建独立的随机数生成器来打乱玩家顺序
            rng = random.Random(self.master_seed)
            if not getattr(self, "duplicate_key", None):
                rng.shuffle(self.player_list)

            # 根据打乱的玩家顺序设置玩家索引
            for index, player in enumerate[GuobiaoPlayer](self.player_list):
                player.player_index = index
                player.original_player_index = index

        else:
            # 测试
            self.master_seed, self.salt, self.commitment, self.isPlayerSetRandomSeed = setup_random_seed_system()
            apply_debug_player_seating(self)
            capture_player_entry_order(self)
            # 测试时不打乱玩家顺序
            for index, player in enumerate[GuobiaoPlayer](self.player_list):
                player.player_index = index
                player.original_player_index = index

        # 牌谱记录游戏头
        init_game_record(self)
        # 牌谱/观战用：子规则与起和限制写入 game_title，客户端据此做番表显示
        self.game_record["game_title"]["sub_rule"] = self.sub_rule
        self.game_record["game_title"]["hepai_limit"] = self.hepai_limit
        if self.match_tier is not None:
            self.game_record["game_title"]["match_tier"] = self.match_tier
        if self.event_id is not None:
            self.game_record["game_title"]["event_id"] = self.event_id
        # 游戏主循环
        while self.current_round <= self.max_round * len(self.player_list):

            # 换位：仅在本局设置下会实际进行该风圈对局时广播（半庄不播西/北圈换位，末局后不推进局数）
            _switch_min_max_round = {len(self.player_list) * circle + 1: circle + 1 for circle in range(1, 4)}
            if len(self.player_list) == 4 and self.current_round in _switch_min_max_round and self.max_round >= _switch_min_max_round[self.current_round]:
                await broadcast_switch_seat(self)
                await asyncio.sleep(4)

            # 记录结算前的分数（用于计算本局分数变化）
            scores_before = {player.original_player_index: player.score for player in self.player_list}

            init_guobiao_tiles(self) # 初始化牌山和手牌
            if blood_battle.enabled(self):
                blood_battle.reset_round(self)

            # 新一局广播前先恢复庄家 playindex。上一局可能在任意玩家处结束，不能把旧索引带入 game_start。
            self.current_player_index = self.dealer_index

            # 广播游戏开始
            await self.broadcast_game_start()
            
            # 牌谱记录对局头
            init_game_round(self)

            # 遍历每个玩家,直到玩家选择pass或没有新的补花行为
            self.game_status = "waiting_buhua_round"
            opening_timing = OpeningFlowerTiming()
            buhua_start = get_debug_buhua_start_index(self) if self.Debug else 0
            for offset in range(len(self.player_list)):
                i = (buhua_start + offset) % len(self.player_list)
                self.player_index_go_to(i)
                action_anymore = True
                while action_anymore: # 如果单个玩家可以补花
                    self.action_dict = check_action_buhua(self, i)
                    # 检测是否可以补花 如果可以补花
                    if self.action_dict[i] != []: 
                        await self.broadcast_ask_hand_action() # 广播补花信息
                        # 如果玩家选择补花 则广播一次摸牌信息
                        if await self.wait_action():
                            await perform_buhua_and_broadcast(
                                self,
                                self.current_player_index,
                                refresh_waiting=False,
                                huapai_before_draw=True,
                                instant=True,
                                opening_timing=opening_timing,
                            )
                        # 如果玩家选择pass 则下一轮循环
                        else:
                            action_anymore = False
                    # 如果不能补花 则下一轮循环
                    else:
                        action_anymore = False

            # 初始行为
            self.player_index_go_to(get_debug_buhua_start_index(self) if self.Debug else self.dealer_index)
            player_action_record_reset(self, self.current_player_index)
            # 开局补花结束只清闲家临时槽。首个出牌者若补过花，保留其
            # 最后一张替代牌作为一次性摸牌槽；未补花则仍按普通首打手切。
            retain_opening_first_player_draw_slot(
                self.player_list,
                self.current_player_index,
            )
            realtime_hand.merge_draw_slots(self)

            await evaluate_actions(self, refresh_waiting_tiles, self.current_player_index, is_first_action=True) # 检查手牌等待牌
            logger.info(f"第一位行动玩家{self.current_player_index}的手牌等待牌为{self.player_list[self.current_player_index].waiting_tiles}")
            first_actions = await evaluate_actions(self, check_action_hand_action, self.current_player_index, is_first_action=True)
            ready_at = opening_timing.replacements_ready_at
            pace_first_bot = ready_at is not None and is_bot(self, self.current_player_index)
            if pace_first_bot:
                while (remaining := ready_at - time.monotonic()) > 0:
                    await asyncio.sleep(remaining)
            # 等待结束才发布首问，重连也只能补发已经打开的操作窗口。
            self.game_status = "waiting_hand_action"
            self.action_dict = first_actions
            self._opening_buhua_complete_pending = not self.Debug
            await self.broadcast_ask_hand_action() # 广播手牌操作
            if pace_first_bot and self._opening_buhua_complete_pending:
                # 闲家收到首问才开始全桌收拢。机器人此时已在思考，两段时间重叠。
                await asyncio.gather(*(drain_viewer(self, i) for i in range(len(self.player_list))))
                await asyncio.sleep(opening_timing.HANDOFF_SECONDS)
            await self.wait_action() # 等待手牌操作
            # 保持到首操作真正结束，确保这段时间发生重连时补发的 ask 仍会
            # 告知 2D 客户端收拢开局补花的替代牌并回到庄家 playindex。
            self._opening_buhua_complete_pending = False

            # 游戏主循环
            while self.game_status != "END":
                await vote_checkpoint(self)
                match self.game_status:

                    # 普通摸牌操作：切换到下一个玩家进行摸牌
                    case "deal_card": # 无人吃碰杠和后发牌历时行为
                        if not getattr(self, "duplicate_key", None) and self.tiles_list == []: # 普通牌山已空
                            self.game_status = "END" # 结束游戏
                            break
                        if blood_battle.enabled(self):
                            blood_battle.advance_active(self)
                        else:
                            self.next_current_index() # 切换到下一个玩家
                        duplicate_rules = duplicate_rules_for(self)
                        if duplicate_rules and not duplicate_rules.can_draw(self.current_player_index):
                            self.duplicate_exhausted_seat = self.player_list[self.current_player_index].original_player_index
                            self.game_record["game_title"]["duplicate_end_reason"] = "duplicate_wall_exhausted"
                            self.hu_class = "liuju"
                            self.game_status = "END"
                            break
                        await evaluate_actions(self, refresh_waiting_tiles, self.current_player_index) # 摸牌前更新听牌
                        self.player_list[self.current_player_index].get_tile(self.tiles_list) # 摸牌
                        # 牌谱记录摸牌
                        player_action_record_deal(self,deal_tile = self.player_list[self.current_player_index].hand_tiles[-1],deal_type = "d")
                        # 广播摸牌操作
                        await self.broadcast_do_action(
                            action_list = ["deal_tile"],
                            action_player = self.current_player_index,
                            deal_tile = self.player_list[self.current_player_index].hand_tiles[-1],
                        )
                        self.action_dict = await evaluate_actions(self, check_action_hand_action,self.current_player_index) # 允许可执行的手牌操作
                        self.game_status = "waiting_hand_action" # 切换到摸牌后状态

                    # 杠后摸牌操作：当前玩家进行摸牌
                    case "deal_card_after_gang": # 杠后发牌历时行为
                        if self.pending_kan_hand_settle_delay:
                            await asyncio.sleep(HAND_SETTLE_GAP_SEC)
                            self.pending_kan_hand_settle_delay = False
                        await evaluate_actions(self, refresh_waiting_tiles, self.current_player_index) # 摸牌前更新听牌
                        self.player_list[self.current_player_index].get_gang_tile(self.tiles_list, self) # 倒序摸牌
                        # 牌谱记录摸牌
                        player_action_record_deal(self,deal_tile = self.player_list[self.current_player_index].hand_tiles[-1],deal_type = "gd")
                        # 广播摸牌操作
                        await self.broadcast_do_action(
                            action_list = ["deal_gang_tile"],
                            action_player = self.current_player_index,
                            deal_tile = self.player_list[self.current_player_index].hand_tiles[-1],
                        )
                        self.action_dict = await evaluate_actions(self, check_action_hand_action,self.current_player_index,is_get_gang_tile=True) # 允许岭上
                        self.game_status = "waiting_hand_action" # 切换到摸牌后状态
                    
                    # 补花摸牌操作：当前玩家进行摸牌
                    case "deal_card_after_buhua": # 补花后发牌历时行为
                        await perform_buhua_and_broadcast(
                            self,
                            self.current_player_index,
                            refresh_waiting=True,
                            huapai_before_draw=False,
                        )
                        self.action_dict = await evaluate_actions(self, check_action_hand_action,self.current_player_index) # 允许可执行的手牌操作
                        self.game_status = "waiting_hand_action" # 切换到摸牌后状态
                        
                    # 等待手牌操作：
                    case "waiting_hand_action": # 摸牌,加杠,暗杠,补花后行为
                        await self.broadcast_ask_hand_action() # 广播手牌操作
                        await self.wait_action() # 等待手牌操作

                    # 等待鸣牌操作：
                    case "waiting_action_after_cut": # 出牌后询问吃碰杠和行为
                        await self.broadcast_ask_other_action() # 广播是否吃碰杠和
                        await self.wait_action() # 等待吃碰杠和操作

                    # 等待加杠操作：
                    case "waiting_action_qianggang": # 加杠后询问胡牌行为
                        await self.broadcast_ask_other_action() # 广播是否胡牌
                        await self.wait_action() # 等待抢杠操作

                    # 等待手牌操作（仅切牌、吃碰后）：
                    case "onlycut_after_action": # 吃碰后切牌行为
                        print("onlycut_after_action")
                        self.action_dict = {i: [] for i in range(len(self.player_list))}
                        self.action_dict[self.current_player_index].append("cut") # 吃碰后只允许切牌
                        self.game_status = "waiting_hand_action" # 切换到摸牌后状态

                    # 玩家和牌操作
                    case "check_hepai":
                        if blood_battle.enabled(self):
                            await blood_battle.settle_win(self)
                            continue
                        logger.info(f"进入check_hepai case: hu_class={self.hu_class}, result_dict keys={list(self.result_dict.keys())}")
                        hu_score, hu_fan = self.result_dict[self.hu_class]
                        # jiagang_tile 非空表示本次为抢杠和（和牌张取自加杠牌，非河牌）
                        is_qianggang = self.jiagang_tile is not None

                        # 从 hu_fan 中获取花牌数量
                        huapai_count = sum(int(fan.split("*")[1]) for fan in hu_fan if fan.startswith("花牌*"))
                        
                        # 正确和牌则执行end程序（判断时减去花牌数量，使用可配置的起和番限制）
                        winner = self.resolve_hepai_player_index(self.hu_class)
                        winning_hand = list(self.player_list[winner].hand_tiles)
                        if self.hu_class != "hu_self":
                            winning_hand.append(self.jiagang_tile if is_qianggang else self.player_list[self.current_player_index].discard_tiles[-1])
                        enough = (huahun.qualifying_fan((hu_score, hu_fan)) >= huahun.minimum(winning_hand, self.player_list[winner].combination_tiles)
                                  if huahun.enabled(self) else hu_score - huapai_count >= self.hepai_limit)
                        if self.jinluo_mode:
                            enough = jinluo.allows_state_win(self, (hu_score, hu_fan), winning_hand,
                                                            self.player_list[winner].combination_tiles, winner)
                        if enough:
                            # 荣和/抢杠确认后才写入手牌，供局终展示/牌谱；错和路径永不污染 hand_tiles
                            if self.hu_class in ("hu_first", "hu_second", "hu_third"):
                                hepai_idx = self.resolve_hepai_player_index(self.hu_class)
                                if is_qianggang:
                                    hepai_tile = self.jiagang_tile
                                    self.jiagang_tile = None
                                    self.qianggang_action_dict = {}
                                    self.qianggang_responses = {}
                                else:
                                    hepai_tile = self.player_list[self.current_player_index].discard_tiles[-1]
                                self.player_list[hepai_idx].hand_tiles.append(hepai_tile)
                            self.game_status = "END"
                            break
                        # 错和则执行错和程序
                        else:
                            hepai_player_index = self.resolve_hepai_player_index(self.hu_class)
                            saved_hu_class = self.hu_class
                            self.player_list[hepai_player_index].record_counter.cuohe_times += 1
                            cuohe_penalty, others_bonus = cuohe_payments(len(self.player_list), self.cuohe_type)
                            for i in self.player_list:
                                if i.player_index == hepai_player_index:
                                    i.score -= cuohe_penalty
                                else:
                                    i.score += others_bonus

                            # 牌谱记录错和（无 end 标记，游戏继续）
                            cuohe_hu_fan = hu_fan + ["错和"]
                            cuohe_score_changes = build_score_changes_by_seat(self.player_list, scores_before)
                            cuohe_score_changes_dict = {
                                p.original_player_index: cuohe_score_changes[p.player_index]
                                for p in self.player_list
                            }
                            # 荣和错和：和牌张仍在河牌；抢杠错和：和牌张为加杠牌。均不写入手牌。
                            cuohe_hepai_tile = None
                            cuohe_display_hand = self.player_list[hepai_player_index].hand_tiles
                            if saved_hu_class in ("hu_first", "hu_second", "hu_third"):
                                if is_qianggang:
                                    cuohe_hepai_tile = self.jiagang_tile
                                else:
                                    cuohe_hepai_tile = self.player_list[self.current_player_index].discard_tiles[-1]
                                cuohe_display_hand = list(cuohe_display_hand) + [cuohe_hepai_tile]
                            player_action_record_hu(self, hu_class=self.hu_class, hu_score=hu_score,
                                                    hu_fan=cuohe_hu_fan, hepai_player_index=hepai_player_index,
                                                    score_changes=cuohe_score_changes,
                                                    hepai_tile=cuohe_hepai_tile)
                            # 错和与日麻对齐：作为计分板独立一行，记录本次罚分与所属局号(current_round)；
                            # 由于错和不推进 current_round，故本局后续真正和牌会出现同一局号的第二行。
                            for player in self.player_list:
                                cuohe_change = player.score - scores_before[player.original_player_index]
                                # 错和随后会刷新 scores_before；罚分必须在此计入局均点，
                                # 否则局终只能统计真正和牌的增量而漏掉错和收支。
                                player.record_counter.round_score_total += cuohe_change
                                if cuohe_change > 0:
                                    player.score_history.append(f"+{cuohe_change:02d}")
                                elif cuohe_change < 0:
                                    player.score_history.append(f"-{abs(cuohe_change):02d}")
                                else:
                                    player.score_history.append("0")
                                player.round_number_history.append(self.current_round)
                            # 更新 scores_before 避免后续结算重复计算错和罚分
                            for player in self.player_list:
                                scores_before[player.original_player_index] = player.score

                            # 广播错和结算结果
                            player_to_score = {}
                            for i in self.player_list:
                                player_to_score[i.player_index] = i.score
                            await self.broadcast_result(
                                                hepai_player_index = hepai_player_index,
                                                player_to_score = player_to_score,
                                                hu_score = hu_score,
                                                hu_fan = cuohe_hu_fan,
                                                hu_class = self.hu_class,
                                                hepai_player_hand = cuohe_display_hand,
                                                hepai_player_huapai = self.player_list[hepai_player_index].huapai_list,
                                                hepai_player_combination_mask = self.player_list[hepai_player_index].combination_mask,
                                                score_changes = cuohe_score_changes_dict,
                                                )
                            # 与正常和牌相同：结算面板 + ready，全部确认后再恢复手牌并续局
                            # 错和后继续本盘，结算确认只是临时借用玩家的剩余局时。
                            saved_times = [(player, player.remaining_time) for player in self.player_list]
                            try:
                                await self.run_hu_result_ready_phase(len(cuohe_hu_fan))
                            finally:
                                for player, remaining_time in saved_times:
                                    player.remaining_time = remaining_time
                            await self.apply_cuohe_resume_after_ready(
                                hepai_player_index, saved_hu_class, is_qianggang=is_qianggang
                            )

                    # 如果没有匹配到
                    case _:
                        logger.error(f"没有匹配到游戏状态: {self.game_status}")

            # 卡牌摸完 或者有人和牌
            hu_score = None
            hu_fan = None
            hepai_player_index = None

            if blood_battle.enabled(self):
                await blood_battle.finish_round(self, scores_before)
                if self.next_status == "match_end":
                    break
                next_game_round_guobiao_switchseat(self)
                continue

            # 局终下一步
            self.next_status = (
                "match_end"
                if duplicate_match_complete(self)
                else "round_end_by_ready"
            )

            # 荣和
            if self.hu_class in ["hu_self","hu_first","hu_second","hu_third"]:
                is_xiaolin = (self.sub_rule == "guobiao/xiaolin")
                is_kshen = (self.sub_rule == "guobiao/kshen")
                is_lanshi = (self.sub_rule == "guobiao/lanshi")

                # 自摸
                if self.hu_class == "hu_self":
                    hu_score, hu_fan = self.result_dict["hu_self"]
                    hepai_player_index = self.current_player_index
                    self.result_dict = {}

                    if is_lanshi:
                        # 蓝十改自摸：和牌者 +(n-1)*2p，其余每家 -2p。
                        changes = calculate_lanshi_score_changes(
                            (player.player_index for player in self.player_list),
                            hepai_player_index,
                            hu_score,
                        )
                        for player in self.player_list:
                            player.score += changes[player.player_index]
                    elif is_xiaolin or is_kshen:
                        # 小林规/K神规自摸：对另外三家各付 n，无基础 8 分
                        self.player_list[hepai_player_index].score += hu_score * 3
                        for i in self.player_list:
                            if i.player_index != hepai_player_index:
                                i.score -= hu_score
                    else:
                        # 标准国标自摸
                        changes = standard_score_changes(len(self.player_list), hepai_player_index, hu_score)
                        for player in self.player_list:
                            player.score += changes[player.player_index]

                    self.player_list[hepai_player_index].record_counter.zimo_times += 1
                    self.player_list[hepai_player_index].record_counter.recorded_fans.append(hu_fan)
                    self.player_list[hepai_player_index].record_counter.win_score += hu_score
                    self.player_list[hepai_player_index].record_counter.win_turn += self.xunmu

                # 荣和他家
                else:
                    if self.hu_class == "hu_first":
                        hu_score, hu_fan = self.result_dict["hu_first"]
                    elif self.hu_class == "hu_second":
                        hu_score, hu_fan = self.result_dict["hu_second"]
                    else:  # hu_third
                        hu_score, hu_fan = self.result_dict["hu_third"]
                    hepai_player_index = self.resolve_hepai_player_index(self.hu_class)
                    logger.info(f"和牌玩家索引{hepai_player_index}")
                    self.result_dict = {}

                    if is_lanshi:
                        # 蓝十改点和：和牌者 +(n-1)*2p，放铳者 -np，其余各 -p。
                        fangpao_index = self.current_player_index
                        changes = calculate_lanshi_score_changes(
                            (player.player_index for player in self.player_list),
                            hepai_player_index,
                            hu_score,
                            fangpao_index,
                        )
                        for player in self.player_list:
                            player.score += changes[player.player_index]
                    elif is_xiaolin:
                        # 小林规点和：全铳制，点和 x2，无基础 8 分
                        self.player_list[hepai_player_index].score += hu_score * 2
                        self.player_list[self.current_player_index].score -= hu_score * 2
                    elif is_kshen:
                        # K神规点和（小牌点炮无责）：12 分以下三家各付 n；
                        # 12 分以上两家各付 12，放铳者付 3n-24。自摸另分支：三家各付 n。
                        fangpao_index = self.current_player_index
                        self.player_list[hepai_player_index].score += hu_score * 3
                        if hu_score < 12:
                            for i in self.player_list:
                                if i.player_index != hepai_player_index:
                                    i.score -= hu_score
                        else:
                            for i in self.player_list:
                                if i.player_index != hepai_player_index and i.player_index != fangpao_index:
                                    i.score -= 12
                            self.player_list[fangpao_index].score -= hu_score * 3 - 24
                    else:
                        # 标准国标荣和
                        changes = standard_score_changes(len(self.player_list), hepai_player_index, hu_score, self.current_player_index)
                        for player in self.player_list:
                            player.score += changes[player.player_index]
                    
                    self.player_list[hepai_player_index].record_counter.dianhe_times += 1
                    self.player_list[hepai_player_index].record_counter.recorded_fans.append(hu_fan)
                    self.player_list[hepai_player_index].record_counter.win_score += hu_score
                    self.player_list[hepai_player_index].record_counter.win_turn += self.xunmu

                    self.player_list[self.current_player_index].record_counter.fangchong_times += 1
                    self.player_list[self.current_player_index].record_counter.fangchong_score += hu_score

                # 广播和牌结算结果
                # 获取所有人分数
                player_to_score = {}
                for i in self.player_list:
                    player_to_score[i.player_index] = i.score
                # 获取和牌显示中的 手牌 花牌 组合掩码
                he_hand = self.player_list[hepai_player_index].hand_tiles
                he_huapai = self.player_list[hepai_player_index].huapai_list
                he_combination_mask = self.player_list[hepai_player_index].combination_mask

                score_changes_dict = build_score_changes_dict(self.player_list, scores_before)
                from .combination_mask_view import build_revealed_angang_masks
                revealed_angang = None if transparent.enabled(self) else build_revealed_angang_masks(self.player_list)

                # 广播和牌结算结果
                await broadcast_result(self,
                                       hepai_player_index = hepai_player_index, # 和牌玩家索引
                                       player_to_score = player_to_score, # 所有玩家分数
                                       hu_score = hu_score, # 和牌分数
                                       hu_fan = hu_fan, # 和牌番种
                                       hu_class = self.hu_class, # 和牌类别
                                       hepai_player_hand = he_hand, # 和牌玩家手牌
                                       hepai_player_huapai = he_huapai, # 和牌玩家花牌列表
                                       hepai_player_combination_mask = he_combination_mask, # 和牌玩家组合掩码
                                       score_changes = score_changes_dict,
                                       revealed_angang_masks = revealed_angang,
                                       # 抢杠牌来自加杠者，不能由客户端沿用上一张弃牌的玩家。
                                       is_qianggang = is_qianggang,
                                       ron_discarder_index = self.current_player_index if self.hu_class != "hu_self" else None,
                                       hepai_tile = he_hand[-1],
                                       next_status = self.next_status,
                                       )
                # 显示和牌传参
                print(f"hu_class: {self.hu_class}, result_dict: {self.result_dict}")
                print(f"player_list_hand_tiles: {self.player_list[hepai_player_index].hand_tiles}")
                print(f"player_list_huapai_list: {self.player_list[hepai_player_index].huapai_list}")
                print(f"player_list_combination_mask: {self.player_list[hepai_player_index].combination_mask}")

            # 广播流局结算结果
            else:
                self.hu_class = "liuju"
                liuju_score_changes = build_score_changes_dict(self.player_list, scores_before)
                from .combination_mask_view import build_revealed_angang_masks
                revealed_angang = None if transparent.enabled(self) else build_revealed_angang_masks(self.player_list)
                tenpai_tiles = {}
                tenpai_hands = {}
                if self.sub_rule == "guobiao/standard":
                    for player in self.player_list:
                        if "peida" in player.tag_list:
                            continue
                        index = player.player_index
                        await evaluate_actions(self, refresh_waiting_tiles, index)
                        if player.waiting_tiles:
                            tenpai_tiles[index] = sorted(player.waiting_tiles)
                            tenpai_hands[index] = list(player.hand_tiles)
                await broadcast_result(self,
                                       hepai_player_index = None, # 和牌玩家索引
                                       player_to_score = None, # 所有玩家分数
                                       hu_score = None, # 和牌分数
                                       hu_fan = None, # 和牌番种
                                       hu_class = self.hu_class, # 和牌类别(流局)
                                       hepai_player_hand = None, # 和牌玩家手牌
                                       hepai_player_huapai = None, # 和牌玩家花牌列表
                                       hepai_player_combination_mask = None, # 和牌玩家组合掩码
                                       score_changes = liuju_score_changes,
                                       revealed_angang_masks = revealed_angang,
                                       tenpai_tiles = tenpai_tiles or None,
                                       tenpai_hands = tenpai_hands or None,
                                       next_status = self.next_status,
                                       )

            record_fulu_rounds_for_players(self.player_list)

            # 记录分数变更到每个玩家的 score_history
            # 计算每个玩家本局的分数变化并记录
            for player in self.player_list:
                score_change = player.score - scores_before[player.original_player_index]
                player.record_counter.round_score_total += score_change
                # 格式化为 +00、-00 或 0
                if score_change > 0:
                    score_change_str = f"+{score_change:02d}"
                elif score_change < 0:
                    score_change_str = f"-{abs(score_change):02d}"  # 负数如 -05
                else:
                    score_change_str = "0"
                player.score_history.append(score_change_str)
                # 与日麻对齐：记录该行对应的局号，供计分板局名列与预测占位使用
                player.round_number_history.append(self.current_round)

            # 牌谱记录本局各玩家分数变化 [p0, p1, p2, p3] 按 original_player_index 排列
            score_changes = build_score_changes_by_seat(self.player_list, scores_before)

            # 牌谱记录和牌/流局 + end 标记
            if self.hu_class in ["hu_self","hu_first","hu_second","hu_third"]:
                player_action_record_hu(self, hu_class=self.hu_class, hu_score=hu_score,
                                        hu_fan=hu_fan, hepai_player_index=hepai_player_index,
                                        score_changes=score_changes)
            else:
                player_action_record_liuju(self)
            player_action_record_round_end(self)

            # 局终：ready → 下一局或整场结束
            if self.next_status != "match_end":
                if self.hu_class == "liuju":
                    await asyncio.sleep(liuju_ready_wait_seconds(include_hand_reveal=bool(tenpai_hands)))
                else:
                    fan_count = len(hu_fan) if hu_fan else 0
                    await self.run_hu_result_ready_phase(fan_count)
                next_game_round_guobiao_switchseat(self)
                logger.info("重新开始下一局")
            else:
                logger.info("最后一局结束，不再推进局数")
                break
            # ↑ 重新开始下一局循环
        
        # 游戏结束所有局数
        logger.info("游戏结束")
        end_game_record(self)
        logger.info(f"最终游戏记录: {self.game_record}")

        # 终局排名：同分并列（竞赛排名 1,2,2,4），同分组内按开局原始风位排序
        assign_competition_final_ranks(self.player_list)
        if getattr(self, "duplicate_key", None):
            # Pending messages use this round's seat indices, including after a seat rotation.
            self.player_list.sort(key=lambda player: player.player_index)
        # 排位赛 PT 计算（同名次均摊其占用名次区间的加/扣分）
        from ...match.settlement import settle_ranked_game
        # The final hand is complete. An all-offline cleanup must not cancel its writes.
        self.finish_round_when_offline = True
        match_type = await run_with_pool_retry(settle_ranked_game, self)
        db = self.db_manager

        async def refresh_statistics(game_id, record, players, room_type, match_type):
            await run_with_pool_retry(db.store_guobiao_game_stats, game_id, players, room_type, match_type,
                                      len(record.get("game_round", {})))
            await run_with_pool_retry(db.store_guobiao_fan_stats, game_id, players, room_type, match_type)

        save_stats = refresh_statistics if self._records_standard_statistics() else None
        game_id = None
        try:
            game_id = await store_single_table_record(
                self.db_manager.store_guobiao_game_record,
                self.game_record,
                self.player_list,
                self.room_type,
                match_type,
                after_deferred_save=save_stats,
            )
        except Exception as e:
            logger.error(f"存储国标牌谱失败: {e}", exc_info=True)
        remember_local_record_detail(self, game_id, match_type)

        # 发送游戏结算信息
        await self.broadcast_game_end() # 广播游戏结束信息
        
        # 对局结束后：一次性下发完整牌谱给观战者，并结束观战增量服务
        if hasattr(self, 'spectator_manager'):
            await self.spectator_manager.send_final_record_and_close()
        
        # 结束游戏生命周期：使用统一的清理方法。
        # 排位匹配对局的匹配状态（承诺锁 / 游戏中人数 / 房间号）统一在 cleanup_game_state_complete
        # 内通过 match_manager.release_match 释放，无需在此单独处理。
        await self.game_server.gamestate_manager.cleanup_game_state_complete(gamestate_id=self.gamestate_id)

        if game_id and save_stats:
            await save_stats(game_id, self.game_record, self.player_list, self.room_type, match_type)
        logger.info(f"游戏实例已清理，room_id: {self.room_id},goodbye!")

    def _records_standard_statistics(self):
        return (self.sub_rule not in (SANMA_SUB_RULE, "guobiao/xiaolin", "guobiao/kshen", "guobiao/lanshi")
                and not (sixteen.enabled(self) or four_jokers.enabled(self) or blood_battle.enabled(self))
                and self.hepai_limit == 8 and not self.jinluo_mode and self.room_type != "events"
                and all(player.user_id > 10 for player in self.player_list))

    def resolve_hepai_player_index(self, hu_class: str) -> int:
        """与局终正和一致：由切牌者与 hu_class 推算实际和牌玩家座位索引。"""
        if hu_class == "hu_self":
            return self.current_player_index
        idx = next_current_num(self.current_player_index, len(self.player_list))
        if hu_class == "hu_first":
            return idx
        idx = next_current_num(idx, len(self.player_list))
        if hu_class == "hu_second":
            return idx
        return next_current_num(idx, len(self.player_list))

    async def run_hu_result_ready_phase(self, fan_count: int) -> None:
        """结算展示时长内进入 waiting_ready，与正常和牌局终流程一致。"""
        await run_synced_hu_ready_phase(self, fan_count, broadcast_ready_status)

    async def apply_cuohe_resume_after_ready(
        self, hepai_player_index: int, hu_class: str, is_qianggang: bool = False
    ) -> None:
        """错和 ready 结束后：陪打标记、回到本局继续打牌（荣和/抢杠错和不改 hand_tiles）。"""
        self.player_list[hepai_player_index].tag_list.append("peida")
        await self.broadcast_refresh_player_tag_list()

        # 清理错和残留
        self.hu_class = ""
        if is_qianggang:
            self.result_dict.pop(hu_class, None) # 其余抢杠者仍使用同一次算番结果
        else:
            self.result_dict = {}

        if hu_class == "hu_self":
            self.action_dict = await evaluate_actions(self, check_action_hand_action, self.current_player_index)
            self.game_status = "waiting_hand_action"
        elif hu_class in ("hu_first", "hu_second", "hu_third"):
            if is_qianggang:
                self.qianggang_responses[hepai_player_index] = "pass"
                self.action_dict = {i: [] for i in range(len(self.player_list))}
                for player_index, actions in self.qianggang_action_dict.items():
                    if "peida" in self.player_list[player_index].tag_list:
                        continue
                    response = self.qianggang_responses.get(player_index)
                    if response in ("hu_first", "hu_second", "hu_third"):
                        if not self.hu_class or self.action_priority[response] > self.action_priority[self.hu_class]:
                            self.hu_class = response
                    elif response is None:
                        self.action_dict[player_index] = list(actions)

                # 已提交的和牌不必再点击；只等待还没回复且优先级更高的候选。
                if self.hu_class:
                    for player_index, actions in self.action_dict.items():
                        if all(self.action_priority[action] <= self.action_priority[self.hu_class] for action in actions):
                            self.action_dict[player_index] = []
                if any(self.action_dict.values()):
                    self.game_status = "waiting_action_qianggang"
                elif self.hu_class:
                    self.game_status = "check_hepai"
                else:
                    # 候选耗尽后加杠才成立，由原玩家摸岭上牌。
                    self.jiagang_tile = None
                    self.result_dict = {}
                    self.qianggang_action_dict = {}
                    self.qianggang_responses = {}
                    self.game_status = "deal_card_after_gang"
            else:
                cut_tile = self.player_list[self.current_player_index].discard_tiles[-1]
                self.action_dict = await evaluate_actions(self, check_action_after_cut, cut_tile)
                if any(self.action_dict[i] for i in self.action_dict):
                    self.game_status = "waiting_action_after_cut"
                else:
                    self.game_status = "deal_card"
        else:
            logger.error(f"错和续局未知 hu_class={hu_class}")
            self.game_status = "deal_card"

        for player in self.player_list:
            await evaluate_actions(self, refresh_waiting_tiles, player.player_index)

    # ========== 观战系统方法（委托给观战管理器） ==========
    
    async def add_spectator(self, user_id: int, connection: Any):
        """添加观战玩家"""
        await self.spectator_manager.add_spectator(user_id, connection)
    
    async def remove_spectator(self, user_id: int):
        """移除观战玩家"""
        await self.spectator_manager.remove_spectator(user_id)


# 挂载广播方法于GuobiaoGameState实例
GuobiaoGameState.wait_action = wait_action
GuobiaoGameState.broadcast_game_start = broadcast_game_start
GuobiaoGameState.broadcast_ask_hand_action = broadcast_ask_hand_action
GuobiaoGameState.broadcast_ask_other_action = broadcast_ask_other_action
GuobiaoGameState.broadcast_do_action = broadcast_do_action
GuobiaoGameState.broadcast_result = broadcast_result
GuobiaoGameState.broadcast_game_end = broadcast_game_end
GuobiaoGameState.broadcast_switch_seat = broadcast_switch_seat
GuobiaoGameState.broadcast_refresh_player_tag_list = broadcast_refresh_player_tag_list
GuobiaoGameState.reconnected_send_pending_ask = reconnected_send_pending_ask
GuobiaoGameState.send_realtime_spectator_snapshot = send_realtime_spectator_snapshot

# 挂载功能函数于GuobiaoGameState实例
GuobiaoGameState.player_index_go_to = player_index_go_to
GuobiaoGameState.player_index_next = player_index_next
GuobiaoGameState.next_current_index = player_index_next
GuobiaoGameState.refresh_waiting_tiles = refresh_waiting_tiles
