using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

public partial class NetworkManager {
    private const double TableSyncTimeoutSeconds = 8;
    // Sequence numbers belong to this connection's view of a table and span its rounds.
    private string tableGame, tableEpoch, syncId;
    private string finishedEpoch;
    private bool supportsTableSync;
    private long appliedSeq, advertisedSeq;
    private int syncAttempts;
    private int heldSeatActions;
    private bool heldActionsRequireSnapshot;
    private double syncDeadline, historicalUntil, lastHistoricalAction;
    private readonly SortedDictionary<long, Response> waiting = new SortedDictionary<long, Response>();
    internal bool AwaitingTableSync => syncId != null;
    public bool TableInputHeld => syncId != null || AutoReconnect.ExpectGameRestore || AutoReconnect.HoldTableQueue || DrainingHistory;
    private bool DrainingHistory {
        get {
            lock (messageQueue) {
                return messageQueue.Count > 0 && messageQueue.Peek().ReceivedAt <= historicalUntil;
            }
        }
    }

    private void ResetTableStream() {
        tableGame = tableEpoch = syncId = null;
        appliedSeq = advertisedSeq = 0;
        syncAttempts = 0;
        heldSeatActions = 0;
        heldActionsRequireSnapshot = false;
        historicalUntil = lastHistoricalAction = 0;
        waiting.Clear();
    }

    public void RequestKnownGame(string gid) {
        if (string.IsNullOrEmpty(gid)) return;
        if (!supportsTableSync) { SendTableRequest(gid, null, true); return; }
        if (syncId != null || !IsWebSocketOpen) return;
        tableGame = gid;
        BeginTableSync(true);
    }

    private void BeginTableSync(bool full) {
        if (syncId != null || tableGame == null || (!full && tableEpoch == null) || !IsWebSocketOpen) return;
        syncId = Guid.NewGuid().ToString("N");
        syncDeadline = MonotonicNow() + TableSyncTimeoutSeconds;
        syncAttempts++;
        SendTableRequest(tableGame, syncId, full);
    }

    private async void SendTableRequest(string gid, string id, bool full) {
        try {
            await websocket.SendText(JsonConvert.SerializeObject(new {
                type = "resync_gamestate", gamestate_id = gid, table_sync_id = id,
                table_epoch = full ? null : tableEpoch, table_seq = appliedSeq
            }));
        } catch (Exception ex) {
            Debug.LogWarning($"对局同步请求发送失败: {ex.Message}");
        }
    }

    private void CheckTableSyncTimeout() {
        if (AutoReconnect.HoldTableQueue) return;
        if (syncId == null && advertisedSeq > appliedSeq && !AutoReconnect.IsActive) {
            // A pong may overtake queued table events. Check the watermark only after dispatch.
            lock (messageQueue) {
                if (messageQueue.Count == 0 && GameSession.Current.IsGameActive) BeginTableSync(false);
            }
        }
        if (syncId == null || MonotonicNow() < syncDeadline) return;
        if (syncAttempts < 3 && IsWebSocketOpen) {
            syncId = null;
            BeginTableSync(true);
        } else {
            syncDeadline = double.PositiveInfinity;
            ForceShowDisconnectDialog();
        }
    }

    private bool ApplySeatPacket(Response response) {
        try {
            if (!GameStateNetworkManager.Instance.TryHandleGameStateMessage(response)) return false;
            if (response.game_end_info != null) RefreshWallet();
            AcceptRewardReceipt(response);
            return true;
        } catch (Exception error) {
            Debug.LogException(error);
            return false;
        }
    }

    private void RepairFromSnapshot() {
        if (syncId == null) BeginTableSync(true);
        else syncDeadline = 0;
    }

    private void RecoverMissingOpening(Response response) {
        string expected = PlayerSession.Current.GamestateId;
        if (tableEpoch != null || string.IsNullOrEmpty(response.gamestate_id)
            || response.table_epoch == finishedEpoch || GameSession.Current.IsRealtimeSpectator
            || (!string.IsNullOrEmpty(expected) && expected != response.gamestate_id)) return;
        tableGame = response.gamestate_id;
        tableEpoch = response.table_epoch;
        advertisedSeq = response.table_seq;
        BeginTableSync(true);
    }

    private bool ApplyNext(Response response) {
        if (response.table_seq != appliedSeq + 1 || response.table_epoch != tableEpoch) return false;
        if (!ApplySeatPacket(response)) {
            RepairFromSnapshot();
            return false;
        }
        appliedSeq = response.table_seq;
        waiting.Remove(appliedSeq);
        return true;
    }

