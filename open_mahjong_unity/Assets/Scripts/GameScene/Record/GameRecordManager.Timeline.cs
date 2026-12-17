using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

public partial class GameRecordManager {
    SpectatorTimeline timeline;
    GameRecord finalSpectatorRecord;
    PlayerRecordInfo[] finalSpectatorPlayers;
    long finalSpectatorAt;
    double lastSpectatorStepMs, minimumHoldUntilMs;
    string transitionLabel;

    static double SpectatorNowMs => Time.realtimeSinceStartupAsDouble * 1000;
    bool TimedStream => timeline != null;
    bool FinalStreamReady => MatchSession?.FinalStreamsApplied ?? (finalSpectatorRecord != null);
    long FinalReleaseMs => MatchSession?.FinalReleaseMs ?? finalSpectatorAt;
    internal bool IsTimedSpectatorLive => TimedStream && IsSpectating && IsLiveSpectatorMode;

    void ResetSpectatorTiming() {
        lastSpectatorStepMs = minimumHoldUntilMs = 0;
        transitionLabel = null;
    }

    // The last delta precedes this envelope. Keep playing the released stream,
    // including private-rule redactions, until the displayed cursor reaches EOF.
    public void CompleteSpectatorStream(string json) {
        if (!IsSpectating || MatchSession != null) return;
        var root = JObject.Parse(json);
        var final = new GameRecord();
        ReplayFrameLoader.Finish(GameRecordJsonDecoder.DecodeRounds(root, final));
        finalSpectatorAt = (long)root["final_at_ms"];
        finalSpectatorPlayers = ExtractPlayerArray(root);
        finalSpectatorRecord = final;
    }

    void FinishSpectatorStream() {
        if (MatchSession != null) {
            autoPlayCoroutine = null;
            FinishMatchSpectator(true);
            return;
        }
        var final = finalSpectatorRecord;
        finalSpectatorRecord = null;
        timeline = null;
        IsSpectating = false;
        IsLiveSpectatorMode = false;
        autoPlayCoroutine = null;
        ShowSpectatorModePanel(false);
        // Use the complete (unredacted) record for review. Keep the chosen seat.
        int last = final.gameRound.rounds.Count;
        int node = final.gameRound.rounds[last].actionTicks.Count;
        ReplayFrameLoader.Finish(LoadRecordAt(final, finalSpectatorPlayers, null, last,
            selectedPlayerOriginalIndex, node));
        UpdateModeUIVisibility();
        if (final.matchResult != null) ShowRecordMatchResult();
        else GameHost.Current.ShowTip("观战", true, "游戏对局结束，已获取全部对局记录");
    }

    // No timer owns a pending tick. Seeking, changing modes and incoming packets
    // all take effect on the next frame, even during a long thinking pause.
    void PlayTimedSpectatorFrame() {
        if (!gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out var round)
            || _recordHuPresentationActive
            || GameCanvas.Instance.IsTableExchangeAnimating) return;
        double now = SpectatorNowMs;
        double target = timeline.Target(now);
        if (currentNode < 0) {
            // Synthetic opening frames have no network ticks of their own.
            if (target >= timeline.Start(currentRoundIndex)) GotoAction(0);
            return;
        }
        var ticks = round.actionTicks;
        if (currentNode >= ticks.Count) {
            if (FinalStreamReady && AtMatchEnd && target >= FinalReleaseMs && now >= minimumHoldUntilMs)
                FinishSpectatorStream();
            else if (SpectatorCurrentRoundEndedWithEndTick() && gameRecord.gameRound.rounds.ContainsKey(currentRoundIndex + 1)
                    && target >= timeline.Start(currentRoundIndex + 1)) {
                ResetSpectatorTiming();
                GotoSelectRound(currentRoundIndex + 1, false);
            }
            return;
        }

        long stamp = timeline.At(currentRoundIndex, currentNode);
        var tick = ticks[currentNode];
        bool nextWinner = ShouldHoldPreviousHuResult(GetTickAction(ticks, currentNode));
        if (target < stamp && !nextWinner) return;
        if (IsRecordSilentTick(tick)) {
            ApplyRecordSilentTick(tick);
            RecordReplay.AnnounceAfterSilentAction?.Invoke(tick);
            currentNode++;
            return;
        }

