using System;
using System.Collections.Generic;

public class LoginRequest { // 登录请求
    public string login_type = "username";
    public string type;
    public string username;
    public string password;
    public bool is_tourist; // 是否为游客登录
}

public class CreateGBRoomRequest {
    public bool hongque_colourless = true;
    public int hongque_min_fan;
    public int hongque_min_points; // 创建国标房间请求
    public bool unlimited_rounds;
    public bool claim_protection = true;
    public string type;
    public string rule;
    public string sub_rule;
    public string roomname; // 服务器期望的字段名
    public int gameround; // 服务器期望的字段名
    public int roundTimerValue; // 服务器期望的字段名
    public int stepTimerValue; // 服务器期望的字段名
    public bool tips;
    public bool count_tips;
    public bool pointer_tips = true;
    public string password;
    public string duplicate_key; // 数据库中的复式牌墙密钥
    public bool use_flowers = true; // 国标花牌；复式由保存的牌墙覆盖
    public bool joker_multi_wait;
    public string no_joker_bonus = "add8";
    public bool black_flower_progressive = true;
    public bool tian_di_ren_he; // 标准国标/三人国标/血战：天地人和各 8 番
    public bool jinluo_mode;
    public string jinluo_weather = "dragon_pairs";
    public string random_seed; // 场景复现主种子：64 位 hex 字符串，空或 "0" 表示关
    public bool open_cuohe; // 是否开启错和
    public int cuohe_type; // 错和形式：0=错和者-30/其余+10，1=错和者-40/其余+0（仅国标）
    public int hepai_limit; // 起和番限制
    public bool tourist_limit; // 游客限制
    public bool allow_spectator; // 允许观战
    public bool tactical_call; // 战术鸣牌（国标/青雀）
    public string hepai_way; // 和牌方式 head_bump / multi_ron（虹雀使用）
    public string event_id; // 赛事房间：有则 room_type=events
}

public class CreateShanghaiRoomRequest : CreateGBRoomRequest {
    public Dictionary<string, object> detailed_config;
}

public class CreateRiichiRoomRequest { // 创建立直麻将房间请求
    public bool claim_protection;
    public Dictionary<string, object> detailed_config;
    public string type;
    public string rule;
    public string sub_rule;
    public string roomname;
    public int gameround;
    public int roundTimerValue;
    public int stepTimerValue;
    public bool tips;
    public bool count_tips;
    public bool pointer_tips = true;
    public bool dora_tips = true;
    public string password;
    public string random_seed; // 场景复现主种子：64 位 hex 字符串，空或 "0" 表示关
    public bool open_cuohe; // 是否开启错和（日麻：向其余三家各赔 3000 并重打本局；国标：罚分后继续本局）
    public int hepai_limit; // 自定义起和番数，低于该番数视为错和
    public bool red_dora; // 是否启用赤宝牌
    public int starting_score;
    public bool allow_kuikae; // 是否允许食替（吃什么打什么）
    public bool open_xiru; // 是否西入
    public bool open_tobi; // 是否击飞
    public string hepai_way; // 和牌方式：head_bump / multi_ron / three_ron_abort
    public bool tourist_limit;
    public bool allow_spectator;
    public string event_id; // 赛事房间：有则 room_type=events
}

public class CreateSichuanRoomRequest { // 创建四川麻将（血战到底）房间请求
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public bool? real_time;
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public bool? hide_moqie;
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public int? tactical_grace_seconds;
    public string wall_source;
    public string duplicate_key;
    public int? duplicate_round_count;
    public bool duplicate_sync_mode;
    public bool reuse_training_room;
    public bool claim_protection = true;
    public string type;
    public string rule;
    public string sub_rule;
    public string roomname;
    public int gameround;
    public int roundTimerValue;
    public int stepTimerValue;
    public bool tips;
    public bool count_tips;
    public bool pointer_tips = true;
    public bool show_moqie_hint;
    public string password;
    public string random_seed; // 场景复现主种子：64 位 hex 字符串，空或 "0" 表示关
    public bool tourist_limit;
    public bool allow_spectator;
    public bool tactical_call; // 战术鸣牌
    public bool blood_battle; // 血战到底：开=和牌后续打至三家和或流局；关=一家和牌即结束本盘
    public int hepai_limit; // 四川默认 0 番，允许平和
    public string event_id; // 赛事房间：有则 room_type=events
}

public class CreateChangshaRoomRequest { // 创建长沙麻将房间请求
    public int exchange_selection_seconds = 30;
    public int first_exchange_wait_seconds = 2;
    public bool early_birds_enabled;
    public bool big_hu_points_enabled;
    public int? exchange_round_count;
    public bool claim_protection = true;
    public string type;
    public string rule;
    public string sub_rule;
    public string roomname;
    public int gameround;
    public int roundTimerValue;
    public int stepTimerValue;
    public bool tips;
    public bool count_tips;
    public bool pointer_tips = true;
    public string password;
    public string random_seed;
    public bool tourist_limit;
    public bool allow_spectator;
    public bool tactical_call;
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
    public string event_id; // 赛事房间：有则 room_type=events
}

public class CreateTaiwanRoomRequest { // 创建台湾麻将房间请求
    public string type;
    public string rule;
    public string sub_rule;
    public string roomname;
    public int gameround;
    public int roundTimerValue;
    public int stepTimerValue;
    public bool tips;
    public bool count_tips;
    public bool pointer_tips = true;
    public string password;
    public string random_seed;
    public bool tourist_limit;
    public bool allow_spectator;
    public bool open_cuohe;
    public int cuohe_type;
    public string event_id;
    public Dictionary<string, object> detailed_config; // 馆规详细配置
}

