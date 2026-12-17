using System;
using System.Collections;
using UnityEngine;
using NativeWebSocket;

// 在 WebSocket 静默断开后，应用回到前台时自动重连登录并恢复对局。
// 观战（实时/延时/待加入）不算座位对局：确认断线后只清本地互斥状态，不恢复观战。
public static class AutoReconnect {
    private enum State {
        Idle,
        Background,
        Reconnecting,
    }

    private struct SessionSnapshot {
        public int UserId;
        public string GameId;
        public bool IsTourist;
        public bool WasLoggedIn;
        public bool WasInGame;
        public bool WasMatchCommitted;
        public bool WasSpectating;
        public string OriginalWindow;
        public string Username;
        public string Password;
    }

    private class WaitState {
        public bool AwaitingLogin;
        public bool LoginDone;
        public bool LoginSuccess;
        public bool RoomSyncDone;
        public bool ReconnectAskReceived;
        public bool GameRestored;
    }

    private static State _state = State.Idle;
    private static SessionSnapshot _snapshot;
    private static WaitState _waitState;
    private static bool _backgroundDisconnectDetected;
    private static int _retryCycle;
    private static double _backgroundEnteredAt = -1d;
    private static double _pendingForegroundAwaySeconds = 0d;
    private const double SilentResyncAwayThresholdSeconds = 10.0d;
    private static string _preservedHistoryGamestateId;
    private static System.Collections.Generic.List<RoundSettlementSnapshot> _preservedSettlementHistory;
    /// <summary>本次重连已在确认断线后丢掉本地观战会话；成功后提示「观战已中断」而非「已恢复连接」。</summary>
    private static bool _abandonedSpectatorSession;

    /// <summary>同场自动重连恢复对局时取回拆桌前暂存的计分板主番历史；换场或非同场则直接丢弃。</summary>
    public static System.Collections.Generic.List<RoundSettlementSnapshot> ConsumePreservedSettlementHistory(string gamestateId) {
        if (string.IsNullOrEmpty(_preservedHistoryGamestateId) || _preservedSettlementHistory == null) {
            return null;
        }
        bool matched = !string.IsNullOrEmpty(gamestateId) && _preservedHistoryGamestateId == gamestateId;
        var result = matched ? new System.Collections.Generic.List<RoundSettlementSnapshot>(_preservedSettlementHistory) : null;
        _preservedHistoryGamestateId = null;
        _preservedSettlementHistory = null;
        return result;
    }

    private static void ClearPreservedSettlementHistory() {
        _preservedHistoryGamestateId = null;
        _preservedSettlementHistory = null;
    }

    private static void PreserveCurrentSettlementHistory() {
        var mgr = NormalGameStateManager.Instance;
        if (mgr == null || string.IsNullOrEmpty(mgr.gamestateId)
            || mgr.roundSettlementHistory == null || mgr.roundSettlementHistory.Count == 0) {
            ClearPreservedSettlementHistory();
            return;
        }
        _preservedHistoryGamestateId = mgr.gamestateId;
        _preservedSettlementHistory = new System.Collections.Generic.List<RoundSettlementSnapshot>(mgr.roundSettlementHistory);
    }

    private static bool probing;
#if UNITY_WEBGL && !UNITY_EDITOR
    // 隐藏标签页仍可获得低频 Update，只有探活时才暂缓派发。
    public static bool HoldTableQueue => _snapshot.WasInGame && probing;
#else
    public static bool HoldTableQueue => _snapshot.WasInGame && (_state == State.Background && _retryCycle == 0 || probing);
#endif
    public static bool IsActive => _state == State.Reconnecting;
    public static bool ExpectGameRestore { get; private set; }
    public static string ExpectedGameId => ExpectGameRestore ? _snapshot.GameId : null;
    public static string OriginalWindow => _snapshot.OriginalWindow;

    private static double MonotonicNow() =>
        System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

    public static bool IsEnabled {
        get {
#if (UNITY_ANDROID || UNITY_IOS || UNITY_WEBGL || UNITY_STANDALONE) && !UNITY_EDITOR
            return true;
#else
            return false;
#endif
        }
    }

