using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

/// <summary>
/// 虹雀的族 GameState，对应服务端 server/gamestate/game_hongque。
///
/// 虹雀不走回合制的 ask/do 询问式协议，而是开局/重连发全量桌面、对局中只发增量事件与当前可选项，
/// 所以它不继承 TurnBasedGameState，而是直接实现 IGameState 的三件事：
/// - 入站：game_start / reconnect / update / ready_status 全部由本类消费，投影到同一张牌桌
///   （TableMirror + Game3DManager + GameCanvas），不另建状态；
/// - 出站：按钮点击与出牌走 gamestate/hongque/action 通道；
/// - 生命周期：结算确认以自己的协议发 ready，退出时清空本局游标。
///
/// 动作词（hongque_win / hongque_group:* / hongque_claim:* …）怎么归类、怎么展示，见 HongqueActionWords。
/// 协程通过 GameSession.Current.Host 挂在场景宿主上，本类不是 MonoBehaviour。
/// </summary>
public sealed class HongqueGameState : GameStateBase {
    public const string RuleId = "hongque";

    /// <summary>当前对局若是虹雀则返回其 GameState，否则 null。</summary>
    public static HongqueGameState Active => RuleRegistry.ActiveGameState as HongqueGameState;

    /// <summary>当前是否有一张虹雀牌桌处于活动状态（供词表等静态查询）。</summary>
    public static bool IsTableActive => Active != null && Active.state != null;

    public override string StateId => "hongque.state_sync";
    public override bool IsActive => state != null;
    public bool IsRoundEnd => state != null && state.phase == "round_end";

    private string gamestateId;
    private HongqueStateInfo state;
    private bool tableInitialized;
    private int displayedRound = -1;
    private int lastProcessedEventId;
    private bool gameEndShown;
    private Coroutine multiRonSequence;
    private Coroutine pendingKongResultSequence;
    private int resultLifecycleRound = -1;
    private string lastActionUiKey;
    private string lastTipsUiKey;
    private int lastDiscardTileId;
    private int lastDiscardPlayerIndex = -1;

    private static MonoBehaviour Host => GameSession.Current.Host;
    private static bool IsSpectating => GameSession.Current.IsRealtimeSpectator;

    // ---- IGameState ----

    public override bool HandleMessage(string suffix, Response response) {
        switch (suffix) {
            case "game_start":
            case "reconnect":
            case "update":
                ApplyState(response.gamestate_id, response.hongque_state);
                return response.hongque_state != null && ReferenceEquals(state, response.hongque_state);
            case "ready_status":
                if (response.ready_status_info != null && EndResultPanel.Instance != null) {
                    EndResultPanel.Instance.UpdateReadyStatus(response.ready_status_info.player_to_ready);
                }
                return true;
            case "game_end":
                GameEndInfo end = response.game_end_info;
                if (end == null) return true;
                gameEndShown = true;
                LocalRecordStore.SavePushedDetail(end.record_detail);
                NormalGameStateManager.Instance.GameEnd(end.master_seed, end.commitment, end.salt, end.player_final_data);
                return true;
            default:
                return false;
        }
    }

    public override bool TryChooseAction(string actionType) {
        if (IsActive && IsSpectating) return true;
        return IsActive && TryChooseEncodedAction(actionType);
    }

    public override bool TryCutTile(int tileId) {
        if (!IsActive || !HongqueTileVisual.IsHongqueId(tileId)) return false;
        if (IsSpectating) return true;
        SendDiscard(tileId);
        return true;
    }

    public override bool TryConfirmRoundResult() {
        if (!IsActive || !IsRoundEnd) return false;
        if (IsSpectating) return true;
        ConfirmRoundResult();
        return true;
    }

    private HongqueScoreHintInfo[] cachedWaitHints = Array.Empty<HongqueScoreHintInfo>();
    private HongqueScoreHintInfo cachedWinHint;
    private readonly Dictionary<string, HongqueScoreHintInfo[]> scoreHints = new Dictionary<string, HongqueScoreHintInfo[]>();
    private string requestedHintKey;
    private Func<IEnumerable<HongqueScoreHintInfo>> requestedCalculation;
    private Action<HongqueScoreHintInfo[]> presentRequestedHints;
    private Coroutine hintRoutine;

    // One calculation in flight. If the player crosses several tiles, only the newest request follows it.
    private void RequestScoreHints(List<int> hand, List<int[]> melds, int? excluded,
            Action<HongqueScoreHintInfo[]> present, bool stable = false) {
        melds ??= new List<int[]>();
        bool w = HongqueWTips.IsActive;
        bool colourless = w && HongqueWTips.Colourless;
        int fan = w ? HongqueWTips.MinimumFan : 0;
        int points = w ? HongqueWTips.MinimumPoints : 0;
        string key = $"{w}|{colourless}|{fan}|{points}|{excluded}|{string.Join(",", hand.OrderBy(t => t))}|"
            + string.Join("/", melds.Select(mask => mask == null ? "" : string.Join(",", mask)));
        presentRequestedHints = present;
        if (scoreHints.TryGetValue(key, out var hit)) {
            requestedHintKey = null;
            present(hit);
            return;
        }
        if (key == requestedHintKey) return;
        if (stable && HasProvidedTenpaiTips) {
            TipsBlock.Instance.HideTipsBlock();
            TipsContainer.Instance.HideTips();
        }
        var tiles = new List<int>(hand);
        var groups = melds.Select(mask => mask == null ? Array.Empty<int>() : (int[])mask.Clone()).ToList();
        requestedHintKey = key;
        requestedCalculation = () => w ? HongqueWTips.ScoreHints(tiles, groups, colourless, fan, points)
            : HongqueTenpai.StandardScoreHints(tiles, groups, excluded);
        if (hintRoutine == null) hintRoutine = Host.StartCoroutine(ResolveScoreHints());
    }

    private IEnumerator ResolveScoreHints() {
        yield return null;
        try {
            while (requestedHintKey != null) {
                string key = requestedHintKey;
#if UNITY_WEBGL && !UNITY_EDITOR
                var rows = new List<HongqueScoreHintInfo>();
                var slice = System.Diagnostics.Stopwatch.StartNew();
                foreach (var row in requestedCalculation()) {
                    if (key != requestedHintKey) break;
                    if (row != null) rows.Add(row);
                    if (slice.ElapsedMilliseconds >= 2) {
                        yield return null;
                        slice.Restart();
                    }
                }
                if (key != requestedHintKey) continue;
                var hints = rows.ToArray();
#else
                var calculate = requestedCalculation;
                var job = RuleTips.RunSnapshot(() => calculate().Where(h => h != null).ToArray());
                while (!job.IsCompleted) yield return null;
                if (job.IsFaulted) {
                    Debug.LogException(job.Exception.GetBaseException());
                    if (requestedHintKey == key) requestedHintKey = null;
                    continue;
                }
                var hints = job.Result;
#endif
                if (scoreHints.Count >= 128) scoreHints.Clear();
                scoreHints[key] = hints;
                if (requestedHintKey == key) {
                    requestedHintKey = null;
                    presentRequestedHints(hints);
                }
                yield return null;
            }
        } finally {
            hintRoutine = null;
        }
    }

