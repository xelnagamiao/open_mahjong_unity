using System;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// GameRecordManager 延时观战模式扩展
/// - 直播观战：自动推进，仅回放已发生的 action tick（不展示 ask 操作按钮）
/// - 牌谱阅览：手动步进
/// </summary>
public partial class GameRecordManager {
    public bool IsSpectating { get; private set; } = false;
    /// <summary>true=直播观战模式 false=牌谱阅览模式(观战中手动浏览历史节点)</summary>
    public bool IsLiveSpectatorMode { get; private set; } = true;

    /// <summary>
    /// 延时观战（牌谱流）专用 gamestate_id，与实时观战/正常对局使用的 UserDataManager.GamestateId 分离。
    /// static：冷启动时 GamePanel 被关掉，GameRecordManager.Awake 可能尚未执行，Instance 为空时仍需能登记会话。
    /// </summary>
    private static string _delayedSpectatorGamestateId = "";
    private static double _delayedSpectatorPreparedAt = 0;
    private const double PendingDelayedSpectatorTimeoutSeconds = 12.0;
    public static int DelayedSpectatorSessionVersion { get; private set; }

    /// <summary>已请求加入延时观战但尚未收到 record_init（或尚未进入 IsSpectating）。</summary>
    public bool HasPendingDelayedSpectatorSession => HasPendingDelayedSpectatorSessionStatic;

    /// <summary>供 Instance 尚未就绪时判断是否有待加入的延时观战（超时自动失效，防止网络异常永久锁死）。</summary>
    public static bool HasPendingDelayedSpectatorSessionStatic {
        get {
            if (string.IsNullOrEmpty(_delayedSpectatorGamestateId)) return false;
            if (Instance != null && Instance.IsSpectating) return false;
            if (_delayedSpectatorPreparedAt > 0
                && Time.realtimeSinceStartupAsDouble - _delayedSpectatorPreparedAt > PendingDelayedSpectatorTimeoutSeconds) {
                _delayedSpectatorGamestateId = "";
                _delayedSpectatorPreparedAt = 0;
                DelayedSpectatorSessionVersion++;
                return false;
            }
            return true;
        }
    }

    private Coroutine autoPlayCoroutine;
    private float autoPlaySpeed = 1.0f;
    private bool waitingForMoreTicks = false;
    private bool PauseAutoPlay => !IsLiveSpectatorMode;
    /// <summary>同一 (局, 节点) 上「已是最后行动」提示仅展示一次，避免滚轮/连点重复刷屏。</summary>
    private int _lastReachedLastActionTipRound = -1;
    private int _lastReachedLastActionTipNode = -1;

    [Header("观战模式面板（仅观战时显示）")]
    [SerializeField] private TMP_Text spectatorModeText;
    [SerializeField] private Button spectatorBackLiveButton;
    [SerializeField] private Button spectatorExitButton;

    /// <summary>
    /// 延时观战：在发出 add_spectator 时绑定目标对局（纯牌谱阅览、实时观战不走此路径）。
    /// </summary>
    public static void PrepareDelayedSpectatorSession(string gamestateId) {
        if (string.IsNullOrEmpty(gamestateId)) return;
        _delayedSpectatorGamestateId = gamestateId;
        _delayedSpectatorPreparedAt = Time.realtimeSinceStartupAsDouble;
        DelayedSpectatorSessionVersion++;
    }

    public static void ClearDelayedSpectatorSession() {
        NetworkManager.Instance?.ClearMatchSpectatorSession();
        _delayedSpectatorGamestateId = "";
        _delayedSpectatorPreparedAt = 0;
        DelayedSpectatorSessionVersion++;
    }

    /// <summary>仅当当前待加入目标与给定 gamestateId 一致（或未指定）时清理，避免旧请求的延迟失败回包误清新请求。</summary>
    public static void ClearDelayedSpectatorSessionIfMatching(string gamestateId) {
        if (!string.IsNullOrEmpty(gamestateId) && _delayedSpectatorGamestateId != gamestateId) return;
        ClearDelayedSpectatorSession();
    }

    /// <summary>延时观战推送是否属于当前会话（message_info.title = gamestate_id）。</summary>
    public static bool IsCurrentDelayedSpectator(string gamestateId) {
        return !string.IsNullOrEmpty(_delayedSpectatorGamestateId)
            && _delayedSpectatorGamestateId == gamestateId;
    }

    /// <summary>
    /// 客户端已放弃延时观战但服务端可能仍保留观战连接时，主动请求移除。
    /// </summary>
    public static void AbandonDelayedSpectatorSessionOnServer() {
        NetworkManager.Instance?.LeaveMatchSpectator();
        if (string.IsNullOrEmpty(_delayedSpectatorGamestateId)) return;
        string gamestateId = _delayedSpectatorGamestateId;
        ClearDelayedSpectatorSession();
        _ = GameStateNetworkManager.Instance.RemoveSpectator(gamestateId);
    }

