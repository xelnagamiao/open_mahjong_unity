// 5.Response 接收数据类型

using System.Collections.Generic;
using Newtonsoft.Json;

[System.Serializable]
public sealed class RegionalTurnInfo {
    public float transfer_seconds;
    public bool self_has_draw_slot;
    public bool opening_action_taken;
    public int[][] dealings, buried, revealed, first_waits_by_player, kong_reveals;
    public int[] transfer, passed, sent_kong, natural_draws, first_waits, declared_ready;
    public int[] ready_discards, passed_fan_by_player;
    public Dictionary<int, int[]> ready_hands;
    public int[][] passed_by_player;
    public bool[] after_kong;
    public bool discard_after_kong;
    public string phase;
    public int? payer, claim_tile, dealer;
}

[System.Serializable]
public sealed class FourJokersHintSnapshot {
    public string sub_rule = "guobiao/four_jokers";
    public int[] hand, waits;
    public string[] melds;
    public Dictionary<int, int[]> discard_waits;
}

public class WashizuHandLayout {
    public int round_index;
    public int revision;
    public int[] tiles;
    public int[] keys;
    public int drawn_key;
    public bool draw_pinned;
}

public class DuplicateMatchInfo {
    public bool? sync_mode;
    public string waiting_for;
    public int? comparison_remaining_ms;
    public int current_board;
    public int table_completed_boards;
    public string id;
    public string status;
    public string table;
    public bool waiting;
    public string scoring;
    public int planned_boards;
    public int completed_boards;
    public int[] scores;
    public int[] small_scores;
    public int[] imp_scores;
    public string[] waiting_tables;
    public List<DuplicateBoardResult> boards;
}
public class DuplicateTableResult { public int[] delta; }
public class DuplicateBoardResult {
    public Dictionary<string, DuplicateTableResult> tables;
    public int number;
    public int[] raw_difference;
    public int[] scores;
    public int[] small_scores;
    public int[] imp_scores;
}

public class SichuanDuplicateLobbyInfo {
    public int version;
    public int[] waiting;
    public bool can_edit;
}

public class RoomInfo {
    public bool real_time;
    public int tactical_grace_seconds = 5;
    public string wall_source;
    public SichuanDuplicateLobbyInfo duplicate_lobby;
    public bool unlimited_rounds;
    public string duplicate_match_id;
    public string duplicate_table;
    public string duplicate_peer_room_id;
    public string duplicate_status;
    public string duplicate_scoring;
    public bool? duplicate_sync_mode;
    public int[] team_by_seat;
    public int[] team_role_by_seat;
    public int roster_revision;
    public bool? use_flowers; // 旧消息缺省含花，蓝十始终无花
    public bool joker_multi_wait;
    public string no_joker_bonus = "add8";
    public bool black_flower_progressive = true;
    public bool tian_di_ren_he;
    public bool jinluo_mode;
    public string jinluo_weather = "dragon_pairs";
    public bool is_duplicate;
    public int duplicate_round_count;
    public string duplicate_wall_type;
    public string room_id;
    public string instance_id;
    public string room_type;
    public string room_rule;
    public string sub_rule;       // 子规则，如 guobiao/standard、guobiao/xiaolin、qingque/standard
    public int hepai_limit;       // 起和番限制
    public bool tourist_limit;    // 是否限制游客加入
    public bool allow_spectator;  // 是否允许观战
    public int max_player;
    public int[] player_list;
    public int[] seat_list; // 固定座位，-1 为空位；player_list 保留入房顺序
    public int[] ready_list; // 已准备玩家的 user_id 列表（房主不计入，机器人默认已准备不入列）
    // key: user_id (string in JSON) -> setting
    public Dictionary<string, UserSettings> player_settings;
    public bool has_password;
    public bool tips;
    public bool count_tips;
    public bool pointer_tips = true;
    public bool dora_tips = true;
    public string host_name;
    public int host_user_id; // 空赛事房可为 0（无房主）；服务端勿再发 null
    public string room_name;
    public int game_round;
    public int round_timer;
    public int step_timer;
    public bool is_game_running; // 游戏是否正在运行
    public string bot_speed = "fast"; // instant / fast / medium / slow，整桌机器人共用
    public bool is_player_set_random_seed; // 场景复现：是否玩家指定主种子
    public bool open_cuohe; // 是否开启错和
    public int cuohe_type; // 国标/台湾错和形式，由房间列表返回
    public bool show_moqie_hint; // 手摸切灰显（河牌摸切灰、手切正常）
    public bool hide_moqie; // 川麻血战复式：不区分手摸切，所有出牌按手切处理
    public bool tactical_call; // 战术鸣牌（国标/青雀）
    public bool claim_protection; // 鸣牌保护（国标/青雀）
    public bool? red_dora;  // 立直麻将专属：是否启用赤宝牌
    public int? starting_score; // 立直麻将起始点数
    public bool? allow_kuikae; // 立直麻将专属：是否允许食替
    public bool? open_xiru; // 立直麻将专属：是否西入
    public bool? open_tobi; // 立直麻将专属：是否击飞
    public string hepai_way; // 立直麻将专属：和牌方式 head_bump / multi_ron / three_ron_abort
    public bool? blood_battle; // 四川麻将专属：是否开启血战到底
    public int open_kong_replacement_count;
    public bool initial_hu_si_xi;
    public bool initial_hu_ban_ban_hu;
    public bool initial_hu_que_yi_se;
    public bool initial_hu_liu_liu_shun;
    public bool initial_hu_san_tong;
    public int bird_count;
    public bool dealer_bird;
    public bool base_score_no_dealer;
    public int small_hu_score;
    public int big_hu_score;
    public bool small_hu_self_draw_only;
    public string score_cap_type = "none";
    public int score_cap_value;
    public int? exchange_round_count;
    public bool wall_wan;
    public bool wall_tong;
    public bool wall_suo;
    public bool wall_winds;
    public bool wall_dragons;
    public bool wall_flowers;
    public Dictionary<string, object> detailed_config; // 当前规则的详细配置
    public string event_id; // 赛事房间关联的赛事 ID
}

public class ChangshaRuleSettings {
    public bool small_hu_self_draw_only;
    public string score_cap_type = "none";
    public int score_cap_value;
    public int[] open_kong_dice;
    public int[] open_kong_wall_positions;
    public int? open_kong_player;
    public int[] open_kong_tiles;
    public int? exchange_round_count;

    public static ChangshaRuleSettings FromGameInfo(GameInfo info) {
        return info?.detailed_config == null ? new ChangshaRuleSettings()
            : JsonConvert.DeserializeObject<ChangshaRuleSettings>(JsonConvert.SerializeObject(info.detailed_config)) ?? new ChangshaRuleSettings();
    }
}

public class EventListEntry {
    public string team_icon_url;
    public string event_id;
    public string name;
    public string status;
    public string role;
    public string kind;
    public string description;
    public string created_at, planned_start_at, planned_end_at;
    public int? member_count;
    public bool is_registered;
    public EventEntrySummary entry_summary;
}

public class EventEntrySummary {
    public bool forbid_tourist;
    public string min_rank;
    public string max_rank;
    public bool has_join_code;
    public bool member_can_create_room;
    public bool auto_approve;
    public bool unregistered_can_create_room;
    public bool unregistered_can_ready;
    public string create_room_permission;

    public string ResolvedCreateRoomPermission() {
        if (create_room_permission == "all"
            || create_room_permission == "registered"
            || create_room_permission == "admin") {
            return create_room_permission;
        }
        if (unregistered_can_create_room) return "all";
        if (member_can_create_room) return "registered";
        return "admin";
    }
}

