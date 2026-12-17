using UnityEngine;
using UnityEngine.Events;
using System;
using System.Threading.Tasks;
using NativeWebSocket;
using System.Collections.Generic;
using Newtonsoft.Json;
using System.Collections;
using System.Net;
using System.Net.Sockets;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

[Serializable]
public class GameEvent : UnityEvent<bool, string> {} // 标准通知类

public partial class NetworkManager : MonoBehaviour {

    public static NetworkManager Instance { get; private set; }
#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")]
    private static extern void InstallWebGLPageVisibility(string gameObjectName);
    [DllImport("__Internal")]
    private static extern void NotifyWebGLMatchFound(float volume);
#endif
    private WebSocket websocket; // 定义websocket

    /// <summary>
    /// 获取 websocket 连接（供其他管理器使用）
    /// </summary>
    public WebSocket GetWebSocket() {
        return websocket;
    }
    private string playerId; // 定义玩家ID
    private bool isConnecting = false; // 定义连接状态
    private bool suppressConnectionFailureUi = false;
    private Coroutine loginConnectionRestartCoroutine;
    private int loginConnectionRestartVersion;
    private readonly struct IncomingMessage {
        public readonly string Json;
        public readonly double ReceivedAt;
        public readonly string Type;
        public IncomingMessage(string json) {
            Json = json;
            Type = Response.ReadMessageType(json);
            ReceivedAt = System.Diagnostics.Stopwatch.GetTimestamp()
                / (double)System.Diagnostics.Stopwatch.Frequency;
        }
    }
    private readonly Queue<IncomingMessage> messageQueue = new Queue<IncomingMessage>();
    private readonly Queue<IncomingMessage> priorityMessageQueue = new Queue<IncomingMessage>();
    private long probeTimestamp;
    private const int LocalCatchupReplayLimit = 15;
    private const int StaleBacklogCountThreshold = 25;
    private const int StaleBacklogAgeMinCount = 16;
    private const double StaleBacklogAgeSeconds = 10.0d;
    private const int MaxMessagesPerFrame = 8;
    private const double MaxFrameDispatchBudgetSeconds = 0.004d;

    public GameEvent ErrorResponse = new GameEvent(); // 定义错误响应事件

    // 心跳/延迟测量
    private const float PingIntervalSeconds = 2f; // ping 发送间隔
    private const float PingTimeoutSeconds = 6f; // 超过该秒数未收到 pong 时视为高延迟
    private const int PingTimeoutMs = 9999; // 超时未收到 pong 时显示的延迟值
    private const int InitialConnectionMaxAttempts = 3;
    private const float ConnectionAttemptTimeoutSeconds = 10f;
    private const float InitialConnectionRetryDelaySeconds = 1.5f;
    private float _pingTimer = PingIntervalSeconds; // 初始为间隔值，连接后立刻 ping 一次
    private long _lastPingTs;
    private float _lastPongElapsed; // 距离上次收到 pong 的时间，用于检测超时
    private int _latencyMs = -1; // -1 表示尚未取得测量

    // AutoReconnect 探活
    public bool ProbePongReceived { get; private set; }

    /// <summary>最近一次 ping/pong 测得的延迟（毫秒）。-1 表示未测得，>=0 为有效值。</summary>
    public int LatencyMs => _latencyMs;
    /// <summary>当前 WebSocket 是否处于已连接状态。</summary>
    public bool IsWebSocketOpen => websocket != null && websocket.State == WebSocketState.Open;
    private WebSocket versionedSocket;
    public bool IsReadyForLogin => IsWebSocketOpen && versionedSocket == websocket;
    /// <summary>主游戏连接的权威生命周期事件，供聊天等从属连接订阅。</summary>
    public event Action<bool> ConnectionAvailabilityChanged;
    /// <summary>延迟变更事件。每次收到 pong 或 ping 超时时触发，参数为最新延迟（毫秒）。</summary>
    public event Action<int> OnLatencyChanged;

    // 主线程调度器
    private Queue<Action> mainThreadActions = new Queue<Action>();
    // 断线弹窗状态：仅 Disconnected 时弹窗；NoMatch 等状态不弹
    private enum DisconnectDialogState { Start, Connected, Disconnected, Shown, NoMatch }
    private DisconnectDialogState _disconnectDialogState = DisconnectDialogState.Start;
    private MessagePrefab disconnectDialog;
    private bool connectionAvailable;
    private bool sessionRevoked;
    private string _sessionLoginPassword;
    public string SessionLoginPassword => _sessionLoginPassword;
    public void ClearSessionCredentials() { _sessionLoginPassword = null; }
    // 解析后的 WebSocket URL（用于存储 DNS 解析结果）

    // 1.Awake方法用于实例化单例进入DontDestroyOnLoad，并配置WebSocket基础的方法
    private void Awake(){
        if (Instance != null && Instance != this){
            Debug.Log($"Destroying duplicate NetworkManager. Existing: {Instance}, New: {this}");
            Destroy(gameObject);
            return;
        }
        Instance = this;
        playerId = System.Guid.NewGuid().ToString(); // 生成一个不同机器唯一的玩家ID
        websocket = new WebSocket($"{ConfigManager.gameUrl}/{playerId}"); // 初始化WebSocket
        BindWebSocketEvents(websocket);
    }

    private static bool IsLoginKickoutMessage(string json) {
        if (!json.Contains("login_kickout")) return false;
        try {
            var control = Newtonsoft.Json.Linq.JObject.Parse(json);
            return (string)control["type"] == "message" && (string)control["message"] == "login_kickout";
        } catch (Newtonsoft.Json.JsonException) { return false; }
    }

    private void EnqueueIncomingMessage(string json) {
        var incoming = new IncomingMessage(json);
        lock (messageQueue) {
            // These three packet types are fully covered by a seat snapshot and its pending ask.
            // Keep round boundaries, settlements, terminal controls and other streams in order.
            if (tableEpoch != null && !AwaitingTableSync && AutoReconnect.HoldTableQueue
                && IsSeatAction(incoming.Type) && (incoming.Type.EndsWith("/do_action", StringComparison.Ordinal)
                    || incoming.Type.EndsWith("/broadcast_hand_action", StringComparison.Ordinal)
                    || incoming.Type.EndsWith("/ask_other_action", StringComparison.Ordinal))
                && Response.ReadEnvelopeString(json, "table_epoch") == tableEpoch
                && ++heldSeatActions > StaleBacklogCountThreshold) {
                heldActionsRequireSnapshot = true;
                return;
            }
            if (incoming.Type == "match/match_found" || incoming.Type == "pong") {
                priorityMessageQueue.Enqueue(incoming);
#if UNITY_WEBGL && !UNITY_EDITOR
                if (incoming.Type == "match/match_found") {
                    bool enabled = ConfigManager.Instance == null || ConfigManager.Instance.MatchSuccessSoundEnabled;
                    float volume = enabled && ConfigManager.Instance != null
                        ? ConfigManager.Instance.GetSoundEffectVolumeRatio()
                        : (enabled ? 1f : 0f);
                    NotifyWebGLMatchFound(volume);
                }
#endif
            } else {
                messageQueue.Enqueue(incoming);
#if OM_SEAT_LIFECYCLE_QA
                QaQueuePeak = Math.Max(QaQueuePeak, messageQueue.Count);
#endif
            }
        }
    }