    public static void OnEnterBackground() {
        if (!IsEnabled) return;
        if (_backgroundEnteredAt < 0d) {
            _backgroundEnteredAt = MonotonicNow();
        }
        if (_state != State.Idle) return;
        CaptureSnapshot();
        if (_snapshot.WasLoggedIn && (!_snapshot.IsTourist || _snapshot.WasInGame)) {
            _state = State.Background;
            Debug.Log(
                "[AutoReconnect] 进入后台，已保存会话快照"
                + $" (userId={_snapshot.UserId}, isTourist={_snapshot.IsTourist}, wasInGame={_snapshot.WasInGame}"
                + $", wasSpectating={_snapshot.WasSpectating})");
        }
    }

    public static void OnEnterForeground(double? explicitAwaySeconds = null) {
        if (!IsEnabled) return;
        double awaySeconds = explicitAwaySeconds.HasValue
            ? Math.Max(0d, explicitAwaySeconds.Value)
            : (_backgroundEnteredAt >= 0d ? Math.Max(0d, MonotonicNow() - _backgroundEnteredAt) : 0d);
        _backgroundEnteredAt = -1d;
        _pendingForegroundAwaySeconds = Math.Max(_pendingForegroundAwaySeconds, awaySeconds);

        Debug.Log(
            $"[AutoReconnect] 回到前台"
            + $" (state={_state}, away={awaySeconds:F2}s, onCloseFlag={_backgroundDisconnectDetected})"
        );
        _backgroundDisconnectDetected = false;
        ChatManager.Instance?.OnEnterForeground();
        if (_state != State.Background) return;
#if UNITY_WEBGL && !UNITY_EDITOR
        // 后台可能已入局或结算。重试期间沿用断线前的恢复目标。
        if (_retryCycle == 0) CaptureSnapshot();
#endif
        if (!_snapshot.WasLoggedIn) {
            _state = State.Idle;
            _pendingForegroundAwaySeconds = 0d;
            return;
        }
        StartAutoReconnect();
    }

    public static bool TryHandleForegroundDisconnect() {
        if (!IsEnabled) return false;
        if (_state != State.Background) return false;
        if (!_snapshot.WasLoggedIn || _snapshot.IsTourist) return false;
        Debug.Log("[AutoReconnect] 尝试自动重连");
        StartAutoReconnect();
        return true;
    }

    // OnClose 回调中调用，返回 true 表示已接管，调用方跳过正常断线 UI。
    public static bool TryHandleOnClose() {
        if (_state == State.Reconnecting) {
            Debug.Log("[AutoReconnect] 重连期间 WebSocket 再次关闭，由自动重连协程接管");
            return true;
        }
        if (_state == State.Background) {
            _backgroundDisconnectDetected = true;
            Debug.Log("[AutoReconnect] 后台期间 WebSocket 关闭，待前台恢复时自动重连");
            return true;
        }
        if (IsEnabled && GameSession.Current.IsGameActive && !GameSession.Current.IsRealtimeSpectator) {
            CaptureSnapshot();
            if (_snapshot.WasLoggedIn && !_snapshot.IsTourist && !string.IsNullOrEmpty(_snapshot.Password)) {
                StartAutoReconnect();
                return true;
            }
        }
        return false;
    }

    public static void OnLoginResponse(bool success) {
        if (_state != State.Reconnecting || _waitState == null) return;
        if (!_waitState.AwaitingLogin || _waitState.LoginDone) return;
        _waitState.AwaitingLogin = false;
        _waitState.LoginDone = true;
        _waitState.LoginSuccess = success;
        Debug.Log("[AutoReconnect] 登录" + (success ? "成功" : "失败"));
    }

    public static void OnRoomSyncDone() {
        if (_state != State.Reconnecting || _waitState == null) return;
        _waitState.RoomSyncDone = true;
        Debug.Log("[AutoReconnect] 房间状态已同步");
    }

