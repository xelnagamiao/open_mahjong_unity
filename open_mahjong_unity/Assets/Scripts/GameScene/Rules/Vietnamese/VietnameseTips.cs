using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>越南 160 张客户端计分与起和提示，与服务端 game_calculation/vietnamese/rules.py 同口径。</summary>
public static class VietnameseTips {
    private static readonly int[] Orphans = { 11, 19, 21, 29, 31, 39, 41, 42, 43, 44, 45, 46, 47 };
    private static readonly HashSet<int> OrphanSet = new HashSet<int>(Orphans);
    private static readonly HashSet<int> JokerSet = new HashSet<int>(VietnameseShape.Jokers);
    private static readonly (char kind, int center, int[] tiles)[] AllGroups =
        VietnameseShape.Tiles.Select(t => ('k', t, new[] { t, t, t }))
        .Concat(VietnameseShape.Tiles.Where(t => t < 40 && t % 10 <= 7).Select(t => ('s', t + 1, new[] { t, t + 1, t + 2 })))
        .ToArray();

    private static bool BoolOption(IDictionary<string, object> config, string key, bool fallback) =>
        config != null && config.TryGetValue(key, out var v) && bool.TryParse(v?.ToString(), out bool b) ? b : fallback;

    private static int IntOption(IDictionary<string, object> config, string key, int fallback) =>
        config != null && config.TryGetValue(key, out var v) && int.TryParse(v?.ToString(), out int n) ? n : fallback;

    private static int[] MeldTiles(string code) {
        if (string.IsNullOrEmpty(code) || code.Length < 3 || !"skgG".Contains(code[0])
            || !int.TryParse(code.Substring(1), out int t) || !VietnameseShape.Tiles.Contains(t))
            return null;
        if (code[0] == 's') return t < 40 && t % 10 >= 2 && t % 10 <= 8 ? new[] { t - 1, t, t + 1 } : null;
        return Enumerable.Repeat(t, code[0] == 'k' ? 3 : 4).ToArray();
    }

    private static bool Use(int[] c, int[] faces, int at, Action onMatch) {
        if (at == faces.Length) { onMatch(); return true; }
        int face = faces[at];
        bool any = false;
        if (c[face] > 0) {
            c[face]--;
            if (Use(c, faces, at + 1, onMatch)) any = true;
            c[face]++;
        }
        foreach (int j in VietnameseShape.Jokers) {
            if (c[j] > 0 && VietnameseShape.Represents(j, face)) {
                c[j]--;
                if (Use(c, faces, at + 1, onMatch)) any = true;
                c[j]++;
            }
        }
        return any;
    }

    private static void EnumerateGroups(int[] c, int left, int minIdx, List<(char kind, int center)> acc,
        HashSet<string> seen, List<(char kind, int center)[]> results) {
        if (results.Count >= 64) return;
        if (left == 0) {
            for (int i = 0; i < c.Length; i++) if (c[i] != 0) return;
            var sorted = acc.OrderBy(g => g.kind).ThenBy(g => g.center).ToArray();
            string key = string.Join(",", sorted.Select(g => $"{g.kind}{g.center}"));
            if (seen.Add(key)) results.Add(sorted);
            return;
        }
        int anchor = 0;
        for (int i = 0; i < VietnameseShape.Tiles.Length; i++) {
            if (c[VietnameseShape.Tiles[i]] > 0) { anchor = VietnameseShape.Tiles[i]; break; }
        }
        int startIdx = anchor == 0 ? minIdx : 0;
        for (int idx = startIdx; idx < AllGroups.Length; idx++) {
            var g = AllGroups[idx];
            if (anchor > 0 && Array.IndexOf(g.tiles, anchor) < 0) continue;
            int before = anchor > 0 ? c[anchor] : 0;
            bool tried = false;
            Use(c, g.tiles, 0, () => {
                if (tried || results.Count >= 64) return;
                if (anchor > 0 && c[anchor] >= before) return;
                tried = true;
                acc.Add((g.kind, g.center));
                EnumerateGroups(c, left - 1, anchor == 0 ? idx : 0, acc, seen, results);
                acc.RemoveAt(acc.Count - 1);
            });
        }
    }

