#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NativeWebSocket;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Opt-in MainScene test. The loopback server drives the same Update and decoder used by normal games.
public class SeatStreamTableValidation : MonoBehaviour {
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static string Address {
        get {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "--seat-stream-ws");
            return i < 0 ? null : args[i + 1];
        }
    }
    public static void RunBatch() {
        if (Address == null || !new Uri(Address).IsLoopback) throw new ArgumentException("Expected loopback fixture");
        BackgroundResyncValidation.RunBatch();
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        EditorApplication.EnterPlaymode();
    }
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void StartFixture() {
        if (Address == null) return;
        NetworkManager.Instance.enabled = false;
        foreach (var chat in Resources.FindObjectsOfTypeAll<ChatManager>()) chat.enabled = false;
        new GameObject("SeatStreamTableValidation").AddComponent<SeatStreamTableValidation>();
    }

    NetworkManager network;
    WebSocket socket;
    MethodInfo pump;
    bool collectingBurst;
    int burstPackets;
    readonly List<string> checks = new List<string>();
    float deadline;
    void Check(bool ok, string label) {
        if (!ok) { Debug.LogError("[SeatTable] FAIL " + label); EditorApplication.Exit(2); throw new Exception(label); }
        checks.Add(label);
    }
    void Update() {
        if (collectingBurst) {
            socket.DispatchMessageQueue();
            if (burstPackets >= 28) collectingBurst = false;
        } else if (pump != null) pump.Invoke(network, null);
        if (deadline > 0 && Time.realtimeSinceStartup > deadline) {
            deadline = 0; Debug.LogError("[SeatTable] timeout after " + string.Join(", ", checks)); EditorApplication.Exit(3);
        }
    }
    long Cursor => (long)typeof(NetworkManager).GetField("appliedSeq", Private).GetValue(network);
    Transform River(string seat) => Game3DManager.Instance.GetPosPanel(seat).discardsPosition;

    IEnumerator Start() {
        deadline = Time.realtimeSinceStartup + 80;
        yield return null;
        network = NetworkManager.Instance;
        // The test needs only a seat identity. SetUserInfo would also authenticate the chat client.
        typeof(UserDataManager).GetProperty(nameof(UserDataManager.UserId)).SetValue(UserDataManager.Instance, 102);
        typeof(UserDataManager).GetProperty(nameof(UserDataManager.Username)).SetValue(UserDataManager.Instance, "Seat 1");
        socket = new WebSocket(Address);
        typeof(NetworkManager).GetField("websocket", Private).SetValue(network,socket);
        var enqueue = typeof(NetworkManager).GetMethod("EnqueueIncomingMessage",Private);
        socket.OnMessage += bytes => {
            string json = System.Text.Encoding.UTF8.GetString(bytes);
            enqueue.Invoke(network, new object[] { json });
            if (collectingBurst && ChangshaExchangeSixResponse.ReadMessageType(json).StartsWith("gamestate/"))
                burstPackets++;
        };
        pump = typeof(NetworkManager).GetMethod("Update", Private);
        var handlePong = typeof(NetworkManager).GetMethod("HandlePong", Private);
        long timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        typeof(NetworkManager).GetField("probeTimestamp", Private).SetValue(network, timestamp);
        handlePong.Invoke(network, new object[] { new Response { client_ts = timestamp - 5000 } });
        Check(!network.ProbePongReceived, "stale pong cannot confirm current probe");
        handlePong.Invoke(network, new object[] { new Response { client_ts = timestamp } });
        Check(network.ProbePongReceived, "matching pong confirms current probe");
        network.ResetProbePongFlag();
        _ = socket.Connect();
        while (socket.State != WebSocketState.Open) yield return null;
        _ = socket.SendText("{\"type\":\"verify/start\"}");
        while (Cursor < 4 || Game3DManager.Instance.HasPendingRecordTableAnimations) yield return null;
        Check(GameSession.Current.IsGameActive,"authoritative snapshot entered game");
        collectingBurst = true;
        _ = socket.SendText("{\"type\":\"verify/burst\"}");
        var river = River("left");
        while (river.childCount == 0) yield return null;
        var tile = river.GetChild(0);
        var start = tile.position;
        float travel = 0;
        for (int i = 0; i < 100 && (i < 3 || Game3DManager.Instance.HasPendingRecordTableAnimations); i++) {
            yield return null;
            travel = Mathf.Max(travel,Vector3.Distance(start,tile.position));
        }
        Check(travel > .001f && Cursor == 6 && river.childCount == 1,"tsumogiri moves across frames and duplicate is ignored");
        Check(burstPackets == 28, "25 polls, cut, draw and duplicate were queued together");
        _ = socket.SendText("{\"type\":\"verify/gap\"}");
        while (Cursor < 8 || network.TableInputHeld || River("self").childCount == 0) yield return null;
        Check(River("self").childCount == 1 && river.childCount == 1,"missing event recovered once");
        typeof(NetworkManager).GetMethod("BeginTableSync",Private).Invoke(network,new object[]{true});
        Check(network.TableInputHeld,"input held while restoring");
        while (network.TableInputHeld || Cursor < 9) yield return null;
        Check(river.childCount == 0 && River("self").childCount == 0,"snapshot and completion restored the authoritative river");
        typeof(NetworkManager).GetMethod("ResetTableStream", Private).Invoke(network, null);
        _ = socket.SendText("{\"type\":\"verify/missing-opening\"}");
        while (Cursor != 2 || network.TableInputHeld) yield return null;
        Check(GameSession.Current.IsGameActive, "lost opening snapshot recovered from heartbeat");
        typeof(NetworkManager).GetMethod("ResetTableStream", Private).Invoke(network, null);
        typeof(NetworkManager).GetField("supportsTableSync", Private).SetValue(network, true);
        network.RequestKnownGame(GameSession.Current.GamestateId);
        Check(network.TableInputHeld, "known game input held before receiving new baseline");
        while (Cursor != 3 || network.TableInputHeld) yield return null;
        Check(river.childCount == 0, "known game recovery acknowledged on fresh cursor");
        while (Game3DManager.Instance.HasPendingRecordTableAnimations) yield return null;
        GameSceneTeardown.ResetToIdle();
        pump = null;
        var closing = socket.Close();
        while (!closing.IsCompleted) yield return null;
        yield return null;
        yield return null;
        Debug.Log("[SeatTable] PASS " + string.Join(", ", checks));
        EditorApplication.Exit(0);
    }
}
#endif