    private bool HandleSeatStream(Response response) {
        if (response.type == "login") supportsTableSync = response.table_sync_version == 1;
        if (response.type == "table/sync_delta" || response.type == "table/sync_done") {
            if (syncId == null || response.table_sync_id != syncId || response.gamestate_id != tableGame) return true;
            bool delta = response.type == "table/sync_delta";
            if (response.table_epoch != tableEpoch || (!delta && !response.success)) {
                syncDeadline = 0;
                return true;
            }
            if (delta && response.table_events != null) {
                foreach (var raw in response.table_events) {
                    var item = ChangshaExchangeSixResponse.Decode(raw.ToString(Formatting.None));
                    if (item.gamestate_id != tableGame || item.table_epoch != tableEpoch) { syncDeadline = 0; return true; }
                    if (item.table_seq > appliedSeq) {
                        double wireTime = (response.received_monotonic ?? MonotonicNow())
                            - Math.Max(0, (double?)raw["table_age_ms"] ?? 0) / 1000.0;
                        if (waiting.TryGetValue(item.table_seq, out Response cached) && cached.received_monotonic.HasValue)
                            wireTime = Math.Min(wireTime, cached.received_monotonic.Value);
                        item.received_monotonic = wireTime;
                        waiting[item.table_seq] = item;
                    }
                }
            }
            bool previous = TableCatchupMode.IsFastForwarding;
            long pendingDelta = response.table_seq - appliedSeq;
            bool allowFastForward = pendingDelta > LocalCatchupReplayLimit;
            try {
                while (waiting.TryGetValue(appliedSeq + 1, out Response next)) {
                    TableCatchupMode.SetFastForwarding(allowFastForward && next.table_seq < response.table_seq);
                    if (!ApplyNext(next)) break;
                }
            } finally { TableCatchupMode.SetFastForwarding(previous); }
            if (appliedSeq < Math.Max(advertisedSeq, response.table_seq) || waiting.Count > 0) syncDeadline = 0;
            else {
                syncId = null;
                syncAttempts = 0;
                if (GameSession.Current.IsGameActive) AutoReconnect.OnGameRestored();
            }
            return true;
        }

        if (response.type == "gamestate/closed") {
            if (response.table_sync_id != null && response.table_sync_id != syncId) return true;
            if (response.gamestate_id == tableGame) ResetTableStream();
            return AutoReconnect.OnKnownGameClosed(response.gamestate_id);
        }

        if (response.table_seq <= 0 || string.IsNullOrEmpty(response.table_epoch)) return false;
        if (response.type == "pong") {
            if (response.gamestate_id == tableGame && response.table_epoch == tableEpoch)
                advertisedSeq = Math.Max(advertisedSeq, response.table_seq);
            else if (response.table_needs_baseline) RecoverMissingOpening(response);
            return false;
        }
        if (GameSession.Current.IsRealtimeSpectator) return false;
        if (response.table_epoch == finishedEpoch) return true;
        bool sameStream = tableGame == response.gamestate_id && tableEpoch == response.table_epoch;
        if (sameStream && response.table_seq <= appliedSeq) return true;
        bool snapshot = IsSnapshot(response.type);
        if (response.table_sync_id != null && response.table_sync_id != syncId) return true;
        if (syncId != null && tableEpoch == null && (response.gamestate_id != tableGame
            || response.table_sync_id != syncId)) return true;
        if (snapshot && (!sameStream || syncId == null || response.table_sync_id == syncId)) {
            if (!ApplySeatPacket(response)) {
                if (sameStream) RepairFromSnapshot();
                else RecoverMissingOpening(response);
                return true;
            }
            if (!sameStream && response.table_sync_id == null) ResetTableStream();
            tableGame = response.gamestate_id;
            tableEpoch = response.table_epoch;
            appliedSeq = response.table_seq;
            foreach (var seq in new List<long>(waiting.Keys))
                if (seq <= appliedSeq) waiting.Remove(seq);
            return true;
        }
        if (!sameStream) {
            // The opening snapshot can time out before the next seat event arrives.
            // Only an addressed event on an uninitialized stream may establish this recovery attempt.
            RecoverMissingOpening(response);
            return true;
        }
        if (response.type.EndsWith("/game_end", StringComparison.Ordinal)) {
            if (!ApplySeatPacket(response)) { RepairFromSnapshot(); return true; }
            finishedEpoch = tableEpoch;
            ResetTableStream();
            return true;
        }
        if (syncId == null && response.table_seq == appliedSeq + 1) ApplyNext(response);
        else {
            if (waiting.Count < 128 || waiting.ContainsKey(response.table_seq)) {
                waiting[response.table_seq] = response;
            } else {
                // The snapshot, or a contiguous replay through this watermark, must cover overflow.
                advertisedSeq = Math.Max(advertisedSeq, response.table_seq);
            }
            BeginTableSync(false);
        }
        return true;
    }
}