    private static List<(int pair, (char kind, int center)[] sets)> StandardShapes(IList<int> hand, int meldCount) {
        var result = new List<(int, (char, int)[])>();
        if (hand.Count != (4 - meldCount) * 3 + 2) return result;
        int[] c = new int[79];
        foreach (int t in hand) {
            if ((!VietnameseShape.Tiles.Contains(t) && !JokerSet.Contains(t)) || ++c[t] > (t < 50 ? 4 : 1))
                return result;
        }
        var acc = new List<(char, int)>(4 - meldCount);
        foreach (int pair in VietnameseShape.Tiles) {
            var seen = new HashSet<string>();
            var groupResults = new List<(char, int)[]>();
            bool matchedPair = false;
            Use(c, new[] { pair, pair }, 0, () => {
                if (matchedPair) return;
                matchedPair = true;
                EnumerateGroups(c, 4 - meldCount, 0, acc, seen, groupResults);
            });
            foreach (var sets in groupResults) result.Add((pair, sets));
        }
        return result;
    }

    private static bool FitsTargets(IList<int> hand, int[] targets) {
        if (hand.Count != targets.Length) return false;
        int[] c = new int[79];
        foreach (int t in hand) c[t]++;
        bool found = false;
        Use(c, targets, 0, () => found = true);
        return found;
    }

    private static Dictionary<string, int> BonusScore(IList<int> flowers, IList<int> handJokers, int seat, bool sameNumberBouquet, bool eightFlowers) {
        var pat = new Dictionary<string, int>();
        var flowerSet = new HashSet<int>(flowers ?? Array.Empty<int>());
        var scored = new HashSet<int>();
        foreach (int start in new[] { 51, 55, 59, 63 }) {
            if (Enumerable.Range(start, 4).All(flowerSet.Contains)) {
                pat[$"bouquet_{start}"] = 6;
                for (int k = 0; k < 4; k++) scored.Add(start + k);
            }
        }
        if (sameNumberBouquet) {
            for (int n = 0; n < 4; n++) {
                var group = new[] { 51 + n, 55 + n, 59 + n, 63 + n };
                if (group.All(flowerSet.Contains)) {
                    pat[$"number_bouquet_{n}"] = n == seat ? 12 : 6;
                    foreach (int t in group) scored.Add(t);
                }
            }
        }
        int seatCount = flowerSet.Where(t => !scored.Contains(t) && t >= 51 && t <= 66 && (t - 51) % 4 == seat).Count();
        if (seatCount > 0) pat["seat_flowers"] = seatCount;
        if (eightFlowers && flowerSet.Count >= 8) pat["eight_flowers"] = flowerSet.Count >= 10 ? 12 : 6;
        var jokers = new HashSet<int>(handJokers);
        if (new[] { 71, 72, 73, 74 }.All(jokers.Contains)) pat["blue_joker_set"] = 6;
        if (new[] { 75, 76, 77, 78 }.All(jokers.Contains)) pat["red_joker_set"] = 6;
        return pat;
    }

    private static Dictionary<string, int> Progressive(Dictionary<string, int> src) {
        var pat = new Dictionary<string, int>(src);
        if (pat.TryGetValue("single_wait", out int sw) && sw == 1
            && pat.TryGetValue("all_runs", out int ar) && ar == 1
            && pat.TryGetValue("fully_closed", out int fc) && fc == 1) {
            pat.Remove("single_wait"); pat.Remove("all_runs"); pat.Remove("fully_closed");
            pat["wait_runs_closed"] = 3;
        }
        var threes = pat.Where(kv => kv.Value == 3 && (kv.Key == "all_called" || kv.Key == "half_flush" || kv.Key == "all_sets" || kv.Key == "wait_runs_closed"))
            .Select(kv => kv.Key).ToList();
        bool big = pat.Any(kv => kv.Value >= 6 && kv.Key != "little_three_dragons" && kv.Key != "no_jokers_bonus" && kv.Key != "wait_closed_bonus");
        bool upgraded = false;
        if (big) {
            int exempt = pat.ContainsKey("big_three_dragons")
                && !pat.Any(kv => kv.Value >= 6 && kv.Key != "big_three_dragons" && kv.Key != "little_three_dragons" && kv.Key != "no_jokers_bonus" && kv.Key != "wait_closed_bonus")
                ? 1 : 0;
            for (int i = exempt; i < threes.Count; i++) { pat[threes[i]] = 6; upgraded = true; }
        } else if (threes.Count >= 3) {
            for (int i = 2; i < threes.Count; i++) { pat[threes[i]] = 6; upgraded = true; }
        }
        if (upgraded) pat.Remove("small_no_jokers_bonus");
        return pat;
    }