public class EventAnnouncementInfo {
    public long announcement_id;
    public string title;
    public string body;
    public string created_at;
}

public class EventRegistrationInfo {
    public string event_id;
    public int user_id;
    public string status;
    public string contact;
    public string remark;
    public string review_note;
}

public class EventReadyPlayer {
    public string event_id;
    public int user_id;
    public string username;
    public string ready_at;
}

public class EventDetailInfo {
    public string team_icon_url;
    public string event_id;
    public int created_by;
    public string name;
    public string description;
    public string status;
    public string kind;
    public string my_role;
    public bool is_admin;
    public bool is_ready;
    public int ready_count;
    public string created_at;
    public string closed_at;
    public string planned_start_at;
    public string planned_end_at;
    public EventRegistrationInfo registration;
    public EventEntrySummary entry_summary;
    public EventAnnouncementInfo[] announcements;
}

public class GameEndInfo {
    public SichuanMatchSettlementInfo sichuan_match; // 显示游戏结束结果
    public DuplicateMatchInfo duplicate_match;
    public bool is_duplicate;
    public int duplicate_round_count;
    public string duplicate_wall_type;
    public int[] duplicate_remaining_tiles; // 复式个人牌山余牌，按原始座位 0..3 排列
    public string master_seed; // 主种子（256 位，JSON 为十进制或 hex 字符串）
    public string commitment; // 承诺值
    public string salt; // 盐字符串
    public Dictionary<string, Dictionary<string, object>> player_final_data; // endgame数据，键为玩家标识（国标为座位索引，可能并列名次），value 含 username、rank、score、pt 等；展示请以 value["rank"] 排序
    public RecordDetail record_detail; // 终局附带完整牌谱；旧客户端无此字段，会忽略
}

public class ShowResultInfo {
    public int[] big_hu_points;
    public bool sichuan_grouped_endgame;
    public SichuanBoardSettlementInfo sichuan_settlement;
    public SingaporeInfo singapore_info;
    public WuhanInfo wuhan_info;
    public WuhanHints wuhan_hints;
    public HangzhouInfo hangzhou_info;
    public string hangzhou_win_source;
    public Newtonsoft.Json.Linq.JObject hangzhou_fan_details;
    public HongzhongInfo hongzhong_info;
    public GuangdongTips guangdong_tips;
    public bool? guangdong_chicken;
    public GuangdongResult guangdong_result;
    public ShenyangInfo shenyang;
    public ChangchunInfo changchun;
    public Dictionary<int, int[]> revealed_hands;
    public GuizhouInfo guizhou_info;
    public YixingInfo yixing_info;
    public MalaysiaInfo malaysia_info;
    public MalaysiaHints malaysia_hints;
    public NanjingInfo nanjing_info;
    public FuzhouInfo fuzhou_info;
    public FuzhouHints fuzhou_hints;
    public NanjingHints nanjing_hints;
    public WenzhouInfo wenzhou_info;
    public NanchangInfo nanchang_info;
    public ShangraoInfo shangrao_info;
    public BeijingInfo beijing_info;
    public DuocaiInfo duocai_info;
    public Dictionary<int,int> guizhou_round_changes;
    public Dictionary<int,int[]> guizhou_end_hands;
    public Dictionary<int,int[]> wenzhou_end_hands;
    public Dictionary<int,int[]> nanchang_end_hands;
    public Dictionary<int,int[]> shangrao_end_hands;
    public Dictionary<int,int[]> beijing_end_hands;
    public ShowResultInfo[] beijing_settlements;
    public Dictionary<int,int[]> duocai_end_hands;
    public GuizhouFan[] guizhou_fan_details;
    public YixingScoreInfo yixing_fan_details;
    public Dictionary<int,int> yixing_round_changes;
    public Dictionary<int,int> nanjing_round_changes;
    public FilipinoInfo filipino_info;
    public VietnameseInfo vietnamese_info;
    public HongKongInfo hongkong_info;
    public string hongkong_flower_win;
    public Dictionary<int,int> hongkong_round_changes;
    public string blood_battle_step;
    public int? blood_event_id;
    public string blood_end_reason;
    public Dictionary<int, int> blood_round_changes; // 显示结算结果
    public int hepai_player_index; // 和牌玩家索引
    public Dictionary<int, int> player_to_score; // 所有玩家分数
    public double hu_score; // 和牌分数
    public string[] hu_fan; // 和牌番种
    public string hu_class; // 和牌类别
    public int[] hepai_player_hand; // 和牌玩家手牌
    public int[] hepai_player_huapai; // 和牌玩家花牌列表
    public int[][] hepai_player_combination_mask; // 和牌玩家组合掩码
    public int action_tick;
    public int? base_fu; // 古典麻将：基础副数
    public string[] fu_fan_list; // 古典麻将：副番名列表

    // 立直麻将扩展字段
    public int? han;                          // 总番数
    public int? fu;                           // 符数
    public int? aka_count;                    // 赤宝牌数量
    public int? dora_count;                   // 表宝牌数量
    public int? ura_dora_count;               // 里宝牌数量
    public int[] dora_indicators;            // 宝牌指示牌（结算快照，含本局已翻开的杠宝牌）
    public int[] ura_dora_indicators;        // 里宝牌指示牌
    public int? honba;                        // 本场数
    public int? riichi_sticks_collected;      // 和牌者收走的立直棒数
    public Dictionary<int, int> score_changes; // 点数变化 {original_player_index: delta}，全规则通用
    public Dictionary<int, int> score_history_changes; // 日麻计分板局差，含已付立直棒；键为 original_player_index
    public int[] initial_hu_dice;
    public int[] initial_hu_bird_seats;
    public Dictionary<string, int>[] initial_hu_payer_details;
    public int[] bird_tiles;
    // 荒牌流局：各家听牌张 {player_index: [tile_id, ...]}，未听家不出现；以及是否发生不听罚符
    public Dictionary<int, int[]> tenpai_tiles;
    public Dictionary<int, int[]> tenpai_hands; // 荒牌流局：听牌家的实际手牌，用于倒牌展示
    public bool? exhaustive_penalty;
    public int[] nagashi_mangan_winners;
    // 战术鸣牌：和牌字体动画/音效已在申请阶段播放，结算时跳过
    public bool? silent;
    // 国标局终亮杠：{player_index: [[2,tile,...], ...]}
    public Dictionary<int, int[][]> revealed_angang_masks;
    // 浪涌麻将：和牌基础点乘倍数后的收分（不含本场/供托）；倍数已含浪潮 +1
    public int? langyong_multiplier;
    public int? langyong_scored_points;
    // 立直责任支付说明：大明杠岭上包付时为责任者座位及原因。
    public int? pao_liable_player_index;
    public string pao_type;
    public int[] kansai_chips;
    // 四川麻将：定缺完成广播携带的各家定缺花色 {player_index: suit(1万/2饼/3条)}
    public Dictionary<int, int> player_to_dingque;
    // 四川麻将·血战到底：本盘是否继续（多家和牌逐次结算）、本次和牌玩家、是否自摸
    public bool? round_continues;
    public int? win_player_index;
    public bool? is_zimo;
    public int? hepai_tile;                       // 和牌张（自摸时仅和牌者可见真实 id）
    public bool? multi_ron;                       // 一炮多响事件标志（客户端每家补花区摆 1 张变暗牌）
    public Dictionary<int, int[]> simultaneous_hu_hands; // 多家和首条结算：全部赢家手牌，统一倒牌
    public bool? skip_hand_reveal;                // 后续赢家只播结算面板，不重复倒牌
    public bool? is_qianggang;                    // 抢杠和：透明克隆加杠牌，不提前收走
    public bool? recycle_discard;                 // 和牌动画结束后回收河牌（多响仅最后一家为 true）
    public bool? suppress_hand_reveal;            // 血战：和牌时不展开手牌
    public bool? defer_score_settlement;          // 血战：和牌时不展示分数，终局再结算
    public int? ron_discarder_index;              // 点炮/一炮多响：点炮者 seat
    public Dictionary<int, int[]> liuju_hu_hands; // 查牌：已和玩家完整手牌
    public int? cha_payer_index;                  // 查牌：没叫/花猪向已和玩家付分的付款方
    // 四川麻将·流局结算：查大叫/查花猪/退税分变与听牌信息
    public Dictionary<int, int> cha_dajiao_changes;
    public Dictionary<int, int> tenpai_max_fan;
    public int[] hua_zhu_players;
    public Dictionary<int, int> gang_refund_changes;
    public Dictionary<int, int[]> tenpai_tiles_sichuan;
    public Dictionary<int, string> liuju_status; // 流局未和家展示状态 {player_index: "ting"/"no_ting"/"hua_zhu_passive"/"hua_zhu_active"/"hua_zhu"(旧)}
    public Dictionary<int, int[]> liuju_hands;    // 流局未和家手牌（亮牌+状态面板用）
    public string liuju_step;                     // reveal_hu/settle_hu/chajiao/final（cha_refund 已并入 chajiao）
    public bool liuju_status_final;               // 流局逐家状态是否为最后一条
    public bool liuju_refund;                     // 该查叫面板内含刮风下雨退税（加“退税”标签 +0.5s）
    /// <summary>本条结算后下一步："round_continue" | "round_end_by_ready" | "match_end"。</summary>
    public string next_status;
}