    public static bool ShouldAutoAcceptReconnectAsk() {
        if (_state != State.Reconnecting || !ExpectGameRestore) return false;
        if (_waitState != null) _waitState.ReconnectAskReceived = true;
        Debug.Log("[AutoReconnect] 自动接受 reconnect_ask");
        return true;
    }

    public static bool OnKnownGameClosed(string gid) {
        if (!IsActive || string.IsNullOrEmpty(gid) || _snapshot.GameId != gid || _waitState == null) return false;
        _waitState.ReconnectAskReceived = true;
        _waitState.GameRestored = true;
        ExpectGameRestore = false;
        UserDataManager.Instance.SetGamestateId("");
        WindowsManager.Instance.SwitchWindow(LobbyStateGuard.IsInRoom ? "room" : "menu");
        NotificationManager.Instance.ShowTip("重连", false, "原对局已结束或已离开");
        return true;
    }

    public static void OnGameRestored() {
        if (_state != State.Reconnecting || _waitState == null) return;
        _waitState.GameRestored = true;
        Debug.Log("[AutoReconnect] 成功重回对局");
    }

    public static bool ShouldSuppressLoginTip() {
        return _state == State.Reconnecting;
    }

    /// <summary>
    /// 主动结束会话时取消后台自动恢复，避免它与新的登录连接竞争。
    /// </summary>
    public static void CancelForSessionReset() {
        CoroutineManager.Ensure();
        CoroutineManager.Instance?.StopNamed(CoroutineKeys.NetworkAutoReconnect);
        NetworkManager.Instance?.ClearSessionCredentials();
        _state = State.Idle;
        _snapshot = default;
        probing = false;
        _waitState = null;
        _backgroundDisconnectDetected = false;
        _retryCycle = 0;
        _backgroundEnteredAt = -1d;
        _pendingForegroundAwaySeconds = 0d;
        ExpectGameRestore = false;
        _abandonedSpectatorSession = false;
        ClearPreservedSettlementHistory();
    }

    private static void CaptureSnapshot() {
        var udm = UserDataManager.Instance;
        string currentWindow = WindowsManager.Instance.GetCurrentWindow();
        bool wasSpectating = GameSessionGuard.IsSpectatorSession;
        // 观战占用 game 窗且实时观战会写入 GamestateId，不能当成座位对局去等 reconnect_ask。
        bool isInGame = !wasSpectating
            && (!string.IsNullOrEmpty(udm.GamestateId) || currentWindow == "game");
        bool isMatchCommitted = !isInGame && !wasSpectating
            && ((MatchNetworkManager.Instance != null && MatchNetworkManager.Instance.IsMatchCommitted)
                || MatchStateManager.Instance.IsMatchFound);
        string sessionPwd = NetworkManager.Instance?.SessionLoginPassword;

        _snapshot = new SessionSnapshot {
            UserId = udm.UserId,
            GameId = udm.GamestateId,
            IsTourist = udm.IsTourist,
            WasLoggedIn = udm.UserId != 0,
            WasInGame = isInGame,
            WasMatchCommitted = isMatchCommitted,
            WasSpectating = wasSpectating,
            OriginalWindow = currentWindow,
            // 邮箱只用于首次定位账户；重连固定使用服务端返回的真实用户名。
            Username = udm.Username ?? udm.SavedLoginUsername ?? "",
            Password = !string.IsNullOrEmpty(sessionPwd) ? sessionPwd : (udm.SavedLoginPassword ?? ""),
        };
    }

    private static void StartAutoReconnect() {
        if (_state == State.Reconnecting) return;
        if (!_snapshot.WasLoggedIn || (_snapshot.IsTourist && !_snapshot.WasInGame)) {
            _state = State.Idle;
            _pendingForegroundAwaySeconds = 0d;
            return;
        }

        _state = State.Reconnecting;
        ExpectGameRestore = _snapshot.WasInGame || _snapshot.WasMatchCommitted;

        // 注意：此处不做任何 UI 变更（不拆对局、不切窗口、不弹 tip）。
        // 只有在 Phase 0 探活确认旧连接确实已断开后，才进入恢复流程并调整 UI，
        // 避免「截图等临时失焦但连接仍存活」时误把玩家踢出对局或退出登录。
        CoroutineManager.Ensure();
        CoroutineManager.Instance?.RunNamed(
            CoroutineKeys.NetworkAutoReconnect,
            AutoReconnectRoutine(),
            restartIfRunning: true
        );
    }