        string action = tick[0];
        // Independent seats may overlap. The replay guard still serializes
        // same-seat changes, meld claims, flower replacement and table reveals.
        if (!CanAnimateNextRecordStep()) return;
        bool end = action == "end";
        if (end || nextWinner) {
            bool nextRound = gameRecord.gameRound.rounds.ContainsKey(currentRoundIndex + 1);
            bool final = end && !nextRound && FinalStreamReady;
            double due = nextWinner ? stamp : final ? FinalReleaseMs : timeline.NextStart(currentRoundIndex);
            var panel = EndResultPanel.Instance;
            var classical = EndShuheWeiPanel.Instance;
            if (classical != null && classical.IsAwaitingRecordResultConfirm && classical.SpectatorReadyAt > 0) {
                if (double.IsInfinity(classical.SpectatorReadyAt)) return;
                minimumHoldUntilMs = Math.Max(minimumHoldUntilMs, classical.SpectatorReadyAt * 1000 + 2000);
            }
            if (panel != null && panel.IsAwaitingRecordResultConfirm && panel.SpectatorResultReadyAt > 0) {
                if (double.IsInfinity(panel.SpectatorResultReadyAt)) return;
                minimumHoldUntilMs = Math.Max(minimumHoldUntilMs, panel.SpectatorResultReadyAt * 1000 + 2000);
            }
            double remaining = Math.Max(due - target, minimumHoldUntilMs - now);
            // A late header must not clear the result or leave a frozen zero.
            if (remaining <= 0 && end && !nextRound && !final) remaining = double.PositiveInfinity;
            if (remaining <= 2000 && panel != null && panel.IsSichuanBoardVisible)
                panel.CompleteSpectatorBoard();
            if (remaining > 0) {
                ShowTransition(nextWinner ? "下一位" : final ? "结算" : "下一局", remaining);
                return;
            }
            ResetSpectatorTiming();
            UpdateSpectatorModeText();
            if (final) {
                currentNode++;
                FinishSpectatorStream();
                return;
            }
        } else {
            if (now < minimumHoldUntilMs) return;
            double lag = target - stamp;
            // Only collapse a long backlog inside one hand. Never seek over a win or draw.
            if (lag >= 20000 && IsContinuingPlayTickAction(action)) {
                int stop = currentNode;
                while (stop < ticks.Count && IsContinuingPlayTickAction(GetTickAction(ticks, stop))
                        && timeline.At(currentRoundIndex, stop) < target - 500) stop++;
                if (stop - currentNode >= 6) {
                    GotoAction(stop);
                    ResetSpectatorTiming();
                    return;
                }
            }
            if (lag > 250 && currentNode > 0 && lastSpectatorStepMs > 0) {
                long gap = stamp - timeline.At(currentRoundIndex, currentNode - 1);
                double spacing = Math.Min(Math.Max(0L, gap), 180) / SpectatorTimeline.Speed(lag);
                if (now - lastSpectatorStepMs < spacing) return;
            }
        }

        SpectatorNextAction();
        lastSpectatorStepMs = now;
        if (MatchSession != null && (action == "liuju" || action == "blood") && tick.Count > 1
            && tick[1] != "board_summary") {
            // Xueliu shows each payment separately. Blood battle groups all
            // transfers into the board panel after the hand reveal.
            if (IsXueliuRecord() && tick[1] == "chajiao")
                minimumHoldUntilMs = now + 1000 * RoundEndTiming.GetSichuanChajiaoPanelDuration(false);
            else if (tick[1] == "reveal_hu")
                minimumHoldUntilMs = now + 1000 * RoundEndTiming.RoundEndHandRevealSeconds;
            return;
        }
        if (action == "liuju" || action == "jiuzhongjiupai" || action == "ryuukyoku"
            || (action == "hu_riichi" && EndLiujuPanel.Instance.gameObject.activeSelf))
            minimumHoldUntilMs = now + 1000 * (RoundEndTiming.RoundEndPresentationFadeSeconds + 2);
        else if (action == "blood" || action == "gr" || action == "shuhewei")
            minimumHoldUntilMs = now + (action == "gr" ? 1800 : 2000);
        if ((action == "blood" || action == "liuju") && tick.Count > 1 && tick[1] == "settle_hu")
            minimumHoldUntilMs = now + 1000 * RoundEndTiming.GetSichuanSettleHuPanelDuration(
                ParseHuFanList(tick, 5)?.Length ?? 0, false);
    }

    void ShowTransition(string key, double remainingMs) {
        string caption = double.IsInfinity(remainingMs) ? PlatformText.Get(WaitingForPartner() ? "等待另一桌结算" : "等待中")
            : PlatformText.Get(key) + " (" + Math.Ceiling(remainingMs / 1000) + ")";
        if (transitionLabel == caption) return;
        transitionLabel = caption;
        EndResultPanel.Instance?.ShowSpectatorTransition(caption);
        EndShuheWeiPanel.Instance?.ShowSpectatorTransition(caption);
        if (spectatorModeText) TableText.Set(spectatorModeText, caption);
    }

    bool WaitingForPartner() {
        if (MatchSession == null || (bool?)MatchSession.Manifest?["sync_mode"] != true) return false;
        var other = MatchSession.Table(MatchSession.ActiveTable == "open" ? "closed" : "open");
        var round = other?["payload"]?["game_round"]?["round_index_" + currentRoundIndex];
        if (round == null) return false;
        return (string)round["action_ticks"]?.Last?.First != "end"
            || (long?)round["action_times_ms"]?.Last > timeline.Target(SpectatorNowMs);
    }
}