public class ShowShuheWeiInfo { // 数和尾结算信息
    public Dictionary<int, int> player_fu; // 各玩家副数 {player_index: fu}
    public Dictionary<int, int> player_to_score; // 结算后各玩家总分
    public Dictionary<int, int> score_changes; // 数和尾分数变化
    public Dictionary<int, string[]> player_fan; // 各玩家番型列表（未和牌玩家通常为空）
    public Dictionary<int, string[]> player_fu_types; // 各玩家副种列表
    public string hu_class; // 本局和牌类型
    public int? hepai_player_index; // 和牌玩家索引（无和牌为空）
    public int[] hepai_player_hand; // 和牌玩家手牌
    public int[][] hepai_player_combination_mask; // 和牌玩家组合掩码
    /// <summary>本条结算后下一步："round_continue" | "round_end_by_ready" | "match_end"。</summary>
    public string next_status;
}


public sealed class SbrExchangeWindow {
    public int tile;
    public bool draw, kong, robbing, last, heaven, earth;
}

public class XueliuExchangeInfo {
    public int[] outgoing_tiles;
    public int[] dice;
    public bool cards_face_down;
    public int direction;
    public int stage;
    public int[] active_players;
    public bool selection_done;
    public int teammate_suit;
    public int outgoing_suit;
    public bool animating;
    public float animation_seconds;
}

public class AskHandActionGBInfo {
    public SbrExchangeWindow sbr_window;
    public DuocaiChoice[] duocai_choices;
    public int[] riichi_cut_tiles;
    public bool? opening_buhua_complete;
    public Dictionary<string,int[]> fuzhou_declaration_candidates;
    public FourJokersHintSnapshot four_jokers_hints;
    public WuhanInfo wuhan_info;
    public WuhanHints wuhan_hints;
    public bool? lajihe_passed_win;
    public XueliuExchangeInfo xueliu_exchange;
    public HangzhouInfo hangzhou_info;
    public JiujiangInfo jiujiang_info;
    public SingaporeInfo singapore_info;
    public JiujiangHints jiujiang_hints;
    public SingaporeHints singapore_hints;
    public Newtonsoft.Json.Linq.JObject exchange_six_info;
    public HongzhongHints hongzhong_hints;
    public GuangdongTips guangdong_tips;
    public ShenyangInfo shenyang;
    public ChangchunInfo changchun;
    public Dictionary<string, int[]> kong_candidates; // 询问手牌操作
    public GuizhouInfo guizhou_info;
    public YixingInfo yixing_info;
    public MalaysiaInfo malaysia_info;
    public MalaysiaHints malaysia_hints;
    public NanjingInfo nanjing_info;
    public FuzhouInfo fuzhou_info;
    public FuzhouHints fuzhou_hints;
    public NanjingHints nanjing_hints;
    public WenzhouInfo wenzhou_info;
    public NanchangInfo nanchang_info;
    public ShangraoInfo shangrao_info;
    public BeijingInfo beijing_info;
    public DuocaiInfo duocai_info;
    public Dictionary<string,int[]> guizhou_kong_tiles;
    public string[] action_list; // 操作列表
    public int remaining_time; // 剩余局时
    public int? step_remaining; // 重连补发的剩余步时；缺省则叠房间完整步时
    public int? remaining_time_ms; // 可选精确预算，缺省兼容整数秒
    public int? step_remaining_ms;
    public int player_index; // 玩家索引
    public int remain_tiles; // 剩余牌数 只有摸牌以后牌堆牌数会减少
    public int[] forced_cut_tiles;
    public int action_tick;
    public string deal_tile_type; // 当前手牌询问对应的摸牌来源
    // 立直麻将：可立直切牌候选 {tile_id: [waiting_tile_id, ...]}，仅 action_list 含 riichi_cut 时下发
    public Dictionary<int, int[]> riichi_candidate_cuts;
    // 立直麻将：吃后切牌阶段的禁切牌列表（食替规则），客户端用于变暗与禁点
    public int[] forbidden_cut_tiles;
    // 台湾麻将：应计入哪种听牌资格。
    public string ready_qualification;
}

public class AskOtherActionGBInfo {
    public SbrExchangeWindow sbr_window;
    public GuangdongTips guangdong_tips;
    public DuocaiChoice[] duocai_choices;
    public Dictionary<string,int[]> fuzhou_declaration_candidates; // 询问切牌后操作
    public string[] action_list; // 操作列表
    public int remaining_time; // 剩余局时
    public int? step_remaining; // 重连补发的剩余步时；缺省则叠房间完整步时
    public int? remaining_time_ms; // 可选精确预算，缺省兼容整数秒
    public int? step_remaining_ms;
    public int cut_tile; // 切牌
    public int action_tick;
    // 立直麻将赤宝牌吃牌候选：键为方向 "chi_left"/"chi_mid"/"chi_right"，值为每条候选的两张真实牌 ID（含 105/205/305）
    public System.Collections.Generic.Dictionary<string, int[][]> chi_candidates;
    // 战术鸣牌：True 时表示申请阶段对更高优先级行为的再次询问；倒计时仍用 remaining_time
    public bool? is_tactical_recheck;
    public Newtonsoft.Json.Linq.JObject exchange_six_info;
    // 川麻复式：real_time 为独立短等待，waiting_draw 为已结束但仍可鸣牌；缺省保持原计时。
    public string claim_wait_mode;
    public double? claim_seconds_remaining;
    public int? player_index; // 询问/关闭通知对应的座位
}

