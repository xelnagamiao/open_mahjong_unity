using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

internal static class GuangdongStandardHints {
    internal const string SubRule = "guangdong/standard";
    internal const string Edition = "guangdong-standard";
    internal const string DisplayName = "广东麻将（标准）";
    internal static Dictionary<string, object> Detail(int horses = 0, int multiplier = 1,
                                                       bool chicken = false, bool chow = true, bool disableDiscardWin = false) =>
        new Dictionary<string, object> {
            ["edition"] = Edition, ["horse_count"] = horses, ["discard_multiplier"] = multiplier,
            ["allow_chicken_discard"] = chicken, ["allow_chow"] = chow,
            [TuidaoRuleBootstrap.DisableDiscardWinKey] = disableDiscardWin,
        };
    private static readonly int[] Tiles = Enumerable.Range(1, 3)
        .SelectMany(suit => Enumerable.Range(1, 9).Select(rank => suit * 10 + rank))
        .Concat(Enumerable.Range(41, 7)).ToArray();
    private static readonly HashSet<int> TileSet = new HashSet<int>(Tiles);
    private static readonly HashSet<int> Orphans = new HashSet<int>(Tiles.Where(t => t >= 40 || t % 10 == 1 || t % 10 == 9));
    private static readonly int[] Winds = { 41, 42, 43, 44 };
    private static readonly int[] Dragons = { 45, 46, 47 };

    private static readonly (string Key, int Points)[] Values = {
        ("big_four_winds", 128), ("pure_terminals", 128), ("nine_gates", 128), ("four_kongs", 128),
        ("triple_luxury_pairs", 128), ("thirteen_orphans", 64), ("big_three_dragons", 64),
        ("little_four_winds", 64), ("all_honors", 64), ("four_concealed", 64),
        ("double_luxury_pairs", 64), ("heavenly", 64), ("earthly", 64), ("mixed_terminals", 32),
        ("three_kongs", 32), ("luxury_pairs", 32), ("full_flush", 24), ("little_three_dragons", 24),
        ("three_concealed", 16), ("seven_pairs", 16), ("all_pungs", 8), ("half_flush", 8),
        ("pure_straight", 8), ("single_wait", 8), ("kong_flower", 8), ("rob_kong", 8),
        ("last_tile", 8), ("last_discard", 8), ("concealed", 4), ("chicken", 2),
    };

    internal readonly struct Context {
        internal readonly bool SelfDraw, RobKong, LastTile, KongFlower, Heavenly, Earthly, AllowChickenDiscard;
        internal Context(bool selfDraw = false, bool robKong = false, bool lastTile = false, bool kongFlower = false,
                         bool heavenly = false, bool earthly = false, bool allowChickenDiscard = false) {
            SelfDraw = selfDraw;
            RobKong = robKong;
            LastTile = lastTile;
            KongFlower = kongFlower;
            Heavenly = heavenly;
            Earthly = earthly;
            AllowChickenDiscard = allowChickenDiscard;
        }
    }

    internal sealed class Result {
        internal readonly int Points;
        internal readonly string[] Fans;
        internal readonly bool Legal;
        internal Result(HashSet<string> found, bool legal) {
            var rows = Values.Where(value => found.Contains(value.Key)).ToArray();
            Fans = rows.Select(row => row.Key).ToArray();
            Points = rows.Sum(row => row.Points);
            Legal = legal;
        }
    }

    private sealed class Meld {
        internal int Tile;
        internal char Kind;
        internal IEnumerable<int> Tiles => Kind == 's' ? new[] { Tile - 1, Tile, Tile + 1 }
            : Enumerable.Repeat(Tile, Kind == 'g' || Kind == 'G' ? 4 : 3);
    }