    private bool TryDequeueNextMessage(out IncomingMessage message) {
        lock (messageQueue) {
            if (priorityMessageQueue.Count > 0) {
                message = priorityMessageQueue.Dequeue();
                return true;
            }
            if (messageQueue.Count > 0 && !AutoReconnect.HoldTableQueue) {
                message = messageQueue.Dequeue();
                return true;
            }
        }
        message = default;
        return false;
    }

    private void BindWebSocketEvents(WebSocket ws) {
        ws.OnMessage += bytes => {
            if (ws != websocket) return;
            string json = System.Text.Encoding.UTF8.GetString(bytes);
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            // Record version rejection before OnClose, even if UI dispatch is queued.
            if (json.Contains("error_version")) {
                try {
                    var control = Newtonsoft.Json.Linq.JObject.Parse(json);
                    if ((string)control["type"] == "message" && (string)control["message"] == "error_version")
                        suppressConnectionFailureUi = true;
                } catch (Newtonsoft.Json.JsonException) { }
            }
#endif
            // Revocation must precede reconnect decisions, even when normal
            // response processing is backlogged behind other game messages.
            if (IsLoginKickoutMessage(json)) {
                sessionRevoked = true;
                AutoReconnect.CancelForSessionReset();
                ChatManager.Instance?.EndSession(false);
            }
            try { EnqueueIncomingMessage(json); }
            catch (JsonException e) { Debug.LogWarning($"Invalid message envelope: {e.Message}"); }
        };

        ws.OnOpen += () => {
            if (ws != websocket) return;
            Debug.Log("WebSocket连接成功");
            isConnecting = false;
            suppressConnectionFailureUi = false;
            sessionRevoked = false;
            OnConnectionEstablished();
            SendReleaseVersion();
        };

        ws.OnError += (errorMsg) => {
            if (ws != websocket) return;
            Debug.LogError($"WebSocket连接失败: {errorMsg}");
            isConnecting = false;
            if (suppressConnectionFailureUi) return;
            ExecuteOnMainThread(() => {
                if (ws != websocket) return;
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                if (suppressConnectionFailureUi) return;
#endif
                if (IsOnLoginPage()) {
                    LoginPanel.Instance?.ShowConnectionError(errorMsg);
                }
                HandleConnectionLostUi();
            });
        };

        ws.OnClose += (code) => {
            if (ws != websocket) return;
#if !UNITY_WEBGL || UNITY_EDITOR
            ws.DispatchMessageQueue();
#endif
            Debug.Log($"WebSocket已关闭: {code}");
            isConnecting = false;
            SetConnectionAvailable(false);
            if (suppressConnectionFailureUi || sessionRevoked) return;
            ExecuteOnMainThread(() => {
                if (ws != websocket) return;
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                if (suppressConnectionFailureUi) return;
#endif
                if (AutoReconnect.TryHandleOnClose()) return;
                GameSceneUIManager.ResetRealtimeSpectatorUi();
                PartyNetworkManager.Instance?.ResetState();
                MatchNetworkManager.Instance?.ClearLocalMatchState();
                if (IsOnLoginPage()) {
                    LoginPanel.Instance?.ShowConnectionError("连接已关闭");
                }
                HandleConnectionLostUi();
            });
        };
    }

    private void OnConnectionEstablished() {
        _disconnectDialogState = DisconnectDialogState.Start;
        SetConnectionAvailable(true);
    }

    private void SetConnectionAvailable(bool available) {
        if (connectionAvailable == available) return;
        connectionAvailable = available;
        ConnectionAvailabilityChanged?.Invoke(available);
    }

    private void MarkDisconnected() {
        if (_disconnectDialogState != DisconnectDialogState.Connected) return;
        _disconnectDialogState = DisconnectDialogState.Disconnected;
        TryShowDisconnectDialog();
    }

    private bool IsOnLoginPage() {
        var wm = WindowsManager.Instance;
        return wm != null && wm.GetCurrentWindow() == "login";
    }

    /// <summary>
    /// 已连上后再断开走 MarkDisconnected；登录页首次连接失败则弹断线重连面板（AutoReconnect 活跃时不介入）。
    /// </summary>
    private void HandleConnectionLostUi() {
        GameSceneUIManager.ResetRealtimeSpectatorUi();
        if (AutoReconnect.IsActive) return;
        if (_disconnectDialogState == DisconnectDialogState.Connected) {
            MarkDisconnected();
            return;
        }
        if (!IsOnLoginPage()) return;
        if (_disconnectDialogState == DisconnectDialogState.Shown
            || _disconnectDialogState == DisconnectDialogState.NoMatch) return;
        ForceShowDisconnectDialog();
    }

    public void ForceShowDisconnectDialog() {
        _disconnectDialogState = DisconnectDialogState.Disconnected;
        TryShowDisconnectDialog();
    }

    private void TryShowDisconnectDialog() {
        if (_disconnectDialogState != DisconnectDialogState.Disconnected) return;
        _disconnectDialogState = DisconnectDialogState.Shown;
        disconnectDialog = NotificationManager.Instance.ShowMessage(
            "连接已断开",
            "与服务器的连接已断开。如正处于一场游戏对局中，点击重连即可回到登录界面并尝试重新连接服务器；游客无法重连至游戏。",
            "disconnect"
        );
    }

    private void OnApplicationPause(bool pause) {
#if UNITY_WEBGL && !UNITY_EDITOR
        return;
#else
        if (pause) {
            AutoReconnect.OnEnterBackground();
            return;
        }
        // 先派发积压消息让 OnClose 尽早触发，再交 AutoReconnect 处理
        websocket?.DispatchMessageQueue();
        AutoReconnect.OnEnterForeground();
        if (!AutoReconnect.IsActive) {
            CheckDisconnectOnForeground();
        }
#endif
    }

    private void OnApplicationFocus(bool hasFocus) {
#if UNITY_WEBGL && !UNITY_EDITOR
        // WebGL 下点输入框/地址栏会频繁触发 canvas 失焦；仅由 JS visibilitychange 驱动前后台切换。
        return;
#else
        // 失焦不等于退到后台：安卓浮窗小屏/分屏/下拉通知栏以及桌面端切窗口时，游戏仍在前台可见运行，
        // 不得调用 OnEnterBackground() 冻结 HoldTableQueue（真正切后台由 OnApplicationPause(true) 驱动）。
        if (!hasFocus) return;
        websocket?.DispatchMessageQueue();
        AutoReconnect.OnEnterForeground();
        if (!AutoReconnect.IsActive) {
            CheckDisconnectOnForeground();
        }
#endif
    }