public class DoActionInfo {
    public int? duocai_meld_index,duocai_wall_position;
    public int? shangrao_burnt_tile;
    public Dictionary<int, WashizuHandLayout> washizu_layouts;
    public MalaysiaInfo malaysia_info;
    public MalaysiaHints malaysia_hints;
    public int? malaysia_meld_index, malaysia_redeemed_tile;
    public WuhanInfo wuhan_info;
    public WuhanHints wuhan_hints;
    public int? draw_from_seat;
    public Dictionary<int, int[]> washizu_hands; // public projection: glass IDs and zero for opaque copies
    public bool? lajihe_passed_win;
    public HangzhouInfo hangzhou_info;
    public JiujiangInfo jiujiang_info;
    public SingaporeInfo singapore_info;
    public JiujiangHints jiujiang_hints;
    public SingaporeHints singapore_hints;
    public Newtonsoft.Json.Linq.JObject exchange_six_info;
    public HongzhongHints hongzhong_hints; // 执行操作
    public WenzhouInfo wenzhou_info;
    public NanchangInfo nanchang_info;
    public ShangraoInfo shangrao_info;
    public BeijingInfo beijing_info;
    public DuocaiInfo duocai_info;
    public GuangdongPublicState guangdong_state;
    public GuangdongTips guangdong_tips;
    public ShenyangInfo shenyang;
    public ChangchunInfo changchun;
    public string[] action_list;
    public int[] duplicate_remaining_tiles; // 非复式省略；0 表示该家牌山已摸完
    public int[] sichuan_wall_masks; // 四面 3D 牌墙占位；原始东南西北，低 14 位，不含牌面
    public int action_player;
    public int action_tick;
    public int? cut_from_player;      // 鸣牌（吃/碰/明杠）必填：被认走的打牌者座位索引；切牌等其它动作可空
    public bool? sea_bottom_discard;  // 长沙海底牌翻开后进入牌河
    public int? cut_tile;           // 可空类型
    public int? tile_count; // 权威可摸牌墙余数；七墩保留会随补牌变化。
    public bool? concealed_discard; // 暗扣报听弃牌；他家 cut_tile 为0。
    public int[] cut_tiles;
    public int? cut_tile_index;     // 可空类型
    public bool? cut_class;         // 可空类型
    public bool? is_timeout_action; // 服务端等待超时后代为执行的切牌
    public int? deal_tile;          // 可空类型
    public bool transfer_face_down; // 自由模式暗面转移；未知牌值为 0，旧服务端默认为明面。
    public int[] transfer_slots;
    public bool free_face_down;
    public int[] deal_tiles;
    public int? buhua_tile;         // 可空类型
    public string combination_target; // 可空类型
    public int[] combination_mask;  // 数组可以为null
    public bool? is_riichi_horizontal; // 立直规则：本张弃牌是否横置（含立直宣告 + 立直牌被吃后续横）
    // 战术鸣牌：True 时表示这是申请阶段广播，仅播放发声与字体动画，不应用状态变化
    public bool? is_claim;
    // 战术鸣牌：True 时表示这是申请阶段后的静默实际行为，仅应用状态变化，不播放发声与字体动画
    public bool? silent;
    // 暗杠/加杠：True=摸杠（末张参与），False=手杠
    public bool? is_mo_gang;
    // 补花：True=摸补（末张花牌），False=手补
    public bool? is_mo_buhua;
    // 花胡转移后的花牌归属者；为空时等同 action_player。
    public int? buhua_recipient;
    // 四川刮风下雨：即时分变 {player_index: delta}
    public Dictionary<int, int> gang_score_changes;
    public string gang_score_type; // guafeng / xiayu1 / xiayu2
    // 台湾麻将：应计入哪种听牌资格。
    public string ready_qualification;
}

public class PlayerInfo {
    public DuocaiMeld[] duocai_melds;
    public int[] duocai_hand_backs;
    public int[][] duocai_meld_backs;
    public int duocai_riichi;
    public bool? has_draw_slot;
    public int? team_id;
    public string team_role;
    public int[] known_concealed_discards; // 房间信息中单个玩家信息
    public string username;             // 玩家名
    public int user_id;                  // 玩家uid
    public int hand_tiles_count;        // 手牌数量
    public int[] hand_tiles;            // 手牌
    public int[] discard_tiles;         // 弃牌 (改为int数组)
    public int[] discard_origin_tiles;        // 理论弃牌
    public string[] combination_tiles;  // 组合牌
    public WenzhouMeldRecord[] meld_records;
    public int[][] combination_mask;   // 组合牌掩码（二维数组，每个副露的掩码是一个子数组）

    public int remaining_time;          // 剩余时间
    public int player_index;            // 东南西北位置 (改为player_index)
    public int original_player_index;   // 原始玩家索引 东南西北 0 1 2 3
    public int score;                   // 得分
    public int[] huapai_list;           // 花牌列表
    public int title_used;              // 使用的称号ID
    public int character_used;          // 使用的角色ID
    public int profile_used;            // 使用的头像ID
    public int avatar_frame_used;
    public int voice_used;              // 使用的音色ID
    public string[] score_history;      // 分数历史变化列表，每局记录 +？、-？ 或 0
    public int[] round_number_history;  // 实际每手对应局数（支持连庄重复）
    public string[] tag_list;           // 标签列表
    public string[] initial_hu_types;   // 长沙麻将起手胡类型
    public bool[] discard_riichi_flags; // 立直规则：与 discard_tiles 同序的横置标记，重连/牌谱重建时还原横置弃牌
    public bool[] discard_moqie_flags; // 与 discard_tiles 同序的摸切标记，重连时还原河牌摸切灰显
    public bool? riichi_accepted;        // 宣言牌响应结束且已付供托，重连时据此还原立直棒
    public int dingque_suit;            // 四川麻将：定缺花色（1万/2饼/3条，0=未定缺），重连/初始同步
    public int? hu_order;
    public int? blood_hu_tile;
    public int? blood_hu_source;
    public bool? blood_hu_zimo;
    public bool? blood_hu_multi;
    public bool? is_hu;                 // 四川麻将·血战到底：该玩家本盘是否已和牌退场
    public bool? has_won;               // 血流：曾经和牌但仍留桌
    public int? win_count;
    public bool? post_hu_lock;          // 血流：和后仅允许摸切
    public int[] xueliu_throw_tiles;    // 血流：开局甩掉的三张
    public int[] sbr_received_tiles;
}

public class WashizuDoublesInfo {
    public int[] team_by_player_index;
    public string[] team_role_by_player_index;
    public Dictionary<int, int> captain_scores;
}