    public override bool HasProvidedTenpaiTips => cachedWaitHints.Length > 0 || cachedWinHint != null;

    public override void RefreshProvidedTenpaiTips() {
        if (!HasProvidedTenpaiTips || TipsContainer.Instance == null) return;
        HongqueTipsRenderer.Render(TipsContainer.Instance, cachedWaitHints, cachedWinHint);
    }

    public override void ClearProvidedTenpaiTips() {
        requestedHintKey = null;
        cachedWaitHints = Array.Empty<HongqueScoreHintInfo>();
        cachedWinHint = null;
    }

    /// <summary>切牌预览：按"打出该牌后的手牌"本地算虹雀听牌/番数提示。</summary>
    public override bool TryShowCutPreviewTips(int cutTileId, bool canShow) {
        if (!IsActive || TipsContainer.Instance == null) return false;
        if (!canShow) return true;
        TableMirror mirror = TableMirror.Current;
        List<int> handAfterDiscard = new List<int>(mirror.SelfHandTiles);
        bool removed = handAfterDiscard.Remove(cutTileId);
        var container = TipsContainer.Instance;
        container.EndCutPreviewTips();
        if (removed) {
            int generation = container.HintGeneration;
            RequestScoreHints(handAfterDiscard, mirror.Self.combination_masks, cutTileId, hints => {
                if (container == null || container.HintGeneration != generation || hints.Length == 0) return;
                HongqueTipsRenderer.RenderCutPreview(container, hints, cutTileId);
                container.hasTips = true;
                container.ShowTips();
            });
        }
        return true;
    }

    public override void OnSessionReset() {
        ResetHintJobs();
        ClearProvidedTenpaiTips();
        StopResultSequence();
        state = null;
        gamestateId = null;
        tableInitialized = false;
        displayedRound = -1;
        lastProcessedEventId = 0;
        gameEndShown = false;
        lastActionUiKey = null;
        lastTipsUiKey = null;
        lastDiscardTileId = 0;
        lastDiscardPlayerIndex = -1;
    }

    // ---- 权威状态投影 ----

    private void ResetHintJobs() {
        if (hintRoutine != null && Host != null) Host.StopCoroutine(hintRoutine);
        hintRoutine = null;
        requestedHintKey = null;
        presentRequestedHints = null;
        requestedCalculation = null;
        scoreHints.Clear();
    }

    public void ApplyState(string newGamestateId, HongqueStateInfo newState) {
        if (newState == null) return;
        bool fullSync = newState.sync_mode == "round_start" || newState.sync_mode == "reconnect";
        if (fullSync) {
            if (newState.players == null || newState.players.Length != 4) {
                Debug.LogError($"虹雀 {newState.sync_mode} 缺少完整四家桌面数据");
                return;
            }
        } else {
            if (newState.sync_mode != "events") {
                Debug.LogError($"虹雀协议类型无效: {newState.sync_mode ?? "<null>"}");
                return;
            }
            if (!tableInitialized || state == null || gamestateId != newGamestateId) {
                Debug.LogError("虹雀在开局/重连完成前收到增量消息，已丢弃");
                return;
            }
            // Incremental packets intentionally omit all table snapshots.
            // Retain immutable/full-sync data locally for the next UI update.
            newState.players = state.players;
            newState.hand = state.hand;
            newState.room_id = state.room_id;
            newState.room_type = state.room_type;
            newState.max_round = state.max_round;
            newState.round_time = state.round_time;
            newState.step_time = state.step_time;
        }
        bool newMatch = gamestateId != newGamestateId;
        HongqueStateInfo previousState = state;
        if (newMatch) {
            lastProcessedEventId = 0;
            gameEndShown = false;
            lastActionUiKey = null;
            lastTipsUiKey = null;
            lastDiscardTileId = 0;
            lastDiscardPlayerIndex = -1;
            // 将 126 张牌面的同步磁盘加载集中到开局，避免首次见到某张牌时卡住出牌/摸牌帧。
            HongqueTileVisual.PreloadAllTextures();
            MahjongObjectPool.Instance?.PrewarmHongquePool(newState.sub_rule == HongqueWScoring.SubRule ? 2 : 1);
            HongqueTenpai.ClearCaches();
            HongqueScoring.ClearCaches();
            HongqueWScoring.ClearCaches();
        }
        gamestateId = newGamestateId;
        state = newState;

        bool reconnectRestore = state.sync_mode == "reconnect";
        bool roundStart = state.sync_mode == "round_start";
        HongqueEventInfo openingDraw = reconnectRestore ? state.pending_draw : FindOpeningDrawEvent(state);
        bool rebuildTable = !tableInitialized || newMatch || reconnectRestore || roundStart;
        if (rebuildTable) {
            ResetHintJobs();
            StopResultSequence();
            gameEndShown = false;
            // Rebuilding the table also clears controls, even at the same action tick.
            lastActionUiKey = null;
            lastTipsUiKey = null;
            lastDiscardTileId = 0;
            lastDiscardPlayerIndex = -1;
            GameInfo tableState = BuildGameInfo(openingDraw);
            NormalGameStateManager.Instance.InitializeGame(true, state.message, tableState);
            tableInitialized = true;
            displayedRound = state.round;
            if (openingDraw != null) {
                ApplyIncrementalEvent(openingDraw);
            }
            MarkEventsProcessed(state);
            if (state.last_discard != null) {
                lastDiscardTileId = HongqueTileVisual.FromCode(state.last_discard.tile);
                lastDiscardPlayerIndex = state.last_discard.player;
                var gsm = NormalGameStateManager.Instance;
                if (gsm.indexToPosition.TryGetValue(lastDiscardPlayerIndex, out string discardPosition)) {
                    gsm.lastDiscardPlayerPosition = discardPosition;
                    Game3DManager.Instance.SyncRecordLastDiscardForRon(discardPosition, lastDiscardTileId);
                }
            }
        } else if (state.phase == "round_end" || state.phase == "game_end") {
            // The hand/table mutations have already arrived as incremental
            // events.  Settlement is an overlay and must not rebuild the table.
            MarkEventsProcessed(state);
        } else {
            // Live messages are event-only.  A missing/unknown event is a
            // protocol error, never permission to reconstruct the table.
            ApplyEventBatch(state);
        }
        ShowRoundResult(previousState, state, rebuildTable);
        if (state.phase == "round_end" || state.phase == "game_end") {
            // Settlement owns the UI until the shared ready phase completes.
            // Do not let the generic no-action branch manufacture a new timer.
            NormalGameStateManager.Instance.SwitchCurrentPlayer("None", "ClearAction", 0);
            if (state.phase == "game_end") {
                requestedHintKey = null;
                ShowGameEnd(state);
            } else {
                ApplyRuleTips();
            }
            return;
        }
        ApplyAvailableActions();
        ApplyRuleTips();
    }