    private void CheckDisconnectOnForeground() {
        if (_disconnectDialogState != DisconnectDialogState.Connected) return;
        if (isConnecting) return;
#if !UNITY_WEBGL || UNITY_EDITOR
        websocket?.DispatchMessageQueue();
#endif
        if (websocket == null || websocket.State != WebSocketState.Open) {
            GameSceneUIManager.ResetRealtimeSpectatorUi();
            if (AutoReconnect.TryHandleForegroundDisconnect()) return;
            MarkDisconnected();
        }
    }

    public WebSocket BeginNewConnection() {
        SetConnectionAvailable(false);
        WebSocket oldSocket = websocket;
        versionedSocket = null;
        websocket = null;

        lock (messageQueue) {
            supportsTableSync = false;
            ResetTableStream();
            messageQueue.Clear();
            priorityMessageQueue.Clear();
        }
        lock (mainThreadActions) {
            mainThreadActions.Clear();
        }

        _latencyMs = -1;
        _pingTimer = PingIntervalSeconds;
        _lastPongElapsed = 0f;
        _lastPingTs = 0;
        _disconnectDialogState = DisconnectDialogState.Start;
        isConnecting = false;

        playerId = System.Guid.NewGuid().ToString();
        string url = $"{ConfigManager.gameUrl}/{playerId}";
        WebSocket newSocket = new WebSocket(url);
        websocket = newSocket;
        BindWebSocketEvents(newSocket);

        isConnecting = true;
        Debug.Log($"[NetworkManager] 新建 WebSocket 连接：{url}");
        RunConnectLoop(newSocket);
        CloseReplacedSocket(oldSocket);

        return newSocket;
    }

    /// <summary>
    /// 结束当前会话并为登录页建立一条全新的匿名连接。
    /// 旧连接先脱离当前会话，再限时关闭；其迟到消息和回调都会被忽略。
    /// </summary>
    public void RestartLoginConnection() {
        if (!isActiveAndEnabled) {
            Debug.LogWarning("[NetworkManager] 无法重建登录连接：NetworkManager 未激活");
            return;
        }

        int version = ++loginConnectionRestartVersion;
        if (disconnectDialog != null) disconnectDialog.CloseMessage();
        disconnectDialog = null;
        if (initialConnectCoroutine != null) {
            StopCoroutine(initialConnectCoroutine);
            initialConnectCoroutine = null;
        }
        if (loginConnectionRestartCoroutine != null) {
            StopCoroutine(loginConnectionRestartCoroutine);
        }
        suppressConnectionFailureUi = false;
        loginConnectionRestartCoroutine = StartCoroutine(RestartLoginConnectionRoutine(version));
    }

    private IEnumerator RestartLoginConnectionRoutine(int version) {
        SetConnectionAvailable(false);
        WebSocket oldSocket = websocket;
        // 先切断身份关系。旧连接从这一刻起不能再投递消息或改变 UI。
        websocket = null;
        isConnecting = true;
        _disconnectDialogState = DisconnectDialogState.Start;

        lock (messageQueue) {
            supportsTableSync = false;
            ResetTableStream();
            messageQueue.Clear();
            priorityMessageQueue.Clear();
        }
        lock (mainThreadActions) {
            mainThreadActions.Clear();
        }

        if (oldSocket != null) {
            if (oldSocket.State == WebSocketState.Connecting) {
                try {
                    oldSocket.CancelConnection();
                } catch (Exception e) {
                    Debug.LogWarning($"[NetworkManager] 取消旧登录连接时出错: {e.Message}");
                }
            } else if (oldSocket.State == WebSocketState.Open) {
                Task closeTask = null;
                try {
                    closeTask = oldSocket.Close();
                } catch (Exception e) {
                    Debug.LogWarning($"[NetworkManager] 关闭旧登录连接时出错: {e.Message}");
                }

                const float closeTimeoutSeconds = 1.5f;
                float elapsed = 0f;
                while (closeTask != null && !closeTask.IsCompleted && elapsed < closeTimeoutSeconds) {
                    if (version != loginConnectionRestartVersion) yield break;
                    elapsed += Time.unscaledDeltaTime;
                    yield return null;
                }
            }
        }

        if (version != loginConnectionRestartVersion) yield break;

        BeginNewConnection();
        loginConnectionRestartCoroutine = null;
    }

    private async void CloseReplacedSocket(WebSocket oldSocket) {
        if (oldSocket == null) return;
        if (oldSocket.State != WebSocketState.Open && oldSocket.State != WebSocketState.Connecting) return;
        try {
            await oldSocket.Close();
        } catch (Exception e) {
            Debug.LogWarning($"[NetworkManager] 后台关闭旧 WebSocket 时出错: {e.Message}");
        }
    }

    /// <summary>
    /// 在后台维持 Connect/Receive 循环；Connect 建立后 OnOpen 会更新 UI。
    /// </summary>
    private async void RunConnectLoop(WebSocket ws) {
        if (ws == null) return;
        try {
            await ws.Connect();
        } catch (Exception e) {
            Debug.LogError($"[NetworkManager] WebSocket Connect 异常: {e.Message}");
            if (ws == websocket) {
                isConnecting = false;
                ExecuteOnMainThread(() => {
                    if (ws != websocket) return;
                    if (IsOnLoginPage()) {
                        LoginPanel.Instance?.ShowConnectionError(e.Message);
                    }
                    HandleConnectionLostUi();
                });
            }
        }
    }

    private Coroutine initialConnectCoroutine;

    private IEnumerator InitialConnectRoutine() {
        suppressConnectionFailureUi = true;

        for (int attempt = 1; attempt <= InitialConnectionMaxAttempts; attempt++) {
            if (attempt > 1) {
                float retryDelay = InitialConnectionRetryDelaySeconds * (attempt - 1);
                Debug.Log($"[NetworkManager] 首次连接重试前等待 {retryDelay:0.0}s");
                while (retryDelay > 0f) {
                    retryDelay -= Time.unscaledDeltaTime;
                    yield return null;
                }

                BeginNewConnection();
            } else {
                isConnecting = true;
                Debug.Log($"开始连接服务器，当前状态: {websocket.State}");
                RunConnectLoop(websocket);
            }

            WebSocket attemptSocket = websocket;
            Debug.Log($"[NetworkManager] 首次连接第 {attempt}/{InitialConnectionMaxAttempts} 次尝试");

            float elapsed = 0f;
            while (elapsed < ConnectionAttemptTimeoutSeconds) {
                if (attemptSocket != websocket) {
                    yield break;
                }
                if (IsReadyForLogin) {
                    suppressConnectionFailureUi = false;
                    Debug.Log($"[NetworkManager] 首次连接成功（第 {attempt} 次尝试）");
                    yield break;
                }
                if (attemptSocket.State == WebSocketState.Closed) {
                    break;
                }
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }

            Debug.LogWarning(
                $"[NetworkManager] 首次连接第 {attempt}/{InitialConnectionMaxAttempts} 次失败"
                + $"（State={attemptSocket.State}）"
            );
            try {
                attemptSocket.CancelConnection();
            } catch (Exception e) {
                Debug.LogWarning($"[NetworkManager] 取消首次连接尝试时出错: {e.Message}");
            }
        }

        isConnecting = false;
        if (IsOnLoginPage()) {
            LoginPanel.Instance?.ShowConnectionError("无法连接至服务器，请稍后重试");
        }
        HandleConnectionLostUi();
    }