    /// <summary>
    /// 开始延时观战：解析初始牌谱、剔除 ask 节点、快进到最新状态、启动自动播放。
    /// 直播定位到播放时钟，保留已发布的后续动作作为缓冲。
    /// </summary>
    public void StartSpectating(string recordJson) {
        if (!IsSpectating && LobbyStateGuard.BlockIfInMatchQueueForSpectator()) return;
        if (!IsSpectating && !HasPendingDelayedSpectatorSession
            && GameSessionGuard.BlockIfExclusiveSession("进入延时观战")) return;

        IsSpectating = true;
        IsLiveSpectatorMode = true;
        waitingForMoreTicks = false;
        ResetReachedLastActionTipGate();
        ClearSpectatorActionButtons();

        var root = JObject.Parse(recordJson);
        var clock = root["released_at_ms"] == null ? null : new SpectatorTimeline(root, SpectatorNowMs);
        var decoded = new GameRecord();
        ReplayFrameLoader.Finish(GameRecordJsonDecoder.DecodeRounds(root, decoded));
        ReplayFrameLoader.Finish(LoadRecordAt(decoded, ExtractPlayerArray(root), null, 1, -1, null));
        timeline = clock;

        // 服务端 ask_hand/ask_other 不入牌谱，仅回放已发生的操作。
        RemoveAskTicksFromAllRounds();
        SyncRoundInspectorAndRoundButtons();

        JumpToLatestState();
        ShowSpectatorModePanel(true);
        BindSpectatorButtons();
        // LoadRecord 会将 CurrentMode 重置为 Record，这里统一回到观战直播模式
        SetSpectatorModeFlags(true);

        if (autoPlayCoroutine != null) {
            StopCoroutine(autoPlayCoroutine);
        }
        autoPlayCoroutine = StartCoroutine(AutoPlayCoroutine());
    }

    public void StopSpectating() {
        if (!IsSpectating) return;
        AbandonDelayedSpectatorSessionOnServer();
        ResetForSessionEnd();
        GameSceneTeardown.ResetToIdle();
    }

    /// <summary>
    /// 会话结束时只清理本地观战状态，不再通过即将被替换的 WebSocket 发送退出请求。
    /// </summary>
    public void ResetForSessionEnd() {
        ClearMatchRecord();
        ReleaseRecordMemory();
        IsSpectating = false;
        IsLiveSpectatorMode = true;
        CurrentMode = RecordManagerMode.Record;
        waitingForMoreTicks = false;
        ResetReachedLastActionTipGate();
        ClearSpectatorActionButtons();
        ShowSpectatorModePanel(false);
        UpdateModeUIVisibility();
        if (autoPlayCoroutine != null) {
            StopCoroutine(autoPlayCoroutine);
            autoPlayCoroutine = null;
        }
        ClearDelayedSpectatorSession();
    }

    /// <summary>切换到牌谱阅览模式：用于观战中手动切离最后节点。</summary>
    public void SwitchToRecordMode() {
        if (!IsSpectating) return;
        if (MatchSession != null) MatchSession.Mode = compareWallToggle != null && compareWallToggle.isOn
            ? MatchRecordSession.PlaybackMode.Compare : MatchRecordSession.PlaybackMode.History;
        SetSpectatorModeFlags(false);
        ClearSpectatorActionButtons();
    }

    /// <summary>切回直播观战模式：自动推进并对齐到当前最新状态。</summary>
    public void SwitchToLiveMode() {
        if (!IsSpectating) return;
        if (MatchSession != null) {
            MatchSession.Mode = MatchRecordSession.PlaybackMode.Live;
            compareWallToggle?.SetIsOnWithoutNotify(false);
            UpdateMatchControls();
        }
        SetSpectatorModeFlags(true);
        ClearSpectatorActionButtons();
        JumpToLatestState();
    }

    /// <summary>
    /// 根据当前节点位置自动判定观战子模式：
    /// - 在最后一局最后节点：直播观战模式
    /// - 否则：牌谱阅览模式
    /// </summary>
    public void RefreshSpectatorModeByNodePosition() {
        if (!IsSpectating) return;
        if (MatchSession != null) {
            if (MatchSession.Mode != MatchRecordSession.PlaybackMode.Live) SetSpectatorModeFlags(false);
            return;
        }
        if (IsAtSpectatorTail()) {
            SetSpectatorModeFlags(true);
        } else {
            SetSpectatorModeFlags(false);
            ClearSpectatorActionButtons();
        }
    }

    public void NotifyReachedLastAction() {
        if (_lastReachedLastActionTipRound == currentRoundIndex
            && _lastReachedLastActionTipNode == currentNode) {
            return;
        }
        _lastReachedLastActionTipRound = currentRoundIndex;
        _lastReachedLastActionTipNode = currentNode;
        GameHost.Current.ShowTip("观战", false, "已经是最后一个行动了");
    }

    private void ResetReachedLastActionTipGate() {
        _lastReachedLastActionTipRound = -1;
        _lastReachedLastActionTipNode = -1;
    }

    /// <summary>供按钮逻辑判断：当前局是否还能继续前进一步。</summary>
    public bool CanAdvanceCurrentRound() {
        return HasMoreSpectatorTicks();
    }