    private static IEnumerator AutoReconnectRoutine()
    {
        _waitState = new WaitState();
        Debug.Log(
            $"[AutoReconnect] 开始重连 (expectGame={ExpectGameRestore}"
            + $", wasSpectating={_snapshot.WasSpectating})");

        var nm = NetworkManager.Instance;

        // Phase 0: 快速探活。若旧连接仍存活（如截图临时失焦），说明并未真正断线，
        // 直接结束：不重连、不重新登录、不改动任何 UI。
        // 在存活连接上重新 Login 会被服务端当作异地登录而顶掉自身连接，导致「退出登录」。
        nm.ResetProbePongFlag();
        bool probeSent = _retryCycle == 0 && nm.SendProbePing();
        probing = probeSent;
        Debug.Log($"[AutoReconnect] [0/4] 快速探活 pingSent={probeSent}");
        if (probeSent)
        {
            // The first frame after thaw can include minutes spent in the background.
            // Give this specific ping its full response window, starting after it was sent.
            double probeDeadline = MonotonicNow() + 2d;
            do
            {
                yield return null;
                if (_state != State.Reconnecting) yield break;
                if (nm.ProbePongReceived)
                {
                    double away = _pendingForegroundAwaySeconds;
                    _pendingForegroundAwaySeconds = 0d;
                    // 保守策略：连接仍存活时，仅当消息队列确实达到积压/跨局滞后阈值才拉全量快照；
                    // 若期间没人出牌或仅积压了少量动作，直接留在原牌桌快速消化，不重建牌桌、不丢计分板主番。
                    probing = false;
                    if (_snapshot.WasInGame) nm.ResumeTableQueue();
                    else if (away >= SilentResyncAwayThresholdSeconds
                        && (MatchStateManager.Instance.IsQueueing || MatchStateManager.Instance.IsMatchFound))
                        MatchNetworkManager.Instance?.RequestQueueStatusForMatchPanel();
                    OnSucceeded(skipAllTips: true, didReconnect: false);
                    yield break;
                }
                if (_backgroundDisconnectDetected)
                {
                    _backgroundDisconnectDetected = false;
                    Debug.Log("[AutoReconnect] 检测到断线，继续重连");
                    break;
                }
            } while (MonotonicNow() < probeDeadline);
        }

        _pendingForegroundAwaySeconds = 0d;
        probing = false;
        // 游客或无可用内存/磁盘密码时无法自动重新登录；确认真断线后直接退回常规断线提示，避免空转重试。
        if (_snapshot.IsTourist || string.IsNullOrEmpty(_snapshot.Username) || string.IsNullOrEmpty(_snapshot.Password)) {
            _state = State.Idle;
            ExpectGameRestore = false;
            _waitState = null;
            nm.ForceShowDisconnectDialog();
            yield break;
        }

        // 走到这里说明已确认断线，正式进入恢复流程。此时才提示并离开可能失效的对局界面。
        GameSceneUIManager.ResetRealtimeSpectatorUi();
        NotificationManager.Instance.ShowTip("重连", true, "正在恢复连接…");
        // 服务端 disconnect 会静默移出匹配等待队列且不发 leave_queue_done；
        // 必须在此对齐本地排队/匹配成功面板，否则切回匹配页会误显示仍在匹配。
        MatchNetworkManager.Instance?.ClearLocalMatchState();
        if (_snapshot.WasSpectating) {
            // 服务端断线已摘掉观战推流；只清本地互斥标志，不对死连接发 remove/exit。
            AbandonLocalSpectatorSession();
        }
        if (ExpectGameRestore || _snapshot.WasSpectating)
        {
            // 自动重连拆桌前暂存本场计分板主番数据，Phase 4 回到同一场对局时自动还原。
            if (_snapshot.WasInGame) {
                if (_retryCycle == 0) PreserveCurrentSettlementHistory();
            }
            // 离开可能已失效的对局/观战界面。座位玩家重回对局须等到收到 game_start；观战不恢复。
            GameSceneTeardown.ResetToIdle();
            WindowsManager.Instance.SwitchWindow("menu");
        }

        // Phase 1: 重连 WebSocket
        const int maxAttempts = 2;
        bool connected = false;
        WebSocket newSocket = null;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (attempt > 1)
            {
                float retryDelay = 1.5f;
                Debug.Log($"[AutoReconnect] 重试前等待 {retryDelay}s");
                while (retryDelay > 0f)
                {
                    yield return null;
                    if (_state != State.Reconnecting) yield break;
                    retryDelay -= Time.unscaledDeltaTime;
                }
            }
            Debug.Log($"[AutoReconnect] [1/4] 第{attempt}/{maxAttempts}次尝试连接");
            var oldWs = nm.GetWebSocket();
            if (oldWs != null && oldWs != newSocket)
            {
                try { oldWs.Close(); } catch { }
                yield return null;
            }
            newSocket = nm.BeginNewConnection();
            if (newSocket == null)
            {
                OnFailed("无法创建连接");
                yield break;
            }
            const float connectTimeout = 10f;
            float elapsed = 0f;
            while (elapsed < connectTimeout)
            {
#if !UNITY_WEBGL || UNITY_EDITOR
                newSocket.DispatchMessageQueue();
#endif
                if (newSocket == nm.GetWebSocket() && nm.IsReadyForLogin)
                {
                    connected = true;
                    break;
                }
                if (_state != State.Reconnecting) yield break;
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            if (connected) break;
            Debug.LogWarning($"[AutoReconnect] 第{attempt}/{maxAttempts}次连接失败(State={newSocket.State})");
        }
        if (!connected)
        {
            Debug.LogWarning("[AutoReconnect] 所有连接尝试均失败");
            OnFailed("无法连接服务器");
            yield break;
        }
        Debug.Log("[AutoReconnect] WebSocket 已连接");

        // Phase 2: 重新登录
        Debug.Log("[AutoReconnect] [2/4] 尝试重新登录");
        _waitState.AwaitingLogin = true;
        nm.Login(_snapshot.Username, _snapshot.Password);
        const float loginTimeout = 12f;
        float loginElapsed = 0f;
        while (loginElapsed < loginTimeout && !_waitState.LoginDone)
        {
            if (_state != State.Reconnecting) yield break;
            loginElapsed += Time.unscaledDeltaTime;
            yield return null;
        }
        _waitState.AwaitingLogin = false;
        if (!_waitState.LoginSuccess)
        {
            OnFailed("登录失败");
            yield break;
        }
        Debug.Log("[AutoReconnect] 登录成功");

        // Phase 3: 按服务端同步房间成员身份；双打对局断线时仍会保留原房间座位。
        Debug.Log("[AutoReconnect] [3/4] 同步房间状态");
        RoomNetworkManager.Instance.SyncMyRoom();
        const float roomSyncTimeout = 5f;
        float roomSyncElapsed = 0f;
        while (roomSyncElapsed < roomSyncTimeout && !_waitState.RoomSyncDone)
        {
            if (_state != State.Reconnecting) yield break;
            roomSyncElapsed += Time.unscaledDeltaTime;
            yield return null;
        }
        if (!_waitState.RoomSyncDone)
        {
            OnFailed("等待房间成员状态超时");
            yield break;
        }

        // Phase 4: 恢复对局（仅在收到 game_start 后才真正进入桌面）
        if (ExpectGameRestore)
        {
            Debug.Log("[AutoReconnect] [4/4] 等待对局");
            const float reconnectAskTimeout = 3f;
            const float gameRestoreTimeout = 12f;
            float waited = 0f;
            // Phase 4a: 等待 reconnect_ask
            while (waited < reconnectAskTimeout && !_waitState.ReconnectAskReceived && !_waitState.GameRestored)
            {
                if (_state != State.Reconnecting) yield break;
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!_waitState.ReconnectAskReceived && !_waitState.GameRestored) {
                if (!_snapshot.WasInGame) {
                    OnSucceeded();
                    yield break;
                }
                nm.RequestKnownGame(_snapshot.GameId);
            }
            // Phase 4b: 等待 game_start
            waited = 0f;
            while (waited < gameRestoreTimeout && !_waitState.GameRestored)
            {
                if (_state != State.Reconnecting) yield break;
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!_waitState.GameRestored)
            {
                OnFailed("等待对局恢复超时");
                yield break;
            }
        }

        Debug.Log("[AutoReconnect] 完成重连");
        OnSucceeded();
    }

