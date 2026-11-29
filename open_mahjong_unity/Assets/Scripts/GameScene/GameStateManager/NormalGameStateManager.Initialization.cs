using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public partial class NormalGameStateManager {
    // 初始化游戏
    public void InitializeGame(bool success, string message, GameInfo gameInfo){
        lastAskHandPlayerIndex = -1;
        // 新对局（gamestate_id 变化）才清空本地结算快照；同一场对局的下一局 game_start 不应清空，
        // 否则会抹掉已累积的主番快照（国标每局都会广播 game_start），导致计分板主番列整列变 —。
        // 重连时若本地快照行数与服务端 score_history 不一致，仍清空以免与分值行错位。
        bool isNewMatch = string.IsNullOrEmpty(gamestateId) || gamestateId != gameInfo.gamestate_id;
        List<RoundSettlementSnapshot> preservedHistory = !IsRealtimeSpectator
            ? AutoReconnect.ConsumePreservedSettlementHistory(gameInfo.gamestate_id)
            : null;
        bool hasRestoredHistory = preservedHistory != null && preservedHistory.Count > 0;
        if (isNewMatch) {
            GameSceneUIManager.ResetRealtimeSpectatorUi();
            ClearRoundSettlementHistory();
            if (hasRestoredHistory) {
                roundSettlementHistory.AddRange(preservedHistory);
            }
            ClearStickerMutes();
        }
        if (!IsRealtimeSpectator) {
            PlayerSession.Current.SetGameSession(gameInfo.gamestate_id, gameInfo.room_id.ToString());
        } else {
            PlayerSession.Current.SetGamestateId(gameInfo.gamestate_id);
        }

        gamestateId = gameInfo.gamestate_id;
        // 0.切换窗口
        MatchStateManager.Instance.StopQueueing();
        MatchNetworkManager.Instance.ResetMatchLock();

        MatchFoundedPanel.Instance?.StopCountdownAndHide();
        GameHost.Current.SwitchWindow("game"); // 切换到游戏场景

        // A reconnect snapshot already contains completed flowers and rivers.
        // Cancel direct draw/flower coroutines as well as queued hand work before rebuilding it.
        Game3DManager.Instance.StopAllRunningAnimations();
        Game3DManager.Instance.Clear3DTile(); // 清空3D手牌

        InitializeSetInfo(gameInfo, isNewMatch, hasRestoredHistory); // 初始化对局数据
        GameCanvas.Instance.InitializeUIInfo(gameInfo,indexToPosition); // 初始化面板信息
        BoardCanvas.Instance.InitializeBoardInfo(gameInfo,indexToPosition); // 初始化桌面信息

        // 先恢复操作区和自动行为，再创建手牌。局末隐藏的操作区不能在理牌已启动后
        // 才 OnEnable，也不能让开局按上局尚未初始化的自动行为抢先执行。
        if (IsRealtimeSpectator) {
            GameSceneUIManager.Instance.InitRealtimeSpectatorStart(isNewMatch);
        } else {
            GameSceneUIManager.Instance.InitGameStart(isNewMatch, gameInfo.use_flowers != false);
        }
        UnlimitedRoundPanel.Instance?.Initialize(gameInfo, !IsRealtimeSpectator);

        // 获取自己的手牌信息（从 PlayerInfo 中获取）
        PlayerInfo selfPlayerInfo = GetSelfPlayerInfo(gameInfo);
        int[] selfHandTilesArray = selfPlayerInfo.hand_tiles;

        RuleRegistry.Current?.PrepareHandDisplay?.Invoke(gameInfo);

        // 初始化手牌区域
        bool openingDrawSlot = RuleRegistry.Current?.OpeningHandHasDrawSlot?.Invoke(gameInfo) == true;
        GameCanvas.Instance.ChangeHandCards(openingDrawSlot ? "InitHandCardsWithDrawSlot" : "InitHandCards",
            0,selfHandTilesArray,null);

        // 初始化他人手牌区域
        Game3DManager.Instance.Change3DTile("InitHandCards",0,0,null,false,null);

        // 初始化游戏开始UI（观战者不显示自动操作）

        // InitGameStart内的HideGameRecord 会将鼠标输入置为 Idle，在此之后进入对局输入模式
        GameSceneMouseInputController.Instance.SetState(GameSceneMouseInputController.StateGame);

        // 根据对局信息生成他家已有的3D卡牌（弃牌、副露、花牌）
        GenerateOtherPlayers3DTiles(gameInfo);

        // 重连时 server 仅向当前行动者补发 ask；其余玩家需从 game_info 恢复黄条
        if (gameInfo != null && indexToPosition.TryGetValue(gameInfo.current_player_index, out string currentPos)) {
            BoardCanvas.Instance.ShowCurrentPlayer(currentPos, remainTiles);
            CurrentPlayer = currentPos;
        }

        IsGameActive = true;
        IsSelfActionRequired = false;
        if (IsRealtimeSpectator && tips && player_to_info.TryGetValue("self", out PlayerInfoClass selfInfo)) {
            TipsBlock.Instance.ShowTipsBlock(selfHandTiles, selfInfo.combination_tiles ?? new List<string>());
        }

        // 族开局：从 GameInfo 读自己的字段、恢复自己的桌面表现（立直棒、定缺标记、分数配置……）
        RuleRegistry.ActiveGameState?.OnGameStart(gameInfo);
    }

    // 生成其他玩家的3D卡牌（弃牌、副露、花牌）
    private void GenerateOtherPlayers3DTiles(GameInfo gameInfo){
        // 遍历所有玩家
        foreach (var player in gameInfo.players_info){
            if (!indexToPosition.ContainsKey(player.player_index)) continue;
            string position = indexToPosition[player.player_index];

            // 1. 生成弃牌（同时复原立直横置标记，重连/初始化时与服务器一致）
            if (player.discard_tiles != null && player.discard_tiles.Length > 0){
                bool[] flags = player.discard_riichi_flags;
                bool[] moqieFlags = player.discard_moqie_flags;
                for (int idx = 0; idx < player.discard_tiles.Length; idx++){
                    int tileId = player.discard_tiles[idx];
                    bool horizontal = flags != null && idx < flags.Length && flags[idx];
                    bool isMoqie = moqieFlags != null && idx < moqieFlags.Length && moqieFlags[idx];
                    Game3DManager.Instance.Change3DTile("SetDiscardWithoutAnimation", tileId, 0, position, isMoqie, null, horizontal);
                    Debug.Log($"生成弃牌: {tileId} horizontal={horizontal}");
                }
            }

            // 2. 生成花牌
            if (player.huapai_list != null && player.huapai_list.Length > 0){
                foreach (int tileId in player.huapai_list){
                    Game3DManager.Instance.Change3DTile("SetBuhuacardWithoutAnimation", tileId, 0, position, false, null);
                }
            }

            // 3. 生成副露（组合牌）
            // 直接遍历副露列表和掩码，调用 ActionAnimation 显示
            // 手牌数量已经反映了副露消耗，不需要再做移除操作
            if (player.combination_tiles != null && player.combination_tiles.Length > 0 &&
                player.combination_mask != null && player.combination_mask.Length > 0){

                // 遍历每个副露组合，直接使用二维数组中的每个子数组
                for (int i = 0; i < player.combination_tiles.Length && i < player.combination_mask.Length; i++){
                    string combinationStr = player.combination_tiles[i];
                    if (string.IsNullOrEmpty(combinationStr) || combinationStr.Length < 2) continue;

                    int[] combinationMask = player.combination_mask[i];
                    if (combinationMask == null || combinationMask.Length == 0) continue;

                    // 统计掩码中加杠牌（值为3）的数量
                    int jiagangCount = 0;
                    foreach (int value in combinationMask){
                        if (value == 3){
                            jiagangCount++;
                        }
                    }

                    // 如果 combination_tiles 的字符串有 "k"（刻子/碰），传入 "peng"
                    if (combinationStr.Contains("k")){
                        Game3DManager.Instance.StartCoroutine(Game3DManager.Instance.ActionAnimationCoroutine(position, "peng", combinationMask, false, i));
                    }
                    // 如果 combination_mask 中有 "3"（加杠），说明是碰后加杠的情况
                    // 需要先调用 "peng" 再调用 "jiagang"，确保 pengToJiagangPosDict 正确缓存
                    else if (jiagangCount > 0){
                        // 先调用 peng，创建碰牌并缓存横置位置
                        Game3DManager.Instance.StartCoroutine(Game3DManager.Instance.ActionAnimationCoroutine(position, "peng", combinationMask, false, i));
                        // 再调用 jiagang，在缓存的位置上添加加杠牌
                        Game3DManager.Instance.StartCoroutine(Game3DManager.Instance.ActionAnimationCoroutine(position, "jiagang", combinationMask, false, i));
                    }
                    else{
                        Game3DManager.Instance.StartCoroutine(Game3DManager.Instance.ActionAnimationCoroutine(position, "None", combinationMask, false, i));
                    }
                }
            }
        }
    }

    // 设置游戏信息
    private void InitializeSetInfo(GameInfo gameInfo, bool isNewMatch, bool hasRestoredHistory = false){
        // 清空操作列表与切牌约束
        allowActionList = new List<string>();
        TurnClock.Current.SetCutConstraints(null, null, null);
        // 清空弃牌列表
        player_to_info["self"].discard_tiles = new List<int>();
        player_to_info["left"].discard_tiles = new List<int>();
        player_to_info["top"].discard_tiles = new List<int>();
        player_to_info["right"].discard_tiles = new List<int>();
        // 清空弃牌横置标记列表（立直规则）
        player_to_info["self"].discard_riichi_flags = new List<bool>();
        player_to_info["left"].discard_riichi_flags = new List<bool>();
        player_to_info["top"].discard_riichi_flags = new List<bool>();
        player_to_info["right"].discard_riichi_flags = new List<bool>();
        // 清空理论弃牌列表
        player_to_info["self"].discard_origin_tiles = new List<int>();
        player_to_info["left"].discard_origin_tiles = new List<int>();
        player_to_info["top"].discard_origin_tiles = new List<int>();
        player_to_info["right"].discard_origin_tiles = new List<int>();
        // 清空花牌列表
        player_to_info["self"].huapai_list = new List<int>();
        player_to_info["left"].huapai_list = new List<int>();
        player_to_info["top"].huapai_list = new List<int>();
        player_to_info["right"].huapai_list = new List<int>();
        // 清空组合牌列表
        player_to_info["self"].combination_tiles = new List<string>();
        player_to_info["left"].combination_tiles = new List<string>();
        player_to_info["top"].combination_tiles = new List<string>();
        player_to_info["right"].combination_tiles = new List<string>();
        player_to_info["self"].combination_masks = new List<int[]>();
        player_to_info["left"].combination_masks = new List<int[]>();
        player_to_info["top"].combination_masks = new List<int[]>();
        player_to_info["right"].combination_masks = new List<int[]>();

        // 如果gameinfo.user_id等于自己的user_id，则设置自身索引为gameinfo.player_index
        if (IsRealtimeSpectator) {
            if (gameInfo.view_player_index.HasValue) {
                selfIndex = gameInfo.view_player_index.Value;
            } else if (RealtimeSpectatorHostUserId > 0) {
                foreach (var player in gameInfo.players_info) {
                    if (player.user_id == RealtimeSpectatorHostUserId) {
                        selfIndex = player.player_index;
                        break;
                    }
                }
            } else {
                foreach (var player in gameInfo.players_info) {
                    if (player.hand_tiles != null && player.hand_tiles.Length > 0) {
                        selfIndex = player.player_index;
                        break;
                    }
                }
            }
        } else {
            foreach (var player in gameInfo.players_info) {
                if (player.user_id == PlayerSession.Current.UserId) {
                    selfIndex = player.player_index;
                    break;
                }
            }
        }
        roomId = gameInfo.room_id; // 存储房间ID
        roomType = gameInfo.room_type;
        Session.MatchTier = gameInfo.match_tier;
        Session.MatchQueueType = gameInfo.match_queue_type;
        roomRule = gameInfo.room_rule;
        subRule = gameInfo.sub_rule;
        // 规则清单/族 GameState 与 roomRule 同步：核心其余部分通过 RuleRegistry.Current / ActiveGameState 取规则差异
        RuleRegistry.SetCurrent(roomRule, subRule);
        detailedConfig = gameInfo.detailed_config != null
            ? new Dictionary<string, object>(gameInfo.detailed_config)
            : new Dictionary<string, object>();
        hepaiLimit = gameInfo.hepai_limit ?? RuleRegistry.Current?.DefaultHepaiLimit ?? 8;
        Session.LoadGuobiaoConfig(gameInfo);
        Session.JokerMultiWait = gameInfo.joker_multi_wait;
        Session.NoJokerBonus = gameInfo.no_joker_bonus ?? "add8";
        Session.BlackFlowerProgressive = gameInfo.black_flower_progressive;
        roomStepTime = gameInfo.step_time; // 存储步时
        roomRoundTime = gameInfo.round_time; // 存储局时
        remainTiles = gameInfo.tile_count; // 存储剩余牌数
        currentRound = gameInfo.current_round; // 存储当前轮数
        maxRound = gameInfo.max_round;
        Mirror.UnlimitedRounds = gameInfo.unlimited_rounds;

        // 获取自己的手牌信息（从 PlayerInfo 中获取）
        PlayerInfo selfPlayerInfo = GetSelfPlayerInfo(gameInfo);
        if (selfPlayerInfo != null && selfPlayerInfo.hand_tiles != null){
            selfHandTiles = selfPlayerInfo.hand_tiles.ToList();
        } else {
            selfHandTiles = new List<int>();
        }
        player_to_info["self"].hand_tiles_count = selfHandTiles.Count;

        Session.FanTips = gameInfo.tips;
        Session.CountTips = gameInfo.count_tips;
        Session.PointerTips = gameInfo.pointer_tips;
        showMoqieHint = gameInfo.show_moqie_hint; // 手摸切灰显
        isOpenCuoHe = gameInfo.open_cuohe; // 存储是否开启错和
        isSetRandomSeed = gameInfo.isPlayerSetRandomSeed; // 存储是否设置随机种子
        Session.IsDuplicate = gameInfo.is_duplicate;

        Session.DuplicateWallType = gameInfo.duplicate_wall_type;
        Mirror.SetDuplicateRemainingTiles(Session.IsDuplicate ? gameInfo.duplicate_remaining_tiles : null);
        if (isOpenCuoHe){
            Debug.Log("开启错和");
        }
        else{
            Debug.Log("关闭错和");
        }
        if (isSetRandomSeed){
            Debug.Log("设置随机种子");
        }
        else{
            Debug.Log("未设置随机种子");
        }
        // 根据自身索引确定其他玩家位置：只映射实际在桌的 player_index，空座位不占座。
        var playerIndexes = new List<int>();
        if (gameInfo.players_info != null) {
            foreach (var player in gameInfo.players_info) {
                playerIndexes.Add(player.player_index);
            }
        }
        TableMirror.Current.BuildSeatMap(selfIndex, playerIndexes);
        TableMirror.Current.ClearUnoccupiedSeatData();
        if (gameInfo.players_info == null) return;
        foreach (var player in gameInfo.players_info){
            if (!indexToPosition.TryGetValue(player.player_index, out string position)) continue;
            if (position == "self") { // 通过player_index确定玩家位置
                player_to_info["self"].username = player.username; // 存储用户名
                player_to_info["self"].userId = player.user_id; // 存储uid
                player_to_info["self"].score = player.score; // 存储分数
                // 存储剩余时间
                selfRemainingTime = player.remaining_time;
                player_to_info["self"].discard_tiles = player.discard_tiles.ToList(); // 存储弃牌列表
                player_to_info["self"].discard_riichi_flags = player.discard_riichi_flags != null ? new List<bool>(player.discard_riichi_flags) : new List<bool>();
                player_to_info["self"].discard_origin_tiles = player.discard_origin_tiles.ToList(); // 存储理论弃牌列表
                player_to_info["self"].combination_tiles = player.combination_tiles.ToList(); // 存储组合牌列表
                player_to_info["self"].combination_masks = CopyCombinationMasks(player.combination_mask);
                player_to_info["self"].huapai_list = player.huapai_list.ToList(); // 存储花牌列表
                player_to_info["self"].title_used = player.title_used; // 存储使用的称号ID
                player_to_info["self"].profile_used = player.profile_used; // 存储使用的头像ID
                player_to_info["self"].avatar_frame_used = player.avatar_frame_used;
                player_to_info["self"].character_used = player.character_used; // 存储使用的角色ID
                player_to_info["self"].voice_used = player.voice_used; // 存储使用的音色ID
                player_to_info["self"].score_history = player.score_history.ToList(); // 存储分数历史变化列表
                player_to_info["self"].round_number_history = player.round_number_history != null ? player.round_number_history.ToList() : new List<int>(); // 存储每手对应局数
                ScoreHistorySettlementHelper.AlignRoundNumberHistory(player_to_info["self"].score_history, player_to_info["self"].round_number_history);
                player_to_info["self"].original_player_index = player.original_player_index; // 存储原始玩家索引
                player_to_info["self"].tag_list = player.tag_list; // 存储标签列表
            } else if (position == "right") {
                player_to_info["right"].username = player.username; // 存储用户名
                player_to_info["right"].score = player.score; // 存储分数
                player_to_info["right"].userId = player.user_id; // 存储uid
                player_to_info["right"].discard_tiles = player.discard_tiles.ToList(); // 存储弃牌列表
                player_to_info["right"].discard_riichi_flags = player.discard_riichi_flags != null ? new List<bool>(player.discard_riichi_flags) : new List<bool>();
                player_to_info["right"].discard_origin_tiles = player.discard_origin_tiles.ToList(); // 存储理论弃牌列表
                player_to_info["right"].combination_tiles = player.combination_tiles.ToList(); // 存储组合牌列表
                player_to_info["right"].combination_masks = CopyCombinationMasks(player.combination_mask);
                player_to_info["right"].huapai_list = player.huapai_list.ToList(); // 存储花牌列表
                player_to_info["right"].hand_tiles_count = player.hand_tiles_count; // 存储手牌数量
                player_to_info["right"].title_used = player.title_used; // 存储使用的称号ID
                player_to_info["right"].profile_used = player.profile_used; // 存储使用的头像ID
                player_to_info["right"].avatar_frame_used = player.avatar_frame_used;
                player_to_info["right"].character_used = player.character_used; // 存储使用的角色ID
                player_to_info["right"].voice_used = player.voice_used; // 存储使用的音色ID
                player_to_info["right"].score_history = player.score_history.ToList(); // 存储分数历史变化列表
                player_to_info["right"].round_number_history = player.round_number_history != null ? player.round_number_history.ToList() : new List<int>(); // 存储每手对应局数
                ScoreHistorySettlementHelper.AlignRoundNumberHistory(player_to_info["right"].score_history, player_to_info["right"].round_number_history);
                player_to_info["right"].original_player_index = player.original_player_index; // 存储原始玩家索引
                player_to_info["right"].tag_list = player.tag_list; // 存储标签列表
            } else if (position == "top") {
                player_to_info["top"].username = player.username; // 存储用户名
                player_to_info["top"].score = player.score; // 存储分数
                player_to_info["top"].userId = player.user_id; // 存储uid
                player_to_info["top"].discard_tiles = player.discard_tiles.ToList(); // 存储弃牌列表
                player_to_info["top"].discard_riichi_flags = player.discard_riichi_flags != null ? new List<bool>(player.discard_riichi_flags) : new List<bool>();
                player_to_info["top"].discard_origin_tiles = player.discard_origin_tiles.ToList(); // 存储理论弃牌列表
                player_to_info["top"].combination_tiles = player.combination_tiles.ToList(); // 存储组合牌列表
                player_to_info["top"].combination_masks = CopyCombinationMasks(player.combination_mask);
                player_to_info["top"].huapai_list = player.huapai_list.ToList(); // 存储花牌列表
                player_to_info["top"].hand_tiles_count = player.hand_tiles_count; // 存储手牌数量
                player_to_info["top"].title_used = player.title_used; // 存储使用的称号ID
                player_to_info["top"].profile_used = player.profile_used; // 存储使用的头像ID
                player_to_info["top"].avatar_frame_used = player.avatar_frame_used;
                player_to_info["top"].character_used = player.character_used; // 存储使用的角色ID
                player_to_info["top"].voice_used = player.voice_used; // 存储使用的音色ID
                player_to_info["top"].score_history = player.score_history.ToList(); // 存储分数历史变化列表
                player_to_info["top"].round_number_history = player.round_number_history != null ? player.round_number_history.ToList() : new List<int>(); // 存储每手对应局数
                ScoreHistorySettlementHelper.AlignRoundNumberHistory(player_to_info["top"].score_history, player_to_info["top"].round_number_history);
                player_to_info["top"].original_player_index = player.original_player_index; // 存储原始玩家索引
                player_to_info["top"].tag_list = player.tag_list; // 存储标签列表
            } else if (position == "left") {
                player_to_info["left"].username = player.username; // 存储用户名
                player_to_info["left"].score = player.score; // 存储分数
                player_to_info["left"].userId = player.user_id; // 存储uid
                player_to_info["left"].discard_tiles = player.discard_tiles.ToList(); // 存储弃牌列表
                player_to_info["left"].discard_riichi_flags = player.discard_riichi_flags != null ? new List<bool>(player.discard_riichi_flags) : new List<bool>();
                player_to_info["left"].discard_origin_tiles = player.discard_origin_tiles.ToList(); // 存储理论弃牌列表
                player_to_info["left"].combination_tiles = player.combination_tiles.ToList(); // 存储组合牌列表
                player_to_info["left"].combination_masks = CopyCombinationMasks(player.combination_mask);
                player_to_info["left"].huapai_list = player.huapai_list.ToList(); // 存储花牌列表
                player_to_info["left"].hand_tiles_count = player.hand_tiles_count; // 存储手牌数量
                player_to_info["left"].title_used = player.title_used; // 存储使用的称号ID
                player_to_info["left"].profile_used = player.profile_used; // 存储使用的头像ID
                player_to_info["left"].avatar_frame_used = player.avatar_frame_used;
                player_to_info["left"].character_used = player.character_used; // 存储使用的角色ID
                player_to_info["left"].voice_used = player.voice_used; // 存储使用的音色ID
                player_to_info["left"].score_history = player.score_history.ToList(); // 存储分数历史变化列表
                player_to_info["left"].round_number_history = player.round_number_history != null ? player.round_number_history.ToList() : new List<int>(); // 存储每手对应局数
                ScoreHistorySettlementHelper.AlignRoundNumberHistory(player_to_info["left"].score_history, player_to_info["left"].round_number_history);
                player_to_info["left"].original_player_index = player.original_player_index; // 存储原始玩家索引
                player_to_info["left"].tag_list = player.tag_list; // 存储标签列表
            }
        }

        // 四川 血流的和后锁手状态是可重连状态，镜像保留给 IGameState 查询。
        foreach (var player in gameInfo.players_info) {
            if (!indexToPosition.TryGetValue(player.player_index, out string position)) continue;
            if (!player_to_info.TryGetValue(position, out PlayerInfoClass info)) continue;
            info.post_hu_lock = player.post_hu_lock;
            info.has_won = player.has_won;
            info.win_count = player.win_count;
            info.xueliu_throw_tiles = player.xueliu_throw_tiles != null
                ? player.xueliu_throw_tiles.ToList()
                : new List<int>();
        }

        // 同一对局恢复/跨局无感对齐时，尽量保留已有局的主番记录：
        // 若后台漏掉了部分局（roundSettlementHistory.Count < scoreRows），仅对漏掉的局补 null 占位，
        // 不再整表清空已有局的主番；仅当本地行数异常超过服务端（越界）时才清空。
        if (!isNewMatch || hasRestoredHistory) {
            int scoreRows = 0;
            foreach (var info in player_to_info.Values) {
                if (info.score_history != null) scoreRows = Mathf.Max(scoreRows, info.score_history.Count);
            }
            if (roundSettlementHistory.Count > scoreRows) {
                ClearRoundSettlementHistory();
            } else {
                while (roundSettlementHistory.Count < scoreRows) {
                    roundSettlementHistory.Add(null);
                }
            }
        }
    }

    // 获取自己的 PlayerInfo
    private PlayerInfo GetSelfPlayerInfo(GameInfo gameInfo){
        if (gameInfo.players_info == null) return null;

        if (IsRealtimeSpectator) {
            foreach (var player in gameInfo.players_info) {
                if (player.player_index == selfIndex) {
                    return player;
                }
            }
            return null;
        }

        int selfUserId = PlayerSession.Current.UserId;
        foreach (var player in gameInfo.players_info){
            if (player.user_id == selfUserId){
                return player;
            }
        }
        return null;
    }

    private static List<int[]> CopyCombinationMasks(int[][] source) {
        var list = new List<int[]>();
        if (source == null) return list;
        foreach (var mask in source) {
            list.Add(mask);
        }
        return list;
    }
}
