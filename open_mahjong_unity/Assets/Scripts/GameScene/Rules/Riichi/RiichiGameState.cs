using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 日本麻将（立直）。对应服务端 game_riichi/RiichiGameState。
/// 与标准骨架的差别：本场/场供/宝牌场况、立直宣告与立直棒表现、立直锁手与立直选牌、途中流局标题、
/// 结算 extras（翻/符/宝牌/里宝/本场/供托）、荒牌流局听牌申报。错和为局终重开，不走局中续打。
/// </summary>
public class RiichiGameState : TurnBasedGameState {
    public const string RuleId = "riichi";

    public static RiichiGameState Active => RuleRegistry.ActiveGameState as RiichiGameState;

    // ---- 场况 ----
    public int Honba { get; private set; }
    public int RiichiSticks { get; private set; }
    public List<int> DoraIndicators { get; private set; } = new List<int>();
    public List<int> KanDoraIndicators { get; private set; } = new List<int>();
    /// <summary>和牌方式 head_bump / multi_ron / three_ron_abort。</summary>
    public string HepaiWay { get; private set; } = "multi_ron";
    public bool RedDora { get; private set; }
    private Dictionary<int, int[]> washizuPublicHands;

    public IEnumerable<int> PublicOpponentHandTiles() {
        if (washizuPublicHands == null) yield break;
        foreach (var pair in washizuPublicHands) {
            if (!Mirror.IndexToPosition.TryGetValue(pair.Key, out string seat) || seat == "self") continue;
            foreach (int tile in pair.Value) if (tile != 0) yield return tile;
        }
    }

    public IEnumerable<int> LiveVisibleIndicatorTiles() {
        foreach (int tile in DoraIndicators) yield return tile;
        foreach (int tile in KanDoraIndicators) yield return tile;
        foreach (int tile in PublicOpponentHandTiles()) yield return tile;
    }
    public int DealerIndex { get; private set; }
    private readonly HashSet<int> acceptedRiichiPlayers = new HashSet<int>();

    public static bool IsReadyLockTag(string tag) => tag == "riichi" || tag == "daburu_riichi";

    public override bool UsesClaimCandidates(string actionType) =>
        actionType == "peng" && (Session.SubRule == "riichi/kansai" || WashizuTile.UsesTransparentHands(Session.SubRule));

    public override bool TryHandleActionButtonClick(string actionType) {
        if (actionType == "riichi_cut") {
            RiichiCutSelectionController.Instance.EnterRiichiCutMode();
            return true;
        }
        return false;
    }

    // =====================================================================
    // 开局
    // =====================================================================

    protected override void OnRoundStarted(GameInfo gameInfo) {
        if (WashizuDoubles.IsEnabled(Session.SubRule) && gameInfo.washizu_doubles != null)
            GameCanvas.Instance.UpdateWashizuRoles(gameInfo.washizu_doubles.team_by_player_index,
                gameInfo.washizu_doubles.team_role_by_player_index, Mirror.IndexToPosition);
        acceptedRiichiPlayers.Clear();
        washizuPublicHands = gameInfo.washizu_hands;
        Game3DManager.Instance?.SetWashizuPublicHands(washizuPublicHands, Mirror.IndexToPosition);
        ApplyRealtimeHandLayouts(gameInfo.washizu_layouts);
        Honba = gameInfo.honba ?? 0;
        RiichiSticks = gameInfo.riichi_sticks ?? 0;
        DoraIndicators = gameInfo.dora_indicators != null ? new List<int>(gameInfo.dora_indicators) : new List<int>();
        KanDoraIndicators = gameInfo.kan_dora_indicators != null ? new List<int>(gameInfo.kan_dora_indicators) : new List<int>();
        HepaiWay = gameInfo.hepai_way ?? "multi_ron";
        RedDora = gameInfo.red_dora ?? false;
        DoraTileSheen.RefreshAll();
        DealerIndex = gameInfo.dealer_index ?? 0;

        // 仅为已支付供托的玩家还原点棒；旧快照未带成立字段时兼容原有标签。
        if (gameInfo.players_info != null) {
            foreach (PlayerInfo player in gameInfo.players_info) {
                if (player?.tag_list == null || player.riichi_accepted == false
                    || !Mirror.IndexToPosition.TryGetValue(player.player_index, out string seat)) continue;
                for (int i = 0; i < player.tag_list.Length; i++) {
                    if (IsReadyLockTag(player.tag_list[i])) {
                        acceptedRiichiPlayers.Add(player.player_index);
                        Game3DManager.Instance.PlaceRiichiTenbouAt(seat);
                        break;
                    }
                }
            }
        }

        TipsContainer.Instance.ResetRyuukyokuTenpaiChoiceForRound();
        TipsContainer.Instance.HideRyuukyokuTenpaiChoice();
        RefreshSelfStatusIndicators();
        RefreshRyuukyokuTenpaiChoice();
    }