    private static bool Prepare(IList<int> hand, IList<string> melds, int count, out List<Meld> calls, out int[] stock) {
        calls = new List<Meld>(4);
        stock = new int[48];
        if (hand == null || hand.Count + 3 * (melds?.Count ?? 0) != count || melds?.Count > 4) return false;
        foreach (int tile in hand) if (!TileSet.Contains(tile) || ++stock[tile] > 4) return false;
        foreach (string code in melds ?? Array.Empty<string>()) {
            if (code == null || code.Length != 3 || !"skgG".Contains(code[0])
                || !int.TryParse(code.Substring(1), out int tile) || !TileSet.Contains(tile)
                || code[0] == 's' && (tile >= 40 || tile % 10 < 2 || tile % 10 > 8)) return false;
            var call = new Meld { Tile = tile, Kind = code[0] };
            foreach (int physical in call.Tiles) if (++stock[physical] > 4) return false;
            calls.Add(call);
        }
        return true;
    }

    internal static Result Score(List<int> hand, List<string> melds, int win, Context context = default) {
        if (!Prepare(hand, melds, 14, out var calls, out var stock) || !hand.Contains(win)) return null;
        var physical = Tiles.Where(tile => stock[tile] != 0).ToArray();
        int suits = physical.Where(tile => tile < 40).Select(tile => tile / 10).Distinct().Count();
        bool honors = physical.Any(tile => tile >= 40);
        var common = new HashSet<string>();
        if (suits == 0) common.Add("all_honors");
        if (suits == 1) common.Add(honors ? "half_flush" : "full_flush");
        if (suits != 0 && physical.All(Orphans.Contains))
            common.Add(honors ? "mixed_terminals" : "pure_terminals");
        bool nineGates = calls.Count == 0 && common.Contains("full_flush")
            && Enumerable.Range(1, 9).All(rank => stock[physical[0] / 10 * 10 + rank] >= (rank == 1 || rank == 9 ? 3 : 1));

        Result best = null;
        void Consider(HashSet<string> found) {
            if (context.Heavenly) found.Add("heavenly");
            if (context.Earthly) found.Add("earthly");
            bool legal = found.Count > 0 || context.SelfDraw || context.RobKong || context.LastTile || context.AllowChickenDiscard;
            if (context.KongFlower) found.Add("kong_flower");
            if (context.RobKong) found.Add("rob_kong");
            else if (context.LastTile) found.Add(context.SelfDraw ? "last_tile" : "last_discard");
            if (found.Count == 0) found.Add("chicken");
            var candidate = new Result(found, legal);
            if (best == null || legal && !best.Legal || legal == best.Legal && candidate.Points > best.Points)
                best = candidate;
        }

        if (calls.Count == 0) {
            if (physical.Length == 13 && physical.All(Orphans.Contains))
                Consider(new HashSet<string> { "thirteen_orphans" });
            if (physical.All(t => stock[t] % 2 == 0)) {
                string[] pairs = { "seven_pairs", "luxury_pairs", "double_luxury_pairs", "triple_luxury_pairs" };
                Consider(new HashSet<string>(common) { pairs[physical.Count(t => stock[t] == 4)] });
            }
        }

        foreach (var shape in StandardMahjongSolver.StandardDecompositions(hand, allowHonors: true)) {
            var fans = new HashSet<string>(common);
            var pungs = new HashSet<int>(calls.Where(m => m.Kind != 's').Select(m => m.Tile));
            var sequences = new HashSet<int>(calls.Where(m => m.Kind == 's').Select(m => m.Tile));
            int concealed = calls.Count(m => m.Kind == 'G');
            bool winInPung = false, winElsewhere = shape.PairTile == win;
            foreach (var meld in shape.Melds) {
                if (meld.Kind == 1) {
                    sequences.Add(meld.TileId);
                    winElsewhere |= meld.TileId / 10 == win / 10 && Math.Abs(meld.TileId - win) <= 1;
                } else {
                    pungs.Add(meld.TileId);
                    concealed++;
                    winInPung |= meld.TileId == win;
                }
            }
            if (!context.SelfDraw && winInPung && !winElsewhere) concealed--;
            if (calls.All(m => m.Kind == 'G')) fans.Add("concealed");
            if (pungs.Count == 4) fans.Add("all_pungs");
            if (calls.Count == 4) fans.Add("single_wait");
            if (Enumerable.Range(1, 3).Any(s => sequences.Contains(s * 10 + 2)
                && sequences.Contains(s * 10 + 5) && sequences.Contains(s * 10 + 8))) fans.Add("pure_straight");
            int kongs = calls.Count(m => m.Kind == 'G' || m.Kind == 'g');
            if (kongs >= 3) fans.Add(kongs == 4 ? "four_kongs" : "three_kongs");
            if (concealed >= 3) fans.Add(concealed == 4 ? "four_concealed" : "three_concealed");
            if (Winds.All(pungs.Contains)) fans.Add("big_four_winds");
            else if (Winds.Contains(shape.PairTile) && Winds.Count(pungs.Contains) == 3) fans.Add("little_four_winds");
            if (Dragons.All(pungs.Contains)) fans.Add("big_three_dragons");
            else if (Dragons.Contains(shape.PairTile) && Dragons.Count(pungs.Contains) == 2) fans.Add("little_three_dragons");
            if (fans.Overlaps(new[] { "big_four_winds", "little_four_winds", "big_three_dragons", "all_honors",
                                     "mixed_terminals", "pure_terminals", "four_concealed" })) fans.Remove("all_pungs");
            if (fans.Overlaps(new[] { "big_four_winds", "little_four_winds", "big_three_dragons" })) fans.Remove("half_flush");
            if (fans.Contains("four_concealed")) fans.Remove("concealed");
            if (nineGates) {
                fans.ExceptWith(new[] { "full_flush", "concealed", "pure_straight" });
                fans.Add("nine_gates");
            }
            Consider(fans);
        }
        return best;
    }

