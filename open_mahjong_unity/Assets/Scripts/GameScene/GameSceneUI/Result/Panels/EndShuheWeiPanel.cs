using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class EndShuheWeiPanel : MonoBehaviour {
    private const string StateNone = "";
    private const string StateGame = "gamestate";
    private const string StateRecord = "recordstate";
    private const float RevealInterval = 0.5f;
    private const float DetailNumberAnimationSeconds = 0.5f;
    private const float DetailPauseSeconds = 0.5f;

    public static EndShuheWeiPanel Instance { get; private set; }

    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private GameObject FanCountPrefab;
    [SerializeField] private Button EndButton;
    [SerializeField] private TextMeshProUGUI EndButtonText;
    [SerializeField] private List<ShuheweiPlayerPanel> playerPanels = new List<ShuheweiPlayerPanel>();

    private Coroutine showRoutine;
    private Coroutine countdownRoutine;
    private string currentState = StateNone;
    private Dictionary<string, int> posToIndex = new Dictionary<string, int>();
    private bool matchEndMode = false;

    /// <summary>整场末局 match_end：等用户点确定以展示暂存的 game_end。</summary>
    public bool IsMatchEndPending => matchEndMode && currentState == StateGame && gameObject.activeSelf;
    public bool IsAwaitingRecordResultConfirm => currentState == StateRecord && gameObject.activeSelf;

    /// <summary>自动播放在结算演出完成、按钮可用后调用。</summary>
    public bool TryConfirmRecordResult() {
        if (!IsAwaitingRecordResultConfirm || EndButton == null || !EndButton.interactable) {
            return false;
        }
        OnClickEndButton();
        return true;
    }

    public void SetNextStatus(string nextStatus) {
        matchEndMode = nextStatus == "match_end";
    }

    private void Awake() {
        if (Instance != null && Instance != this) {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        if (EndButton != null) {
            EndButton.onClick.AddListener(OnClickEndButton);
        }
        CollectPlayerPanels();
        ResetReadyStatus();
    }

    private void OnEnable() {
        ResetReadyStatus();
    }

    public void ShowShuhewei(
        Dictionary<int, int> player_fu,
        Dictionary<int, int> player_to_score,
        Dictionary<int, int> score_changes,
        Dictionary<int, string[]> player_fan,
        Dictionary<int, string[]> player_fu_types,
        Dictionary<int, string> indexToPosition,
        Dictionary<string, PlayerInfoClass> player_to_info,
        bool isRecord = false,
        bool animate = true
    ) {
        PrepareShuhewei(player_fu, player_to_score, score_changes, player_fan, player_fu_types, indexToPosition, player_to_info, isRecord);
        PlayPreparedShuhewei(player_fu, player_to_score, score_changes, player_fan, player_fu_types, isRecord, animate);
    }

    public void PrepareShuhewei(
        Dictionary<int, int> player_fu,
        Dictionary<int, int> player_to_score,
        Dictionary<int, int> score_changes,
        Dictionary<int, string[]> player_fan,
        Dictionary<int, string[]> player_fu_types,
        Dictionary<int, string> indexToPosition,
        Dictionary<string, PlayerInfoClass> player_to_info,
        bool isRecord = false
    ) {
        if (showRoutine != null) {
            StopCoroutine(showRoutine);
            showRoutine = null;
        }
        if (countdownRoutine != null) {
            StopCoroutine(countdownRoutine);
            countdownRoutine = null;
        }

        currentState = isRecord ? StateRecord : StateGame;
        if (isRecord) {
            matchEndMode = false;
            bool timed = GameRecordManager.Instance != null && GameRecordManager.Instance.IsTimedSpectatorLive;
            RoundEndPresentation.Instance?.ShowRecordRoot(timed);
            SpectatorReadyAt = timed ? double.PositiveInfinity : 0;
        }
        CollectPlayerPanels();
        ResetReadyStatus();
        if (titleText != null) {
            titleText.text = "数和尾";
        }
        if (EndButton != null) {
            EndButton.interactable = false;
            EndButton.gameObject.SetActive(true);
        }
        gameObject.SetActive(true);

        posToIndex.Clear();
        foreach (var kvp in indexToPosition) {
            posToIndex[kvp.Value] = kvp.Key;
        }

        InitializeAllPanels(player_to_info);
    }

    public void PlayPreparedShuhewei(
        Dictionary<int, int> player_fu,
        Dictionary<int, int> player_to_score,
        Dictionary<int, int> score_changes,
        Dictionary<int, string[]> player_fan,
        Dictionary<int, string[]> player_fu_types,
        bool isRecord = false,
        bool animate = true
    ) {
        showRoutine = StartCoroutine(PlayReveal(player_fu, player_to_score, score_changes, player_fan, player_fu_types, isRecord, animate));
    }

    private IEnumerator PlayReveal(
        Dictionary<int, int> player_fu,
        Dictionary<int, int> player_to_score,
        Dictionary<int, int> score_changes,
        Dictionary<int, string[]> player_fan,
        Dictionary<int, string[]> player_fu_types,
        bool isRecord,
        bool animate
    ) {
        string[] order = { "self", "left", "top", "right" };
        if (!animate) {
            for (int i = 0; i < order.Length; i++) {
                FillOnePlayer(order[i], player_to_score, score_changes, player_fan, player_fu_types, animate: false);
            }
            EnableEndButton(isRecord);
            yield break;
        }
        for (int i = 0; i < order.Length; i++) {
            string pos = order[i];
            if (!posToIndex.ContainsKey(pos)) {
                continue;
            }
            int playerIndex = posToIndex[pos];
            string[] fanList = player_fan != null && player_fan.ContainsKey(playerIndex) ? player_fan[playerIndex] : Array.Empty<string>();
            string[] fuTypeList = player_fu_types != null && player_fu_types.ContainsKey(playerIndex) ? player_fu_types[playerIndex] : Array.Empty<string>();
            int displayFu = ShuheweiPlayerPanel.SumFuValues(fuTypeList);
            int displayFan = ShuheweiPlayerPanel.SumFanValues(fanList);
            int displayFuPoint = ShuheweiPlayerPanel.CalculateRoundFuPoint(displayFu, displayFan);

            ShuheweiPlayerPanel panel = GetPanelByKey(pos);
            yield return StartCoroutine(panel.PlayFuAndFanReveal(
                fuTypeList,
                fanList,
                FanCountPrefab,
                DetailNumberAnimationSeconds,
                DetailPauseSeconds
            ));
            panel.SetRoundStats(displayFu, displayFan, displayFuPoint);
            int totalScore = player_to_score.ContainsKey(playerIndex) ? player_to_score[playerIndex] : 0;
            int change = score_changes.ContainsKey(playerIndex) ? score_changes[playerIndex] : 0;
            panel.SetTotalScore(totalScore, change);
            yield return new WaitForSeconds(RevealInterval);
        }

        EnableEndButton(isRecord);
    }

    private void FillOnePlayer(
        string pos,
        Dictionary<int, int> player_to_score,
        Dictionary<int, int> score_changes,
        Dictionary<int, string[]> player_fan,
        Dictionary<int, string[]> player_fu_types,
        bool animate
    ) {
        if (!posToIndex.ContainsKey(pos)) return;
        int playerIndex = posToIndex[pos];
        string[] fanList = player_fan != null && player_fan.ContainsKey(playerIndex) ? player_fan[playerIndex] : Array.Empty<string>();
        string[] fuTypeList = player_fu_types != null && player_fu_types.ContainsKey(playerIndex) ? player_fu_types[playerIndex] : Array.Empty<string>();
        int displayFu = ShuheweiPlayerPanel.SumFuValues(fuTypeList);
        int displayFan = ShuheweiPlayerPanel.SumFanValues(fanList);
        int displayFuPoint = ShuheweiPlayerPanel.CalculateRoundFuPoint(displayFu, displayFan);
        ShuheweiPlayerPanel panel = GetPanelByKey(pos);
        if (!animate) {
            panel.ApplyFuAndFanInstant(fuTypeList, fanList, FanCountPrefab);
        }
        panel.SetRoundStats(displayFu, displayFan, displayFuPoint);
        int totalScore = player_to_score.ContainsKey(playerIndex) ? player_to_score[playerIndex] : 0;
        int change = score_changes.ContainsKey(playerIndex) ? score_changes[playerIndex] : 0;
        panel.SetTotalScore(totalScore, change);
    }

    public double SpectatorReadyAt { get; private set; }
    public void ShowSpectatorTransition(string text) {
        if (IsAwaitingRecordResultConfirm && SpectatorReadyAt > 0 && EndButtonText) EndButtonText.text = text;
    }
    private void EnableEndButton(bool isRecord) {
        if (isRecord && SpectatorReadyAt > 0) {
            SpectatorReadyAt = Time.realtimeSinceStartupAsDouble;
            ShowSpectatorTransition(PlatformText.Get("等待中"));
            return;
        }
        if (EndButton != null) {
            EndButton.interactable = true;
        }
        if (isRecord) {
            if (EndButtonText != null) {
                EndButtonText.text = "确认";
            }
            return;
        }
        if (matchEndMode) {
            if (EndButtonText != null) {
                EndButtonText.text = "确定";
            }
            return;
        }
        if (SettlementSync.Current?.player_to_ready != null) UpdateReadyStatus(SettlementSync.Current.player_to_ready);
        countdownRoutine = StartCoroutine(CountDownAndHide(Mathf.RoundToInt(RoundEndTiming.HuConfirmCountdownSeconds)));
    }

    private IEnumerator CountDownAndHide(int seconds) {
        if (SettlementSync.Current != null) {
            while (currentState == StateGame) {
                bool ready = SettlementSync.SelfReady;
                if (ready) EndButton.interactable = false;
                EndButtonText.text = ready ? "已准备" : !EndButton.interactable ? "确认中…"
                    : SettlementSync.RemainingSeconds is int remaining ? $"确定({remaining})" : "确定";
                yield return null;
            }
            yield break;
        }
        for (int i = seconds; i > 0; i--) {
            if (EndButtonText != null) {
                EndButtonText.text = $"确定({i})";
            }
            yield return new WaitForSeconds(1f);
        }
        if (EndButtonText != null) {
            EndButtonText.text = "确定(0)";
        }
        if (EndButton != null) {
            EndButton.interactable = false;
        }
        gameObject.SetActive(false);
    }

    private void InitializeAllPanels(Dictionary<string, PlayerInfoClass> player_to_info) {
        for (int i = 0; i < playerPanels.Count; i++) {
            ShuheweiPlayerPanel panel = playerPanels[i];
            string posKey = GetPositionKey(panel.Position);
            string username = player_to_info.ContainsKey(posKey) ? player_to_info[posKey].username : "";
            int userId = player_to_info.ContainsKey(posKey) ? player_to_info[posKey].userId : 0;
            panel.SetUserName(StreamerModeHelper.FormatGamestatePlayerName(username, posKey, userId));
            panel.ResetRoundStats();
            panel.SetReady(false);
            panel.ClearFanContainer();
        }
    }

    private void ResetReadyStatus() {
        for (int i = 0; i < playerPanels.Count; i++) {
            if (playerPanels[i] == null) {
                continue;
            }
            playerPanels[i].HideReadyIndicators();
        }
    }

    private ShuheweiPlayerPanel GetPanelByKey(string posKey) {
        for (int i = 0; i < playerPanels.Count; i++) {
            if (GetPositionKey(playerPanels[i].Position) == posKey) {
                return playerPanels[i];
            }
        }
        throw new Exception($"未配置位置面板: {posKey}");
    }

    private string GetPositionKey(ShuheweiPanelPosition position) {
        if (position == ShuheweiPanelPosition.Self) return "self";
        if (position == ShuheweiPanelPosition.Left) return "left";
        if (position == ShuheweiPanelPosition.Top) return "top";
        return "right";
    }

    public void UpdateReadyStatus(Dictionary<int, bool> playerToReady) {
        if (matchEndMode) {
            return;
        }
        if (SettlementSync.SelfReady && EndButton != null) EndButton.interactable = false;
        foreach (var kvp in playerToReady) {
            if (!NormalGameStateManager.Instance.indexToPosition.ContainsKey(kvp.Key)) {
                continue;
            }
            string position = NormalGameStateManager.Instance.indexToPosition[kvp.Key];
            bool isReady = kvp.Value;
            GetPanelByKey(position).SetReady(isReady);
        }
    }

    private void OnClickEndButton() {
        if (EndButton != null) {
            EndButton.interactable = false;
        }
        if (currentState == StateRecord) {
            gameObject.SetActive(false);
            GameRecordManager.Instance.AdvanceToNextAction();
            return;
        }
        if (currentState == StateGame) {
            if (matchEndMode) {
                ClearEndShuheWeiPanel();
                NormalGameStateManager.Instance.FlushPendingGameEnd();
                return;
            }
            GameStateNetworkManager.Instance.SendAction("ready", 0);
        }
    }

    public void ClearEndShuheWeiPanel() {
        if (showRoutine != null) {
            StopCoroutine(showRoutine);
            showRoutine = null;
        }
        if (countdownRoutine != null) {
            StopCoroutine(countdownRoutine);
            countdownRoutine = null;
        }
        currentState = StateNone;
        matchEndMode = false;
        gameObject.SetActive(false);
        if (EndButton != null) {
            EndButton.interactable = false;
        }
        if (EndButtonText != null) {
            EndButtonText.text = "确定";
        }
        ResetReadyStatus();
        for (int i = 0; i < playerPanels.Count; i++) {
            ShuheweiPlayerPanel panel = playerPanels[i];
            if (panel == null) {
                continue;
            }
            panel.ResetRoundStats();
            panel.ClearFanContainer();
        }
    }

    private void CollectPlayerPanels() {
        ShuheweiPlayerPanel[] foundPanels = GetComponentsInChildren<ShuheweiPlayerPanel>(true);
        if (foundPanels == null || foundPanels.Length == 0) {
            return;
        }
        playerPanels.Clear();
        for (int i = 0; i < foundPanels.Length; i++) {
            if (foundPanels[i] != null) {
                playerPanels.Add(foundPanels[i]);
            }
        }
    }
}