    // 申报是对局操作，不受听牌提示开关或悬停预览影响。
    protected override void OnHandAskReceived(AskHandActionGBInfo info) {
        base.OnHandAskReceived(info);
        RefreshRyuukyokuTenpaiChoice();
    }

    protected override void OnDoAction(Response response) {
        if (response.do_action_info?.is_claim != true && response.do_action_info?.washizu_hands != null)
            washizuPublicHands = response.do_action_info.washizu_hands;
        // Deletions can start their first animation frame synchronously. Make
        // removed physical keys available before that frame chooses a tile.
        if (response.do_action_info?.is_claim != true) ApplyRealtimeHandLayouts(response.do_action_info?.washizu_layouts);
        base.OnDoAction(response);
        if (response.do_action_info?.is_claim != true && response.do_action_info?.washizu_hands != null)
            Game3DManager.Instance?.SetWashizuPublicHands(response.do_action_info.washizu_hands, Mirror.IndexToPosition);
    }

    private void ApplyRealtimeHandLayouts(Dictionary<int, WashizuHandLayout> layouts, Response acknowledgement = null) {
        if (Session.SubRule != WashizuTile.RealtimeSubRule || layouts == null) return;
        Game3DManager.Instance?.SetWashizuRealtimeLayouts(layouts, Mirror.IndexToPosition);
        if (layouts.TryGetValue(Session.SelfIndex, out WashizuHandLayout self))
            GameCanvas.Instance.ReceiveWashizuSelfLayout(self, acknowledgement);
        foreach (var pair in layouts) {
            if (pair.Key == Session.SelfIndex) continue;
            if (washizuPublicHands == null) washizuPublicHands = new Dictionary<int, int[]>();
            washizuPublicHands[pair.Key] = pair.Value.tiles;
        }
    }

    protected override void OnActionPlayed(TableAction action) {
        base.OnActionPlayed(action);
        RefreshRyuukyokuTenpaiChoice();
    }

    private void RefreshRyuukyokuTenpaiChoice() {
        TipsContainer tips = TipsContainer.Instance;
        if (tips == null) return;
        if (!IsActive || Session.IsRealtimeSpectator || IsSelfLocked
            || Mirror.RemainTiles < 0 || Mirror.RemainTiles > 15) {
            tips.HideRyuukyokuTenpaiChoice();
            return;
        }
        // 摸牌或吃碰后尚未弃牌时，保留上一稳定手牌的面板及申报选择。
        // 14 张并不代表退出听牌；实际弃牌后再重算，避免每巡闪隐。
        if (Mirror.SelfHandTiles.Count % 3 != 1) return;
        // 只根据实际弃牌后的手牌判断，不能用“假设打出某张牌”的听牌预览。
        HashSet<int> waits = RuleTips.ComputeWaiting(RuleRegistry.Current, new TingpaiQuery {
            Hand = Mirror.SelfHandTiles,
            Melds = Mirror.Self.combination_tiles ?? new List<string>(),
            DetailedConfig = Session.DetailedConfig,
        });
        tips.UpdateRyuukyokuTenpaiChoice(waits);
    }

    // =====================================================================
    // 族专有广播
    // =====================================================================