    private void SendDiscard(int tileId) {
        if (!IsActive) return;
        // 点击出牌即结束本地操作窗口。不能等服务端 discard 帧回来后再清理，
        // 否则倒计时协程会在网络往返期间短暂刷新出旧值或默认值。
        GameCanvas.Instance.StopTimeRunning();
        GameSceneMouseInputController.Instance.SetActionInputPhase(
            GameSceneMouseInputController.InputPhaseNone);
        Send("discard", HongqueTileVisual.ToCode(tileId));
        NormalGameStateManager.Instance.allowActionList.Clear();
        GameCanvas.Instance.ClearActionButton();
    }

    private bool TryChooseEncodedAction(string encodedAction) {
        if (!IsActive || string.IsNullOrEmpty(encodedAction) || !encodedAction.StartsWith("hongque_")) {
            return false;
        }
        if (encodedAction == HongqueActionWords.Win) Send("win");
        else if (encodedAction.StartsWith(HongqueActionWords.WinPrefix)) {
            Send("win", null, encodedAction.Substring(HongqueActionWords.WinPrefix.Length));
        }
        else if (encodedAction == HongqueActionWords.Supplement) Send("supplement");
        else if (encodedAction == HongqueActionWords.Pass) Send("pass");
        else if (encodedAction == HongqueActionWords.ForcePass) Send("force_pass");
        else if (encodedAction.StartsWith(HongqueActionWords.ClaimPrefix)) {
            Send("claim", null, encodedAction.Substring(HongqueActionWords.ClaimPrefix.Length));
        }
        else if (encodedAction.StartsWith(HongqueActionWords.KongPrefix)) {
            Send("kong", null, encodedAction.Substring(HongqueActionWords.KongPrefix.Length));
        }
        else return false;

        NormalGameStateManager.Instance.allowActionList.Clear();
        GameCanvas.Instance.ClearActionButton();
        GameSceneMouseInputController.Instance.SetActionInputPhase(
            GameSceneMouseInputController.InputPhaseNone);
        return true;
    }

    /// <summary>当前窗口的全部有效候选（带 id）。kind 为 null 时不按种类过滤。</summary>
    public HongqueCandidateInfo[] GetCandidates(string kind = null) {
        return state?.candidates?
            .Where(item => item != null && !string.IsNullOrEmpty(item.id) && (kind == null || item.kind == kind))
            .ToArray() ?? Array.Empty<HongqueCandidateInfo>();
    }

