using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

/// <summary>Matches local calculations for Malaysia 84-tile hints and evaluates replay hands directly.</summary>
public sealed class MalaysiaHintsCache {
    private MalaysiaHints hints;
    private Action onLocalReady;
    public void Reset() { hints = null; onLocalReady = null; }
    public void Accept(MalaysiaHints value) { if (value?.source_hand_tiles != null) hints = value; }

    private bool TryRows(List<int> hand, List<string> melds, out int[] waits, out JObject details) {
        waits = null; details = null;
        if (hints?.local_request != null) {
            var local = LocalHintSnapshots.Read<JObject>(hints.local_request, onLocalReady);
            if (local == null) return false;
            var sourceHand = local["source_hand_tiles"]?.ToObject<int[]>();
            var sourceMelds = local["source_melds"]?.ToObject<string[]>();
            if (hand == null || !LocalHintSnapshots.SameMelds(sourceMelds, melds)) return false;
            if (LocalHintSnapshots.SameTiles(hand, sourceHand)) {
                waits = local["waiting_tiles"]?.ToObject<int[]>();
                details = local["waiting_details"] as JObject;
                return true;
            }
            if (LocalHintSnapshots.TryFindSingleCut(sourceHand, hand, out int cut)) {
                waits = local["waiting_by_discard"]?[cut.ToString()]?.ToObject<int[]>();
                details = local["waiting_details_by_discard"]?[cut.ToString()] as JObject;
                return waits != null;
            }
            return false;
        }
        return false;
    }

    private static JObject BuildReplayContext(List<int> flowers, int seat, IDictionary<string, object> config) {
        bool multipleMax = config != null && config.TryGetValue("multiple_max", out var v) && bool.TryParse(v?.ToString(), out bool b) && b;
        return new JObject {
            ["bonuses"] = new JArray(flowers ?? new List<int>()),
            ["seat"] = Math.Max(0, seat % 3),
            ["multiple_max"] = multipleMax,
        };
    }

    public HashSet<int> Waiting(TingpaiQuery q) {
        if (q?.Hand == null) return new HashSet<int>();
        if (q.RecordPlayerIndex.HasValue) {
            var ctx = BuildReplayContext(null, q.RecordPlayerIndex.Value, q.DetailedConfig);
            return new HashSet<int>(RegionalLocalCalculator.Waiting("malaysia", q.Hand, q.Melds ?? new List<string>(), ctx));
        }
        onLocalReady = q.OnReady;
        return TryRows(q.Hand, q.Melds, out var waits, out _)
            ? new HashSet<int>(waits ?? Array.Empty<int>())
            : new HashSet<int>();
    }

    public WaitTileHint Describe(WaitHintQuery q) {
        if (q?.HandWithWin == null) return WaitTileHint.None("未起和");
        if (q.Record == null) {
            var before = new List<int>(q.HandWithWin);
            if (before.Remove(q.HepaiTile) && TryRows(before, q.Melds, out var waits, out var details)
                && (waits ?? Array.Empty<int>()).Contains(q.HepaiTile)
                && details?[q.HepaiTile.ToString()] is JObject row) {
                return new WaitTileHint { Kind = (string)row["kind"], Label = (string)row["label"] };
            }
        }
        var ctx = BuildReplayContext(q.Record?.SelfHuapaiList ?? q.SelfFlowers, q.Record?.SelfPlayerIndex ?? q.SelfIndex, q.Record?.DetailedConfig ?? q.DetailedConfig);
        var computed = RegionalLocalCalculator.MalaysiaDescribe(q.HandWithWin, q.Melds ?? new List<string>(), ctx);
        return new WaitTileHint { Kind = (string)computed["kind"], Label = (string)computed["label"] };
    }
}
