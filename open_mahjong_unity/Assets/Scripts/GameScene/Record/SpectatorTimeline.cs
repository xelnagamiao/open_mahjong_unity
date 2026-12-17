using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

/// <summary>Times are in the server's released replay, never the device's wall clock.</summary>
internal sealed class SpectatorTimeline {
    // One 250 ms publish interval plus headroom for network jitter.
    internal const double BufferMs = 500;
    readonly Dictionary<int, long> starts = new();
    readonly Dictionary<int, List<long>> times = new();
    int announcedRound;
    long announcedStartMs;
    // Both views of a paired match observe the same release clock. Switching
    // tables must never re-anchor it to the last packet on the quieter table.
    internal sealed class Clock {
        double offset = double.NegativeInfinity;
        public double Target(double localMs) => localMs + offset;
        public void Observe(long releasedMs, double localMs) =>
            offset = Math.Max(offset, releasedMs - localMs - BufferMs);
    }
    readonly Clock clock;

    public SpectatorTimeline(JObject record, double localMs) : this(record, record, new Clock()) {
        Observe((long)record["released_at_ms"], localMs);
    }

    internal SpectatorTimeline(JObject record, JObject playback, Clock clock) {
        this.clock = clock;
        foreach (var pair in ((JObject)playback["round_starts_ms"]).Properties()) {
            int index = int.Parse(pair.Name);
            AddRound(index, (long)pair.Value, record["game_round"]["round_index_" + index]);
        }
        if (playback["round_timing"] is JObject timing) AnnounceNextRound(timing);
    }

    public double Target(double localMs) => clock.Target(localMs);
    // Use the least delayed sample. A stalled packet cannot rewind playback.
    public void Observe(long releasedMs, double localMs) =>
        clock.Observe(releasedMs, localMs);

    public void AddRound(int index, long start, JToken data) {
        starts[index] = start;
        times[index] = new List<long>();
        Append(index, data["action_ticks"] as JArray, data["action_times_ms"] as JArray);
    }

    public void Append(int index, JArray ticks, JArray stamps) {
        if (ticks == null || ticks.Count == 0) return;
        if (stamps == null || ticks.Count != stamps.Count)
            throw new FormatException("观战动作与时间戳数量不一致");
        List<long> dest = times[index];
        for (int i = 0; i < ticks.Count; i++) {
            if (!(ticks[i] is JArray tick)) continue;
            string action = (string)tick.First;
            if (action == "ask_hand" || action == "ask_other") continue;
            dest.Add((long)stamps[i]);
        }
    }

    public long Start(int index) => starts[index];
    // A timestamp can drive the countdown but must never make a hand seekable.
    public void AnnounceNextRound(JToken timing) {
        int next = (int)timing["round_index"] + 1;
        if (!starts.ContainsKey(next - 1) || starts.ContainsKey(next) || next < announcedRound) return;
        announcedRound = next;
        announcedStartMs = (long)timing["next_round_start_ms"];
    }

    public double NextStart(int current) {
        if (starts.TryGetValue(current + 1, out long actual)) return actual;
        return announcedRound == current + 1 ? announcedStartMs : double.PositiveInfinity;
    }

    public long At(int index, int node) => times[index][node];
    public int RoundAt(double target) {
        int current = 1;
        foreach (var pair in starts)
            if (pair.Key > current && pair.Value <= target) current = pair.Key;
        return current;
    }

    public int NodeAt(int round, double target) {
        var values = times[round];
        int node = 0;
        while (node < values.Count && values[node] <= target) node++;
        return node;
    }

    public static double Speed(double lagMs) => lagMs < 1000 ? 1 :
        lagMs < 3000 ? 1.15 : lagMs < 6000 ? 1.35 : lagMs < 10000 ? 1.6 : 2;
}