    public void ShowSpectatorInfo() {
        if (!IsSpectatorSession) return;
        ToggleInfoPage(InfoPage.Game);
    }

    /// <summary>
    /// 接收服务端推送的增量数据：ask 节点丢弃，仅将已发生的操作追加到 actionTicks。
    /// </summary>
    public void AppendSpectatorTicks(string updatesJson) {
        if (gameRecord == null || !IsSpectating) return;

        bool roundStructureChanged = false;
        bool currentRoundChanged = false;
        bool hasRecordData = false;

        JArray updates = JArray.Parse(updatesJson);
        if (TimedStream && updates.First?["released_at_ms"] != null)
            timeline.Observe((long)updates.First["released_at_ms"], SpectatorNowMs);
        foreach (JToken update in updates) {
            string type = update["type"]?.Value<string>();

            if (type == "round_timing") {
                if (TimedStream) timeline.AnnounceNextRound(update);
                continue;
            }
            hasRecordData = true;
            if (type == "new_round") {
                int roundIndex = update["round_index"]?.Value<int>() ?? 0;
                JObject roundDataJson = update["round_data"] as JObject;
                if (roundDataJson == null || roundIndex <= 0) continue;

                Round newRound = ParseSpectatorRound(roundDataJson, roundIndex);
                if (TimedStream) timeline.AddRound(roundIndex, (long)update["round_start_ms"], roundDataJson);
                RemoveAskTicksFromRound(newRound);
                gameRecord.gameRound.rounds[roundIndex] = newRound;
                roundStructureChanged = true;
            } else if (type == "ticks") {
                int roundIndex = update["round_index"]?.Value<int>() ?? 0;
                JArray newTicks = update["new_ticks"] as JArray;
                if (newTicks == null) continue;
                if (!gameRecord.gameRound.rounds.TryGetValue(roundIndex, out Round roundData)) continue;
                int targetNode = roundData.actionTicks.Count;
                if (TimedStream) timeline.Append(roundIndex, newTicks, update["action_times_ms"] as JArray);

                foreach (JToken tickToken in newTicks) {
                    JArray tickArr = tickToken as JArray;
                    if (tickArr == null) continue;
                    List<string> tick = ConvertTickArrayToList(tickArr);
                    if (IsAskTick(tick)) {
                        continue;
                    }
                    roundData.actionTicks.Add(tick);
                    GameRecordJsonDecoder.ValidateKanMoGangTick(tick, $"round_index_{roundIndex} tick#{targetNode}");
                    // 观战实时累计分值变化，确保计分板分值列随结算更新而非恒为 0
                    GameRecordJsonDecoder.AccumulateScoreChangesFromTick(roundData, tick);
                    targetNode++;
                    if (roundIndex == currentRoundIndex) {
                        currentRoundChanged = true;
                    }
                }
            }
        }

        if (!hasRecordData) return;
        if (roundStructureChanged || currentRoundChanged) {
            SyncRoundInspectorAndRoundButtons();
            if (gameRecord.gameRound.rounds.ContainsKey(currentRoundIndex)) {
                BuildTurnIndex();
                RefreshCurrentRecordTexts();
            }
            // 计分板若处于打开状态，随结算实时刷新分值列
            if (ScoreHistoryPanel.Instance != null && ScoreHistoryPanel.Instance.gameObject.activeSelf) {
                RefreshRecordScoreTable();
            }
        }

        if (waitingForMoreTicks) {
            waitingForMoreTicks = false;
        }

        // 若用户在牌谱阅览模式且已到最后一局最后节点，恢复直播模式
        if (MatchSession == null && !IsLiveSpectatorMode && gameRecord?.gameRound?.rounds != null) {
            int lastRound = 0;
            foreach (var kvp in gameRecord.gameRound.rounds) {
                if (kvp.Key > lastRound) lastRound = kvp.Key;
            }
            if (currentRoundIndex == lastRound &&
                gameRecord.gameRound.rounds.TryGetValue(lastRound, out Round lr) &&
                lr.actionTicks != null &&
                currentNode >= lr.actionTicks.Count) {
                SwitchToLiveMode();
            }
        }
    }

    private void BindSpectatorButtons() {
        spectatorBackLiveButton.onClick.RemoveAllListeners();
        spectatorBackLiveButton.onClick.AddListener(SwitchToLiveMode);
        spectatorExitButton.onClick.RemoveAllListeners();
        spectatorExitButton.onClick.AddListener(OnClickExitSpectator);
    }

    private void OnClickExitSpectator() {
        PostGameNavigator.ExitToLobby();
    }

    private void ShowSpectatorModePanel(bool show) {
        if (spectatingPanel) spectatingPanel.SetActive(show);
        LayoutRecordControlButtons(recordAutoPlayButton && recordAutoPlayButton.gameObject.activeSelf);
    }