public class GameInfo {
    public RegionalTurnInfo regional_turn;
    public NewChineseInfo new_chinese;
    public SanhuaInfo sanhua;
    public bool real_time;
    public int tactical_grace_seconds = 5;
    public bool unlimited_rounds;
    public UnlimitedRoundInfo unlimited_info;
    public WashizuDoublesInfo washizu_doubles;
    public FourJokersHintSnapshot four_jokers_hints;
    public Dictionary<int, WashizuHandLayout> washizu_layouts;
    public WuhanInfo wuhan_info;
    public WuhanHints wuhan_hints;
    public DuplicateMatchInfo duplicate_match;
    public Dictionary<int, int[]> washizu_hands; // public projection: glass IDs and zero for opaque copies
    public bool? lajihe_passed_win;
    public SichuanTeamsInfo sichuan_teams;
    public HangzhouInfo hangzhou_info;
    public HongzhongInfo hongzhong_info;
    public JiujiangInfo jiujiang_info;
    public SingaporeInfo singapore_info;
    public JiujiangHints jiujiang_hints;
    public SingaporeHints singapore_hints;
    public Newtonsoft.Json.Linq.JObject exchange_six_info;
    public HongzhongHints hongzhong_hints; // 游戏开始时传递房间信息
    public GuangdongPublicState guangdong_state;
    public GuangdongTips guangdong_tips;
    public ShenyangInfo shenyang;
    public ChangchunInfo changchun;
    public GuizhouInfo guizhou_info;
    public YixingInfo yixing_info;
    public MalaysiaInfo malaysia_info;
    public MalaysiaHints malaysia_hints;
    public NanjingInfo nanjing_info;
    public FuzhouInfo fuzhou_info;
    public FuzhouHints fuzhou_hints;
    public NanjingHints nanjing_hints;
    public WenzhouInfo wenzhou_info;
    public NanchangInfo nanchang_info;
    public ShangraoInfo shangrao_info;
    public BeijingInfo beijing_info;
    public DuocaiInfo duocai_info;
    public FilipinoInfo filipino_info;
    public VietnameseInfo vietnamese_info;
    public HongKongInfo hongkong_info;
    public Dictionary<string,HongKongWait[]> hongkong_waits;
    public Dictionary<string,WenzhouWait[]> wenzhou_waits;
    public Dictionary<string,NanchangWait[]> nanchang_hints;
    public ShangraoHints shangrao_hints;
    public BeijingHints beijing_hints;
    public DuocaiHints duocai_hints;
    public bool? use_flowers;
    public bool joker_multi_wait;
    public string no_joker_bonus = "add8";
    public bool black_flower_progressive = true;
    public bool tian_di_ren_he;
    public bool jinluo_mode;
    public string jinluo_weather = "dragon_pairs";
    public bool is_duplicate;
    public int duplicate_round_count;
    public string duplicate_wall_type;
    public int[] duplicate_remaining_tiles; // 开局/重连的个人牌山余牌，按原始座位 0..3 排列
    public int[] sichuan_wall_masks;
    public int room_id;                 // 房间ID
    public string gamestate_id;         // 游戏状态ID（用于发送游戏操作请求）
    public bool tips;                   // 是否提示
    public bool count_tips;
    public bool pointer_tips = true;
    public bool dora_tips = true;
    public int current_player_index;    // 当前玩家索引
    public int action_tick;             // 操作帧
    public int max_round;               // 最大局数
    public int tile_count;              // 牌山剩余牌数
    public string commitment;           // 承诺值（对局内广播，256 位）
    public string salt;                   // 盐字符串
    public int current_round;           // 当前轮数
    public int step_time;               // 步时
    public int round_time;              // 局时
    public string match_queue_type;     // 当前牌桌的匹配队列；旧数据允许缺省
    public string match_tier;
    public string room_type;            // 房间类型（custom/match等）
    public string room_rule;            // 房间规则（guobiao/qingque等）
    public string sub_rule;             // 子规则（如 guobiao/standard、guobiao/xiaolin），用于番表显示
    public int? hepai_limit;           // 起和番限制
    public bool open_cuohe;             // 是否开启错和
    public bool show_moqie_hint;        // 手摸切灰显
    public bool hide_moqie;             // 川麻血战复式：不区分手摸切
    public bool tactical_call;          // 战术鸣牌（国标/青雀）
    public bool claim_protection;       // 鸣牌保护（国标/青雀）
    public bool isPlayerSetRandomSeed;  // 是否设置随机种子
    public int[] player_entry_order;    // shuffle 前对局入场顺序 user_id[4]
    public PlayerInfo[] players_info;   // 玩家信息列表
    public int[] self_hand_tiles;       // 当前玩家手牌 (可选)

    // 立直麻将扩展字段
    public int? honba;                  // 本场棒数
    public int? riichi_sticks;          // 场供立直棒数
    public int[] dora_indicators;      // 初始宝牌指示牌
    public int[] kan_dora_indicators;  // 杠宝牌指示牌
    public string hepai_way;            // 和牌方式 head_bump / multi_ron / three_ron_abort
    public bool? red_dora;              // 是否启用赤宝牌
    public int? dealer_index;           // 当前亲家索引
    public int? view_player_index;      // 实时观战视角座位（客户端作为 self 渲染）
    public ShowResultInfo blood_battle_result;
    public bool? blood_battle;          // 四川麻将：是否开启血战到底
    public Dictionary<string, object> xueliu_rule_profile;
    public int sbr_exchange_direction;
    public float? exchange_receipt_seconds;
    public int? open_kong_replacement_count;
    public bool? initial_hu_si_xi;
    public bool? initial_hu_ban_ban_hu;
    public bool? initial_hu_que_yi_se;
    public bool? initial_hu_liu_liu_shun;
    public bool? initial_hu_san_tong;
    public int? bird_count;
    public bool? dealer_bird;
    public bool? base_score_no_dealer;
    public int? small_hu_score;
    public int? big_hu_score;
    public Dictionary<string, object> detailed_config; // 当前规则的详细配置
}

public class SwitchSeatInfo { // 换位信息
    public int current_round;           // 当前局数
}

public class RefreshPlayerTagListInfo { // 刷新玩家标签列表信息
    public Dictionary<int, string[]> player_to_tag_list; // 玩家索引到标签列表的映射 {player_index: tag_list}
    // 宣告只播放语音；成立时同步立直棒和绝对分数。
    public GuangdongTips guangdong_tips;
    public int? riichi_declared_player_index;
    public int? riichi_accepted_player_index;
    public Dictionary<int, int> player_to_score;
    public int? riichi_sticks;
}

public class ReadyStatusInfo {
    public HangzhouInfo hangzhou_info; // 准备状态信息
    public GuizhouInfo guizhou_info;
    public YixingInfo yixing_info;
    public MalaysiaInfo malaysia_info;
    public MalaysiaHints malaysia_hints;
    public NanjingInfo nanjing_info;
    public FuzhouInfo fuzhou_info;
    public FuzhouHints fuzhou_hints;
    public NanjingHints nanjing_hints;
    public WenzhouInfo wenzhou_info;
    public NanchangInfo nanchang_info;
    public ShangraoInfo shangrao_info;
    public BeijingInfo beijing_info;
    public DuocaiInfo duocai_info;
    public int action_tick;
    public FilipinoInfo filipino_info;
    public VietnameseInfo vietnamese_info;
    public HongKongInfo hongkong_info;
    public bool can_cut_pull;
    public Dictionary<int, bool> player_to_ready; // 玩家索引到准备状态的映射 {player_index: ready}
}
public class PlayerRecordInfo { // 玩家对局记录信息
    public string table_id;            // 复式比赛中的开室或闭室
    public int user_id;                 // 用户ID
    public string username;            // 用户名
    public int? score;                  // 旧牌谱可能没有结算分数
    public int? rank;                   // 旧牌谱可能没有名次
    public int? original_player_index;  // 开局原始风位 0东1南2西3北
    public int? title_used;             // 使用的称号ID（可为空）
    public int? character_used;        // 使用的角色ID（可为空）
    public int? profile_used;           // 使用的头像ID（可为空）
    public int? avatar_frame_used;
    public int? voice_used;            // 使用的音色ID（可为空）
}

