using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class GameRecordManager {
    private const float AutoPlayPollIntervalSeconds = 0.1f;

    [SerializeField] private Button recordAutoPlayButton;
    [SerializeField] private TMP_Text recordAutoPlayButtonText;
    private Coroutine recordAutoPlayCoroutine;
    private int _recordPlaybackGeneration;
    private int _pendingRecordDelayedAdvanceCount;

    public bool IsRecordAutoPlaying { get; private set; }

    private Button backRoundButton, nextRoundButton;

    private void InitializeRecordRoundButtons() {
        backRoundButton = CreateRoundButton(backXunmuButton, "PreviousRound", "上一局", StepToPreviousRoundFromInput);
        nextRoundButton = CreateRoundButton(nextXunmuButton, "NextRound", "下一局", StepToNextRoundFromInput);
    }

    private static Button CreateRoundButton(Button template, string name, string text, UnityEngine.Events.UnityAction onClick) {
        var button = Instantiate(template, template.transform.parent, false);
        button.name = name;
        button.gameObject.SetActive(false);
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(onClick);
        TableText.Set(button.GetComponentInChildren<TMP_Text>(true), text);
        return button;
    }

    private void InitializeRecordAutoPlayButton() {
        if (!recordAutoPlayButton) return;
        recordAutoPlayButton.onClick.RemoveListener(ToggleRecordAutoPlay);
        recordAutoPlayButton.onClick.AddListener(ToggleRecordAutoPlay);
        recordAutoPlayButton.gameObject.SetActive(false);
        UpdateRecordAutoPlayButtonText();
        LayoutRecordControlButtons(false);
    }

    private void LayoutRecordControlButtons(bool includeAutoPlay) {
        if (!nextStepButton || nextStepButton.transform.parent is not RectTransform parentRect) return;
        parentRect.anchoredPosition = new Vector2(70f, parentRect.anchoredPosition.y);
        TableHudReplayLayout.Arrange(parentRect, new[] {
            showTileListButton, showGameRoundContentButton, backXunmuButton,
            showXunmuContentButton, nextXunmuButton, backStepButton, nextStepButton
        }, includeAutoPlay ? recordAutoPlayButton : null);
        AlignRecordControlPopups();
    }

    private void AlignRecordControlPopups() {
        AlignRecordControlPopup(roundScrollView, showGameRoundContentButton);
        AlignRecordControlPopup(xunmuScrollView, showXunmuContentButton);
        if (tileListView) tileListView.GetComponent<TableHudWallPopup>()?.Reposition();
    }

    private static void AlignRecordControlPopup(ScrollRect popup, Button button) {
        if (popup == null || button == null || button.transform is not RectTransform buttonRect) return;
        var selector = popup.GetComponent<TableHudSelectorPopup>();
        if (selector != null) { selector.Reposition(); return; }
        var rect = (RectTransform)popup.transform;
        // 操作条会因自动播放按钮显隐重新排列；子面板跟随按钮，保持位于操作条上方。
        if (rect.parent != buttonRect.parent) rect.SetParent(buttonRect.parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.anchoredPosition = new Vector2(buttonRect.anchoredPosition.x, 8f);
        rect.SetAsLastSibling();
    }

    public void ToggleRecordAutoPlay() {
        if (IsRecordAutoPlaying) {
            StopRecordAutoPlay();
            return;
        }
        if (gameRecord?.gameRound?.rounds == null || IsSpectating || CurrentMode != RecordManagerMode.Record) {
            return;
        }

        CancelPendingRecordStepInput();
        IsRecordAutoPlaying = true;
        UpdateRecordAutoPlayButtonText();
        recordAutoPlayCoroutine = StartCoroutine(RecordAutoPlayCoroutine());
    }

    private IEnumerator RecordAutoPlayCoroutine() {
        var pollWait = new WaitForSeconds(AutoPlayPollIntervalSeconds);

        while (IsRecordAutoPlaying) {
            if (gameRecord?.gameRound?.rounds == null || IsSpectating || CurrentMode != RecordManagerMode.Record) {
                CompleteRecordAutoPlay(showCompletedTip: false);
                yield break;
            }

            if (_recordHuPresentationActive || _pendingRecordDelayedAdvanceCount > 0
                || Game3DManager.Instance.HasPendingRecordHandAnimations) {
                yield return pollWait;
                continue;
            }

            if (EndResultPanel.Instance != null && EndResultPanel.Instance.IsAwaitingRecordResultConfirm) {
                // EndButtonClick 会在按钮尚不可用时安全返回；番种演出完毕后会自动确认并推进。
                EndResultPanel.Instance.EndButtonClick();
                yield return pollWait;
                continue;
            }

            if (EndShuheWeiPanel.Instance != null && EndShuheWeiPanel.Instance.IsAwaitingRecordResultConfirm) {
                EndShuheWeiPanel.Instance.TryConfirmRecordResult();
                yield return pollWait;
                continue;
            }

            if (BlocksRecordNavigation) {
                yield return pollWait;
                continue;
            }

            if (!gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundData)
                || roundData.actionTicks == null) {
                CompleteRecordAutoPlay();
                yield break;
            }

            if (currentNode >= roundData.actionTicks.Count) {
                int nextRound = currentRoundIndex + 1;
                if (gameRecord.gameRound.rounds.ContainsKey(nextRound)) {
                    GotoSelectRound(nextRound, false);
                    yield return new WaitForSeconds(0.5f);
                    continue;
                }
                FinishRecordMatch();
                yield break;
            }

            string action = PeekNextTickAction();
            int previousRound = currentRoundIndex;
            int previousNode = currentNode;
            NextStep();

            if (previousRound == currentRoundIndex && previousNode == currentNode) {
                yield return pollWait;
            } else {
                yield return new WaitForSeconds(GetRecordAutoPlayDelay(action));
            }
        }
    }

    private static float GetRecordAutoPlayDelay(string action) {
        switch (action) {
            case "d":
            case "gd":
            case "nd":
            case "bd":
            case "bh":
            case "nuki":
                return 0.5f;
            case "c":
                return 0.7f;
            case "riichi":
                return 0.6f;
            case "ag":
            case "jg":
            case "cl":
            case "cm":
            case "cr":
            case "ca":
            case "p":
            case "g":
                return 0.8f;
            default:
                return 0.6f;
        }
    }

    private void StopRecordAutoPlay() {
        if (recordAutoPlayCoroutine != null) {
            StopCoroutine(recordAutoPlayCoroutine);
            recordAutoPlayCoroutine = null;
        }
        IsRecordAutoPlaying = false;
        UpdateRecordAutoPlayButtonText();
    }

    private void CompleteRecordAutoPlay(bool showCompletedTip = true) {
        recordAutoPlayCoroutine = null;
        bool wasPlaying = IsRecordAutoPlaying;
        IsRecordAutoPlaying = false;
        UpdateRecordAutoPlayButtonText();
        if (wasPlaying && showCompletedTip) {
            GameHost.Current.ShowTip("牌谱", true, "自动播放完毕");
        }
    }

    private void UpdateRecordAutoPlayButtonText() {
        var icon = recordAutoPlayButton != null ? recordAutoPlayButton.GetComponentInChildren<TableHudIcon>(true) : null;
        if (icon != null) {
            icon.symbol = IsRecordAutoPlaying ? TableHudIcon.Symbol.Pause : TableHudIcon.Symbol.Play;
            icon.SetVerticesDirty();
        }
        if (recordAutoPlayButtonText != null) {
            TableText.Set(recordAutoPlayButtonText, IsRecordAutoPlaying ? "table.replay.pause" : "table.replay.play");
        }
    }

    private void UpdateRecordAutoPlayButtonVisibility() {
        bool visible = CurrentMode == RecordManagerMode.Record && !IsSpectating;
        backRoundButton.gameObject.SetActive(visible);
        nextRoundButton.gameObject.SetActive(visible);
        if (!visible && IsRecordAutoPlaying) {
            StopRecordAutoPlay();
        }
        if (recordAutoPlayButton) recordAutoPlayButton.gameObject.SetActive(visible);
        LayoutRecordControlButtons(visible);
    }

    private void InvalidateRecordDelayedAdvances() {
        CancelPendingRecordStepInput();
        _recordPlaybackGeneration++;
        _pendingRecordDelayedAdvanceCount = 0;
    }

    /// <summary>Shift + 滚轮直接切到下一局局首，并停止自动播放。</summary>
    public void StepToNextRoundFromInput() {
        StopRecordAutoPlay();
        if (BlocksRecordNavigation) return;
        GotoSelectRound(currentRoundIndex + 1);
    }

    private int PreviousRecordRoundIndex() {
        var rounds = gameRecord?.gameRound?.rounds;
        if (rounds == null || rounds.Count == 0) return 0;
        int previous = rounds.Keys.Where(index => index < currentRoundIndex).DefaultIfEmpty(0).Max();
        // Offline replay may wrap. Live spectators must never jump to a future deal.
        return previous > 0 || IsSpectatorSession ? previous : rounds.Keys.Max();
    }

    public void StepToPreviousRoundFromInput() {
        StopRecordAutoPlay();
        if (BlocksRecordNavigation) return;
        int previous = PreviousRecordRoundIndex();
        if (previous > 0) GotoSelectRound(previous);
    }

    public bool IsRecordTransportControl(Transform target) => nextStepButton
        && target && (target == nextStepButton.transform.parent || target.IsChildOf(nextStepButton.transform.parent));

    public void NextXunmu() {
        StopRecordAutoPlay();
        if (BlocksRecordNavigation) return;
        if (IsTimedSpectatorLive) return;
        if (!gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundData) ||
            roundData.actionTicks == null) {
            if (IsSpectatorSession) {
                NotifyReachedLastAction();
            }
            return;
        }

        if (xunmuNodeList.Count == 0) {
            if (IsSpectatorSession) {
                NotifyReachedLastAction();
            }
            return;
        }
        int targetNode = -1;
        for (int i = 0; i < xunmuNodeList.Count; i++) {
            int node = xunmuNodeList[i];
            if (node > currentNode) {
                targetNode = node;
                break;
            }
        }
        bool updateMode = !(IsSpectatorSession && CurrentMode == RecordManagerMode.Spectator);
        int pauseNode = FindXunmuSettlementNode(roundData, targetNode);
        if (pauseNode >= 0) {
            GotoSelectNode(pauseNode, updateMode);
            NextStep();
            return;
        }
        if (targetNode >= 0) {
            GotoSelectNode(targetNode, updateMode);
            return;
        }

        // 已在最后一巡：若还没到本局最后节点，先跳到本局最后节点
        int lastNodeIndex = Mathf.Max(0, roundData.actionTicks.Count - 1);
        if (currentNode < lastNodeIndex) {
            GotoSelectNode(lastNodeIndex, updateMode);
            return;
        }

        // 已在最后节点前一位时，执行最后一步
        if (currentNode == lastNodeIndex) {
            NextStep();
            return;
        }

        if (IsSpectatorSession) {
            NotifyReachedLastAction();
        }
    }

    public void BackXunmu() {
        StopRecordAutoPlay();
        if (BlocksRecordNavigation) return;
        if (IsSpectatorSession && CurrentMode == RecordManagerMode.Spectator) {
            SwitchToRecordMode();
        }
        if (xunmuNodeList.Count == 0) return;
        int targetNode = -1;
        for (int i = xunmuNodeList.Count - 1; i >= 0; i--) {
            int node = xunmuNodeList[i];
            if (node < currentNode) {
                targetNode = node;
                break;
            }
        }
        if (targetNode < 0) {
            // 在 0 巡继续向上：切到上一局最后一巡
            int prevRound = PreviousRecordRoundIndex();
            if (prevRound >= 1 && gameRecord.gameRound.rounds.ContainsKey(prevRound)) {
                GotoSelectRound(prevRound, true);
                int lastXunNode = xunmuNodeList.Count > 0 ? xunmuNodeList[xunmuNodeList.Count - 1] : 0;
                GotoSelectNode(lastXunNode);
            }
            return;
        }
        GotoSelectNode(targetNode);
    }

    public void NextStep() {
        if (IsRecordMatchResultVisible) return;
        if (AtMatchEnd && !BlocksRecordNavigation) { FinishRecordMatch(); return; }
        if (HasPendingRecordStepInput) return;
        AdvanceRecordStep();
    }

    private void AdvanceRecordStep(bool allowBuhuaDraw = false) {
        if (IsTimedSpectatorLive) return;
        if (!CanAdvanceRecordStepNow(allowBuhuaDraw)) {
            return;
        }
        if (IsSpectatorSession) {
            if (!CanAdvanceCurrentRound()) {
                NotifyReachedLastAction();
                return;
            }
        }
        NextAction();
        if (IsSpectatorSession && CurrentMode == RecordManagerMode.RecordOnSpectator) {
            RefreshSpectatorModeByNodePosition();
        }
    }

    public void BackStep() {
        HideRecordMatchResult();
        StopRecordAutoPlay();
        if (IsAwaitingRecordResult || (_recordHuPresentationActive && !BuffersRecordStepInput())) return;
        if (AtReplayRoundStart) {
            int previous = PreviousRecordRoundIndex();
            if (previous <= 0) return;
            var ticks = gameRecord.gameRound.rounds[previous]?.actionTicks;
            if (ticks == null) return;
            int node = LastPlayableRoundNode(ticks);
            currentRoundIndex = previous;
            ReplayFrameLoader.Finish(PrepareRound(previous, node));
            return;
        }
        if (IsSpectatorSession && CurrentMode == RecordManagerMode.Spectator) {
            SwitchToRecordMode();
        }
        GotoAction(FindPreviousUserStepNode(currentNode));
        if (IsSpectatorSession) RefreshSpectatorModeByNodePosition();
    }

    // Stop before settlement so stepping back does not immediately advance to the next hand.
    private int LastPlayableRoundNode(List<List<string>> ticks) {
        int node = ticks.Count;
        while (node > 0) {
            string action = GetTickAction(ticks, node - 1);
            if (action != "end" && action != "shuhewei" && !IsSpectatorSettlementTick(action)
                && !IsRecordSilentTick(ticks[node - 1])) break;
            node--;
        }
        return node;
    }

    private void ShowGameRoundContent() {
        StopRecordAutoPlay();
        AlignRecordControlPopups();
        bool shouldOpenRound = !roundScrollView.gameObject.activeSelf;
        roundScrollView.gameObject.SetActive(shouldOpenRound);
        if (shouldOpenRound) {
            EnsureRoundButtons();
            xunmuScrollView.gameObject.SetActive(false);
        }
    }

    private void ShowXunmuContent() {
        StopRecordAutoPlay();
        AlignRecordControlPopups();
        bool shouldOpenXunmu = !xunmuScrollView.gameObject.activeSelf;
        xunmuScrollView.gameObject.SetActive(shouldOpenXunmu);
        if (shouldOpenXunmu) {
            EnsureTurnButtons();
            roundScrollView.gameObject.SetActive(false);
        }
    }

    private void ShowTileList() {
        StopRecordAutoPlay();
        AlignRecordControlPopups();
        bool shouldShow = !tileListView.activeSelf;
        if (shouldShow) {
            tileListView.SetActive(true);
            EnsureTileListBuilt();
            RefreshRecordChongHint();
            FocusTileListScrollOnWallSection();
        } else {
            tileListView.SetActive(false);
            RefreshRecordChongHint();
        }
    }

    private void ShowGameInfo() {
        ToggleInfoPage(InfoPage.Game);
    }

    private void UpdateGameInfoButtonLabel() {
        if (showGameInfoButtonLabel == null) return;
        TableText.Set(showGameInfoButtonLabel, IsSpectatorSession ? "观战信息" : "对局信息");
    }

    private void ShowRoundInfo() {
        ToggleInfoPage(InfoPage.Status);
    }

    private void QuitRecord() {
        PostGameNavigator.ExitToLobby(forceTeardown: true);
    }

    private static readonly HashSet<string> XunmuPauseActionKeys = new HashSet<string> {
        "hu_self", "hu_first", "hu_second", "hu_third", "hu_riichi",
        "liuju", "ryuukyoku", "shuhewei"
    };

    private bool IsTerminalPauseAction(string action) {
        if (string.IsNullOrEmpty(action) || !XunmuPauseActionKeys.Contains(action)) return false;
        if (RecordHuTickFollowsShuhewei() && IsClassicalFollowSettlementAction(action)) return false;
        return true;
    }

    /// <summary>currentNode 是下一条待播动作。跨巡先播途中第一笔国标错和，末巡则先播下一笔结算。</summary>
    private int FindXunmuSettlementNode(Round roundData, int nextTurnNode) {
        bool lastTurn = nextTurnNode < 0;
        if (!lastTurn && RecordRuleManifest?.RuleId != GuobiaoGameState.RuleId) return -1;
        int end = lastTurn ? roundData.actionTicks.Count : nextTurnNode;
        for (int i = Mathf.Max(0, currentNode); i < end; i++) {
            List<string> tick = roundData.actionTicks[i];
            if (tick == null || tick.Count == 0) continue;
            if (lastTurn ? IsTerminalPauseAction(tick[0]) : IsRecordCuoheTick(tick)) return i;
        }
        return -1;
    }
}