    internal static HashSet<int> Waiting(List<int> hand, List<string> melds) {
        if (!Prepare(hand, melds, 13, out var calls, out var stock)) return new HashSet<int>();
        var result = new HashSet<int>(StandardMahjongSolver.StandardWaitingTiles(hand, allowHonors: true, allowFifthCopy: false));
        if (calls.Count == 0) {
            var odd = Tiles.Where(tile => stock[tile] % 2 != 0).ToArray();
            if (odd.Length == 1) result.Add(odd[0]);
            if (hand.All(Orphans.Contains)) {
                var missing = Orphans.Where(t => stock[t] == 0).ToArray();
                if (missing.Length == 0) result.UnionWith(Orphans);
                else if (missing.Length == 1 && Orphans.Any(t => stock[t] == 2)) result.Add(missing[0]);
            }
        }
        result.RemoveWhere(tile => stock[tile] >= 4);
        return result;
    }

    internal static WaitTileHint Describe(List<int> hand, List<string> melds, int win, JObject state) {
        bool allowChicken = (bool?)state?["allow_chicken_discard"] ?? false;
        bool passed = (bool?)state?["passed_win"] ?? false;
        bool last = (bool?)state?["last_tile"] ?? false;
        bool rob = (bool?)state?["rob_kong"] ?? false;
        var ron = Score(hand, melds, win, new Context(robKong: rob, lastTile: last, allowChickenDiscard: allowChicken));
        if (ron == null) return WaitTileHint.None("未满足");
        var draw = Score(hand, melds, win, new Context(selfDraw: true, lastTile: last,
            kongFlower: (bool?)state?["kong_flower"] ?? false));
        if (passed) return WaitTileHint.None("未起和");
        if (!ron.Legal || (!rob && (bool?)state?[TuidaoRuleBootstrap.DisableDiscardWinKey] == true))
            return WaitTileHint.TsumoOnly($"仅自摸\n{draw.Points}分");
        string label = $"{ron.Points}分";
        if (draw.Points != ron.Points) label += $"\n自摸{draw.Points}分";
        return WaitTileHint.Ron(label);
    }
}