    // 2.Start方法用于连接到服务器
    private void Start() {
        if (Instance == this && !isConnecting) {
#if !UNITY_WEBGL || UNITY_EDITOR
            LocalRecordStore.EnsureReady(null);
#else
            InstallWebGLPageVisibility(gameObject.name);
#endif
            initialConnectCoroutine = StartCoroutine(InitialConnectRoutine());
        }
    }

    private static double MonotonicNow() =>
        System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

    private static bool IsSeatAction(string type) =>
        type != null && type.StartsWith("gamestate/", StringComparison.Ordinal)
        && type.IndexOf('/', "gamestate/".Length) >= 0;

    private static bool IsSnapshot(string type) => IsSeatAction(type)
        && (type.EndsWith("/game_start", StringComparison.Ordinal) || type.EndsWith("/reconnect", StringComparison.Ordinal));

    /// <summary>WebGL JS visibilitychange 回调：0 表示进入后台，正数表示离开前台的毫秒数。</summary>
    public void OnWebGLVisibilityChanged(string payload) {
        if (string.IsNullOrEmpty(payload) || payload == "0") {
            AutoReconnect.OnEnterBackground();
            return;
        }
        double awaySeconds = 0d;
        if (double.TryParse(payload, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double awayMs) && awayMs > 0d) {
            awaySeconds = awayMs / 1000d;
        }
        AutoReconnect.OnEnterForeground(awaySeconds);
        if (!AutoReconnect.IsActive) {
            CheckDisconnectOnForeground();
        }
    }

    /// <summary>WebGL 后台 Web Worker 心跳回调：仅发送轻量 ping 保活主连接与聊天连接。</summary>
    public void OnWebGLBackgroundHeartbeat() {
        if (IsWebSocketOpen) {
            _pingTimer = 0f;
            SendPing();
        }
        ChatManager.Instance?.SendBackgroundHeartbeat();
    }

    // Only evaluated after an actual foreground return, before draining the held FIFO.
    private bool HasStaleGameBacklog(out double lastActionAt, out int seatActionCount) {
        lastActionAt = 0;
        seatActionCount = 0;
        double oldest = double.PositiveInfinity;
        bool boundary = false;
        lock (messageQueue) {
            foreach (var item in messageQueue) {
                if (!IsSeatAction(item.Type)) continue;
                try {
                    string gid = Response.ReadEnvelopeString(item.Json, "gamestate_id");
                    if (!string.IsNullOrEmpty(gid) && gid != GameSession.Current.GamestateId) continue;
                } catch (JsonException) { continue; }
                seatActionCount++;
                lastActionAt = item.ReceivedAt;
                oldest = Math.Min(oldest, item.ReceivedAt);
                boundary |= IsSnapshot(item.Type) || item.Type.EndsWith("/show_result")
                    || item.Type.EndsWith("/show_shuhewei") || item.Type.EndsWith("/game_end");
            }
        }
        double age = MonotonicNow() - oldest;
        return seatActionCount >= StaleBacklogCountThreshold
            || (seatActionCount >= StaleBacklogAgeMinCount && age >= StaleBacklogAgeSeconds)
            || (boundary && seatActionCount >= 2 && age >= 1.5d);
    }

    public void ResumeTableQueue() {
        historicalUntil = MonotonicNow();
        if (AwaitingTableSync) syncDeadline = historicalUntil + TableSyncTimeoutSeconds;
        bool stale = HasStaleGameBacklog(out lastHistoricalAction, out int seatActionCount);
        // 轻度堆积（<= 15 条且未触发快照重建）在本地按正常动画/飘字/音效播放，不开静默快进。
        if (!heldActionsRequireSnapshot && !stale && seatActionCount <= LocalCatchupReplayLimit) {
            lastHistoricalAction = 0;
        }
        if (tableEpoch != null && GameSession.Current.IsGameActive && !GameSession.Current.IsRealtimeSpectator) {
            // A native callback can arrive after thaw. The server's journal preserves the original ask age.
            if (heldActionsRequireSnapshot || stale) BeginTableSync(true);
            else if (advertisedSeq > appliedSeq || lastHistoricalAction > 0) BeginTableSync(false);
        }
        heldActionsRequireSnapshot = false;
        heldSeatActions = 0;
    }

    public void SendCancelTimeoutAutoMoqie(string gamestateId) {
        if (!IsWebSocketOpen || string.IsNullOrEmpty(gamestateId)) return;
        try {
            var payload = new Dictionary<string, object> {
                ["type"] = "cancel_timeout_auto_moqie",
                ["gamestate_id"] = gamestateId,
            };
            _ = websocket.SendText(JsonConvert.SerializeObject(payload));
        } catch (Exception e) {
            Debug.LogWarning($"[NetworkManager] 发送 cancel_timeout_auto_moqie 失败: {e.Message}");
        }
    }

    // 网络管理器实例在 Update 中处理消息队列
    private void Update(){
        // 非WebGL平台需要调用DispatchMessageQueue来处理WebSocket消息
#if !UNITY_WEBGL || UNITY_EDITOR
        websocket?.DispatchMessageQueue();
#endif

        CheckTableSyncTimeout();
        double dispatchStart = MonotonicNow();
        for (int processed = 0; processed < MaxMessagesPerFrame; processed++) {
            if (!TryDequeueNextMessage(out IncomingMessage message)) break;
            bool historical = message.ReceivedAt < lastHistoricalAction && IsSeatAction(message.Type);
            try {
                TableCatchupMode.SetFastForwarding(historical);
                Get_Message(message.Json, message.ReceivedAt, message.Type);
            } finally {
                TableCatchupMode.SetFastForwarding(false);
            }
            if (IsSnapshot(message.Type) || MonotonicNow() - dispatchStart >= MaxFrameDispatchBudgetSeconds) break;
        }

        // 处理主线程调度器
        if (mainThreadActions.Count > 0) {
            Action action;
            lock(mainThreadActions) {
                action = mainThreadActions.Dequeue();
            }
            action?.Invoke();
        }

        // 周期性 ping：仅在已连接时发送，长时间未收到 pong 视为高延迟
        if (websocket != null && websocket.State == WebSocketState.Open) {
            _pingTimer += Time.unscaledDeltaTime;
            _lastPongElapsed += Time.unscaledDeltaTime;
            if (_pingTimer >= PingIntervalSeconds) {
                _pingTimer = 0f;
                SendPing();
            }
            // 超过 PingTimeoutSeconds 仍未收到 pong：视为高延迟，但不主动断开
            if (_lastPingTs > 0 && _lastPongElapsed > PingTimeoutSeconds && _latencyMs != PingTimeoutMs) {
                _latencyMs = PingTimeoutMs;
                OnLatencyChanged?.Invoke(_latencyMs);
            }
        }
    }