public class GetRoomListRequest { // 获取房间列表请求
    public string type;
    public bool show_tip; // True=手动刷新显示tips，False=静默刷新
    public string event_id;
}

public class SyncMyRoomRequest { // 同步当前玩家房间状态（重连后拉取权威房间信息）
    public string type;
    public int duplicate_lobby_version = 1;
}

public class JoinRoomRequest { // 加入房间请求
    public string type;
    public int duplicate_lobby_version = 1;
    public string room_id;
    public string password;
}

public class LeaveRoomRequest { // 离开房间请求
    public string type;
    public string room_id;
}

public class StartGameRequest { // 开始游戏请求
    public int? roster_revision;
    public string type;
    public string room_id;
}

public class SendChineseGameTileRequest { // 发送国标游戏牌请求
    public string type;
    public bool? cutClass;
    public int TileId;
    public int cutIndex;
    public string gamestate_id; // 游戏状态ID
    public int? action_tick; // 本次切牌所回应的询问帧；服务端用于丢弃过期提交
}

public class SendActionRequest {
    public string settlement_id;
    public string choice_id; // 发送国标游戏操作请求
    public string type; // 消息类型 "send_action"
    public string action; // 操作类型 "cut" "chi_left" "chi_mid" "chi_right" "peng" "gang" "angang" "hu" "buhua"
    public int? targetTile; // 暗杠目标牌 加杠目标牌
    public bool? cutClass; // 切牌类型
    public int? TileId; // 切牌
    public string gamestate_id; // 游戏状态ID
    public int? chiComboIndex; // 立直麻将赤宝牌吃牌候选索引，默认 0 表示优先非赤 5
    public int? action_tick; // 本次操作所回应的询问帧；服务端用于丢弃战术鸣牌前的过期提交
    public int[] selectedTiles; // 四川 血流选三张：选择的三张真实牌 ID
}

public class SetRyuukyokuTenpaiRequest {
    public string type;
    public string gamestate_id;
    public bool tenpai;
}

public class GetRecordListRequest { // 获取游戏记录请求
    public string type;
    public int limit = 20;
    public int offset = 0;
    public bool favorites_only;
}

public class UpdateRecordFavoriteRequest {
    public string type;
    public string game_id;
    public bool is_favorite;
}

public class GetLeaderboardRequest { // 获取国标段位排行榜请求
    public string rule = "guobiao", data_request_id;
    public string type;
}

public class GetPlayerInfoRequest { // 获取玩家信息请求
    public string type;
    public string userid;
}

public class GetGuobiaoStatsRequest { // 获取国标统计数据请求
    public string type;
    public string userid;
    public bool need_player_info; // 是否需要玩家信息（第一次加载时需要）
}

public class GetRiichiStatsRequest { // 获取立直统计数据请求
    public string type;
    public string userid;
    public bool need_player_info; // 是否需要玩家信息（第一次加载时需要）
}

public class GetQingqueStatsRequest { // 获取青雀统计数据请求
    public string type;
    public string userid;
    public bool need_player_info; // 是否需要玩家信息（第一次加载时需要）
}



public class SendReleaseVersionRequest {
    public int table_sync_version = 1; // 发送发布版本号与发行版声明请求
    public string type;
    public int release_version;
    public int base_version; // 非安卓端发送 0，不参与框架版本判断
    public string version_declaration;
}

public class GetServerStatsRequest { // 获取服务器统计信息请求
    public string type;
}

public class PingRequest { // 心跳/延迟测量请求 服务器原样回传 client_ts
    public string type;
    public string table_epoch;
    public long table_seq;
    public long client_ts; // 客户端发送时刻(毫秒)
}

public class ReconnectRequest { // 重连请求
    public string type;
    public bool reconnect;
}

public class AddBotToRoomRequest { // 添加机器人请求
    public string type;
    public string room_id;
    public int? seat_index;
}

public class KickPlayerFromRoomRequest { // 房主移除玩家请求
    public string type;
    public string room_id;
    public int target_user_id;
    public int? seat_index;
}

public class SetReadyRequest { // 设置准备状态请求
    public int? roster_revision;
    public string type;
    public string room_id;
    public bool ready;
}

public class GetSpectatorListRequest { // 获取观战列表请求
    public string type;
}

public class AddSpectatorRequest { // 添加观战请求
    public string type;
    public string gamestate_id;
}

public class RemoveSpectatorRequest { // 移除观战请求
    public string type;
    public string gamestate_id;
}

public class SendStickerRequest {
    public string type;
    public string gamestate_id;
    public string sticker;
}

public class VoteStartRequest {
    public int? deal_id; // 和掉绑定实际发牌序号
    public string type;
    public string gamestate_id;
    public string vote_type; // "pause" / "end"
}

public class VoteResponseRequest {
    public string exchange_vote_id; // 换六张投票回传服务端标识
    public string type;
    public string gamestate_id;
    public string vote; // "agree" / "refuse"
}

public class VoteResumeRequest { // 解除暂停
    public string type;
    public string gamestate_id;
}

public class CreateFreeRoomRequest {
    public bool pointer_tips = true;
    public string type;
    public string rule;
    public string sub_rule;
    public string roomname;
    public string password;
    public string random_seed;
    public bool tourist_limit;
    public bool wall_wan;
    public bool wall_tong;
    public bool wall_suo;
    public bool wall_winds;
    public bool wall_dragons;
    public bool wall_flowers;
}
