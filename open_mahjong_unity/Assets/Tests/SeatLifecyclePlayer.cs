#if OM_SEAT_LIFECYCLE_QA
using System;
using System.Collections;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

// Compiled only into the loopback lifecycle test player.
public class SeatLifecyclePlayer : MonoBehaviour {
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void UseFixture() {
        ConfigManager.SetLocalServices(true);
        ConfigManager.gameUrl = "ws://127.0.0.1:18761/game";
        ConfigManager.chatUrl = "ws://127.0.0.1:18761/chat";
        ConfigManager.webUrl = ConfigManager.webApiUrl = "http://127.0.0.1:18762";
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Observe() => new GameObject("Seat lifecycle observer").AddComponent<SeatLifecyclePlayer>();

    Transform tracked;
    Vector3 start;
    float travel;
    double nextReport;
    bool loggedIn;
    IEnumerator Start() {
        Application.targetFrameRate = 30;
        while (NetworkManager.Instance == null || !NetworkManager.Instance.IsReadyForLogin) yield return null;
        NetworkManager.Instance.Login("Seat 1", "local-fixture-only");
        loggedIn = true;
    }
    void LateUpdate() {
        var net = NetworkManager.Instance;
        if (!loggedIn || net == null || !net.IsWebSocketOpen || !GameSession.Current.IsGameActive) return;
        var mirror = TableMirror.Current;
        var river = Game3DManager.Instance.GetPosPanel("left").discardsPosition;
        var tile = river.childCount == 0 ? null : river.GetChild(river.childCount - 1);
        if (tracked != tile) {
            tracked = tile;
            travel = 0;
            if (tile != null) start = tile.position;
        }
        if (tile != null) travel = Mathf.Max(travel, Vector3.Distance(start, tile.position));
        if (Time.realtimeSinceStartupAsDouble < nextReport) return;
        nextReport = Time.realtimeSinceStartupAsDouble + 0.25;
        var snapshot = new {
            type = "verify/report", platform = Application.platform.ToString(), gid = GameSession.Current.GamestateId,
            hand = mirror.SelfHandTiles.OrderBy(x => x).ToArray(),
            rivers = TableMirror.Seats.ToDictionary(x => x, x => mirror.Info(x).discard_tiles.ToArray()),
            meshes = TableMirror.Seats.ToDictionary(x => x, x => Game3DManager.Instance.GetPosPanel(x).discardsPosition.childCount),
            timer = GameCanvas.Instance.QaDecisionSeconds, tick = TurnClock.Current.LastAskActionTick,
            travel, held = net.TableInputHeld, seq = net.QaCursor, queue = net.QaQueuePeak,
            tickCount = Time.frameCount, active = AutoReconnect.IsActive
        };
        _ = net.GetWebSocket().SendText(JsonConvert.SerializeObject(snapshot));
    }
}

public partial class GameCanvas { internal int QaDecisionSeconds => IsCountdownRunning ? TotalRemainSeconds : -1; }
public partial class NetworkManager {
    internal long QaCursor => appliedSeq;
    internal int QaQueuePeak;
}
#endif