    private static void OnSucceeded(bool skipAllTips = false, bool didReconnect = true) {
        if (didReconnect) {
            NetworkManager.Instance?.ResumeMatchSpectator();
        }
        bool abandonedSpectator = _abandonedSpectatorSession;
        _state = State.Idle;
        ExpectGameRestore = false;
        _waitState = null;
        _backgroundDisconnectDetected = false;
        _retryCycle = 0;
        _abandonedSpectatorSession = false;
        if (skipAllTips) return;
        if (abandonedSpectator) {
            NotificationManager.Instance.ShowTip("观战", false, "观战已中断，请重新进入");
            return;
        }
        NotificationManager.Instance.ShowTip("重连", true, "已自动恢复连接");
    }

    /// <summary>
    /// 只清本地观战互斥状态，不向服务端发退出（断线后连接已失效，服务端已在 disconnect 时移除）。
    /// </summary>
    private static void AbandonLocalSpectatorSession() {
        if (NetworkManager.HasMatchSpectatorSession) {
            NetworkManager.Instance.SuspendMatchSpectator();
            return;
        }
        NormalGameStateManager.Instance?.StopAsRealtimeSpectator();
        if (GameRecordManager.Instance != null) {
            GameRecordManager.Instance.ResetForSessionEnd();
        } else {
            GameRecordManager.ClearDelayedSpectatorSession();
        }
        WindowsManager.Instance?.SetBackToGameVisible(false);
        _abandonedSpectatorSession = true;
        Debug.Log("[AutoReconnect] 已清理本地观战会话");
    }