public class RecordInfo {
    [Newtonsoft.Json.JsonIgnore] public Newtonsoft.Json.Linq.JObject metadata;
    public Newtonsoft.Json.Linq.JObject match_summary;
    public string game_id;              // 对局ID（base62字符串）
    public string rule;                 // 规则类型（GB/JP）
    public string sub_rule;             // 子规则（如 guobiao/standard、guobiao/xiaolin、qingque/standard）
    public string match_type;           // 局数类型（如 1/4、2/4、4/4_rank），用于区分全庄战、半庄战、天梯等
    public string match_queue_type;     // 排位队列（如 beginner_quanzhuang），可选
    public string created_at;           // 创建时间
    public PlayerRecordInfo[] players;  // 对局玩家信息
    public bool is_favorite;            // 当前用户是否收藏
    public string note;                 // 当前用户的牌谱备注
}

public class RecordDetail { // 完整的游戏牌谱记录（按ID查询时返回）
    public Newtonsoft.Json.Linq.JObject local_table_metadata;
    public string selected_table_id;
    public Newtonsoft.Json.Linq.JObject legacy_cursor_map;
    public string wall_source;
    public bool is_duplicate;
    public string duplicate_key;
    public string game_id;              // 对局ID（base62字符串）
    public bool cloud_saved;            // 服务端确认已保存云端；旧牌谱缺少字段时默认 false
    public string rule;                 // 规则类型（GB/JP）
    public string sub_rule;             // 子规则（如 guobiao/standard、guobiao/xiaolin、qingque/standard）
    public Newtonsoft.Json.Linq.JObject record; // 完整的比赛牌谱
    public string created_at;           // 创建时间
    public PlayerRecordInfo[] players;  // 该游戏的4个玩家信息（按排名排序）
    public string match_type;           // 局数类型（本地牌谱用）
    public bool perspective;            // 客户端视角记录：他家未公开牌为 0
}

public static class DuplicateWallDisplay {
    public static string TypeName(string wallType) {
        switch (wallType) {
            case "training": return "训练牌山";
            case "manual": return "手动牌山";
            case "seed": return "复现牌山";
            case "key": return "密钥牌山";
            default: return "复式牌墙";
        }
    }
}

public class PlayerStatsInfo { // 玩家统计数据信息（单个规则和模式的统计）
    public string rule;                 // 规则标识（GB/JP）
    public string mode;                // 数据模式
    public int? total_games;           // 总对局数
    public int? total_rounds;          // 累计回合数
    public int? win_count;             // 和牌次数
    public int? self_draw_count;       // 自摸次数
    public int? deal_in_count;         // 放铳次数
    public int? total_fan_score;       // 累计番数
    public int? total_win_turn;       // 累计和巡
    public int? total_fangchong_score; // 累计放铳分
    public int? first_place_count;    // 一位次数
    public int? second_place_count;    // 二位次数
    public int? third_place_count;    // 三位次数
    public int? fourth_place_count;    // 四位次数
    public int? fulu_round_count;      // 副露局数
    public int? cuohe_count;           // 错和次数（国标）
    public int? total_round_score;     // 累计小局净得分（国标局均点分子）
    public Dictionary<string, int> fan_stats; // 番种统计数据（字段名 -> 次数）
    public Dictionary<string, int> riichi_details; // 日麻立直、流局和点数原始计数
}

public class TitleDefinition {
    public int title_id;
    public string name;
    public string description;
    public bool is_enabled;
    public int sort_order;
}

public class TitleGrant {
    public int title_id;
    public string granted_at;
}

public class TitleState {
    public int user_id;
    public int equipped_title_id = 1;
    public TitleDefinition[] catalog;
    public TitleGrant[] owned;
}

public class TitleChange {
    public int user_id;
    public int title_id;
}

public class UserSettings { // 用户设置信息（称号、头像、角色、音色）
    public int user_id;                // 用户ID
    public string username;            // 用户名
    public int title_id;              // 称号ID
    public int profile_image_id;      // 使用的头像ID
    public int avatar_frame_id;
    public int character_id;          // 选择的角色ID
    public int voice_id;              // 选择的音色ID
}

public class RuleStatsResponse { // 单个规则的统计数据响应
    public string rule;                    // 规则标识（guobiao/riichi）
    public PlayerStatsInfo[] history_stats; // 历史统计数据列表（按模式分组）
    public Dictionary<string, int> total_fan_stats; // 汇总番种统计数据（普通对局，所有模式总和）
    public Dictionary<string, int> ranked_fan_stats; // 天梯对局(_rank)番种统计（仅国标）
}

public class RuleRating {
    public string rule, system, rank_name;
    public float rank_score, elo = 1500;
    public int games;
}

public class PlayerInfoResponse { // 玩家信息响应（包含所有统计数据）
    public Dictionary<string, RuleRating> ratings;
    public int user_id;                // 用户ID
    public UserSettings user_settings; // 用户设置信息
    public PlayerStatsInfo[] gb_stats; // 国标麻将统计数据列表
    public PlayerStatsInfo[] jp_stats; // 立直麻将统计数据列表
    public string guobiao_rank;        // 国标段位
    public float guobiao_score;        // 国标分数
}

public class UserConfig { // 用户游戏配置信息（音量等）
    public int user_id;                // 用户ID
    public int volume;                 // 音量设置（0-100）
}

public class RankData { // 段位数据（登录时同步）
    public Dictionary<string, RuleRating> ratings;
    public string guobiao_rank;
    public float guobiao_score;
    public bool is_sponsor;
    public bool is_beginner_qualified;
    public bool is_intermediate_qualified;
    public bool is_advanced_qualified;
    public bool is_mcrpl_qualified;
}

public class QueueStatusEntry { // 单个队列的状态
    public int waiting;
    public int playing;
}

public class LoginInfo { // 登录信息
    public int user_id;                // 用户ID
    public string username;             // 用户名
    public string userkey;              // 用户名对应的秘钥
    public bool is_tourist;             // 是否为游客账户
}

public class MessageInfo { // 消息信息
    public string title;    // 消息标题
    public string content;  // 消息内容
    public int required_release_version; // 旧服务器未提供时为 0
    public int required_base_version;
}

public class ServerStatsInfo { // 服务器统计信息
    public int online_players;  // 在线人数
    public int waiting_rooms;   // 等待房间数（自定义房间）
    public int venue_waiting_rooms = -1; // 旧服务器未提供时显示未知
    public int playing_rooms;   // 进行房间数（自定义房间）
    public int match_playing_games;  // 进行中的排位匹配对局数
}

public class SpectatorInfo { // 观战信息
    public string match_id;
    public string table_id;
    [Newtonsoft.Json.JsonIgnore] public SpectatorInfo[] paired_tables;
    public string rule;         // 规则类型（guobiao/qingque）
    public string sub_rule;     // 子规则类型（guobiao/standard等）
    public string player1_name; // 玩家1 用户名
    public string player2_name; // 玩家2 用户名
    public string player3_name; // 玩家3 用户名
    public string player4_name; // 玩家4 用户名
    public string gamestate_id; // 游戏状态ID
    public string event_id;
    public string room_type;
    public string match_queue_type;
    public string match_tier;
    public int[] team_by_player_index;
    public int? current_round;  // 圈内局号，连庄不递增
    public int? total_rounds;   // 计划总副数；0 表示不限局数，null 表示未知
}

public class FriendInfo { // 好友 / 关注信息
    public int user_id;           // 被关注者的 user_id
    public string username;        // 用户名
    public int profile_image_id;   // 头像 ID
    public string state;           // "offline" / "online" / "in_game"
    public string gamestate_id;    // 仅当 state == "in_game" 时有值
}