    public static int? Score(IList<int> hand, IList<string> melds, IList<int> flowers, int winningTile,
        bool selfDraw, int seat, int roundWind, IDictionary<string, object> config = null) {
        melds = melds ?? Array.Empty<string>();
        if (hand == null || !hand.Contains(winningTile) || melds.Count > 4 || hand.Count != (4 - melds.Count) * 3 + 2)
            return null;
        bool sevenPairs = BoolOption(config, "seven_pairs", false);
        bool sameNumberBouquet = BoolOption(config, "same_number_bouquet", false);
        bool eightFlowers = BoolOption(config, "eight_flowers", false);
        int orphansPhan = IntOption(config, "orphans_phan", 13);

        var exposedTiles = new List<int>();
        foreach (string code in melds) {
            var mt = MeldTiles(code);
            if (mt == null) return null;
            exposedTiles.AddRange(mt);
        }
        bool noJokers = !hand.Any(JokerSet.Contains);
        bool closed = melds.All(c => c[0] == 'G');
        var candidates = new List<Dictionary<string, int>>();

        var before = new List<int>(hand);
        before.Remove(winningTile);
        bool singleWait = false;
        if (selfDraw) {
            var waits = VietnameseShape.Waiting(new TingpaiQuery {
                Hand = before,
                Melds = melds as List<string> ?? new List<string>(melds),
                DetailedConfig = config as Dictionary<string, object>,
            });
            singleWait = waits.Count == 1;
        }

        foreach (var (pair, sets) in StandardShapes(hand, melds.Count)) {
            var allSets = sets.Concat(melds.Select(c => (c[0], int.Parse(c.Substring(1))))).ToArray();
            var faces = new List<int> { pair, pair };
            foreach (var (k, v) in allSets) {
                if (k == 's') { faces.Add(v - 1); faces.Add(v); faces.Add(v + 1); }
                else { int cnt = k == 'g' || k == 'G' ? 4 : 3; for (int i = 0; i < cnt; i++) faces.Add(v); }
            }
            var triplets = new HashSet<int>(allSets.Where(s => s.Item1 != 's').Select(s => s.Item2));
            int quads = allSets.Count(s => s.Item1 == 'g' || s.Item1 == 'G');
            int concealedQuads = allSets.Count(s => s.Item1 == 'G');
            bool allPungs = allSets.All(s => s.Item1 != 's');
            int dragonCount = triplets.Count(t => t >= 45 && t <= 47);
            int windCount = triplets.Count(t => t >= 41 && t <= 44);
            int suits = faces.Where(t => t < 40).Select(t => t / 10).Distinct().Count();
            bool honors = faces.Any(t => t >= 40);

            var pat = new Dictionary<string, int>();
            if (selfDraw && closed) pat["fully_closed"] = 1;
            if (selfDraw && singleWait) pat["single_wait"] = 1;
            if (allSets.All(s => s.Item1 == 's') && pair != 41 + seat && pair != roundWind && pair < 45) pat["all_runs"] = 1;
            if (triplets.Contains(41 + seat)) pat["seat_wind"] = 1;
            if (triplets.Contains(roundWind)) pat["round_wind"] = 1;
            if (dragonCount > 0) pat["dragon_sets"] = dragonCount;
            if (quads > 0) pat["quads"] = quads;
            if (!selfDraw && melds.Count == 4 && melds.All(c => c[0] != 'G')) pat["all_called"] = 3;
            if (suits == 1) pat[honors ? "half_flush" : "full_flush"] = honors ? 3 : 6;
            if (allPungs) pat["all_sets"] = 3;
            if (dragonCount == 2 && pair >= 45 && pair <= 47 && !triplets.Contains(pair)) pat["little_three_dragons"] = 6;
            if (faces.All(t => t >= 40 || t % 10 == 1 || t % 10 == 9)) {
                string name = suits == 0 ? "all_honors" : !honors ? "all_terminals" : "terminals_honors";
                pat[name] = name == "terminals_honors" ? 6 : 24;
                pat.Remove("all_sets");
            }
            if (dragonCount == 3) { pat["big_three_dragons"] = 9; pat.Remove("dragon_sets"); }
            if (selfDraw && closed && allPungs) { pat["four_closed_sets"] = 18; pat.Remove("all_sets"); }
            if (windCount == 3 && pair >= 41 && pair <= 44 && !triplets.Contains(pair)) {
                pat["little_four_winds"] = 24; pat.Remove("seat_wind"); pat.Remove("round_wind");
            }
            if (quads == 4) {
                pat[concealedQuads == 4 ? "four_closed_quads" : "four_quads"] = concealedQuads == 4 ? 30 : 24;
                pat.Remove("all_sets"); pat.Remove("quads"); pat.Remove("four_closed_sets");
            }
            if (windCount == 4) {
                pat["big_four_winds"] = 48;
                pat.Remove("all_sets"); pat.Remove("half_flush"); pat.Remove("seat_wind"); pat.Remove("round_wind");
            }
            if (closed && melds.Count == 0) {
                for (int s = 1; s <= 3; s++) {
                    var base13 = new[] { 1, 1, 1, 2, 3, 4, 5, 6, 7, 8, 9, 9, 9 }.Select(n => s * 10 + n).ToArray();
                    if (Enumerable.Range(1, 9).Any(n => FitsTargets(hand, base13.Concat(new[] { s * 10 + n }).ToArray()))) {
                        pat["nine_gates"] = 18; pat.Remove("full_flush"); break;
                    }
                }
            }
            candidates.Add(pat);
        }

        if (melds.Count == 0 && Orphans.Any(t => FitsTargets(hand, Orphans.Concat(new[] { t }).ToArray()))) {
            var pat = new Dictionary<string, int> { ["thirteen_orphans"] = orphansPhan, ["terminals_honors"] = 6 };
            if (selfDraw) pat["fully_closed"] = 1;
            candidates.Add(pat);
        }

        if (melds.Count == 0 && hand.Count == 14 && sevenPairs && selfDraw && VietnameseShape.IsComplete(hand, 0, true)) {
            var pat = new Dictionary<string, int> { ["seven_pairs"] = 6, ["fully_closed"] = 1 };
            var natural = hand.Where(t => !JokerSet.Contains(t)).ToArray();
            int suits = natural.Where(t => t < 40).Select(t => t / 10).Distinct().Count();
            bool honors = natural.Any(t => t >= 40);
            if (suits == 1) pat[honors ? "half_flush" : "full_flush"] = honors ? 3 : 6;
            if (natural.All(t => t >= 40 || t % 10 == 1 || t % 10 == 9)) {
                string name = suits == 0 ? "all_honors" : !honors ? "all_terminals" : "terminals_honors";
                pat[name] = name == "terminals_honors" ? 6 : 24;
            }
            if (singleWait) pat["single_wait"] = 1;
            candidates.Add(pat);
        }

        if (candidates.Count == 0) return null;

        var bonus = BonusScore(flowers, hand.Where(JokerSet.Contains).ToArray(), seat, sameNumberBouquet, eightFlowers);
        int bestPhan = -1;
        foreach (var raw in candidates) {
            var pat = new Dictionary<string, int>(raw);
            if (noJokers && pat.Any(kv => kv.Value >= 6)) pat["no_jokers_bonus"] = 6;
            else if (noJokers && pat.ContainsKey("all_sets")) pat["small_no_jokers_bonus"] = 1;
            if (pat.ContainsKey("single_wait") && pat.ContainsKey("fully_closed") && pat.Values.Any(v => v >= 12)) {
                pat.Remove("single_wait"); pat.Remove("fully_closed"); pat["wait_closed_bonus"] = 6;
            }
            pat = Progressive(pat);
            foreach (var kv in bonus) pat[kv.Key] = kv.Value;
            if (pat.Count == 0 && noJokers) pat["no_jokers_mosquito"] = 6;
            int total = pat.Values.Sum();
            if (total > bestPhan) bestPhan = total;
        }
        return bestPhan >= 0 ? bestPhan : (int?)null;
    }