    protected override bool HandleExtraMessage(string suffix, Response response) {
        switch (suffix) {
            case "hand_order":
                if (response.gamestate_id != UserDataManager.Instance.GamestateId) return true;
                ApplyRealtimeHandLayouts(response.washizu_layouts, response);
                return true;
            case "declare_riichi":
                OnRiichiDeclared(response);
                return true;
            case "riichi_accepted":
                OnRiichiAccepted(response);
                return true;
            case "update_dora":
                Debug.Log($"收到宝牌更新: {response.message}");
                OnDoraUpdated(response.dora_indicators, response.kan_dora_indicators);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// 宣言广播确认座位，随后到达的 cut 行动负责横置声明牌。
    /// </summary>
    private void OnRiichiDeclared(Response response) {
        Debug.Log($"收到立直宣告: {response.message}");
        RefreshPlayerTagListInfo info = response.refresh_player_tag_list_info;
        RefreshTags(info?.player_to_tag_list);
        int? declarer = info?.riichi_declared_player_index;
        if (!TableCatchupMode.IsFastForwarding && declarer.HasValue
            && Mirror.IndexToPosition.TryGetValue(declarer.Value, out string seat)) {
            SoundManager.Instance.PlayRiichiVoice(seat);
            GameCanvas.Instance?.ShowActionDisplay(seat, "riichi", RuleId);
        }
    }

    /// <summary>宣言牌响应结束后成立：同步已扣供托的绝对分数，只在结算时记计分板局差。</summary>
    private void OnRiichiAccepted(Response response) {
        RefreshPlayerTagListInfo info = response.refresh_player_tag_list_info;
        if (info == null) return;
        RefreshTags(info.player_to_tag_list);
        Presenter.ApplyScores(info.player_to_score);
        if (info.riichi_sticks.HasValue) RiichiSticks = info.riichi_sticks.Value;
        RefreshRoundPanel();
        int? declarer = info.riichi_accepted_player_index;
        if (declarer.HasValue && acceptedRiichiPlayers.Add(declarer.Value)
            && Mirror.IndexToPosition.TryGetValue(declarer.Value, out string seat)) {
            Game3DManager.Instance.PlayRiichiTenbouFlight(seat);
        }
    }

    /// <summary>宝牌/杠宝牌翻开广播。</summary>
    private void OnDoraUpdated(int[] doraFromServer, int[] kanDoraFromServer) {
        if (doraFromServer != null) DoraIndicators = new List<int>(doraFromServer);
        if (kanDoraFromServer != null) KanDoraIndicators = new List<int>(kanDoraFromServer);
        DoraTileSheen.RefreshAll();
        RefreshRoundPanel();
        TipsContainer.Instance?.RefreshTenpaiTipsIfCached();
    }

    private void RefreshRoundPanel() {
        if (RoundPanel.Instance != null) {
            RoundPanel.Instance.RefreshIndicators(RuleId, RoundIndicatorDisplay.Riichi(Honba, RiichiSticks, DoraIndicators, KanDoraIndicators));
        }
    }

    // =====================================================================
    // 锁手 / 立直选牌
    // =====================================================================

    /// <summary>自家已立直：自动摸切只能打摸入牌，手牌区按此置灰。</summary>
    public override bool IsSelfLocked => SeatHasTag("self", IsReadyLockTag);

    public override void OnAskWindowClosed(AskCloseReason reason) {
        RiichiCutSelectionController.Instance?.ExitRiichiCutMode();
    }

    public override void OnPlayerTagsRefreshed() {
        base.OnPlayerTagsRefreshed();
        if (IsSelfLocked) {
            TipsContainer.Instance.ResetRyuukyokuTenpaiChoiceForRound();
            TipsContainer.Instance.HideRyuukyokuTenpaiChoice();
        }
        GameCanvas.Instance?.RefreshHandTileSelectability();
    }

    /// <summary>振听标记（服务端只向本人同步 furiten）；浪涌子规则下任一家带 langyong_wave 即亮浪潮标记。</summary>
    public override void RefreshSelfStatusIndicators() {
        GameCanvas canvas = GameCanvas.Instance;
        if (canvas == null) return;
        canvas.SetSelfStatusIndicator(GameCanvas.StatusSlotFuriten, SeatHasTag("self", tag => tag == "furiten"));
        bool wave = Session.SubRule == "riichi/langyong" && AnySeatHasTag(tag => tag == "langyong_wave");
        canvas.SetSelfStatusIndicator(GameCanvas.StatusSlotLangyongWave, wave);
    }

    private static bool AnySeatHasTag(System.Func<string, bool> predicate) {
        foreach (string seat in new[] { "self", "right", "top", "left" }) {
            if (SeatHasTag(seat, predicate)) return true;
        }
        return false;
    }

    // =====================================================================
    // 结算
    // =====================================================================

    protected override SettlementEnvelope BuildEnvelope(ShowResultInfo info) {
        SettlementEnvelope env = base.BuildEnvelope(info);
        env.Extras = BuildExtras(info);
        return env;
    }

    /// <summary>从 show_result_info 提取立直扩展信息（han/fu/dora/里宝牌/本场/场供/赤宝牌数）；未携带相关字段时返回 null。</summary>
    public static RiichiEndResultExtras BuildExtras(ShowResultInfo info) {
        bool hasHuExtras = info.han != null || info.fu != null || info.ura_dora_indicators != null || info.honba != null
            || info.pao_liable_player_index != null || info.pao_type != null;
        bool hasRyuuExtras = (info.tenpai_tiles != null && info.tenpai_tiles.Count > 0) || info.exhaustive_penalty != null;
        if (!hasHuExtras && !hasRyuuExtras && info.score_history_changes == null) return null;
        return new RiichiEndResultExtras {
            Han = info.han ?? 0,
            Fu = info.fu ?? 0,
            AkaCount = info.aka_count ?? 0,
            DoraCount = info.dora_count ?? 0,
            UraDoraCount = info.ura_dora_count ?? 0,
            DoraIndicators = info.dora_indicators != null ? new List<int>(info.dora_indicators) : new List<int>(),
            UraDoraIndicators = info.ura_dora_indicators != null ? new List<int>(info.ura_dora_indicators) : new List<int>(),
            Honba = info.honba ?? 0,
            RiichiSticksCollected = info.riichi_sticks_collected ?? 0,
            ScoreChanges = info.score_changes,
            ScoreHistoryChanges = info.score_history_changes,
            TenpaiTiles = info.tenpai_tiles,
            TenpaiHands = info.tenpai_hands,
            NotenPenaltyAfterDraw = info.exhaustive_penalty ?? false,
            NagashiManganWinners = info.nagashi_mangan_winners,
            LangyongScoredPoints = info.langyong_scored_points ?? 0,
            LangyongMultiplier = info.langyong_multiplier ?? 0,
            PaoLiablePlayerIndex = info.pao_liable_player_index,
            PaoType = info.pao_type,
            KansaiChips = info.kansai_chips,
        };
    }

    /// <summary>和牌：收供托、清立直棒并刷新场况；荒牌/途中流局：只清桌上立直棒，供托计数留场。</summary>
    protected override void OnTableClosedForSettlement(SettlementEnvelope env) {
        RiichiEndResultExtras extras = env.ExtrasAs<RiichiEndResultExtras>();
        if (extras != null && env.IsHu) {
            if (extras.RiichiSticksCollected > 0) {
                RiichiSticks = 0;
                Game3DManager.Instance.ClearAllRiichiTenbous();
                RefreshRoundPanel();
            }
        } else if (env.HuClass == "ryuukyoku" || SpecialLiujuCaptions.IsSpecialLiuju(env.HuClass)) {
            if (extras?.NagashiManganWinners?.Length > 0 && Session.SubRule == "riichi/kansai") {
                RiichiSticks = 0;
                RefreshRoundPanel();
            }
            Game3DManager.Instance.ClearAllRiichiTenbous();
        }
    }

    protected override void AppendScoreboard(SettlementEnvelope env) {
        if (SettlementSync.IsRestoring) return;
        RiichiEndResultExtras extras = env.ExtrasAs<RiichiEndResultExtras>();
        Presenter.AppendScoreboard(env, extras?.ScoreChanges, extras?.ScoreHistoryChanges);
    }

    protected override string GetSpecialLiujuCaption(string huClass) {
        if (huClass == "jiuzhongjiupai") return SpecialLiujuCaptions.JiuzhongjiupaiCaption(RuleId);
        if (SpecialLiujuCaptions.IsRiichiAbort(huClass)) return SpecialLiujuCaptions.RiichiAbortCaption(huClass);
        return null;
    }

    protected override void OnGameEnd(Response response) {
        TipsContainer.Instance.HideRyuukyokuTenpaiChoice();
        var finalScores = new Dictionary<int, int>();
        if (response.game_end_info?.player_final_data != null) {
            foreach (var player in response.game_end_info.player_final_data.Values) {
                if (player.TryGetValue("original_player_index", out object original)
                    && player.TryGetValue("score", out object score))
                    finalScores[System.Convert.ToInt32(original)] = System.Convert.ToInt32(score);
            }
        }
        if (Presenter.ApplyFinalScoreHistory(finalScores)) GameSceneUIManager.Instance?.UpdateScoreRecord();
        base.OnGameEnd(response);
    }

    public override void OnSessionReset() {
        washizuPublicHands = null;
        acceptedRiichiPlayers.Clear();
        TipsContainer.Instance?.HideRyuukyokuTenpaiChoice();
        Honba = 0;
        RiichiSticks = 0;
        RedDora = false;
        DoraIndicators = new List<int>();
        KanDoraIndicators = new List<int>();
        if (RiichiCutSelectionController.Instance != null && RiichiCutSelectionController.Instance.IsActive) {
            RiichiCutSelectionController.Instance.ExitRiichiCutMode();
        }
    }
}