public class FriendRequestInfo { // 好友申请信息
    public int user_id;
    public string username;
    public int profile_image_id;
    public int created_at; // unix 秒，拒绝后再申请会得到新值
}

public class RealtimeSpectatorEntry { // 实时观战者条目
    public int user_id;
    public string username;
}

public class LeaderboardEntry { // 国标段位排行榜条目
    public string rule = "guobiao", system = "grade", rank_name;
    public float rank_score, elo = 1500;
    public int games;
    public int rank_position;
    public int user_id;
    public string username;
    public int profile_image_id;
    public string guobiao_rank;
    public float guobiao_score;
}

public class StickerInfo {
    public int player_index; // 当局座位索引（兼容旧逻辑）
    public int original_player_index; // 开局固定风位，结算换座期间按此定位面板
    public string sticker;
}

public class VoteInfo {
    public string exchange_vote_id; // 换六张和掉或提前看鸟
    public string phase;            // idle/voting/pause_pending/paused/resume_countdown/end_countdown
    public string vote_type;        // "pause" / "end"
    public int agree;               // 换六张专属投票包含机器人
    public int refuse;              // 拒绝人数（仅真人）
    public int total;               // 所需票数
    public int countdown;           // 当阶段倒计时初值（秒），客户端本地递减
    public Dictionary<string, string> votes; // {player_index: "agree"/"refuse"/"none"/"bot"}
    public string reason;           // 取消原因等提示
}

[System.Serializable]
public class HongqueMeldInfo {
    public string kind;
    public string[] tiles;
    public int from_player;
    public string claimed_tile;
}

[System.Serializable]
public class HongqueCandidateInfo {
    public string id;
    public string kind;
    public string[] tiles;
    public string[] hand_tiles;
    public int priority;
    public int meld_index;
    public string[][] groups;
    public int @base;
    public int fan_total;
    public int points;
    public HongqueFanInfo[] fans;
    public HongqueKongStepInfo[] kong_steps;
}

[System.Serializable]
public class HongqueKongStepInfo {
    public int meld_index;
    public string[] hand_tiles;
    public string[] tiles;
}

[System.Serializable]
public class HongqueEventInfo {
    public int id;
    public string type;
    public int player;
    public int from_player;
    public string tile;
    public string[] tiles;
    public string[] hand_tiles;
    public string kind;
    public string base_kind;
    public int meld_index;
    public string claimed_tile;
    public bool online;
    public bool cut_class;
    public bool silent;
    public int[] players;
}

[System.Serializable]
public class HongqueRoundResultInfo {
    public string reason;
    public int[] winner_indices;
    public HongqueWinnerResultInfo[] winners;
    public Dictionary<int, int> score_changes;
    public Dictionary<int, int> scores;
    public bool silent;
    public bool multi_ron;
}

[System.Serializable]
public class HongqueFanInfo {
    public string name;
    public int value;
    public int count;
    public int total;
}

[System.Serializable]
public class HongqueWinnerResultInfo {
    public Dictionary<int, int> score_changes;
    public int player;
    public string[] hand;
    private string winningTile;
    [JsonIgnore] public bool HasWinningTile { get; private set; }
    public string winning_tile {
        get => winningTile;
        set { winningTile = value; HasWinningTile = true; }
    }
    public string[][] partition;
    public string[][] groups;
    public int @base;
    public HongqueFanInfo[] fans;
    public int fan_total;
    public int points;
    public HongqueMeldInfo[] melds;
}

[System.Serializable]
public class HongqueScoreHintInfo {
    public string status_label;
    public string tile;
    public int @base;
    public int fan_total;
    public int points;
    public HongqueFanInfo[] fans;
    public bool self_draw_only; // 只能自摸和（杠和听牌），客户端据此黄色叠底
}

[System.Serializable]
public class HongqueWinHintContext {
    public string tile;
    public bool self_draw;
    public bool before_first_discard;
    public bool wall_empty;
}

[System.Serializable]
public class HongquePlayerInfo {
    public int index;
    public int user_id;
    public string username;
    public int hand_count;
    public string[] hand;
    public string[] discards;
    public HongqueMeldInfo[] melds;
    public int score;
    public int supplements;
    public bool online;
    public int title_used;
    public int profile_used;
    public int avatar_frame_used;
    public int character_used;
    public int voice_used;
    public string[] score_history;
    public int[] round_number_history;
}

[System.Serializable]
public class HongqueStateInfo {
    public string sub_rule = "hongque/v1.6";
    public bool hongque_colourless = true;
    public int hongque_min_fan;
    public int hongque_min_points;
    public string match_queue_type;
    public string match_tier;
    public bool pointer_tips = true;
    public HongqueEventInfo pending_draw;
    public HongqueEventInfo last_discard;
    public string sync_mode;
    public int room_id;
    public string room_type;
    public string phase;
    public int round;
    public int max_round;
    public int dealer;
    public int current_player;
    public int wall_count;
    public int you;
    public int action_tick;
    public int remaining_time;
    public int step_remaining;
    public int round_time;
    public int step_time;
    public bool tips;
    public bool count_tips;
    public string message;
    public HongqueRoundResultInfo round_result;
    public HongqueEventInfo[] events;
    public string[] hand;
    public string[] legal_actions;
    public HongqueCandidateInfo[] candidates;
    public HongqueScoreHintInfo win_hint;
    public HongqueWinHintContext local_win_context;
    public string[] waiting_tiles;
    public HongqueScoreHintInfo[] waiting_hints;
    public HongquePlayerInfo[] players;
}

public class FreeTableInfo {
    public FreeTransferTileInfo[] transfer_tiles;
    public Dictionary<string, int> hand_counts;
    public Dictionary<string, int[]> river_tokens;
    public Dictionary<string, int[]> flower_tokens;
    public Dictionary<string, string> votes;
    public int? transfer_tile;
    public bool transfer_face_down;
    public int score_revision;
    // Null for state synchronization and older servers; set only for accepted table actions.
    public int? actor_player_index;
    public Dictionary<string, int> scores;
    public Dictionary<string, bool> revealed;
    public int? revealed_player_index;
    public int[] revealed_hand;
    public int? last_river_player;
    public int? last_river_tile;
}

public class FreeTransferTileInfo {
    public int slot;
    public int tile;
    public bool face_down;
    public int token;
}

public class RecentPlacement {
    public string game_id;
    public string ended_at;
    public int rank;
    public string match_type;
}

public class GuobiaoBigWin {
    public string game_id;
    public string ended_at;
    public int total_fan;
    public string fan_name;
    public string[] fans;
    public string win_type;
    public int winning_tile;
    public int[] concealed_tiles;
    public int[][] melds;
    public int[] flower_tiles;
    public int[][] combination_mask;
    public int round_index;
    public int action_index;
}

public class PlayerRecentCategory {
    public RecentPlacement[] placements;
    public GuobiaoBigWin big_win;
}

public class PlayerRecentRecordsResponse {
    public int user_id;
    public string request_id;
    public Dictionary<string, Dictionary<string, PlayerRecentCategory>> rules;
}

[System.Serializable]
public sealed class DealerChoiceInfo {
    public int dealer_index;
    public string selected;
    public double available_in_ms, remaining_ms;
}

[System.Serializable]
public sealed class SettlementSyncInfo {
    public DealerChoiceInfo dealer_choice;
    public string gamestate_id, round_id, result_id, phase;
    public int sequence, revision;
    public bool restore;
    public double? remaining_ms, deadline_ms;
    public double server_time_ms;
    public Dictionary<int, bool> player_to_ready;
}

