using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class RegionalTurnHints {
    private sealed class Unit {
        internal readonly char Kind;
        internal readonly int Head;
        internal readonly bool Declared, Open;
        internal Unit(char kind, int head, bool declared = false, bool open = false) {
            Kind = kind; Head = head; Declared = declared; Open = open;
        }
        internal int[] Tiles => Kind == 's' ? new[] { Head, Head + 1, Head + 2 }
            : Enumerable.Repeat(Head, Kind == 'g' ? 4 : Kind == 'q' ? 2 : 3).ToArray();
        internal bool Pung => Kind == 'g' || Kind == 'k';
    }

    private static readonly int[] Tiles = Enumerable.Range(1, 3).SelectMany(suit =>
        Enumerable.Range(1, 9).Select(rank => suit * 10 + rank)).Concat(Enumerable.Range(41, 7)).ToArray();
    private static readonly HashSet<int> Orphans = new HashSet<int>(new[] { 11, 19, 21, 29, 31, 39, 41, 42, 43, 44, 45, 46, 47 });

    private static Dictionary<string, int> ReadFans(string entries) => entries.Split(new[] { ' ', '\r', '\n' },
        StringSplitOptions.RemoveEmptyEntries).Select(item => item.Split('=')).ToDictionary(pair => pair[0], pair => int.Parse(pair[1]));
    private static readonly Dictionary<string, int> KawuxingFans = ReadFans(
        "屁和=1 碰碰和=2 明四归一=2 暗四归一=4 七对=4 龙七对=8 双龙七对=16 大三元=8 小三元=4 " +
        "杠上开花=2 杠上炮=2 抢杠和=2 清一色=4 手抓一=4 亮倒=2 卡五星=2");
    private static readonly Dictionary<string, int> XiangshanFans = ReadFans(
        "平和=1 单吊将=1 嵌张=1 边张=1 对碰=1 断幺=2 门清=1 自摸=1 自风刻=1 圈风刻=1 三元刻=1 碰碰和=6 混一色=6 清一色=12 字一色=40 大三元=25 " +
        "板轿=6 双板轿=15 踏板轿=25 踏踏板轿=75 大吊车=7 拉杠=1 岭上开花=1 海底捞月=1 正花=2 副花=1 四花=12 八花=30");
    private static readonly (int Season, int Plant)[] XiangshanFlowersBySeat = {
        (51, 55), // 东：春、梅
        (52, 56), // 南：夏、兰
        (53, 58), // 西：秋、菊
        (54, 57), // 北：冬、竹
    };
    private static readonly Dictionary<string, int> FourSeasFans = ReadFans(
        "五门齐=20 混一色=30 清一色=60 九莲明灯=160 字一色=240 九莲宝灯=480 平和=5 对对和=30 七对=60 连七对=320 大七星=480 " +
        "杠七对=80 双杠七对=160 三杠七对=320 全不靠=30 七星不靠=40 组龙不靠=60 十三幺=160 筋不靠=30 断幺=5 混带幺=30 清带幺=40 " +
        "混幺九=80 清幺九=320 混全带=20 清全带=60 全称=120 混全单=20 混全双=30 全单=60 全双=80 全筋=120 混全连=20 全连=40 " +
        "一杠=10 双杠=30 三杠=120 四杠=480 番牌=10 小三元=80 大三元=160 三元对=40 小三风=30 大三风=80 三风对=20 四喜对=80 小四喜=240 大四喜=320 " +
        "一般高=10 双般高=80 三同顺=120 四同顺=480 一般低=5 双般低=60 三步高=60 四步高=160 银梯=240 老少副=5 一条龙=40 连环龙=120 双龙会=320 " +
        "连六=5 双连六=40 镜连六=60 连刻=10 小三连刻=30 三连刻=80 双连刻=120 四连刻=240 金梯=320 四归一=10 双四归=80 八归=120 十二归=480 " +
        "连丁=5 双飞燕=40 双连丁=40 双边高=60 四连丁=120 玉琮=160 玉璧=240 王龙=240 大中华=480 喜相逢=5 三色同顺=30 双同刻=10 小三同刻=30 三同刻=80 " +
        "镜同=40 镜同顺刻=60 镜同刻=120 花龙=20 三色连刻=40 海底捞月=20 河底摸鱼=20 人和=60 地和=120 天和=160 金鸡夺食=20 岭上开花=20 柳暗花明=0");
    internal static Dictionary<string,string> FanNames(bool xiangshan, bool kawuxing = false) =>
        (kawuxing ? KawuxingFans : xiangshan ? XiangshanFans : FourSeasFans).Keys.ToDictionary(name => name, name => name);
    internal static string FanValue(string label, bool xiangshan, bool kawuxing = false) =>
        (kawuxing ? KawuxingFans : xiangshan ? XiangshanFans : FourSeasFans).TryGetValue(label ?? "", out int score)
            ? kawuxing ? $"×{score}" : $"{score}{(xiangshan ? "番" : "分")}" : "";

    private static bool Suited(int tile) => tile >= 11 && tile <= 39 && tile % 10 != 0;
    private static bool KawuxingTile(int tile, string subRule) => tile >= 45 && tile <= 47
        || Suited(tile) && (subRule == RegionalTurnGameState.Kawuxing || tile / 10 != 1);
    private static bool SevenPairs(int[] hand, Unit[] melds) =>
        melds.Length == 0 && hand.Length == 14 && hand.GroupBy(tile => tile).All(group => group.Count() % 2 == 0);
    private static Unit[] ReadMelds(IEnumerable<string> melds) =>
        (melds ?? Array.Empty<string>()).Select(code => new Unit(char.ToLowerInvariant(code[0]),
            int.Parse(code.Substring(1)), true, char.IsLower(code[0]))).ToArray();

    private static List<Unit[]> Forms(int[] hand, Unit[] melds) {
        var forms = new List<Unit[]>();
        if (hand.Length != 14 - melds.Length * 3 || hand.Any(tile => !Tiles.Contains(tile))) return forms;
        var counts = new int[48];
        foreach (int tile in hand) counts[tile]++;
        var units = new List<Unit>(melds);
        void Search() {
            int index = Array.FindIndex(counts, count => count > 0);
            if (index < 0) {
                if (units.Count == 5) forms.Add(units.ToArray());
                return;
            }
            if (counts[index] >= 3) {
                counts[index] -= 3;
                units.Add(new Unit('k', index));
                Search();
                units.RemoveAt(units.Count - 1);
                counts[index] += 3;
            }
            if (Suited(index) && index % 10 <= 7 && counts[index + 1] > 0 && counts[index + 2] > 0) {
                for (int i = index; i < index + 3; i++) counts[i]--;
                units.Add(new Unit('s', index));
                Search();
                units.RemoveAt(units.Count - 1);
                for (int i = index; i < index + 3; i++) counts[i]++;
            }
        }
        foreach (int tile in Tiles) {
            if (counts[tile] < 2) continue;
            counts[tile] -= 2;
            units.Add(new Unit('q', tile));
            Search();
            units.RemoveAt(units.Count - 1);
            counts[tile] += 2;
        }
        return forms;
    }

    private static string Special(int[] hand) {
        if (hand.Length != 14) return null;
        if (hand.Distinct().Count() == 13 && hand.All(Orphans.Contains)) return "十三幺";
        if (hand.Distinct().Count() != 14) return null;
        var groups = Enumerable.Range(1, 3).Select(s => hand.Where(t => t / 10 == s).Select(t => (t % 10 - 1) % 3).Distinct().ToArray()).ToArray();
        if (groups.Any(group => group.Length != 1)) return null;
        int residues = groups.Select(group => group[0]).Distinct().Count();
        if (residues == 1) return "筋不靠";
        if (residues != 3) return null;
        int honors = hand.Count(t => t >= 41);
        return honors == 5 ? "组龙不靠" : honors == 7 ? "七星不靠" : "全不靠";
    }

    internal static HashSet<int> Waiting(TingpaiQuery q) {
        var result = new HashSet<int>();
        if (q.Hand == null) return result;
        var melds = ReadMelds(q.Melds);
        var physical = q.Hand.Concat(melds.SelectMany(m => m.Tiles)).ToArray();
        bool kawuxing = RegionalTurnGameState.IsKawuxing(q.SubRule);
        if (kawuxing && physical.Any(tile => !KawuxingTile(tile, q.SubRule))) return result;
        var allowedTiles = kawuxing ? Tiles.Where(tile => KawuxingTile(tile, q.SubRule)) : Tiles;
        foreach (int tile in allowedTiles) {
            if (physical.Count(t => t == tile) >= 4) continue;
            var hand = q.Hand.Append(tile).ToArray();
            if (Forms(hand, melds).Count > 0 || kawuxing && SevenPairs(hand, melds)
                || (q.SubRule == RegionalTurnGameState.FourSeas && melds.Length == 0
                && (Special(hand) != null || (hand.Length == 14 && hand.GroupBy(t => t).All(g => g.Count() % 2 == 0)))))
                result.Add(tile);
        }
        return result;
    }

    internal static WaitTileHint Describe(WaitHintQuery q) {
        if (q.HandWithWin == null) return WaitTileHint.None("未满足");
        var hand = q.HandWithWin.ToArray();
        var melds = ReadMelds(q.Melds);
        var physical = hand.Concat(melds.SelectMany(m => m.Tiles)).ToArray();
        if (physical.GroupBy(t => t).Any(g => g.Count() > 4)) return WaitTileHint.None("未满足");
        var forms = Forms(hand, melds);
        bool xiangshan = q.SubRule == RegionalTurnGameState.Xiangshan;
        RegionalTurnInfo info = q.Record == null ? RegionalTurnGameState.Info : q.Record.RegionalTurn;
        bool last = q.Record != null ? q.Record.RemainTiles == 0 : TableMirror.Current.RemainTiles == 0;
        bool afterKong = info?.after_kong != null && q.SelfIndex >= 0 && q.SelfIndex < info.after_kong.Length
            && info.after_kong[q.SelfIndex];
        bool claim = info?.claim_tile == q.HepaiTile && info.payer != q.SelfIndex;
        bool rob = claim && info.phase == "waiting_action_qianggang";
        bool buried = claim && info.phase == "four_seas_reveal";
        if (xiangshan) {
            if (forms.Count == 0) return WaitTileHint.None("未满足");
            int baseFan = forms.Max(form => XiangshanScore(q, form, physical)) + XiangshanFlowerFan(q);
            int selfFan = baseFan + (last ? 1 : 0) + (afterKong ? 1 : 0);
            int fan = baseFan + (last || rob ? 1 : 0);
            if (fan < 1 && selfFan < 1) return WaitTileHint.None("未起和");
            int selfPoints = selfFan > 0 ? XiangshanSelfDrawPayout(selfFan + 1, q.SelfIndex, info) : 0;
            bool ronAllowed = fan >= 1 && (q.MergedWay == null || q.MergedWay.Contains("点和"));
            if (!ronAllowed) return selfPoints > 0 ? WaitTileHint.TsumoOnly($"仅自摸\n{selfPoints}点") : WaitTileHint.None("未起和");

            int[] payers = claim && info.payer is int activePayer
                ? new[] { activePayer } : Enumerable.Range(0, 4).Where(seat => seat != q.SelfIndex).ToArray();
            bool sentKong = claim && !rob && info.phase == "waiting_action_after_cut";
            int[] ronPoints = payers.Select(payer => XiangshanRonPayout(fan, q.SelfIndex, payer, info,
                rob, sentKong && info.sent_kong?.SequenceEqual(new[] { payer, q.SelfIndex }) == true)).ToArray();
            int minRon = ronPoints.Min(), maxRon = ronPoints.Max();
            string ronLabel = minRon == maxRon ? $"{minRon}点" : $"{minRon}–{maxRon}点";
            if (selfPoints == 0) return WaitTileHint.RonOnly($"仅点和\n{ronLabel}");
            return ronPoints.All(points => points == selfPoints)
                ? WaitTileHint.Ron(ronLabel)
                : WaitTileHint.Ron($"点和{ronLabel}\n自摸{selfPoints}点");
        }
        if (RegionalTurnGameState.IsKawuxing(q.SubRule)) {
            if (physical.Any(tile => !KawuxingTile(tile, q.SubRule))) return WaitTileHint.None("未满足");
            int fan = KawuxingShapeScore(q.HepaiTile, hand, melds, physical, forms,
                info?.declared_ready?.Contains(q.SelfIndex) == true);
            if (fan == 0) return WaitTileHint.None("未满足");
            int cap = fan == 16 ? 16 : 8;
            int selfFan = afterKong ? Math.Min(cap, fan * 2) : fan;
            int ronFan = rob || claim && info.discard_after_kong ? Math.Min(cap, fan * 2) : fan;
            int threshold = Math.Max(1, q.HepaiLimit);
            if (selfFan < threshold && ronFan < threshold) return WaitTileHint.None("未起和");
            int opponents = q.SubRule == RegionalTurnGameState.KawuxingThree ? 2 : 3;
            string selfText = $"{selfFan * opponents}点";
            string ronText = $"{ronFan * opponents}点";
            bool canRon = ronFan >= threshold && ronFan > AtSeat(info?.passed_fan_by_player, q.SelfIndex, 0)
                && (q.MergedWay == null || q.MergedWay.Contains("点和"));
            if (!canRon) return selfFan >= threshold ? WaitTileHint.TsumoOnly($"仅自摸\n{selfText}") : WaitTileHint.None("未起和");
            if (selfFan < threshold) return WaitTileHint.RonOnly($"仅点和\n{ronText}");
            return WaitTileHint.Ron(selfFan == ronFan ? selfText : $"点和{ronText}\n自摸{selfText}");
        }
        var special = melds.Length == 0 ? Special(hand) : null;
        if (melds.Length == 0 && hand.Length == 14 && hand.GroupBy(t => t).All(g => g.Count() % 2 == 0))
            forms.Add(hand.GroupBy(t => t).SelectMany(g => Enumerable.Repeat(new Unit('q', g.Key), g.Count() / 2)).ToArray());
        if (forms.Count == 0 && special == null) return WaitTileHint.None("未满足");
        var detail = q.Record?.DetailedConfig ?? q.DetailedConfig;
        bool high = detail != null && detail.TryGetValue("high_minimum", out var raw) && raw?.ToString().ToLowerInvariant() == "true";
        int natural = AtSeat(info?.natural_draws, q.SelfIndex, -1);
        int[] firstWaits = q.Record == null ? info?.first_waits : AtSeat(info?.first_waits_by_player, q.SelfIndex, null);
        bool early = info?.dealer is int dealer && dealer != q.SelfIndex && melds.Length == 0
            && firstWaits?.Contains(q.HepaiTile) == true;
        bool renhe = claim && !rob && !buried && early && natural == 0;
        int ronOccasion = renhe ? 60 : rob || last && !buried ? 20 : 0;
        int selfOccasion = afterKong ? (last ? 40 : 20)
            : early && natural == 1 ? 120
            : info?.dealer == q.SelfIndex && !info.opening_action_taken && info.phase == "waiting_hand_action"
                && (q.Record != null ? q.Record.RegionalLastDrawTile : TableMirror.Current.LastDealTileId) == q.HepaiTile ? 160
            : last ? 20 : 0;
        int ron = FourSeasScore(forms, physical, melds, q.SelfIndex, special, ronOccasion);
        int self = FourSeasScore(forms, physical, melds, q.SelfIndex, special, selfOccasion);
        if (buried) ron = (ron + 1) / 2;
        bool passed = q.Record != null && info?.passed_by_player != null && q.SelfIndex >= 0 && q.SelfIndex < info.passed_by_player.Length
            ? info.passed_by_player[q.SelfIndex]?.Contains(q.HepaiTile) == true
            : info?.passed?.Contains(q.HepaiTile) == true;
        if (!passed && (ron >= (high ? 40 : 20) || high && (rob || last && !buried))) {
            if (buried) return WaitTileHint.RonOnly($"仅点和\n{ron * 4}点");
            return WaitTileHint.Ron($"点和{ron * (renhe ? 6 : 4)}点\n自摸{self * 6}点");
        }
        if (buried) return WaitTileHint.None("未起和");
        if (self >= (high ? 20 : 10)) return WaitTileHint.TsumoOnly($"仅自摸\n{self * 6}点");
        return WaitTileHint.None("未起和");
    }

    private static T AtSeat<T>(T[] entries, int seat, T fallback) =>
        entries != null && seat >= 0 && seat < entries.Length ? entries[seat] : fallback;

    private static int XiangshanScore(WaitHintQuery q, Unit[] units, int[] physical) {
        int[] suits = physical.Where(Suited).Select(t => t / 10).Distinct().ToArray();
        var pungs = units.Where(u => u.Pung).ToArray();
        int dragons = pungs.Count(u => u.Head >= 45);
        int seatWind = 41 + q.SelfIndex;
        int roundWind = 41 + Math.Max(0, q.CurrentRound - 1) / 4;
        int total = (suits.Length == 0 ? 40 : suits.Length == 1 ? physical.Any(t => t >= 41) ? 6 : 12 : 0)
            + (physical.All(t => !Orphans.Contains(t)) ? 2 : 0) + (units.All(u => !u.Open) ? 1 : 0)
            + (units.Count(u => u.Open) == 4 ? 7 : 0) + (pungs.Length == 4 ? 6 : 0)
            + (dragons == 3 ? 25 : dragons)
            + pungs.Count(u => u.Head == seatWind)
            + pungs.Count(u => u.Head == roundWind);
        var repeats = units.Where(u => u.Kind == 's').GroupBy(u => u.Head).Select(g => g.Count()).OrderByDescending(n => n).ToArray();
        if (repeats.Length > 0) total += repeats[0] == 4 ? 75 : repeats[0] == 3 ? 25 : repeats[0] == 2
            ? repeats.Length == 2 && repeats[1] == 2 ? 15 : 6 : 0;
        var pair = units.First(u => u.Kind == 'q');
        bool validFlatPair = pair.Head < 45 && pair.Head != seatWind && pair.Head != roundWind;
        bool allRuns = units.Count(u => u.Kind == 's') == 4;
        foreach (var unit in units.Where(u => !u.Declared && u.Tiles.Contains(q.HepaiTile))) {
            int rank = unit.Head % 10, offset = q.HepaiTile - unit.Head;
            if (unit.Kind == 'q') return total + 1;
            if (unit.Kind == 'k') return total + XiangshanFans["对碰"];
            if (unit.Kind != 's') continue;
            if (offset == 1) return total + 1;
            if (rank == 1 && offset == 2 || rank == 7 && offset == 0) return total + 1;
            if (allRuns && validFlatPair) return total + 1;
        }
        return total;
    }

    private static int XiangshanFlowerFan(WaitHintQuery q) {
        if (q.SelfFlowers == null || q.SelfFlowers.Count == 0) return 0;
        var flowers = q.SelfFlowers.Where(tile => tile >= 51 && tile <= 58).Distinct().ToArray();
        if (flowers.Length == 8) return XiangshanFans["八花"];

        var (ownSeason, ownPlant) = AtSeat(XiangshanFlowersBySeat, q.SelfIndex, (0, 0));
        return GroupFan(51, ownSeason) + GroupFan(55, ownPlant);

        int GroupFan(int first, int ownTile) {
            var group = flowers.Where(tile => tile >= first && tile < first + 4).ToArray();
            return group.Length == 4 ? XiangshanFans["四花"]
                : group.Sum(tile => XiangshanFans[tile == ownTile ? "正花" : "副花"]);
        }
    }

    private static int KawuxingShapeScore(int win, int[] hand, Unit[] melds, int[] physical, List<Unit[]> forms, bool ready) {
        bool flush = physical.All(Suited) && physical.Select(tile => tile / 10).Distinct().Count() == 1;
        int common = (flush ? 4 : 1) * (ready ? 2 : 1);
        int best = 0;
        if (SevenPairs(hand, melds)) {
            int quads = hand.GroupBy(tile => tile).Count(group => group.Count() == 4);
            best = Math.Min(quads >= 2 ? 16 : 8, common * (quads >= 2 ? 16 : quads == 1 ? 8 : 4));
        }
        var quadsInHand = physical.GroupBy(tile => tile).Where(group => group.Count() == 4
            && (flush || group.Key == win) && !melds.Any(unit => unit.Kind == 'g' && unit.Head == group.Key))
            .Select(group => group.Key).ToArray();
        int fourReturns = (quadsInHand.Any(tile => melds.Any(unit => unit.Kind == 'k' && unit.Head == tile)) ? 2 : 1)
            * (quadsInHand.Any(tile => !melds.Any(unit => unit.Kind == 'k' && unit.Head == tile)) ? 4 : 1);
        int singleTile = melds.Length == 4 && melds.All(unit => unit.Open) ? 4 : 1;
        foreach (var form in forms) {
            int dragons = form.Count(unit => unit.Pung && unit.Head >= 45);
            int dragonFan = dragons == 3 ? 8 : dragons == 2 && form.Any(unit => unit.Kind == 'q' && unit.Head >= 45) ? 4 : 1;
            int allPungs = form.All(unit => unit.Pung || unit.Kind == 'q') ? 2 : 1;
            int cardFive = Suited(win) && win % 10 == 5
                && form.Any(unit => unit.Kind == 's' && !unit.Declared && unit.Head == win - 1) ? 2 : 1;
            best = Math.Max(best, Math.Min(8, common * fourReturns * singleTile * dragonFan * allPungs * cardFive));
        }
        return best;
    }

    private static int XiangshanRonPayout(int fan, int winner, int payer, RegionalTurnInfo info,
        bool robKong, bool sentKong) {
        int total = 0;
        int basePoints = fan * (robKong || sentKong ? 5 : 2);
        int partnerPoints = fan * (robKong ? 5 : 2);
        for (int seat = 0; seat < 4; seat++) {
            if (seat == winner) continue;
            int layer = XiangshanLayers(winner, seat, info);
            if (seat == payer) total += basePoints << layer;
            else if (layer > 0) total += partnerPoints << (layer - 1);
        }
        return total;
    }

    private static int XiangshanSelfDrawPayout(int fan, int winner, RegionalTurnInfo info) {
        int total = 0;
        bool hasPartner = false;
        for (int seat = 0; seat < 4; seat++) {
            if (seat == winner) continue;
            int layer = XiangshanLayers(winner, seat, info);
            if (layer == 0) continue;
            hasPartner = true;
            total += fan * 5 * (1 << (layer - 1));
        }
        return hasPartner ? total : fan * 3;
    }

    private static int XiangshanLayers(int winner, int seat, RegionalTurnInfo info) {
        if (info?.dealings?.Length != 4) return 0;
        return (info.dealings[winner][seat] >= 3 ? 1 : 0) + (info.dealings[seat][winner] >= 3 ? 1 : 0);
    }

    private static int FourSeasScore(List<Unit[]> forms, int[] physical, Unit[] melds, int seat, string special, int occasion) {
        int[] suits = physical.Where(Suited).Select(t => t / 10).Distinct().ToArray();
        bool honor = physical.Any(t => t >= 41);
        string color = suits.Length == 0 ? "字一色" : suits.Length == 1 ? honor ? "混一色" : "清一色"
            : suits.Length == 3 && physical.Any(t => t >= 41 && t <= 44) && physical.Any(t => t >= 45) ? "五门齐" : null;
        int best = special == null ? 0 : Math.Min(200, FourSeasFans[special] + (color == null ? 0 : FourSeasFans[color]) + occasion);
        foreach (var units in forms) {
            int value = FourSeasForm(units, physical, melds, seat, color, occasion);
            best = Math.Max(best, value);
        }
        return best;
    }
}