    private async void SendPing() {
        try {
            _lastPingTs = Math.Max(_lastPingTs + 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            var request = new PingRequest {
                type = "ping",
                table_epoch = tableEpoch, table_seq = appliedSeq,
                client_ts = _lastPingTs,
            };
            await websocket.SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogWarning($"发送 ping 失败: {e.Message}");
            _latencyMs = PingTimeoutMs;
            OnLatencyChanged?.Invoke(_latencyMs);
        }
    }

    private void HandlePong(Response response) {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long sendTs = response.client_ts > 0 ? response.client_ts : _lastPingTs;
        int rtt = (int)Math.Max(0, now - sendTs);
        _latencyMs = rtt;
        _lastPongElapsed = 0f;
        if (probeTimestamp != 0 && response.client_ts == probeTimestamp) ProbePongReceived = true;
        OnLatencyChanged?.Invoke(_latencyMs);
    }

    public void ResetProbePongFlag() {
        ProbePongReceived = false;
        probeTimestamp = 0;
    }

    public bool SendProbePing() {
        if (websocket == null || websocket.State != WebSocketState.Open) return false;
        try {
            ProbePongReceived = false;
            _lastPingTs = Math.Max(_lastPingTs + 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            probeTimestamp = _lastPingTs;
            var request = new PingRequest {
                type = "ping",
                table_epoch = tableEpoch, table_seq = appliedSeq,
                client_ts = _lastPingTs,
            };
            // fire-and-forget，异常由 SendPing 内部处理
            _ = websocket.SendText(JsonConvert.SerializeObject(request));
            return true;
        } catch {
            return false;
        }
    }

    // 主线程调度器方法
    private void ExecuteOnMainThread(Action action){
        lock(mainThreadActions) {
            mainThreadActions.Enqueue(action);
        }
    }

    // 处理登录响应
    private void HandleLoginResponse(Response response){
        AutoReconnect.OnLoginResponse(response.success);
        if (response.success) {
            // 各账号的队列版本号独立计数；换号时先清理，再展示大厅并启动轮询。
            if (UserDataManager.Instance.UserId != response.login_info.user_id) {
                MatchNetworkManager.Instance?.ClearLocalMatchState();
            }
            // AutoReconnect 期间若原本就在大厅子页/房间页/牌谱页，不强行跳回 menu；
            // 仅在登录页或普通手动登录时切换至 menu。
            bool preserveWindowOnAutoReconnect = AutoReconnect.IsActive
                && WindowsManager.Instance != null
                && WindowsManager.Instance.GetCurrentWindow() != "login";
            if (!preserveWindowOnAutoReconnect) {
                WindowsManager.Instance.SwitchWindow("menu");
            }
            // 设置用户信息
            MeunPanel.Instance.SetUserInfo(
                response.login_info.username,
                response.login_info.userkey,
                response.login_info.user_id,
                response.login_info.is_tourist
            );
            if (!AutoReconnect.IsActive) {
                RoomNetworkManager.Instance?.CancelPendingRoomEntry();
                RoomListPanel.Instance?.ResetSessionCaches();
                RecordPanel.Instance?.ResetSessionCaches();
                CreatePanel.ResetAllSessionCaches();
            }
            // 保存用户信息
            if (response.user_settings != null) {
                UserDataManager.Instance.SetUserSettings(
                    response.user_settings.title_id,
                    response.user_settings.profile_image_id,
                    response.user_settings.character_id,
                    response.user_settings.voice_id,
                    response.user_settings.avatar_frame_id
                );
            }
            if (response.rank_data != null) {
                UserDataManager.Instance.SetRatings(response.rank_data.ratings);
                UserDataManager.Instance.SetRankData(
                    response.rank_data.guobiao_rank,
                    response.rank_data.guobiao_score,
                    response.rank_data.is_sponsor,
                    response.rank_data.is_mcrpl_qualified,
                    response.rank_data.is_beginner_qualified,
                    response.rank_data.is_intermediate_qualified,
                    response.rank_data.is_advanced_qualified
                );
            }
            UserContainer.Instance.ShowUserSettings(response.user_settings);
            UnreadBadgeStore.BindUser(response.login_info.user_id);
            FriendNetworkManager.Instance?.ListFriends();
            FriendNetworkManager.Instance?.ListFriendRequests();
            StartCoroutine(LoadNoticeBadgeIndex());
            // 完全重新登录也要恢复服务端保留的房间；自动重连有自己的同步阶段。
            SharedRoomInvite.OnLoginSucceeded();
            if (!AutoReconnect.IsActive) RoomNetworkManager.Instance?.SyncMyRoom();
            ConfigManager.Instance?.OfferEnglishTileLabels();
        }
    }

    private IEnumerator LoadNoticeBadgeIndex() {
        ActivityIndexFile index = null;
        yield return ActivityHttp.GetIndex(data => index = data, _ => { });
        UnreadBadgeStore.ReplaceNoticeIndex(index);
    }

    // 显示服务器统计信息（简化版，直接使用服务器返回的数据）
    private void DisplayServerStats(ServerStatsInfo stats) {
        if (stats != null) {
            MeunPanel.Instance.DisplayServerStats(
                stats.online_players,
                stats.waiting_rooms,
                stats.playing_rooms,
                stats.match_playing_games,
                stats.venue_waiting_rooms
            );
        }
    }

    // 3.Get_Message方法用于处理服务器返回的消息
    private void Get_Message(string jsonStr, double receivedAt, string type) {
        try {
            if (type == "data/get_record_by_id") {
                Response parsed = null;
                ReplayFrameLoader.Begin(GameRecordJsonDecoder.ReadArchiveJson(jsonStr, envelope => parsed = GameRecordJsonDecoder.TakeArchiveResponse(envelope)),
                    error => {
                        Debug.LogException(error);
                        NotificationManager.Instance?.ShowTip("牌谱", false, "牌谱数据无法读取");
                    },
                    () => DispatchResponse(parsed, null, receivedAt));
                return;
            }
            DispatchResponse(Response.Decode(jsonStr, type), jsonStr, receivedAt);
        } catch (Exception error) {
            Debug.LogException(error);
        }
    }

    private void DispatchResponse(Response response, string jsonStr, double receivedAt) {
        try {
            if (HandleMatchSpectatorMessage(jsonStr, response.type)) return;
            // Login responses contain the chat credential; do not persist it in logs.
            if (response.type == "login") Debug.Log($"收到登录响应: success={response.success}");
            else if (response.type == "data/get_record_by_id") Debug.Log($"收到牌谱响应: {response.record_detail?.game_id}");
            else if (response.type == "table/sync_delta") Debug.Log(
                $"收到补发对局消息: game={response.gamestate_id}, seq={response.table_seq}, count={response.table_events?.Length ?? 0}");
            else if (response.type != "pong") Debug.Log($"收到服务器消息: {jsonStr}");
            response.received_monotonic = receivedAt;

            if (HandleSeatStream(response)) return;
            AcceptRewardReceipt(response);
            if (response.type == "reward/redeem") {
                RedeemResponseReceived?.Invoke(response);
                return;
            }
            if (response.type == "reward/received") return;

            if (response.type != null && response.type.StartsWith("chat/")) {
                ChatManager.Instance?.HandleConversationResponse(JsonConvert.DeserializeObject<ChatConversationResponse>(jsonStr));
                return;
            }
            if (response.type != null && response.type.StartsWith("mail/")) {
                HandleMailResponse(response);
                return;
            }
            if (response.type != null && response.type.StartsWith("inventory/")) {
                HandleInventoryResponse(response);
                return;
            }
            if (response.type != null && (response.type.StartsWith("shop/") || response.type.StartsWith("wallet/"))) {
                HandleCommerceResponse(response);
                return;
            }
            if (response.type != null && response.type.StartsWith("title/")) {
                HandleTitleResponse(response);
                return;
            }

            if (response.type != null && response.type.StartsWith("party/")) {
                PartyNetworkManager.Instance?.Handle(response);
                return;
            }

            // 好友 / 实时观战相关消息统一交由 FriendNetworkManager 处理
            if (response.type != null && response.type.StartsWith("friend/")) {
                FriendNetworkManager.Instance?.HandleFriendMessage(response);
                return;
            }

            // 赛事相关消息统一交由 EventNetworkManager 处理
            if (response.type != null && response.type.StartsWith("event/")) {
                EventNetworkManager.Instance?.HandleEventMessage(response);
                return;
            }

            // 对局消息统一交由 GameStateNetworkManager 按 gamestate/{rule}/{suffix} 路由
            if (response.type != null && response.type.StartsWith("gamestate/")) {
                if (response.game_end_info != null) RefreshWallet();
                GameStateNetworkManager.Instance.HandleGameStateMessage(response);
                return;
            }

            switch (response.type){
                case "login":
                    HandleLoginResponse(response);
                    if (!AutoReconnect.ShouldSuppressLoginTip()) {
                        NotificationManager.Instance.ShowTip("login",true,"登录成功");
                    }
                    break;
                case "get_server_stats": // 获取服务器统计信息
                    DisplayServerStats(response.server_stats);
                    break;
                case "pong": // 心跳回包，用于计算延迟
                    HandlePong(response);
                    break;
                case "error_message":
                    Debug.Log($"错误消息: {response.message}");
                    // 加入/创建失败时取消待进入，避免滞后 refresh_room_info 错误跳进房间页
                    RoomNetworkManager.Instance.CancelPendingRoomEntry();
                    ErrorResponse.Invoke(response.success, response.message);
                    NotificationManager.Instance.ShowTip("error_message",false,response.message);
                    break;
                case "room/resolve_invite":
                case "room/join_invite":
                    SharedRoomInvite.Instance?.Receive(response);
                    break;
                // 房间相关消息交由 RoomNetworkManager 处理
                case "room/create_room_done":
                case "room/get_room_list":
                case "room/refresh_room_info":
                case "room/sync_not_in_room":
                case "room/join_room_done":
                case "room/leave_room_done":
                case "room/minecraft_reveal_end":
                case "room/minecraft_reveal_prompt":
                    RoomNetworkManager.Instance.HandleRoomMessage(response);
                    break;
                // 数据相关消息交由 DataNetworkManager 处理
                case "data/get_record_list":
                case "data/get_record_by_id":
                case "data/update_record_favorite":
                case "data/get_guobiao_stats":
                case "data/get_player_info_by_name":
                case "data/get_player_recent_records":
                case "data/get_riichi_stats":
                case "data/get_qingque_stats":
                case "data/get_classical_stats":
                case "data/get_rule_stats":
                case "data/get_leaderboard":
                case "data/get_ranked_stats":
                    DataNetworkManager.Instance.HandleDataMessage(response);
                    break;
                // 观战系统：初始牌谱 / 增量更新 → GameRecordManager
                case "spectator/record_init":
                    HandleSpectatorRecordInit(response);
                    break;
                case "spectator/record_update":
                    HandleSpectatorRecordUpdate(response);
                    break;
                case "spectator/record_complete":
                    HandleSpectatorRecordComplete(response);
                    break;
                // 观战系统：加入/离开通知
                case "spectator/add_spectator":
                    HandleSpectatorAddResult(response);
                    break;
                case "spectator/remove_spectator":
                    HandleSpectatorRemoveResult(response);
                    break;
                // 游戏状态相关消息交由 GameStateNetworkManager 处理（gamestate/ 前缀已在 switch 前统一转发）
                case "switch_seat":
                case "refresh_player_tag_list":
                    GameStateNetworkManager.Instance.HandleGameStateMessage(response);
                    break;
                // 匹配系统消息交由 MatchNetworkManager 处理
                case "match/join_queue_done":
                case "match/leave_queue_done":
                case "match/queue_status":
                case "match/failed":
                case "match/match_found":
                    MatchNetworkManager.Instance.HandleMatchMessage(response);
                    break;

                case "get_player_info":
                    Debug.Log($"收到玩家信息: {response.message}");
                    NotificationManager.Instance.OpenPlayerInfoPanel(response.success, response.message, response.player_info);
                    break;

                case "game_tip":
                    NotificationManager.Instance.ShowTip("验证", false, response.message);
                    break;

                case "tips":
                    // 服务端验证失败的提示并重置按钮
                    // AutoReconnect 时，视为登录失败信号
                    if (AutoReconnect.IsActive) {
                        AutoReconnect.OnLoginResponse(false);
                    }
                    NotificationManager.Instance.ShowTip("验证", false, response.message);
                    LoginPanel.Instance.ResetLoginButton();
                    break;

                case "message":
                    // 处理服务端发送的消息（版本不匹配、账户被顶替、重连提示等）
                    // AutoReconnect 时静默接受 reconnect_ask
                    if (response.message == "reconnect_ask" && AutoReconnect.ShouldAutoAcceptReconnectAsk()) {
                        string expected = !string.IsNullOrEmpty(AutoReconnect.ExpectedGameId)
                            ? AutoReconnect.ExpectedGameId : response.gamestate_id;
                        if (supportsTableSync && !string.IsNullOrEmpty(expected))
                            RequestKnownGame(expected);
                        else ReconnectResponse(true);
                        break;
                    }
                    // 传入 title, content 以及 message 标识符 (error_version/login_kickout/reconnect_ask)
                    if (response.message == "error_version") {
                        _disconnectDialogState = DisconnectDialogState.NoMatch;
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                        // The server closes a rejected version's socket deliberately.
                        // It must not turn this update choice into a network error.
                        suppressConnectionFailureUi = true;
                        LoginPanel.Instance?.ShowVersionMismatch();
#endif
                    } else if (response.message == "login_kickout") {
                        AutoReconnect.CancelForSessionReset();
                        ChatManager.Instance?.EndSession(false);
                        _disconnectDialogState = DisconnectDialogState.Shown;
                    }
                    var serverMessage = NotificationManager.Instance.ShowMessage(
                        response.message_info.title,
                        response.message_info.content,
                        response.message
                    );
                    if (response.message == "error_version" && serverMessage != null) {
                        serverMessage.RequiredReleaseVersion = response.message_info.required_release_version;
                        serverMessage.RequiredBaseVersion = response.message_info.required_base_version;
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                        // Build the choices after assigning the server's version requirements.
                        serverMessage.ShowMessage(response.message_info.title, response.message_info.content, "error_version");
#endif
                    }

                    LoginPanel.Instance.ResetLoginButton();
                    break;

                default:
                    NotificationManager.Instance.ShowTip("未知的消息类型", false,"未知的消息类型");
                    throw new Exception($"未知的消息类型: {response.type}");
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"消息处理错误: {e.Message}\n{e.StackTrace}");  // 添加堆栈信息
        }
    }

    // ========== 观战消息处理 ==========

    // 切入牌桌需等一帧完成组件初始化；这期间 Update 仍会收到下一条网络消息。
    // 先保存增量和终局包，初始牌谱重建完成后按原顺序交接，不能交给尚未开始的观战丢弃。
    private Response pendingSpectatorRecordInit;
    private int pendingSpectatorSessionVersion;
    private readonly Queue<Response> pendingSpectatorRecordMessages = new Queue<Response>();

    private bool BufferPendingSpectatorRecordMessage(Response response) {
        if (pendingSpectatorRecordInit == null
            || pendingSpectatorSessionVersion != GameRecordManager.DelayedSpectatorSessionVersion
            || pendingSpectatorRecordInit.message_info?.title != response.message_info?.title) return false;
        pendingSpectatorRecordMessages.Enqueue(response);
        return true;
    }

    private Response[] FinishPendingSpectatorRecordInit(Response response) {
        if (!ReferenceEquals(pendingSpectatorRecordInit, response)) return Array.Empty<Response>();
        Response[] pending = pendingSpectatorRecordMessages.ToArray();
        pendingSpectatorRecordMessages.Clear();
        pendingSpectatorRecordInit = null;
        return pending;
    }

    /// <summary>
    /// 服务端下发初始牌谱（add_spectator 成功后的 record_init）：先切 game 窗，再 StartSpectating。
    /// 不在点击观战按钮时切页，仅由本消息驱动。
    /// </summary>
    private void HandleSpectatorRecordInit(Response response) {
        if (!response.success) {
            Debug.LogWarning($"观战初始数据失败: {response.message}");
            GameRecordManager.ClearDelayedSpectatorSession();
            return;
        }
        if (!AcceptDelayedSpectatorPayload(response)) {
            Debug.Log("忽略非当前会话的延时观战 record_init");
            return;
        }
        string recordJson = response.message_info?.content;
        if (string.IsNullOrEmpty(recordJson)) {
            Debug.LogError("观战初始数据为空");
            GameRecordManager.ClearDelayedSpectatorSession();
            return;
        }
        pendingSpectatorRecordMessages.Clear();
        pendingSpectatorRecordInit = response;
        pendingSpectatorSessionVersion = GameRecordManager.DelayedSpectatorSessionVersion;
        StartCoroutine(CoEnterDelayedSpectatorFromRecordInit(response, pendingSpectatorSessionVersion));
    }

    private IEnumerator CoEnterDelayedSpectatorFromRecordInit(Response response, int sessionVersion) {
        if (BlocksIncomingDelayedSpectatorSession()) {
            Debug.Log("忽略延时观战 record_init：当前已在匹配或对局/其它观战会话中");
            FinishPendingSpectatorRecordInit(response);
            GameRecordManager.AbandonDelayedSpectatorSessionOnServer();
            yield break;
        }

        WindowsManager.Instance.SwitchWindow("game");
        yield return null;

        // 等待期间可能退出、重新加入同一桌、收到另一份初始牌谱，或已匹配成功。
        if (!ReferenceEquals(pendingSpectatorRecordInit, response)
            || sessionVersion != GameRecordManager.DelayedSpectatorSessionVersion
            || !AcceptDelayedSpectatorPayload(response)) {
            FinishPendingSpectatorRecordInit(response);
            yield break;
        }
        if (BlocksIncomingDelayedSpectatorSession()) {
            FinishPendingSpectatorRecordInit(response);
            GameRecordManager.AbandonDelayedSpectatorSessionOnServer();
            yield break;
        }

        var grm = GameRecordManager.Instance;
        if (grm == null) {
            Debug.LogError("观战 record_init：GameRecordManager 未就绪");
            FinishPendingSpectatorRecordInit(response);
            GameRecordManager.AbandonDelayedSpectatorSessionOnServer();
            yield break;
        }

        bool started = false;
        try {
            grm.StartSpectating(response.message_info.content);
            started = grm.IsSpectating;
        } catch (Exception e) {
            Debug.LogError($"加载观战初始牌谱失败: {e.Message}");
            grm.ResetForSessionEnd();
        }
        Response[] pending = FinishPendingSpectatorRecordInit(response);
        if (!started) {
            GameRecordManager.AbandonDelayedSpectatorSessionOnServer();
            yield break;
        }
        foreach (Response message in pending) {
            if (message.type == "spectator/record_complete") HandleSpectatorRecordComplete(message);
            else HandleSpectatorRecordUpdate(message);
        }
    }

    private void HandleSpectatorRecordUpdate(Response response) {
        if (!response.success || !AcceptDelayedSpectatorPayload(response)) return;
        if (BufferPendingSpectatorRecordMessage(response)) return;
        string updatesJson = response.message_info?.content;
        if (string.IsNullOrEmpty(updatesJson)) return;
        GameRecordManager.Instance?.AppendSpectatorTicks(updatesJson);
    }

    private void HandleSpectatorRecordComplete(Response response) {
        if (!response.success || !AcceptDelayedSpectatorPayload(response)) return;
        if (BufferPendingSpectatorRecordMessage(response)) return;
        if (GameRecordManager.Instance == null) return;
        if (!GameRecordManager.Instance.IsSpectating || !AcceptDelayedSpectatorPayload(response)) {
            Debug.Log("忽略迟到/非本场的延时观战 record_complete");
            return;
        }

        string msg = string.IsNullOrEmpty(response.message) ? "游戏对局结束，已获取全部对局记录" : response.message;
        NotificationManager.Instance.ShowTip("观战", true, msg);

        string recordJson = response.message_info?.content;
        if (!string.IsNullOrEmpty(recordJson)) {
            try {
                GameRecordManager.Instance.StartSpectating(recordJson);
            } catch (Exception e) {
                Debug.LogError($"加载完整观战牌谱失败: {e.Message}");
            }
        }
        if (GameRecordManager.Instance.IsSpectating) {
            GameRecordManager.Instance.SwitchToRecordMode();
        }
        GameRecordManager.ClearDelayedSpectatorSession();
    }

    private void HandleSpectatorAddResult(Response response) {
        if (!string.IsNullOrEmpty(response.gamestate_id)
            && !GameRecordManager.IsCurrentDelayedSpectator(response.gamestate_id)) {
            Debug.Log($"忽略已过期的延时观战结果: gamestate_id={response.gamestate_id}, success={response.success}");
            return;
        }
        if (response.success) {
            NotificationManager.Instance.ShowTip("观战", true, response.message);
        } else {
            GameRecordManager.ClearDelayedSpectatorSessionIfMatching(response.gamestate_id);
            NotificationManager.Instance.ShowTip("观战", false, response.message);
        }
    }

    private void HandleSpectatorRemoveResult(Response response) {
        Debug.Log($"观战移除: {response.message}");
        // 客户端退出时已 StopSpectating；迟到的上一场 remove 回包不得踢掉当前观战
        if (GameRecordManager.Instance != null && GameRecordManager.Instance.IsSpectating) return;
        GameRecordManager.ClearDelayedSpectatorSession();
    }

    /// <summary>message_info.title 必须为当前延时观战的 gamestate_id。</summary>
    private static bool AcceptDelayedSpectatorPayload(Response response) {
        // 会话 id 为 static：冷启动 GamePanel 未激活时 Instance 可能仍为 null
        return GameRecordManager.IsCurrentDelayedSpectator(response.message_info?.title);
    }

    /// <summary>
    /// 是否应拒绝延时观战 record_init：不含「已发出 add_spectator、等待 record_init」的待加入状态。
    /// </summary>
    private static bool BlocksIncomingDelayedSpectatorSession() {
        if (LobbyStateGuard.IsInMatchQueue) return true;
        var gsm = NormalGameStateManager.Instance;
        if (gsm != null && (gsm.IsGameActive || gsm.IsRealtimeSpectator)) return true;
        var grm = GameRecordManager.Instance;
        if (grm != null && grm.IsSpectating) return true;
        return false;
    }

    // 发送发布版版本号与发行版声明
    public async void SendReleaseVersion(){
        var ws = websocket;
        try {
            var request = new SendReleaseVersionRequest {
                type = "send_release_version",
                release_version = ConfigManager.releaseVersion,
#if UNITY_ANDROID && !UNITY_EDITOR
                // Android HybridCLR framework revision is unrelated to an iOS player.
                base_version = ConfigManager.base_version,
#endif
                version_declaration = ConfigManager.versionDeclaration
            };
            Debug.Log($"发送发布版本号: {request.release_version}, 发行版声明: {request.version_declaration}");
            await ws.SendText(JsonConvert.SerializeObject(request));
            if (ws != websocket || ws.State != WebSocketState.Open) return;
            // Native transports can report Open before invoking OnOpen. Login must follow the version frame.
            versionedSocket = ws;
            ExecuteOnMainThread(() => {
                if (ws == websocket && IsReadyForLogin && IsOnLoginPage())
                    LoginPanel.Instance?.ShowConnectedState();
            });
            if (_disconnectDialogState == DisconnectDialogState.Start) {
                _disconnectDialogState = DisconnectDialogState.Connected;
            }
            // Public catalog also supports shared replay viewers without a login.
            await ws.SendText("{\"type\":\"title/catalog\"}");
            await ws.SendText("{\"type\":\"inventory/catalog\"}");
        }
        catch (Exception e)
        {
            Debug.LogError($"发送版本号失败: {e.Message}");
            NotificationManager.Instance.ShowTip("send_release_version",false,"发送版本号失败,请检查网络连接");
        }
    }

    // 4.以下是所有定义的消息发送类型 客户端所有消息发送都通过以下列表
    // 4.1 登录方法 login 从LoginPanel发送
    public async void Login(string username, string password, bool is_tourist = false, string loginType = "username"){
        try {
            if (!IsReadyForLogin) {
                NotificationManager.Instance.ShowTip("登录", false, "尚未连接至OMU服务器");
                LoginPanel.Instance.ResetLoginButton();
                return;
            }
            // 仅在内存记录本次会话凭证供 AutoReconnect 使用（不写磁盘，登出/被顶号时清空）
            _sessionLoginPassword = is_tourist ? null : password;
            // 如果网络连接成功，则发送登录消息
            var request = new LoginRequest {
                type = "login",
                login_type = loginType,
                username = is_tourist ? null : username,  // 游客登录时username为null
                password = is_tourist ? null : password,  // 游客登录时password为null
                is_tourist = is_tourist
            };
            Debug.Log($"发送登录请求: login_type={loginType}, is_tourist={is_tourist}");
            await websocket.SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"登录发送错误: {e.Message}");
            NotificationManager.Instance.ShowTip("登录", false, "尚未连接至OMU服务器");
            LoginPanel.Instance.ResetLoginButton();
        }
    }

    public async void Register(string email, string username, string password, string confirmPassword) {
        try {
            if (!IsWebSocketOpen) {
                NotificationManager.Instance.ShowTip("注册", false, "尚未连接至OMU服务器");
                LoginPanel.Instance.ResetLoginButton();
                return;
            }
            await websocket.SendText(JsonConvert.SerializeObject(new {
                type = "register", email, username, password, confirm_password = confirmPassword
            }));
        } catch (Exception e) {
            Debug.LogError($"注册发送错误: {e.Message}");
            NotificationManager.Instance.ShowTip("注册", false, "注册请求发送失败，请重试");
            LoginPanel.Instance.ResetLoginButton();
        }
    }

    // 房间相关方法已移至 RoomNetworkManager
    // 游戏状态相关方法已移至 GameStateNetworkManager

    // 4.11 游客登录方法 TouristLogin 从LoginPanel发送
    public void TouristLogin() {
        try {
            if (websocket.State != WebSocketState.Open) {
                NotificationManager.Instance.ShowTip("登录", false, "尚未连接至OMU服务器");
                return;
            }
            // 游客登录 不传递用户名和密码
            Login("", "", is_tourist: true);
        }
        catch (Exception)
        {
            NotificationManager.Instance.ShowTip("登录", false, "尚未连接至OMU服务器");
            LoginPanel.Instance.ResetLoginButton();
        }
    }

    // 4.12 获取服务器统计信息方法 GetServerStats
    public async void GetServerStats() {
        try {
            if (websocket.State != WebSocketState.Open) {
                return; // 连接未建立时不发送请求
            }
            var request = new GetServerStatsRequest
            {
                type = "get_server_stats"
            };
            await websocket.SendText(JsonConvert.SerializeObject(request));
        }
        catch (Exception e)
        {
            Debug.LogError($"获取服务器统计信息失败: {e.Message}");
        }
    }

    // 4.13 放弃重连方法 GiveUpReconnect
    public async void ReconnectResponse(bool reconnect) {
        try {
            if (websocket == null) return;
            var request = new ReconnectRequest {
                type = "reconnect_response",
                reconnect = reconnect
            };
            await websocket.SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"发送重连响应失败: {e.Message}");
        }
    }

    private async void OnApplicationQuit() {
        try {
            if (websocket != null && websocket.State == WebSocketState.Open)
                await websocket.Close();
        } catch (Exception e) {
            Debug.LogWarning($"退出时关闭 WebSocket 失败: {e.Message}");
        }
    }
    // 添加机器人方法已移至 RoomNetworkManager
}