    // 重连失败：延迟重试（最多 2 个周期），耗尽后回退到正常断线弹窗
    private static void OnFailed(string reason) {
        Debug.LogWarning($"[AutoReconnect] 重连失败: {reason} (周期 {_retryCycle})");
        if (_retryCycle < 2) {
            _retryCycle++;
            _state = State.Background;
            _waitState = null;
            _backgroundDisconnectDetected = false;
            CoroutineManager.Ensure();
            CoroutineManager.Instance?.RunNamed(
                CoroutineKeys.NetworkAutoReconnect,
                DeferredRetryRoutine(_retryCycle),
                restartIfRunning: true
            );
            return;
        }
        _state = State.Idle;
        ExpectGameRestore = false;
        _waitState = null;
        _backgroundDisconnectDetected = false;
        _retryCycle = 0;
        _abandonedSpectatorSession = false;
        NetworkManager.Instance.ForceShowDisconnectDialog();
    }

    private static IEnumerator DeferredRetryRoutine(int cycle) {
        float delay = cycle <= 1 ? 3f : 8f;
        Debug.Log($"[AutoReconnect] 延迟 {delay}s 后重试 (周期 {cycle})");
        NotificationManager.Instance.ShowTip("重连", true, $"正在恢复连接…（第{cycle + 1}次尝试）");
        while (delay > 0f) {
            yield return null;
            if (_state == State.Idle) yield break;
            delay -= Time.unscaledDeltaTime;
        }
        if (_state == State.Background && _snapshot.WasLoggedIn) {
            StartAutoReconnect();
        }
    }
}