    private void UpdateSpectatorModeText() {
        TableText.Set(spectatorModeText, IsLiveSpectatorMode ? "table.replay.live_mode" : "table.replay.replay_mode");
        TMP_Text label = spectatorBackLiveButton.GetComponentInChildren<TMP_Text>(true);
        TableText.Set(label, "table.replay.return_live");
        spectatorBackLiveButton.interactable = !IsLiveSpectatorMode;
    }

    private void SetSpectatorModeFlags(bool live) {
        IsLiveSpectatorMode = live;
        CurrentMode = live ? RecordManagerMode.Spectator : RecordManagerMode.RecordOnSpectator;
        UpdateSpectatorModeText();
        UpdateModeUIVisibility();
        RefreshReplayPresentation();
    }

    private IEnumerator AutoPlayCoroutine() {
        // Finish binding the table before an already complete stream can exit.
        if (TimedStream && MatchSession != null) yield return null;
        while (IsSpectating) {
            if (PauseAutoPlay && MatchSession != null && MatchSession.FinalStreamsApplied) {
                autoPlayCoroutine = null;
                FinishMatchSpectator(false);
                yield break;
            }
            if (TimedStream) {
                if (!PauseAutoPlay) PlayTimedSpectatorFrame();
                yield return null;
                continue;
            }
            if (PauseAutoPlay) {
                yield return new WaitForSeconds(0.3f);
                continue;
            }

            // 直播观战由 AutoPlay + end tick 驱动推进；和牌面板会置 IsAwaitingRecordResultConfirm，
            // 若在此阻塞则永远无法执行 end tick 切局。停留时长由 GetSpectatorEndHoldDelay 控制。
            if (BlocksRecordNavigation && !IsLiveSpectatorMode) {
                yield return new WaitForSeconds(0.1f);
                continue;
            }

            if (!HasMoreSpectatorTicks()) {
                int nextRound = currentRoundIndex + 1;
                if (gameRecord.gameRound.rounds.ContainsKey(nextRound) && SpectatorCurrentRoundEndedWithEndTick()) {
                    ClearRecordRoundEndPanels();
                    GotoSelectRound(nextRound, false);
                    continue;
                }
                waitingForMoreTicks = true;
                yield return new WaitForSeconds(0.5f);
                continue;
            }

            int playbackRound = currentRoundIndex;
            int playbackNode = currentNode;
            string nextAction = PeekNextTickAction();
            bool holdPreviousHuResult = ShouldHoldPreviousHuResult(nextAction);
            if (IsHongqueRecord() && (nextAction == "end" || holdPreviousHuResult)) {
                // 连杠的落牌、飘字与语音可能长于面板原本的停留预算。
                // 先等结算面板实际准备好，再开始它的停留计时，不能让 end 紧跟面板首帧。
                while (IsSpectating && !PauseAutoPlay && currentRoundIndex == playbackRound
                        && currentNode == playbackNode && _recordHuPresentationActive) {
                    yield return null;
                }
                if (!IsSpectating) yield break;
                if (PauseAutoPlay || currentRoundIndex != playbackRound || currentNode != playbackNode) continue;
            }
            // end tick 会清除上一条结算（和牌/流局）面板。这里需按结算面板的完整演出时长保持，
            // 否则会出现“和牌面板一闪而过就进入下一局”的问题（应与真实玩家 8 秒确认倒计时一致）。
            float delay = nextAction == "end" || holdPreviousHuResult
                ? GetSpectatorEndHoldDelay()
                : GetSpectatorDelay(nextAction);
            yield return new WaitForSeconds(delay / autoPlaySpeed);
            // end tick 会 ClearRecordRoundEndPanels → CancelRecordHuPresentation，中断进行中的和牌 3D 演出协程。
            // 必须等演出协程结束再执行 end，否则和牌面板一闪而过或根本没显示完。
            if (nextAction == "end" || holdPreviousHuResult) {
                float waited = 0f;
                while (_recordHuPresentationActive && waited < 10f) {
                    yield return new WaitForSeconds(0.1f);
                    waited += 0.1f;
                }
            }
            // 手补花需先飞花再收拢，实际时长超过 bd 的 0.3 秒间隔。
            // 若提前摸入下一张，上一笔收拢会清掉新摸牌的标记，随后摸补就会漏删花牌。
            while (IsSpectating && !PauseAutoPlay && Game3DManager.Instance.HasPendingRecordHandAnimations) {
                yield return null;
            }
            if (!IsSpectating) yield break;
            // 等待期间可能滚轮回退、切局或切换为阅览模式，不得再执行旧位置的待播行动。
            if (PauseAutoPlay || currentRoundIndex != playbackRound || currentNode != playbackNode) continue;
            SpectatorNextAction();
        }
    }