public class Response {
    private static readonly Newtonsoft.Json.JsonSerializerSettings LosslessRecordSettings = new Newtonsoft.Json.JsonSerializerSettings {
        DateParseHandling = Newtonsoft.Json.DateParseHandling.None
    };

    public static string ReadMessageType(string json) => ReadEnvelopeString(json, "type");

    public static string ReadEnvelopeString(string json, string property) {
        using (var reader = new Newtonsoft.Json.JsonTextReader(new System.IO.StringReader(json))) {
            while (reader.Read()) {
                if (reader.TokenType != Newtonsoft.Json.JsonToken.PropertyName || reader.Depth != 1) continue;
                bool matches = (string)reader.Value == property;
                if (!reader.Read()) break;
                if (matches) return reader.Value as string;
                reader.Skip();
            }
        }
        return null;
    }

    public static Response Decode(string json) =>
        Newtonsoft.Json.JsonConvert.DeserializeObject<Response>(json, LosslessRecordSettings);

    public static Response Decode(string json, string type) => Decode(json);

    public string table_epoch, table_sync_id;
    public long table_seq;
    public bool table_needs_baseline;
    public int table_sync_version;
    public Newtonsoft.Json.Linq.JObject[] table_events;
    public LobbyParty party;
    public LobbyFriendInvite party_invite; // 所有后端的返回数据都由Response类接收
    public bool? timeout_auto_moqie;
    public bool? active;
    public SettlementSyncInfo settlement_sync;
    public Response[] settlement_restore;
    public Dictionary<int, WashizuHandLayout> washizu_layouts;
    public int? hand_order_request_id;
    public DuplicateMatchInfo duplicate_match_info;
    [Newtonsoft.Json.JsonIgnore]
    public double? received_monotonic; // 本机收件时间，禁止从网络字段赋值
    public string rating_rule, data_request_id;
    public string invite_request_id;
    public RoomInviteInfo invite_info;
    public Newtonsoft.Json.Linq.JObject exchange_six_event;
    // 消息头
    public string type; // 消息类型
    public bool success; // 消息是否成功
    public string message; // 消息内容
    public string gamestate_id; // 对局状态标识
    public string reason;
    public string room_id;
    public string room_instance_id;
    public bool show_tip; // room/get_room_list 时回显：True=显示刷新成功tips
    // 消息体
    public MessageInfo message_info; // 用于返回消息信息
    public RoomInfo[] room_list; // 返回房间列表
    public RoomInfo room_info; // 返回单个房间信息
    public GameInfo game_info; // gameinfo用于开始游戏 其中包含player_info
    public AskHandActionGBInfo ask_hand_action_info; // 国标游戏中询问切片补花暗杠自摸
    public AskOtherActionGBInfo ask_other_action_info; // 国标游戏中询问吃碰杠和
    public DoActionInfo do_action_info; // 国标游戏中执行操作
    public ShowResultInfo show_result_info; // 国标游戏中显示结算结果
    public ShowShuheWeiInfo show_shuhewei_info; // 古典麻将数和尾结算
    public GameEndInfo game_end_info; // 国标游戏中显示游戏结束结果
    public SwitchSeatInfo switch_seat_info; // 国标游戏中换位信息
    public RefreshPlayerTagListInfo refresh_player_tag_list_info; // 刷新玩家标签列表信息
    public ReadyStatusInfo ready_status_info; // 准备状态信息
    public RecordInfo[] record_list; // 返回游戏记录列表（元数据）
    public RecordDetail record_detail; // 返回单个完整牌谱记录
    public string game_id; // 更新收藏时回传牌谱ID
    public bool is_favorite; // 更新收藏后回传
    public PlayerInfoResponse player_info; // 返回玩家信息
    public RuleStatsResponse rule_stats; // 返回单个规则的统计数据
    public PlayerRecentRecordsResponse player_recent_records;
    public LoginInfo login_info; // 返回登录信息
    public UserSettings user_settings; // 返回用户设置信息
    public string request_id;
    public bool allow_live;
    public TitleState title_state;
    public RewardReceipt reward_receipt;
    public bool reward_retryable;
    public InventoryState inventory_state;
    public WalletState wallet_state;
    public ShopOffer[] shop_offers;
    public WalletEntry[] wallet_entries;
    public bool commerce_retryable;
    public int commerce_status;
    public string order_id;
    public long total_minor;
    public InventoryItem[] inventory_catalog;
    public InventoryAppearance[] inventory_appearances;
    public bool inventory_retryable;
    public MailEntry[] mails;
    public MailEntry mail;
    public int unread_count;
    public bool mail_retryable;
    public TitleDefinition[] title_catalog;
    public TitleChange[] title_changes;
    public UserConfig user_config; // 返回用户游戏配置信息
    public RankData rank_data; // 返回段位数据
    public ServerStatsInfo server_stats; // 返回服务器统计信息
    public SpectatorInfo[] spectator_list; // 返回观战列表
    public Dictionary<string, QueueStatusEntry> queue_status; // 匹配队列状态
    public Dictionary<string, int> match_rule_player_counts;
    public string my_queue; // 当前玩家所在等待队列（get_queue_status / join_queue_done）
    public string[] my_queues;
    public string match_queue_type;
    public long? match_revision;
    public string match_request_id;
    public int? match_player_count;
    public bool match_committed; // 已匹配成功且对局尚未结束
    public long client_ts; // pong 消息回传：客户端发送 ping 的时间戳（毫秒）
    // 好友 / 关注 / 实时观战
    public FriendInfo[] friend_list;             // 关注列表
    public FriendRequestInfo[] friend_request_list; // 好友申请列表
    public int? friend_count;                    // 当前关注人数
    public int? friend_max;                      // 关注上限
    public string realtime_request_id;           // 实时观战请求 ID
    public int? realtime_from_user_id;           // 发起者 user_id
    public string realtime_from_username;        // 发起者 username
    public int? realtime_to_user_id;             // 接收者 user_id
    public string realtime_to_username;          // 接收者 username
    public string realtime_gamestate_id;         // 关联对局 gamestate_id
    public RealtimeSpectatorEntry[] realtime_spectators; // 当前实时观战者列表
    public int[] dora_indicators; // update_dora 顶层字段：初始宝牌指示牌
    public int[] kan_dora_indicators; // update_dora 顶层字段：杠宝牌指示牌
    public LeaderboardEntry[] leaderboard_list; // 国标段位排行榜
    public int leaderboard_self_position;
    public StickerInfo sticker_info; // 对局表情包广播
    public UnlimitedRoundInfo unlimited_info;
    public VoteInfo vote_info; // 房间对局投票暂停/结束状态同步
    public HongqueStateInfo hongque_state; // 虹雀开局/重连数据或实时增量
    public FreeTableInfo free_table_info; // 自由模式桌面附加状态
    public EventListEntry[] event_list; // 当前用户可建房的 active 赛事列表
    public EventDetailInfo event_detail;
    public EventReadyPlayer[] ready_players;
    public EventRegistrationInfo[] registration_list;
}

public class UnlimitedRoundPlayer {
    public int user_id;
    public string username;
}

public class UnlimitedRoundInfo {
    public int revision;
    public bool enabled;
    public bool finishing;
    public int current_round;
    public List<UnlimitedRoundPlayer> withdrawn_players;
    public UnlimitedRoundPlayer returned_player;
    public float countdown;
}
