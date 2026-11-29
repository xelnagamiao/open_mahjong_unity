using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>菲律宾经典十六张客户端计分提示，与服务端 game_calculation/filipino/rules.py 同口径。</summary>
public static class FilipinoTips {
    private static bool BoolOption(IDictionary<string, object> config, string key, bool fallback) =>
        config != null && config.TryGetValue(key, out var v) && bool.TryParse(v?.ToString(), out bool b) ? b : fallback;

    private static int IntOption(IDictionary<string, object> config, string key, int fallback) =>
        config != null && config.TryGetValue(key, out var v) && int.TryParse(v?.ToString(), out int n) ? n : fallback;

    private static int[] MeldTiles(string code) {
        if (string.IsNullOrEmpty(code) || code.Length < 3 || !"skgG".Contains(code[0])
            || !int.TryParse(code.Substring(1), out int t) || t < 11 || t > 39 || t % 10 == 0)
            return null;
        if (code[0] == 's') return t % 10 >= 2 && t % 10 <= 8 ? new[] { t - 1, t, t + 1 } : null;
        return Enumerable.Repeat(t, code[0] == 'k' ? 3 : 4).ToArray();
    }

    public static int Score(IList<int> hand, IList<string> melds, IList<int> flowers, int winningTile,
        int discardCount = 99, IDictionary<string, object> config = null) {
        melds = melds ?? Array.Empty<string>();
        flowers = flowers ?? Array.Empty<int>();
        if (hand == null || !hand.Contains(winningTile) || melds.Count > 5 || hand.Count != 17 - 3 * melds.Count)
            return 0;

        int basePoints = Math.Max(1, IntOption(config, "base_points", 4));
        bool sevenPairs = BoolOption(config, "seven_pairs", true);
        bool pairQuadsAsTwo = BoolOption(config, "pair_quads_as_two", false);
        bool ambitions = BoolOption(config, "ambitions", true);

        var counts = new int[40];
        var physical = new int[40];
        var physicalList = new List<int>(22);
        for (int i = 0; i < hand.Count; i++) {
            int t = hand[i];
            if (t < 11 || t > 39 || t % 10 == 0 || ++physical[t] > 4) return 0;
            counts[t]++;
            physicalList.Add(t);
        }
        var exposed = new List<(char kind, int tile)>(melds.Count);
        for (int i = 0; i < melds.Count; i++) {
            var mt = MeldTiles(melds[i]);
            if (mt == null) return 0;
            foreach (int t in mt) {
                if (++physical[t] > 4) return 0;
                physicalList.Add(t);
            }
            exposed.Add((melds[i][0], int.Parse(melds[i].Substring(1))));
        }

        var previous = new List<int>(hand);
        previous.Remove(winningTile);
        var prevCounts = new int[40];
        for (int i = 0; i < previous.Count; i++) prevCounts[previous[i]]++;
        var waiting = FilipinoShape.Waiting(new TingpaiQuery {
            Hand = previous,
            Melds = melds as List<string> ?? new List<string>(melds),
            DetailedConfig = config as Dictionary<string, object> ?? (config != null ? new Dictionary<string, object>(config) : null),
        });

        bool noFlowers = flowers.Count == 0;
        bool menqing = !melds.Any(c => c[0] == 's' || c[0] == 'k' || c[0] == 'g');
        bool allExposed = melds.Count == 5 && melds.All(c => c[0] != 'G');
        bool pureSuit = physicalList.Select(t => t / 10).Distinct().Count() == 1;
        bool oneToNine = Enumerable.Range(1, 3).Any(s => Enumerable.Range(1, 9).All(r => physical[s * 10 + r] > 0));
        bool beforeFive = discardCount < 5;

        int ScoreCandidate(bool isSeven, int pair, IList<(char kind, int tile)> concealed) {
            int pts = basePoints;
            if (!ambitions) return pts;
            if (noFlowers) pts += 1;
            if (menqing) pts += 1;
            if (allExposed) pts += 1;
            if (isSeven) pts += 2;
            if (!isSeven) {
                bool allChows = exposed.All(g => g.kind == 's') && concealed.All(g => g.kind == 's');
                bool allPungs = exposed.All(g => g.kind != 's') && concealed.All(g => g.kind != 's');
                if (allChows) pts += 1;
                if (allPungs) pts += 1;
            }
            if (pureSuit) pts += 1;
            if (oneToNine) pts += 1;
            if (beforeFive) pts += 2;
            if (waiting.Count == 1) {
                pts += 1;
            } else if (!isSeven && concealed.Any(g => g.kind == 'k' && g.tile == winningTile) && prevCounts[pair] >= 2) {
                pts += 1;
            }
            return pts;
        }

        int best = 0;
        var decomps = StandardMahjongSolver.StandardDecompositions(hand as IReadOnlyList<int> ?? new List<int>(hand), allowHonors: false);
        for (int i = 0; i < decomps.Count; i++) {
            var d = decomps[i];
            var concealed = new List<(char kind, int tile)>(d.Melds.Length);
            for (int j = 0; j < d.Melds.Length; j++) {
                var u = d.Melds[j];
                concealed.Add((u.Kind == 1 ? 's' : 'k', u.TileId));
            }
            best = Math.Max(best, ScoreCandidate(false, d.PairTile, concealed));
        }

        if (sevenPairs && melds.Count <= 1) {
            bool IsPairs() {
                int sum = 0;
                for (int i = 0; i < FilipinoShape.Tiles.Length; i++) {
                    int n = counts[FilipinoShape.Tiles[i]];
                    if ((n & 1) != 0 || (!pairQuadsAsTwo && n > 2)) return false;
                    sum += n;
                }
                return sum == 14;
            }
            if (melds.Count == 1) {
                if (IsPairs()) best = Math.Max(best, ScoreCandidate(true, 0, Array.Empty<(char, int)>()));
            } else {
                for (int i = 0; i < FilipinoShape.Tiles.Length; i++) {
                    int t = FilipinoShape.Tiles[i];
                    if (counts[t] >= 3) {
                        counts[t] -= 3;
                        if (IsPairs()) best = Math.Max(best, ScoreCandidate(true, 0, new[] { ('k', t) }));
                        counts[t] += 3;
                    }
                    if (t % 10 <= 7 && counts[t] > 0 && counts[t + 1] > 0 && counts[t + 2] > 0) {
                        counts[t]--; counts[t + 1]--; counts[t + 2]--;
                        if (IsPairs()) best = Math.Max(best, ScoreCandidate(true, 0, new[] { ('s', t + 1) }));
                        counts[t]++; counts[t + 1]++; counts[t + 2]++;
                    }
                }
            }
        }
        return best;
    }

    public static WaitTileHint Describe(WaitHintQuery q) {
        if (q?.HandWithWin == null) return WaitTileHint.None("未满足");
        var config = q.Record?.DetailedConfig ?? q.DetailedConfig;
        var flowers = q.Record?.SelfHuapaiList ?? q.SelfFlowers;
        int discardCount = 99;
        if (q.Record?.PlayersByPosition != null) {
            discardCount = q.Record.PlayersByPosition.Values.Sum(p => p?.DiscardTiles?.Count ?? 0);
        } else if (TableMirror.Current?.PlayerToInfo != null) {
            discardCount = TableMirror.Current.PlayerToInfo.Values.Sum(p => p?.discard_tiles?.Count ?? 0);
            if (q.PendingCutTileId.HasValue) discardCount++;
        }
        int pts = Score(q.HandWithWin, q.Melds, flowers, q.HepaiTile, discardCount, config);
        if (pts <= 0) return WaitTileHint.None("未满足");
        int selfMult = IntOption(config, "self_draw_multiplier", 2);
        int selfPts = pts * (selfMult == 1 ? 1 : 2);
        return WaitTileHint.Ron(selfPts != pts ? $"点和{pts}点\n自摸{selfPts}点" : $"{pts}点");
    }
}