    public static WaitTileHint Describe(WaitHintQuery q) {
        if (q?.HandWithWin == null) return WaitTileHint.None("未满足");
        var config = q.Record?.DetailedConfig ?? q.DetailedConfig;
        var flowers = q.Record?.SelfHuapaiList ?? q.SelfFlowers;
        int seat = Math.Max(0, (q.Record?.SelfPlayerIndex ?? q.SelfIndex) % 4);
        int round = Math.Max(1, q.Record?.CurrentRound ?? q.CurrentRound);
        int roundWind = 41 + ((round - 1) / 4) % 4;
        int? ron = Score(q.HandWithWin, q.Melds, flowers, q.HepaiTile, false, seat, roundWind, config);
        int? self = Score(q.HandWithWin, q.Melds, flowers, q.HepaiTile, true, seat, roundWind, config);
        if (ron.HasValue) {
            string ronText = VietnameseScoreText.Amount(ron.Value);
            string selfText = self.HasValue ? VietnameseScoreText.Amount(self.Value) : ronText;
            return WaitTileHint.Ron(self.HasValue && self.Value != ron.Value ? $"点和{ronText}\n自摸{selfText}" : ronText);
        }
        if (self.HasValue) return WaitTileHint.TsumoOnly($"仅自摸\n{VietnameseScoreText.Amount(self.Value)}");
        return WaitTileHint.None("未满足");
    }
}
