using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

/// <summary>广东 MIL 本地提示：实战与牌谱均通过 local_request 在客户端异步计算，牌谱缺快照时直接走 GuangdongBaseHints。</summary>
internal static class GuangdongLocalTips {
    private static readonly Dictionary<int, JObject> localRequests = new Dictionary<int, JObject>();

    internal static void Clear(bool record = false) {
        foreach (int key in localRequests.Keys.Where(k => record ? k >= 0 : k < 0).ToArray()) {
            localRequests.Remove(key);
        }
        if (record) GuangdongBaseHints.Clear();
    }

    internal static void Accept(GuangdongTips tips, bool record = false, int seat = 0) {
        int source = record ? seat : -1;
        if (tips?.local_request != null) localRequests[source] = tips.local_request;
        else localRequests.Remove(source);
    }

    internal static HashSet<int> Waiting(TingpaiQuery query) {
        return Waiting(query, query.RecordPlayerIndex.HasValue, query.RecordPlayerIndex ?? 0);
    }

    internal static HashSet<int> Waiting(TingpaiQuery query, bool record, int seat = 0) {
        if (query.SubRule == GuangdongStandardHints.SubRule)
            return GuangdongStandardHints.Waiting(query.Hand, query.Melds);
        if (localRequests.TryGetValue(record ? seat : -1, out var request)) {
            return new HashSet<int>(
                LocalHintSnapshots.Rows(request, query.Hand, query.OnReady)?.Properties().Select(p => int.Parse(p.Name))
                ?? Enumerable.Empty<int>());
        }
        return record ? GuangdongBaseHints.Waiting(query.Hand, query.Melds) : new HashSet<int>();
    }

    internal static WaitTileHint Describe(WaitHintQuery query) {
        if (query.SubRule == GuangdongStandardHints.SubRule) {
            localRequests.TryGetValue(query.Record?.SelfPlayerIndex ?? -1, out var snapshot);
            JObject context = snapshot?["context"] as JObject;
            if (context == null && query.DetailedConfig != null) context = JObject.FromObject(query.DetailedConfig);
            return GuangdongStandardHints.Describe(query.HandWithWin, query.Melds, query.HepaiTile, context);
        }
        if (localRequests.TryGetValue(query.Record?.SelfPlayerIndex ?? -1, out var request)) {
            var before = new List<int>(query.HandWithWin ?? new List<int>());
            before.Remove(query.HepaiTile);
            var row = LocalHintSnapshots.Rows(request, before)?[query.HepaiTile.ToString()];
            return row == null ? null : new WaitTileHint { Kind = (string)row["kind"], Label = (string)row["label"] };
        }
        return query.Record != null ? GuangdongBaseHints.Describe(query) : null;
    }
}