    private async void Send(string action, string tile = null, string candidateId = null) {
        if (!IsActive || IsSpectating || NetworkManager.Instance?.TableInputHeld == true) return;
        try {
            var request = new {
                type = "gamestate/hongque/action",
                gamestate_id = gamestateId,
                action_tick = state.action_tick,
                action,
                settlement_id = action == "ready" ? SettlementSync.ResultId : null,
                tile,
                candidate_id = candidateId,
            };
            await NetworkManager.Instance.GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"发送虹雀操作失败: {e.Message}");
        }
    }

    private void ApplyAvailableActions() {
        if (state.phase == "round_end" || state.phase == "game_end") {
            NormalGameStateManager.Instance.SwitchCurrentPlayer("None", "ClearAction", 0);
            lastActionUiKey = null;
            return;
        }
        List<string> actions = new List<string>();
        string[] legalActions = IsSpectating ? Array.Empty<string>() : state.legal_actions ?? Array.Empty<string>();
        if (legalActions.Contains("discard")) actions.Add("cut");
        if (legalActions.Contains("win")) actions.Add(HongqueActionWords.WinAction(GetCandidates("win"), true));
        if (legalActions.Contains("supplement")) actions.Add(HongqueActionWords.Supplement);
        if (state.candidates != null) {
            if (legalActions.Contains("kong") && state.candidates.Any(item => item?.kind == "kong")) {
                actions.Add(HongqueActionWords.GroupPrefix + "kong");
            }
            if (legalActions.Contains("claim")) {
                string ron = HongqueActionWords.WinAction(GetCandidates("win"), false);
                if (ron != null) actions.Add(ron);
                foreach (string kind in new[] { "double", "triplet", "rainbow", "sequence" }) {
                    if (state.candidates.Any(item => item?.kind == kind)) actions.Add(HongqueActionWords.GroupPrefix + kind);
                }
            }
        }
        if (legalActions.Contains("pass")) actions.Add(HongqueActionWords.Pass);
        if (GameSettings.Current.ForcePassEnabled && legalActions.Contains("force_pass")) {
            actions.Add(HongqueActionWords.ForcePass);
        }

        string actionUiKey = string.Join("|", new[] {
            gamestateId ?? string.Empty,
            state.round.ToString(),
            state.action_tick.ToString(),
            state.phase ?? string.Empty,
            state.current_player.ToString(),
            string.Join(",", actions),
            string.Join(",", (state.candidates ?? Array.Empty<HongqueCandidateInfo>())
                .Where(item => item != null)
                .Select(item => $"{item.id}:{item.kind}"))
        });
        if (actionUiKey == lastActionUiKey) return;
        lastActionUiKey = actionUiKey;

        NormalGameStateManager gsm = NormalGameStateManager.Instance;
        gsm.allowActionList = actions;
        if (actions.Count > 0) {
            // 虹雀询问用最近一次 discard 事件的牌 id 定位可操作牌，避免场上同点数歧义。
            gsm.currentAskCutTileId = lastDiscardTileId;
            string switchType = state.phase == "claim" ? "askMingPaiAction" : "askHandAction";
            gsm.SwitchCurrentPlayer(
                "self", switchType, state.remaining_time, state.you,
                false, null, state.step_remaining);
        } else if (IsSpectating) {
            gsm.SwitchCurrentPlayer("None", "ClearAction", 0);
            if (gsm.indexToPosition.TryGetValue(state.current_player, out string position)) {
                BoardCanvas.Instance.ShowCurrentPlayer(position, state.wall_count);
            }
        } else if (state.phase != "turn") {
            // resolving 是出牌事件与鸣牌询问之间的中间帧；claim 无操作表示本家
            // 已经回答。两者都只能清理输入，不能用 AskHandAction(0, ...)
            // 制造一个“0+步时”倒计时，否则会在出牌后闪出默认数字再消失。
            gsm.SwitchCurrentPlayer("self", "ClearAction", 0);
        } else {
            // 真正 turn 阶段且轮到其它家时，用通用入口更新行动者指示；
            // SwitchCurrentPlayer 会走非本家分支并保持计时器关闭。
            TableMirror.Current.RemainTiles = state.wall_count;
            gsm.AskHandAction(0, state.current_player, Array.Empty<string>());
        }
    }

    private void ApplyRuleTips() {
        if (TipsBlock.Instance == null || TipsContainer.Instance == null) return;
        NormalGameStateManager gsm = NormalGameStateManager.Instance;
        string handKey = gsm != null && gsm.selfHandTiles != null
            ? string.Join(",", gsm.selfHandTiles.OrderBy(id => id))
            : string.Empty;
        string meldKey = string.Empty;
        if (gsm != null
                && gsm.player_to_info != null
                && gsm.player_to_info.TryGetValue("self", out PlayerInfoClass selfInfo)
                && selfInfo.combination_masks != null) {
            meldKey = string.Join("/", selfInfo.combination_masks
                .Where(mask => mask != null)
                .Select(mask => string.Join(",", mask)));
        }
        string tipsUiKey = string.Join("|", new[] {
            gamestateId ?? string.Empty,
            state.round.ToString(),
            state.action_tick.ToString(),
            state.phase ?? string.Empty,
            state.tips.ToString(),
            state.count_tips.ToString(),
            state.current_player.ToString(),
            state.you.ToString(),
            state.local_win_context?.tile ?? state.win_hint?.tile ?? string.Empty,
            state.local_win_context?.self_draw.ToString() ?? string.Empty,
            state.local_win_context?.before_first_discard.ToString() ?? string.Empty,
            state.wall_count.ToString(),
            lastDiscardTileId.ToString(),
            handKey,
            meldKey
        });
        if (tipsUiKey == lastTipsUiKey) return;
        lastTipsUiKey = tipsUiKey;
        if (!(state.tips || state.count_tips) || state.phase == "round_end" || state.phase == "game_end") {
            TipsBlock.Instance.HideTipsBlock();
            TipsContainer.Instance.HideTips();
            return;
        }
        HongqueScoreHintInfo[] waits = Array.Empty<HongqueScoreHintInfo>();
        HongqueScoreHintInfo winHint = state.win_hint;
        if (state.local_win_context != null && gsm != null && gsm.player_to_info != null
                && gsm.player_to_info.TryGetValue("self", out PlayerInfoClass currentMelds)) {
            winHint = HongqueScoring.BuildWinHint(gsm.selfHandTiles,
                currentMelds.combination_masks, state.local_win_context);
        }
        bool showStableWaits = winHint == null
            && (state.phase == "turn" || state.phase == "claim")
            && !(state.phase == "turn" && state.current_player == state.you);
        if (showStableWaits && gsm != null && gsm.player_to_info != null
                && gsm.player_to_info.TryGetValue("self", out PlayerInfoClass selfMelds)) {
            RequestScoreHints(
                gsm.selfHandTiles,
                selfMelds.combination_masks,
                lastDiscardPlayerIndex == state.you ? lastDiscardTileId : (int?)null,
                result => PresentRuleHints(result, null), stable: true);
            return;
        }
        requestedHintKey = null;
        PresentRuleHints(waits, winHint);
    }

    private void PresentRuleHints(HongqueScoreHintInfo[] waits, HongqueScoreHintInfo winHint) {
        if (winHint != null || waits.Length > 0) {
            cachedWaitHints = waits ?? Array.Empty<HongqueScoreHintInfo>();
            cachedWinHint = winHint;
            TipsContainer.Instance.SetCustomWaitingTiles(HongqueTipsRenderer.ExtractWaitingTileIds(cachedWaitHints, cachedWinHint));
            HongqueTipsRenderer.Render(TipsContainer.Instance, cachedWaitHints, cachedWinHint);
            TipsBlock.Instance.ShowProvidedTips();
            return;
        }
        ClearProvidedTenpaiTips();
        TipsBlock.Instance.HideTipsBlock();
        TipsContainer.Instance.HideTips();
    }

    private void MarkEventsProcessed(HongqueStateInfo update) {
        if (update?.events == null || update.events.Length == 0) return;
        lastProcessedEventId = Mathf.Max(lastProcessedEventId, update.events.Max(item => item?.id ?? 0));
    }

    private void ApplyEventBatch(HongqueStateInfo update) {
        if (update?.events == null) return;
        HongqueEventInfo[] pending = update.events
            .Where(item => item != null && item.id > lastProcessedEventId)
            .OrderBy(item => item.id)
            .ToArray();
        if (pending.Length == 0) return;
        foreach (HongqueEventInfo actionEvent in pending) {
            if (!CanApplyIncrementally(actionEvent)) {
                Debug.LogError($"虹雀实时事件未实现，已丢弃事件: {actionEvent.type} (id={actionEvent.id})");
                continue;
            }
            ApplyIncrementalEvent(actionEvent);
        }
        lastProcessedEventId = pending[pending.Length - 1].id;
    }

    private static bool CanApplyIncrementally(HongqueEventInfo actionEvent) {
        switch (actionEvent.type) {
            case "draw":
            case "supplement":
            case "discard":
            case "claim_apply":
            case "sequence":
            case "triplet":
            case "rainbow":
            case "double":
            case "kong":
            case "presence":
            case "self_draw":
            case "ron":
            case "draw_game":
                return true;
            default:
                return false;
        }
    }

    private void ApplyIncrementalEvent(HongqueEventInfo actionEvent) {
        NormalGameStateManager gsm = NormalGameStateManager.Instance;
        if (actionEvent.type == "presence") {
            HongquePlayerInfo player = state.players.FirstOrDefault(item => item.index == actionEvent.player);
            if (player != null) player.online = actionEvent.online;
            if (gsm.indexToPosition.TryGetValue(actionEvent.player, out string playerPosition)
                    && gsm.player_to_info.TryGetValue(playerPosition, out PlayerInfoClass playerInfo)) {
                playerInfo.tag_list = actionEvent.online ? Array.Empty<string>() : new[] { "offline" };
                GameCanvas.Instance.UpdatePlayerTagList(new Dictionary<int, string[]> {
                    { actionEvent.player, playerInfo.tag_list }
                });
            }
            return;
        }
        if (actionEvent.type == "draw" || actionEvent.type == "supplement") {
            bool isSupplement = actionEvent.type == "supplement";
            int tileId = string.IsNullOrEmpty(actionEvent.tile) ? 0 : HongqueTileVisual.FromCode(actionEvent.tile);
            if (isSupplement && gsm.indexToPosition.TryGetValue(actionEvent.player, out string supplementPosition)) {
                // 补牌不移出花牌：使用专属报声，再由静音的补牌摸牌动作加入新张。
                GameCanvas.Instance.ShowActionDisplay(supplementPosition, HongqueActionWords.Supplement, RuleId);
                SoundManager.Instance.PlayActionSound(supplementPosition, HongqueActionWords.Supplement);
                SoundManager.Instance.PlayPhysicsSound("buhua");
            }
            gsm.DoAction(
                new[] { isSupplement ? "deal_buhua_tile" : "deal_tile" },
                actionEvent.player, null, null, null, null,
                tileId, null, null, null, null, isSilent: isSupplement);
            return;
        }
        if (actionEvent.type == "discard") {
            int tileId = HongqueTileVisual.FromCode(actionEvent.tile);
            lastDiscardTileId = tileId;
            lastDiscardPlayerIndex = actionEvent.player;
            gsm.DoAction(
                new[] { "cut" }, actionEvent.player, tileId, null, null, actionEvent.cut_class,
                null, null, null, null, null, isSilent: false);
            return;
        }

        if (actionEvent.type == "self_draw" || actionEvent.type == "ron" || actionEvent.type == "draw_game") {
            return;
        }

        if (actionEvent.type == "kong") {
            ApplyKongEvent(actionEvent);
            return;
        }

        if (actionEvent.type == "claim_apply") {
            ApplyClaimApplication(actionEvent);
            return;
        }

        int claimedTile = HongqueTileVisual.FromCode(actionEvent.tile);
        int[] meldMask = BuildMeldMask(actionEvent);
        string baseKind = string.IsNullOrEmpty(actionEvent.base_kind) ? actionEvent.type : actionEvent.base_kind;
        bool rainbow = actionEvent.type == "rainbow" || actionEvent.type == "double";
        bool claimApplied = actionEvent.silent;
        string tableAction = baseKind == "triplet" ? "peng" : "chi_left";
        int[] meldTiles = ConvertTiles(actionEvent.tiles);
        string prefix = baseKind == "triplet" ? "k" : "s";
        string target = prefix + (meldTiles.Length > 0 ? meldTiles[0].ToString() : claimedTile.ToString());
        gsm.DoAction(
            new[] { tableAction }, actionEvent.player, claimedTile, null, null, false,
            null, null, null, meldMask, target,
            isSilent: rainbow || claimApplied, cut_from_player: actionEvent.from_player);
        NormalizeHongqueMeldMasks(actionEvent.player);
        if (rainbow && !claimApplied
                && gsm.indexToPosition.TryGetValue(actionEvent.player, out string position)) {
            GameCanvas.Instance.ShowActionDisplay(position, actionEvent.type == "double" || actionEvent.kind == "double" ? HongqueActionWords.Double : HongqueActionWords.Rainbow, RuleId);
        }
    }

    /// <summary>
    /// 战术鸣牌申请帧：只播放发声/动画，不改动牌面。
    /// 申请已亮相后，对应执行帧会带 silent 标记，本家按钮在提交后由服务端状态清空，
    /// 其它更高优先级玩家仍保留亮牌按钮，可在剩余询问窗口内抢断。
    /// </summary>
    private void ApplyClaimApplication(HongqueEventInfo actionEvent) {
        NormalGameStateManager gsm = NormalGameStateManager.Instance;
        if (gsm == null || !gsm.indexToPosition.TryGetValue(actionEvent.player, out string position)) {
            return;
        }
        string kind = string.IsNullOrEmpty(actionEvent.kind) ? actionEvent.base_kind : actionEvent.kind;
        if (kind == "rainbow" || kind == "double") {
            GameCanvas.Instance.ShowActionDisplay(position, actionEvent.type == "double" || actionEvent.kind == "double" ? HongqueActionWords.Double : HongqueActionWords.Rainbow, RuleId);
            return;
        }
        string action = kind == "win" ? "hu" : (kind == "triplet" ? "peng" : "chi_left");
        SoundManager.Instance.PlayActionSound(position, action);
        SoundManager.Instance.PlayPhysicsSound(action);
        GameCanvas.Instance.ShowActionDisplay(position, action, "hongque");
    }

    private void ApplyKongEvent(HongqueEventInfo actionEvent) {
        NormalGameStateManager gsm = NormalGameStateManager.Instance;
        if (!gsm.indexToPosition.TryGetValue(actionEvent.player, out string position)
                || !gsm.player_to_info.TryGetValue(position, out PlayerInfoClass playerInfo)) return;
        string[] addedCodes = actionEvent.hand_tiles ?? Array.Empty<string>();
        if (addedCodes.Length == 0) return;

        if (actionEvent.meld_index < 0 || actionEvent.meld_index >= playerInfo.combination_tiles.Count) {
            Debug.LogError($"虹雀杠事件的副露索引无效: {actionEvent.meld_index}");
            return;
        }

        // 组装增长后的完整副露掩码：flag 3=本次加入，1=原副露的认走张，0=其余旧张。
        List<string> remainingAdded = addedCodes.ToList();
        bool claimedMarked = false;
        List<int> mask = new List<int>();
        foreach (string code in actionEvent.tiles ?? Array.Empty<string>()) {
            int addedIndex = remainingAdded.IndexOf(code);
            int flag;
            if (addedIndex >= 0) {
                flag = 3;
                remainingAdded.RemoveAt(addedIndex);
            } else if (!claimedMarked && code == actionEvent.claimed_tile) {
                flag = 1;
                claimedMarked = true;
            } else {
                flag = 0;
            }
            mask.Add(flag);
            mask.Add(HongqueTileVisual.FromCode(code));
        }

        // 更新副露数据：编码串 + 完整掩码（支持 3→4→5→6 连续补顺/补杠）。
        List<int> meldTiles = new List<int>();
        for (int i = 1; i < mask.Count; i += 2) {
            if (mask[i] != 0) meldTiles.Add(mask[i]);
        }
        string oldCode = playerInfo.combination_tiles[actionEvent.meld_index];
        HongqueMeldShape shape = HongqueWTips.IsActive ? HongqueWScoring.Classify(meldTiles) : HongqueScoring.ClassifyMeld(meldTiles);
        string prefix = shape == null
            ? (oldCode.Length > 0 ? oldCode[0].ToString() : "s")
            : (shape.Kind == "triplet" ? "k" : shape.Kind == "rainbow" ? "h" : "s");
        int firstTile = meldTiles.Count > 0
            ? meldTiles[0]
            : HongqueTileVisual.FromCode(actionEvent.claimed_tile);
        playerInfo.combination_tiles[actionEvent.meld_index] = prefix + firstTile;
        playerInfo.combination_masks[actionEvent.meld_index] = ToVerticalMeldMask(mask.ToArray());

        // 逻辑手牌立即消费；可见的删牌、移入副露与报声由同一家动画队列按步完成。
        for (int i = 0; i < addedCodes.Length; i++) {
            int tileId = HongqueTileVisual.FromCode(addedCodes[i]);
            if (position == "self") {
                gsm.selfHandTiles.Remove(tileId);
            } else {
                playerInfo.hand_tiles_count = Mathf.Max(0, playerInfo.hand_tiles_count - 1);
            }
        }
        if (position == "self") {
            playerInfo.hand_tiles_count = gsm.selfHandTiles.Count;
        }

        Game3DManager.Instance.PlayHongqueKong(position, ConvertTiles(addedCodes),
            playerInfo.combination_masks, actionEvent.meld_index);
    }

    private static int[] ToVerticalMeldMask(int[] mask) {
        if (mask == null) return Array.Empty<int>();
        int[] vertical = (int[])mask.Clone();
        for (int i = 0; i + 1 < vertical.Length; i += 2) {
            vertical[i] = 0;
        }
        return vertical;
    }

    private static void NormalizeHongqueMeldMasks(int playerIndex) {
        NormalGameStateManager gsm = NormalGameStateManager.Instance;
        if (gsm == null || !gsm.indexToPosition.TryGetValue(playerIndex, out string position)
                || !gsm.player_to_info.TryGetValue(position, out PlayerInfoClass playerInfo)
                || playerInfo.combination_masks == null) {
            return;
        }
        for (int i = 0; i < playerInfo.combination_masks.Count; i++) {
            playerInfo.combination_masks[i] = ToVerticalMeldMask(playerInfo.combination_masks[i]);
        }
        // 普通吃碰已经由 DoAction 排入通用副露动画；这里只归一化计分板使用的竖立标记。
        // 若此处立即重建 3D 副露，会先显示最终位置，再由已排队的动画重复生成并移动一次。
    }

    private static int[] BuildMeldMask(HongqueEventInfo actionEvent) {
        List<int> mask = new List<int>();
        bool claimedMarked = false;
        foreach (string code in actionEvent.tiles ?? Array.Empty<string>()) {
            int id = HongqueTileVisual.FromCode(code);
            bool claimed = !claimedMarked && code == actionEvent.tile;
            mask.Add(claimed ? 1 : 0);
            mask.Add(id);
            claimedMarked |= claimed;
        }
        return mask.ToArray();
    }

    private void ConfirmRoundResult() {
        if (!IsRoundEnd) return;
        Send("ready");
    }

    private void StopResultSequence() {
        resultLifecycleRound = -1;
        if (pendingKongResultSequence != null && Host != null) Host.StopCoroutine(pendingKongResultSequence);
        pendingKongResultSequence = null;
        if (multiRonSequence != null && Host != null) Host.StopCoroutine(multiRonSequence);
        multiRonSequence = null;
        RoundEndPresentation.Instance?.StopActiveSequence();
    }

    private void ShowRoundResult(HongqueStateInfo previous, HongqueStateInfo current, bool restored) {
        if (current?.round_result == null || current.phase != "round_end") return;
        if (resultLifecycleRound != current.round && current.round_result.winner_indices?.Length > 0
                && current.round_result.winners?.Length > 0) {
            // 接受结算即开始缓存 ready；杠字、语音和倒牌都属于本轮结算生命周期。
            // 同轮重入只恢复演出，不得再次清空等待期间已收到的准备状态。
            EndResultPanel.Instance?.BeginGameResultLifecycle();
            resultLifecycleRound = current.round;
        }
        if (!restored && Game3DManager.Instance != null && Game3DManager.Instance.HasPendingHongqueWinAnnouncement) {
            // 连续杠批次紧跟自摸结算时，包括空手和也必须先完成每张牌的落位。
            // 在 SettlementSync 消费结果之前等待，避免 ready 更新重复启动或提前显示分数。
            if (pendingKongResultSequence == null)
                pendingKongResultSequence = Host.StartCoroutine(ShowResultAfterTableAnimations(previous, current));
            return;
        }
        if (pendingKongResultSequence != null) return;
        if (!SettlementSync.Present(SettlementSync.Current, restored)) return;
        if (!restored && previous != null && previous.phase == "round_end"
                && previous.round == current.round && previous.action_tick == current.action_tick) return;
        int[] winners = current.round_result.winner_indices ?? Array.Empty<int>();
        NormalGameStateManager gsm = NormalGameStateManager.Instance;
        if (current.round_result.scores == null || current.round_result.scores.Count != 4) {
            Debug.LogError("虹雀结算消息缺少四家最终分数");
            return;
        }
        Dictionary<int, int> scores = new Dictionary<int, int>(current.round_result.scores);
        gsm.SwitchCurrentPlayer("None", "ClearAction", 0);
        TipsBlock.Instance?.HideTipsBlock();
        TipsContainer.Instance?.HideTips();
        RecordScoreboardSettlements(current, restored);
        foreach (KeyValuePair<int, string> seat in gsm.indexToPosition) {
            if (scores.TryGetValue(seat.Key, out int score) && gsm.player_to_info.TryGetValue(seat.Value, out PlayerInfoClass info)) {
                info.score = score;
            }
        }
        BoardCanvas.Instance?.UpdatePlayerScores(scores, gsm.indexToPosition);
        if (winners.Length == 0) {
            RoundEndPresentation.Instance.PresentLiuju("流局");
            return;
        }
        if (current.round_result.winners == null || current.round_result.winners.Length == 0) return;
        if (restored) {
            HongqueWinnerResultInfo last = current.round_result.winners.LastOrDefault(item => item != null);
            if (last != null) PresentHuResult(last, scores, current, finalPanel: true);
            return;
        }
        if (current.round_result.multi_ron && current.round_result.winners.Length > 1) {
            // 多家和：按服务端座位顺序依次展示每位赢家的结算面板，
            // 中间面板自动关闭，最后一家才进入确认/准备阶段。
            EndResultPanel.Instance?.SetReadyStatusVisible(false);
            multiRonSequence = Host.StartCoroutine(ShowMultiRonSequence(current, scores));
            return;
        }

        HongqueWinnerResultInfo result = current.round_result.winners
            .FirstOrDefault(item => item != null && item.player == current.you)
            ?? current.round_result.winners.FirstOrDefault(item => item != null);
        if (result == null || result.player < 0 || result.player >= 4) return;

        PresentHuResult(result, scores, current, finalPanel: true);
    }

    private IEnumerator ShowResultAfterTableAnimations(HongqueStateInfo previous, HongqueStateInfo current) {
        int generation = Game3DManager.Instance.RecordHandAnimationVersion;
        while (Game3DManager.Instance != null && Game3DManager.Instance.HasPendingHongqueWinAnnouncement) {
            yield return null;
            if (Game3DManager.Instance == null || generation != Game3DManager.Instance.RecordHandAnimationVersion) {
                pendingKongResultSequence = null;
                yield break;
            }
        }
        pendingKongResultSequence = null;
        if (state != null && state.phase == "round_end" && state.round == current.round)
            ShowRoundResult(previous, current, restored: false);
    }

    private static void RecordScoreboardSettlements(HongqueStateInfo current, bool restored) {
        NormalGameStateManager gsm = NormalGameStateManager.Instance;
        if (gsm == null || current?.round_result == null) return;
        HongqueWinnerResultInfo[] winners = current.round_result.winners
            ?? Array.Empty<HongqueWinnerResultInfo>();
        int count = Math.Max(1, winners.Length);
        int scoreRows = gsm.player_to_info.Values.Max(info => info.score_history?.Count ?? 0);
        if (restored) {
            // Full snapshots already include these score rows. Restore only their
            // explanations, without adding scores or duplicate history entries.
            while (gsm.roundSettlementHistory.Count < scoreRows) gsm.roundSettlementHistory.Add(null);
        }
        for (int i = 0; i < count; i++) {
            HongqueWinnerResultInfo result = winners.Length == 0 ? null : winners[i];
            int winner = result?.player ?? -1;
            var changes = new Dictionary<int, int>();
            foreach (int seat in gsm.indexToPosition.Keys)
                changes[seat] = result?.score_changes != null && result.score_changes.TryGetValue(seat, out int delta) ? delta : 0;
            string huClass = result == null ? "liuju"
                : current.round_result.reason == "self_draw" ? "hu_self" : "hu";
            string username = winner >= 0 ? gsm.player_to_info[gsm.indexToPosition[winner]].username : "";
            var snapshot = ScoreHistorySettlementHelper.CreateFromShowResult(
                gsm.subRule, huClass, winner, username, result?.points ?? 0, BuildFanTokens(result),
                ConvertTiles(result?.hand), BuildResultMeldMasks(result?.melds),
                result?.@base, null, null, changes);
            if (restored) {
                int row = scoreRows - count + i;
                if (row >= 0) gsm.roundSettlementHistory[row] = snapshot;
            } else {
                SettlementPresenter.Current.AppendScoreboard(snapshot, changes);
            }
        }
        GameSceneUIManager.Instance.UpdateScoreRecord();
    }

    private static string[] BuildFanTokens(HongqueWinnerResultInfo result) {
        return (result?.fans ?? Array.Empty<HongqueFanInfo>())
            // 服务端已把复计番合并为一个条目并给出 total；客户端逐条照单展示。
            .Select(fan => $"{fan.name}|{fan.total}")
            .ToArray();
    }

    private IEnumerator ShowMultiRonSequence(HongqueStateInfo current, Dictionary<int, int> finalScores) {
        HongqueWinnerResultInfo[] results = current.round_result.winners;
        int[] order = current.round_result.winner_indices
            ?? results.Select(item => item.player).ToArray();
        NormalGameStateManager gsm = NormalGameStateManager.Instance;
        Dictionary<int, int[]> simultaneousHuHands = results
            .Where(item => item != null)
            .ToDictionary(item => item.player, item => ConvertTiles(item.hand));
        // Reconstruct the pre-settlement scores, then apply each authoritative
        // winner row in order, including that hand's discarder penalty.
        Dictionary<int, int> initialScores = new Dictionary<int, int>(finalScores);
        foreach (var change in current.round_result.score_changes) {
            if (initialScores.ContainsKey(change.Key)) initialScores[change.Key] -= change.Value;
        }
        foreach (KeyValuePair<int, string> seat in gsm.indexToPosition) {
            if (initialScores.TryGetValue(seat.Key, out int score)
                    && gsm.player_to_info.TryGetValue(seat.Value, out PlayerInfoClass playerInfo)) {
                playerInfo.score = score;
            }
        }
        BoardCanvas.Instance?.UpdatePlayerScores(initialScores, gsm.indexToPosition);
        for (int i = 0; i < order.Length; i++) {
            HongqueWinnerResultInfo result = results
                .FirstOrDefault(item => item != null && item.player == order[i]);
            if (result == null) continue;
            bool isLast = i == order.Length - 1;
            EndResultPanel.Instance?.SetReadyStatusVisible(isLast);
            Dictionary<int, int> stageScoreChanges = new Dictionary<int, int>();
            foreach (KeyValuePair<int, string> seat in gsm.indexToPosition) {
                int delta = result.score_changes.TryGetValue(seat.Key, out int value) ? value : 0;
                initialScores[seat.Key] += delta;
                if (gsm.player_to_info.TryGetValue(seat.Value, out PlayerInfoClass playerInfo)) {
                    stageScoreChanges[playerInfo.original_player_index] = delta;
                }
            }
            Dictionary<int, int> stageScores = new Dictionary<int, int>(initialScores);
            yield return PresentHuResultCoroutine(
                result, stageScores, stageScoreChanges, current, isLast,
                i == 0 ? simultaneousHuHands : null,
                skipHandReveal: i > 0);
            BoardCanvas.Instance?.UpdatePlayerScores(stageScores, gsm.indexToPosition);
        }
    }

    private IEnumerator PresentHuResultCoroutine(
        HongqueWinnerResultInfo result, Dictionary<int, int> scores,
        Dictionary<int, int> stageScoreChanges,
        HongqueStateInfo current, bool finalPanel,
        Dictionary<int, int[]> simultaneousHuHands = null,
        bool skipHandReveal = false) {
        // 服务端每个 fans 条目对应客户端一行；复计结果使用服务端合并后的 total。
        string[] fanTokens = BuildFanTokens(result);
        string huClass = current.round_result.reason == "self_draw" ? "hu_self" : "hu";
        // 与其他麻将规则共用完整结算链：清操作与提示 -> 和牌字样/音效 -> 3D 倒牌 -> 结算面板。
        // 荣和复用河牌移入流程，计分用完整手牌只传给通用结算，不改变桌面手牌数据。
        yield return RoundEndPresentation.Instance.PresentHuResultSequenceCoroutine(
            result.player, scores, result.points, fanTokens, huClass,
            ConvertTiles(result.hand), Array.Empty<int>(),
            BuildResultMeldMasks(result.melds),
            result.@base, null, null, stageScoreChanges,
            isSilent: current.round_result.silent,
            hepaiTile: ResolveWinningPresentationTile(result),
            finalPanel: finalPanel,
            simultaneousHuHands: simultaneousHuHands,
            skipHandReveal: skipHandReveal);
    }

    private static int ResolveWinningPresentationTile(HongqueWinnerResultInfo result) {
        // 0 保留旧协议的默认行为；-1 表示新协议明确说明没有独立和牌张。
        if (!result.HasWinningTile) return 0;
        return string.IsNullOrEmpty(result.winning_tile) ? -1 : HongqueTileVisual.FromCode(result.winning_tile);
    }

    private void PresentHuResult(
        HongqueWinnerResultInfo result, Dictionary<int, int> scores,
        HongqueStateInfo current, bool finalPanel) {
        // 服务端每个 fans 条目对应客户端一行；复计结果使用服务端合并后的 total。
        string[] fanTokens = BuildFanTokens(result);
        string huClass = current.round_result.reason == "self_draw" ? "hu_self" : "hu";
        // 与其他麻将规则共用完整结算链：清操作与提示 -> 和牌字样/音效 -> 3D 倒牌 -> 结算面板。
        // 荣和复用河牌移入流程，计分用完整手牌只传给通用结算，不改变桌面手牌数据。
        RoundEndPresentation.Instance.PresentHuResultSequence(
            result.player, scores, result.points, fanTokens, huClass,
            ConvertTiles(result.hand), Array.Empty<int>(),
            BuildResultMeldMasks(result.melds),
            result.@base, null, null, current.round_result.score_changes,
            isSilent: current.round_result.silent,
            hepaiTile: ResolveWinningPresentationTile(result),
            finalPanel: finalPanel);
    }

    /// <summary>
    /// 终局：服务端在最后一局 ready 结束后广播 game_end。
    /// 关闭上一局的结算面板，用最终分数展示排位并允许返回大厅。
    /// </summary>
    private void ShowGameEnd(HongqueStateInfo current) {
        // Ranked games must wait for the authoritative game_end packet with Elo results.
        if (gameEndShown || GameSession.Current.RoomType == "match") return;
        gameEndShown = true;
        HongqueRoundResultInfo result = current.round_result;
        if (result?.scores == null || result.scores.Count != 4) {
            Debug.LogError("虹雀终局消息缺少四家最终分数");
            return;
        }
        NormalGameStateManager gsm = NormalGameStateManager.Instance;
        gsm.SwitchCurrentPlayer("None", "ClearAction", 0);
        TipsBlock.Instance?.HideTipsBlock();
        TipsContainer.Instance?.HideTips();

        Dictionary<int, int> scores = new Dictionary<int, int>(result.scores);
        foreach (KeyValuePair<int, string> seat in gsm.indexToPosition) {
            if (scores.TryGetValue(seat.Key, out int score)
                    && gsm.player_to_info.TryGetValue(seat.Value, out PlayerInfoClass info)) {
                info.score = score;
            }
        }
        BoardCanvas.Instance?.UpdatePlayerScores(scores, gsm.indexToPosition);

        // 关闭上一局的“和牌/流局”结算面板，展示最终排位与分数。
        EndResultPanel.Instance?.ClearEndResultPanel();
        EndGamePanel.Instance?.ClearEndGamePanel();

        List<HongquePlayerInfo> ordered = (current.players ?? Array.Empty<HongquePlayerInfo>())
            .Where(player => player != null)
            .OrderByDescending(player => scores.TryGetValue(player.index, out int s) ? s : player.score)
            .ToList();
        Dictionary<string, Dictionary<string, object>> finalData =
            new Dictionary<string, Dictionary<string, object>>();
        for (int i = 0; i < ordered.Count; i++) {
            HongquePlayerInfo player = ordered[i];
            int score = scores.TryGetValue(player.index, out int s) ? s : player.score;
            finalData[player.index.ToString()] = new Dictionary<string, object> {
                ["username"] = player.username,
                ["user_id"] = player.user_id,
                ["score"] = score,
                ["rank"] = i + 1,
                ["pt"] = 0f,
                ["currency_delta_minor"] = 0L,
                ["original_player_index"] = player.index,
            };
        }
        PlayerSession.Current.SetGamestateId("");
        EndGamePanel.Instance?.ShowGameEndPanel("", "", "", finalData);
    }

    private static int[][] BuildResultMeldMasks(HongqueMeldInfo[] melds) {
        if (melds == null) return Array.Empty<int[]>();
        List<int[]> result = new List<int[]>();
        foreach (HongqueMeldInfo meld in melds) {
            List<int> mask = new List<int>();
            foreach (string code in meld.tiles ?? Array.Empty<string>()) {
                // 虹雀副露统一竖排：结算展示也不区分认走张。
                mask.Add(0);
                mask.Add(HongqueTileVisual.FromCode(code));
            }
            result.Add(mask.ToArray());
        }
        return result.ToArray();
    }

    private static HongqueEventInfo FindOpeningDrawEvent(HongqueStateInfo snapshot) {
        if (snapshot?.events == null || snapshot.phase != "turn" || snapshot.players == null) return null;
        if (snapshot.players.Any(player =>
                (player.discards != null && player.discards.Length > 0)
                || (player.melds != null && player.melds.Length > 0)
                || player.supplements > 0)) {
            return null;
        }
        return snapshot.events
            .Where(item => item != null && item.type == "draw" && item.player == snapshot.dealer)
            .OrderByDescending(item => item.id)
            .FirstOrDefault();
    }

    private GameInfo BuildGameInfo(HongqueEventInfo excludedOpeningDraw = null) {
        PlayerInfo[] players = new PlayerInfo[state.players.Length];
        for (int i = 0; i < state.players.Length; i++) {
            players[i] = BuildPlayerInfo(state.players[i], excludedOpeningDraw);
        }
        PlayerInfo self = players.First(player => player.player_index == state.you);
        return new GameInfo {
            room_id = state.room_id,
            gamestate_id = gamestateId,
            view_player_index = IsSpectating ? state.you : (int?)null,
            tips = state.tips,
            count_tips = state.count_tips,
            pointer_tips = state.pointer_tips,
            current_player_index = state.current_player,
            action_tick = state.action_tick,
            max_round = state.max_round,
            tile_count = state.wall_count,
            current_round = state.round,
            step_time = state.step_time,
            round_time = state.round_time,
            room_type = string.IsNullOrEmpty(state.room_type) ? "custom" : state.room_type,
            match_queue_type = state.match_queue_type,
            match_tier = state.match_tier,
            room_rule = "hongque",
            sub_rule = state.sub_rule,
            dealer_index = state.dealer,
            players_info = players,
            player_entry_order = players.Select(player => player.user_id).ToArray(),
            self_hand_tiles = self.hand_tiles ?? Array.Empty<int>(),
            dora_indicators = Array.Empty<int>(),
            kan_dora_indicators = Array.Empty<int>(),
            detailed_config = new Dictionary<string, object> { {"hongque_colourless", state.hongque_colourless}, {"hongque_min_fan", state.hongque_min_fan}, {"hongque_min_points", state.hongque_min_points} },
        };
    }

    private PlayerInfo BuildPlayerInfo(HongquePlayerInfo source, HongqueEventInfo excludedOpeningDraw = null) {
        List<string> combinations = new List<string>();
        List<int[]> masks = new List<int[]>();
        if (source.melds != null) {
            foreach (HongqueMeldInfo meld in source.melds) {
                int[] tileIds = ConvertTiles(meld.tiles);
                string prefix = meld.kind == "triplet" ? "k" : meld.kind == "rainbow" ? "h" : "s";
                combinations.Add(prefix + (tileIds.Length > 0 ? tileIds[0].ToString() : "0"));
                List<int> mask = new List<int>();
                foreach (int id in tileIds) {
                    // 虹雀不保留来源座位横置；计分板与桌面统一保存竖立标记。
                    mask.Add(0);
                    mask.Add(id);
                }
                masks.Add(mask.ToArray());
            }
        }
        List<int> hand = (source.index == state.you ? ConvertTiles(state.hand) : ConvertTiles(source.hand)).ToList();
        bool excludeDraw = excludedOpeningDraw != null && excludedOpeningDraw.player == source.index;
        if (excludeDraw && source.index == state.you && !string.IsNullOrEmpty(excludedOpeningDraw.tile)) {
            hand.Remove(HongqueTileVisual.FromCode(excludedOpeningDraw.tile));
        }
        int handCount = source.index == state.you ? hand.Count : Mathf.Max(0, source.hand_count - (excludeDraw ? 1 : 0));
        return new PlayerInfo {
            username = source.username,
            user_id = source.user_id,
            hand_tiles_count = handCount,
            hand_tiles = hand.ToArray(),
            discard_tiles = ConvertTiles(source.discards),
            discard_origin_tiles = ConvertTiles(source.discards),
            combination_tiles = combinations.ToArray(),
            combination_mask = masks.ToArray(),
            remaining_time = state.remaining_time,
            player_index = source.index,
            original_player_index = source.index,
            score = source.score,
            title_used = source.title_used > 0 ? source.title_used : 1,
            profile_used = source.profile_used > 0 ? source.profile_used : 1,
            avatar_frame_used = source.avatar_frame_used,
            character_used = source.character_used > 0 ? source.character_used : 1,
            voice_used = source.voice_used > 0 ? source.voice_used : 1,
            huapai_list = Array.Empty<int>(),
            score_history = source.score_history ?? Array.Empty<string>(),
            round_number_history = source.round_number_history ?? Array.Empty<int>(),
            tag_list = Array.Empty<string>(),
            initial_hu_types = Array.Empty<string>(),
            discard_riichi_flags = new bool[source.discards?.Length ?? 0],
        };
    }

    private static int[] ConvertTiles(string[] codes) {
        if (codes == null) return Array.Empty<int>();
        return codes.Select(HongqueTileVisual.FromCode).Where(id => id != 0).ToArray();
    }
}