    private bool HasMoreSpectatorTicks() {
        if (gameRecord?.gameRound?.rounds == null) return false;
        if (!gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundData)) return false;
        return roundData.actionTicks != null && currentNode < roundData.actionTicks.Count;
    }

    private string PeekNextTickAction() {
        if (currentNode < 0) return "";
        if (!gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundData)) return "";
        if (roundData.actionTicks == null) return "";
        int node = currentNode;
        while (node < roundData.actionTicks.Count && IsRecordSilentTick(roundData.actionTicks[node])) {
            node++;
        }
        if (node >= roundData.actionTicks.Count) return "";
        List<string> tick = roundData.actionTicks[node];
        return tick[0];
    }

    private float GetSpectatorDelay(string action) {
        switch (action) {
            case "state": return 0f;
            case "reset":
            case "ask_hand":
            case "ask_other": return 0f;
            case "d":
            case "gd":
            case "nd":
            case "bd": return 0.3f;
            case "c": return 0.4f;
            case "bh":
            case "nuki": return 0.3f;
            case "ag":
            case "jg": return 0.6f;
            case "cl":
            case "cm":
            case "cr":
            case "ca":
            case "p":
            case "g": return 0.6f;
            // 和牌前仅短暂停留以展示和牌张/摸切张，真正的“面板停留”由其后的 end tick 保持（见 GetSpectatorEndHoldDelay）。
            case "hu_self":
            case "hu_first":
            case "hu_second":
            case "hu_third":
            case "hu_riichi":
                if (action != "hu_riichi" && RecordHuTickFollowsShuhewei()) return 0.05f;
                return 1.0f;
            case "liuju":
                if (RecordHuTickFollowsShuhewei()) return 0.05f;
                return 2.0f;
            case "jiuzhongjiupai": return 2.0f;
            case "shuhewei": return 5.0f;
            case "end": return 0.5f;
            default: return 0.3f;
        }
    }

    /// <summary>
    /// 计算 end tick 的保持时长：end 会清除上一条结算面板，需保持到结算演出完成。
    /// - 和牌：按番/符数量计算完整面板演出时长，确认段用 SpectatorHuConfirmCountdownSeconds（5 秒）；
    /// - 流局/九种九牌：保持流局提示停留时间；
    /// - 其它：沿用默认短延时。
    /// </summary>
    private float GetSpectatorEndHoldDelay() {
        const float defaultDelay = 0.5f;
        if (gameRecord?.gameRound?.rounds == null) return defaultDelay;
        if (!gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundData)) return defaultDelay;
        if (roundData.actionTicks == null || currentNode <= 0 || currentNode > roundData.actionTicks.Count) return defaultDelay;

        List<string> prevTick = roundData.actionTicks[currentNode - 1];
        if (prevTick == null || prevTick.Count == 0) return defaultDelay;

        string prev = prevTick[0];
        if (RecordHuTickFollowsShuhewei() && (IsRecordHuClass(prev) || prev == "liuju")) {
            return defaultDelay;
        }
        if (prev == "blood" && prevTick.Count > 1) {
            if (prevTick[1] == "settle_hu") return RoundEndTiming.GetSichuanSettleHuPanelDuration(ParseHuFanList(prevTick, 5)?.Length ?? 0, true);
            if (prevTick[1] == "reveal_hu") return RoundEndTiming.RoundEndHandRevealSeconds;
        }
        switch (prev) {
            case "hu_self":
            case "hu_first":
            case "hu_second":
            case "hu_third": {
                // tick: [hu_class, hepai_index, hu_score, hu_fan_json, score_changes_json, base_fu?, fu_fan_list?]
                int fanCount = ParseHuFanList(prevTick, 3)?.Length ?? 0;
                bool guizhou = IsGuizhouRecord();
                if (guizhou) fanCount += GuizhouSettlementDisplay.Build(recordGuizhouInfo, ParseTickInt(prevTick, 1))?.Labels.Length ?? 0;
                int fuFanCount = prevTick.Count > 6 ? (ParseHuFanList(prevTick, 6)?.Length ?? 0) : 0;
                return RoundEndTiming.GetHuResultPanelDuration(fanCount, fuFanCount, 0f,
                    confirmCountdownSeconds: RoundEndTiming.SpectatorHuConfirmCountdownSeconds) + (guizhou ? .24f : 0f);
            }
            case "hu_riichi": {
                // tick: [hu_riichi, hepai_index, hu_class, han, fu, yaku[], ...]
                string huClass = prevTick.Count > 2 ? prevTick[2] : "hu_self";
                if (huClass == "jiuzhongjiupai" || SpecialLiujuCaptions.IsRiichiAbort(huClass)) {
                    return 2.0f;
                }
                int yakuCount = ParseHuFanList(prevTick, 5)?.Length ?? 0;
                return RoundEndTiming.GetHuResultPanelDuration(yakuCount, 0, 0f,
                    confirmCountdownSeconds: RoundEndTiming.SpectatorHuConfirmCountdownSeconds);
            }
            case "liuju":
            case "jiuzhongjiupai":
            case "ryuukyoku":
                return 2.0f;
            default:
                return defaultDelay;
        }
    }

    private void SpectatorNextAction() {
        if (!gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundData)) return;
        if (roundData.actionTicks == null) return;
        ConsumeRecordSilentTicks(roundData);
        if (currentNode >= roundData.actionTicks.Count) return;

        List<string> tick = roundData.actionTicks[currentNode];
        string action = tick[0];

        if (action == "end") {
            ClearRecordRoundEndPanels();
            currentNode++;
            int nextRound = currentRoundIndex + 1;
            if (gameRecord.gameRound.rounds.ContainsKey(nextRound)) {
                GotoSelectRound(nextRound, false);
            }
        } else if (action == "blood" && IsBloodBattleRecord()) {
            HandleSichuanLiujuStepReplay(tick);
            currentNode++;
            UpdateCurrentXunmuText();
        } else if (action == "liuju") {
            if (tick.Count >= 2 && UsesSichuanSettlementRecord()) {
                HandleSichuanLiujuStepReplay(tick);
                currentNode++;
                UpdateCurrentXunmuText();
            } else if (RecordHuTickFollowsShuhewei()) {
                NextAction();
            } else {
                RoundEndPresentation.Instance.PresentLiuju("流局", TimedStream, publicBaoTile: NewChineseRecordSettlementBao);
                currentNode++;
                UpdateCurrentXunmuText();
            }
        } else if (action == "jiuzhongjiupai") {
            TryGetActiveRecordRuleContext(out string roomRule, out _);
            RoundEndPresentation.Instance.PresentLiuju(SpecialLiujuCaptions.JiuzhongjiupaiCaption(roomRule), TimedStream);
            currentNode++;
            UpdateCurrentXunmuText();
        } else {
            // 局中错和不结束本局、不产生 end tick，其结算面板没有关闭时机。
            // 当本局继续打牌的行动 tick 到来、且仍残留着上一条（错和）结算面板时，先关闭面板，避免观战画面被一直盖住而“卡住”。
            if (IsContinuingPlayTickAction(action) && EndResultPanel.Instance != null
                && EndResultPanel.Instance.IsAwaitingRecordResultConfirm) {
                TryResumeAfterRecordCuoheContinue();
                EndResultPanel.Instance.ClearEndResultPanel();
            }
            NextAction();
        }
    }

    /// <summary>本局内继续推进牌局的行动 tick（摸/切/补花/吃碰杠/立直）；和牌/数和尾等结算 tick 不在其列。</summary>
    private static bool IsContinuingPlayTickAction(string action) {
        switch (action) {
            case "d":
            case "gd":
            case "nd":
            case "bd":
            case "c":
            case "bh":
            case "nuki":
            case "ag":
            case "jg":
            case "rk":
            case "cl":
            case "cm":
            case "cr":
            case "p":
            case "g":
            case "riichi":
                return true;
            default:
                return false;
        }
    }

    private static void ClearSpectatorActionButtons() {
        GameCanvas.Instance.ClearActionButton();
    }

    private void JumpToLatestState() {
        if (gameRecord?.gameRound?.rounds == null) return;
        ClearRecordRoundEndPanels();
        int lastRound = 1;
        foreach (var kvp in gameRecord.gameRound.rounds) {
            if (kvp.Key > lastRound) lastRound = kvp.Key;
        }
        double target = TimedStream ? timeline.Target(SpectatorNowMs) : 0;
        if (TimedStream) lastRound = timeline.RoundAt(target);
        ResetSpectatorTiming();
        currentRoundIndex = lastRound;
        InitGameRound(lastRound);
        int tickCount = 0;
        List<List<string>> actionTicks = null;
        if (gameRecord.gameRound.rounds.TryGetValue(lastRound, out Round rd) && rd.actionTicks != null) {
            actionTicks = rd.actionTicks;
            tickCount = actionTicks.Count;
        }
        // 快进到最新 node，但保留末尾「结算 + end」给 AutoPlay 正常播和牌/流局面板；GotoAction 只重建状态不触发演出。
        int catchUpNode;
        if (TimedStream) {
            catchUpNode = TimedCatchUpNode(timeline, actionTicks, lastRound, target);
        } else {
            catchUpNode = ResolveSpectatorCatchUpNode(actionTicks);
            catchUpNode = PreserveTrailingUnfinishedSettlements(actionTicks, catchUpNode);
        }
        if (catchUpNode > 0 || (TimedStream && currentNode < 0)) {
            GotoAction(catchUpNode);
        }
        waitingForMoreTicks = catchUpNode >= tickCount;
    }

    private int TimedCatchUpNode(SpectatorTimeline clock, List<List<string>> ticks, int round, double target) {
        int node = clock.NodeAt(round, target);
        while (node > 0 && GetTickAction(ticks, node - 1) == "end") node--;
        // The paired board includes all transfers. Don't replay each one on every switch.
        if (MatchSession != null && node > 0 && ticks[node - 1].Count > 1
            && (ticks[node - 1][0] == "liuju" || ticks[node - 1][0] == "blood"))
            return ticks[node - 1][1] == "board_summary" || ticks[node - 1][1] == "chajiao"
                && SichuanLobby.IsXueliuDoubles((string)MatchSession.Manifest?["sub_rule"]) ? node - 1 : node;
        while (node > 0 && IsSpectatorSettlementTick(GetTickAction(ticks, node - 1))) node--;
        return node;
    }

    /// <summary>
    /// 观战追帧目标 node：跳过已完结的 end，且若末尾是「结算→end」则停在结算 tick 前，由 AutoPlay 播面板后再 end 切局。
    /// </summary>
    private static int ResolveSpectatorCatchUpNode(List<List<string>> ticks) {
        if (ticks == null || ticks.Count == 0) return 0;
        int node = ticks.Count;
        while (node > 0 && GetTickAction(ticks, node - 1) == "end") {
            node--;
        }
        if (node < ticks.Count) {
            while (node > 0 && IsSpectatorSettlementTick(GetTickAction(ticks, node - 1))) {
                node--;
            }
        }
        return node;
    }

    private static string GetTickAction(List<List<string>> ticks, int index) {
        if (ticks == null || index < 0 || index >= ticks.Count) return "";
        List<string> tick = ticks[index];
        return tick != null && tick.Count > 0 ? tick[0] : "";
    }

    private static bool IsSpectatorSettlementTick(string action) {
        switch (action) {
            case "hu_self":
            case "hu_first":
            case "hu_second":
            case "hu_third":
            case "hu_riichi":
            case "liuju":
            case "jiuzhongjiupai":
            case "ryuukyoku":
            case "blood":
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// 本局 tick 已全部播完且最后一条为 end（与牌谱切局条件一致，防止下一局 key 先到就提前跳局）。
    /// </summary>
    private bool SpectatorCurrentRoundEndedWithEndTick() {
        if (!gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundData)) {
            return false;
        }
        if (roundData.actionTicks == null || roundData.actionTicks.Count == 0) {
            return false;
        }
        if (currentNode < roundData.actionTicks.Count) {
            return false;
        }
        List<string> lastTick = roundData.actionTicks[roundData.actionTicks.Count - 1];
        return lastTick != null && lastTick.Count > 0 && lastTick[0] == "end";
    }

    private string BuildSpectatorInfoString() {
        if (gameRecord?.gameRound?.rounds == null || gameRecord.gameRound.rounds.Count == 0) {
            return "暂无观战信息";
        }

        int lastRound = currentRoundIndex;
        foreach (int r in gameRecord.gameRound.rounds.Keys) {
            if (r > lastRound) lastRound = r;
        }

        int currentRoundActionCount = 0;
        int tileWallCount = 0;
        int currentRoundLabel = 0;
        if (gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round rd)) {
            currentRoundActionCount = rd.actionTicks?.Count ?? 0;
            tileWallCount = rd.tilesList?.Count ?? 0;
            currentRoundLabel = rd.currentRound;
        }

        int p0 = ReadGameTitleInt(gameRecord.gameTitle, "p0_uid", 0);
        int p1 = ReadGameTitleInt(gameRecord.gameTitle, "p1_uid", 0);
        int p2 = ReadGameTitleInt(gameRecord.gameTitle, "p2_uid", 0);
        int p3 = ReadGameTitleInt(gameRecord.gameTitle, "p3_uid", 0);
        string p0Name = userIdToUsername.TryGetValue(p0, out string n0) ? n0 : p0.ToString();
        string p1Name = userIdToUsername.TryGetValue(p1, out string n1) ? n1 : p1.ToString();
        string p2Name = userIdToUsername.TryGetValue(p2, out string n2) ? n2 : p2.ToString();
        string p3Name = userIdToUsername.TryGetValue(p3, out string n3) ? n3 : p3.ToString();

        string modeText = CurrentMode == RecordManagerMode.Spectator ? "直播观战模式" :
            (CurrentMode == RecordManagerMode.RecordOnSpectator ? "牌谱阅览模式(观战内)" : "牌谱模式");
        string liveText = IsLiveSpectatorMode ? "是" : "否";
        string atTailText = IsAtSpectatorTail() ? "是" : "否";

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("【观战信息】");
        sb.AppendLine($"模式: {modeText}");
        sb.AppendLine($"直播推进: {liveText}");
        sb.AppendLine($"是否在最新节点: {atTailText}");
        sb.AppendLine($"当前局: {currentRoundIndex}/{lastRound} (局标识:{currentRoundLabel})");
        sb.AppendLine($"当前节点: {currentNode}/{currentRoundActionCount}");
        sb.AppendLine($"当前行动玩家Index: {currentPlayerIndex}");
        sb.AppendLine($"当前视角玩家Index: {selectedPlayerIndex} (UID:{selectedPlayerUserid})");
        sb.AppendLine($"牌山剩余: {tileWallCount}");
        AppendCommitmentSaltLines(sb, gameRecord.gameTitle);
        sb.AppendLine($"玩家0: {p0Name} (ID:{p0})");
        sb.AppendLine($"玩家1: {p1Name} (ID:{p1})");
        sb.AppendLine($"玩家2: {p2Name} (ID:{p2})");
        sb.AppendLine($"玩家3: {p3Name} (ID:{p3})");
        return sb.ToString();
    }

    private bool IsAtSpectatorTail() {
        if (gameRecord?.gameRound?.rounds == null || gameRecord.gameRound.rounds.Count == 0) {
            return true;
        }
        int lastRound = 0;
        foreach (int r in gameRecord.gameRound.rounds.Keys) {
            if (r > lastRound) lastRound = r;
        }
        if (!gameRecord.gameRound.rounds.TryGetValue(lastRound, out Round lastRoundData) || lastRoundData.actionTicks == null) {
            return currentRoundIndex >= lastRound;
        }
        int tailNode = lastRoundData.actionTicks.Count;
        return currentRoundIndex == lastRound && currentNode >= tailNode;
    }

    private void SyncRoundInspectorAndRoundButtons() {
        _roundsListForInspector = gameRecord.gameRound.GetRoundsList();
        foreach (Round round in _roundsListForInspector) {
            round.UpdateActionTicksDisplay();
        }
        InvalidateRoundButtons();
    }

    private void UpdateModeUIVisibility() {
        bool inRecord = CurrentMode == RecordManagerMode.Record;
        bool inSpectator = CurrentMode == RecordManagerMode.Spectator || CurrentMode == RecordManagerMode.RecordOnSpectator;

        if (inSpectator) ExitButtonManager.Instance.ShowForSpectator();
        else if (inRecord) ExitButtonManager.Instance.ShowForRecord();
        else ExitButtonManager.Instance.HideAll();
        showGameInfoButton.gameObject.SetActive(true);
        UpdateGameInfoButtonLabel();
        // Keep an open status panel attached to the replay cursor.
        UpdateRecordAutoPlayButtonVisibility();
        UpdateRecordShareButtonVisibility();
    }

    private static bool IsAskTick(List<string> tick) {
        return tick != null && tick.Count > 0 && (tick[0] == "ask_hand" || tick[0] == "ask_other");
    }

    private static List<string> ConvertTickArrayToList(JArray tickArr) {
        return GameRecordJsonDecoder.ParseActionTick(tickArr);
    }

    private void RemoveAskTicksFromAllRounds() {
        if (gameRecord?.gameRound?.rounds == null) return;
        foreach (Round round in gameRecord.gameRound.rounds.Values) {
            RemoveAskTicksFromRound(round);
        }
    }

    private static void RemoveAskTicksFromRound(Round round) {
        if (round?.actionTicks == null) return;
        round.actionTicks.RemoveAll(IsAskTick);
    }

    private static int SafeGetInt(Dictionary<string, object> dict, string key) {
        if (dict != null && dict.TryGetValue(key, out object val) && val != null) {
            try { return Convert.ToInt32(val); } catch { return 0; }
        }
        return 0;
    }

    private static PlayerRecordInfo[] ExtractPlayerArray(JObject root) {
        try {
            JArray settingsArr = root["players_settings"] as JArray;
            if (settingsArr == null || settingsArr.Count == 0) return null;

            PlayerRecordInfo[] result = new PlayerRecordInfo[settingsArr.Count];
            for (int i = 0; i < settingsArr.Count; i++) {
                JObject ps = settingsArr[i] as JObject;
                if (ps == null) continue;
                result[i] = new PlayerRecordInfo {
                    user_id = ps["user_id"]?.Value<int>() ?? 0,
                    original_player_index = ps["original_player_index"]?.Value<int?>(),
                    username = ps["username"]?.Value<string>() ?? "",
                    title_used = ps["title_used"]?.Value<int>(),
                    profile_used = ps["profile_used"]?.Value<int>(),
                    avatar_frame_used = ps["avatar_frame_used"]?.Value<int>() ?? 0,
                    character_used = ps["character_used"]?.Value<int>(),
                    voice_used = ps["voice_used"]?.Value<int>(),
                };
            }
            return result;
        } catch {
            return null;
        }
    }

    private Round ParseSpectatorRound(JObject roundData, int roundIndex) {
        Round round = new Round();
        if (gameRecord?.gameTitle != null) {
            var playerUserIds = new Dictionary<int, int> {
                [0] = SafeGetInt(gameRecord.gameTitle, "p0_uid"),
                [1] = SafeGetInt(gameRecord.gameTitle, "p1_uid"),
                [2] = SafeGetInt(gameRecord.gameTitle, "p2_uid"),
                [3] = SafeGetInt(gameRecord.gameTitle, "p3_uid"),
            };
            GameRecordJsonDecoder.ApplyPlayerUserIds(round, playerUserIds);
        }
        GameRecordJsonDecoder.ApplyRoundHeader(round, roundData, roundIndex, RecordPlayerCount);

        round.actionTicks = new List<List<string>>();
        JArray actionTicks = roundData["action_ticks"] as JArray;
        if (actionTicks != null) {
            foreach (JToken tickToken in actionTicks) {
                JArray tickArr = tickToken as JArray;
                if (tickArr == null) continue;
                List<string> tick = ConvertTickArrayToList(tickArr);
                round.actionTicks.Add(tick);
                GameRecordJsonDecoder.ValidateKanMoGangTick(tick, $"round_index_{roundIndex}");
                // 观战同样累计分值变化，避免计分板分值列全为 0
                GameRecordJsonDecoder.AccumulateScoreChangesFromTick(round, tick);
            }
        }

        return round;
    }
}
