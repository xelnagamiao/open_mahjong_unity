using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class RegionalTurnHints {
    private static readonly Dictionary<string, string[]> FourSeasIncludedFans =
        new[] {
            "连七对:清一色,混一色,五门齐,全连,混全连", "大七星:字一色,三元对,四喜对,三风对,小三风",
            "混幺九:混全单", "清幺九:全单,混全单,混全双", "全双:断幺", "四杠:对对和,平和",
            "大四喜:对对和,平和,番牌", "双般高:平和", "四同顺:平和", "双般低:平和",
            "四步高:平和,连六", "银梯:清一色,混一色,五门齐,平和,连六", "连环龙:平和",
            "双龙会:清一色,混一色,五门齐,平和,双般高,一般高", "双连六:平和",
            "镜连六:平和,喜相逢,镜同,双同刻,三色同顺,小三同刻", "双连刻:对对和,平和",
            "四连刻:对对和,平和", "金梯:清一色,混一色,五门齐,对对和,平和,全连,混全连",
            "十二归:三连刻,小三连刻,连刻", "四连丁:连六,连刻", "玉琮:一般高",
            "玉璧:双四归,四归一,连刻,一般低,连六", "王龙:清一色,混一色,五门齐,全连,混全连,老少副",
            "大中华:清一色,混一色,五门齐,一般高", "镜同:平和", "镜同刻:对对和,平和"
        }.Select(row => row.Split(':')).ToDictionary(row => row[0], row => row[1].Split(','));

    private static IEnumerable<int[]> FourSeasSubsets(int count, int size) {
        for (int mask = 1; mask < (1 << count); mask++) {
            var indexes = Enumerable.Range(0, count).Where(i => (mask & (1 << i)) != 0).ToArray();
            if (indexes.Length == size) yield return indexes;
        }
    }

    private static int FourSeasForm(Unit[] units, int[] physical, Unit[] melds, int seat, string color, int occasion) {
        var categories = new Dictionary<string, HashSet<(string name, int mask)>>();
        int full = (1 << units.Length) - 1;
        void Add(string category, string name, params int[] indexes) {
            if (!categories.TryGetValue(category, out var options)) {
                options = new HashSet<(string name, int mask)>();
                categories.Add(category, options);
            }
            int mask = indexes.Length == 0 ? full : indexes.Aggregate(0, (bits, i) => bits | (1 << i));
            options.Add((name, mask));
        }

        var counts = physical.GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());
        bool honors = physical.Any(t => t >= 41);
        if (color == "清一色" && physical.Length == 14 && counts.Count == 9
            && counts.Where(g => g.Key % 10 == 1 || g.Key % 10 == 9).All(g => g.Value >= 3)) {
            color = melds.Any(meld => meld.Open) ? "九莲明灯" : "九莲宝灯";
        }
        if (color != null) Add("A", color);
        var pairs = Enumerable.Range(0, units.Length).Where(i => units[i].Kind == 'q').ToArray();
        var pungs = Enumerable.Range(0, units.Length).Where(i => units[i].Pung).ToArray();
        int[] winds = pungs.Where(i => units[i].Head >= 41 && units[i].Head <= 44).ToArray();
        int[] dragons = pungs.Where(i => units[i].Head >= 45).ToArray();
        bool sevenPairs = pairs.Length == 7;
        if (sevenPairs) {
            int quads = counts.Count(entry => entry.Value == 4);
            int[] pairRanks = pairs.Select(i => units[i].Head % 10).OrderBy(rank => rank).ToArray();
            string pairFan = counts.Keys.All(t => t >= 41) && counts.Count == 7 ? "大七星" :
                color == "清一色" && pairRanks.SequenceEqual(Enumerable.Range(pairRanks[0], 7)) ? "连七对" :
                new[] { "七对", "杠七对", "双杠七对", "三杠七对" }[quads];
            Add("B", pairFan);
            int windPairs = counts.Keys.Count(t => t >= 41 && t <= 44);
            if (windPairs >= 3) Add("E2", windPairs == 4 ? "四喜对" : "三风对");
            if (counts.ContainsKey(45) && counts.ContainsKey(46) && counts.ContainsKey(47)) Add("E1", "三元对");
        } else {
            int pair = pairs[0], pairTile = units[pair].Head;
            if (pungs.Length == 4) Add("B", "对对和");
            if (units.Count(u => u.Kind == 's') == 4) Add("B", "平和");
            int kongs = melds.Count(m => m.Kind == 'g');
            if (kongs > 0) Add("D", new[] { "一杠", "双杠", "三杠", "四杠" }[kongs - 1]);
            foreach (int pung in pungs.Where(i => units[i].Head >= 45 || units[i].Head == 41 + seat)) Add("E1", "番牌", pung);
            if (dragons.Length == 3) Add("E1", "大三元", dragons);
            else if (dragons.Length == 2 && pairTile >= 45) Add("E1", "小三元", dragons.Append(pair).ToArray());
            if (winds.Length >= 3) Add("E2", winds.Length == 4 ? "大四喜" : pairTile >= 41 && pairTile <= 44 ? "小四喜" : "大三风");
            else if (winds.Length == 2 && pairTile >= 41 && pairTile <= 44) Add("E2", "小三风");
            FourSeasMeldPatterns(units, Add);
            string ranks = string.Concat(physical.Select(t => t % 10).OrderBy(rank => rank));
            if (color == "清一色" && (ranks == "12344455666789" || ranks == "11123455678999"))
                Add("F6", "王龙");
        }
        if (physical.All(t => !Orphans.Contains(t))) Add("C1", "断幺");
        if (units.All(u => u.Tiles.Any(Orphans.Contains))) Add("C1", honors ? "混带幺" : "清带幺");
        if (physical.All(Orphans.Contains)) Add("C1", honors ? "混幺九" : "清幺九");
        var numbered = units.Where(u => Suited(u.Head)).ToArray();
        if (numbered.Length > 0) {
            var ranksPerUnit = numbered.Select(u => u.Tiles.Select(t => t % 10).Distinct().ToArray()).ToArray();
            if (ranksPerUnit.Skip(1).Aggregate(ranksPerUnit[0].AsEnumerable(), (ranks, group) => ranks.Intersect(group)).Any()) {
                bool centered = numbered.Select(u => u.Head % 10 + (u.Kind == 's' ? 1 : 0)).Distinct().Count() == 1;
                Add("C2", honors ? "混全带" : centered ? "全称" : "清全带");
            }
            var ranks = physical.Where(Suited).Select(t => t % 10).ToArray();
            if (ranks.All(rank => rank % 2 == 1)) Add("C3", honors ? "混全单" : "全单");
            if (ranks.All(rank => rank % 2 == 0)) Add("C3", honors ? "混全双" : "全双");
            if (!honors && ranks.Select(rank => rank % 3).Distinct().Count() == 1) Add("C3", "全筋");
            var continuous = ranksPerUnit.SelectMany(group => group).OrderBy(rank => rank).ToArray();
            if (numbered.Length >= 2 && continuous.SequenceEqual(Enumerable.Range(continuous[0], continuous.Length)))
                Add("C4", honors ? "混全连" : "全连");
        }

        int best = 0;
        var categoryOptions = categories.Values.Select(options => {
            var subsets = new List<(int mask, string[] names)> { (0, Array.Empty<string>()) };
            foreach (var option in options) {
                var valid = subsets.Where(other => (option.mask & other.mask) == 0)
                    .Select(other => (option.mask | other.mask, other.names.Append(option.name).ToArray())).ToArray();
                subsets.AddRange(valid);
            }
            return subsets.Select(option => option.names).ToArray();
        }).ToArray();
        var selected = new List<string>();
        void Choose(int category) {
            if (category < categoryOptions.Length) {
                foreach (var option in categoryOptions[category]) {
                    selected.AddRange(option);
                    Choose(category + 1);
                    selected.RemoveRange(selected.Count - option.Length, option.Length);
                }
                return;
            }
            var included = new HashSet<string>(selected.Where(FourSeasIncludedFans.ContainsKey)
                .SelectMany(name => FourSeasIncludedFans[name]));
            var scores = selected.Where(name => !included.Contains(name)).Select(name => FourSeasFans[name]).ToArray();
            int yakuman = scores.Where(score => score > 200).DefaultIfEmpty().Max();
            best = Math.Max(best, yakuman > 0 ? yakuman : Math.Min(200, scores.Sum() + occasion));
        }
        Choose(0);
        return best;
    }

    private static void FourSeasMeldPatterns(Unit[] units, Action<string, string, int[]> add) {
        var same = new List<int[]>();
        var steps = new List<int[]>();
        var pungs = new List<int[]>();
        var returns = new List<(int run, int pung)>();
        var links = new List<(int run, int pung)>();
        var sixes = new List<int[]>();
        var mirrors = new List<int[]>();
        foreach (int[] indexes in FourSeasSubsets(units.Length, 2)) {
            int i = indexes[0], j = indexes[1];
            Unit first = units[i], second = units[j];
            if (!Suited(first.Head) || !Suited(second.Head)) continue;
            int a = first.Head % 10, b = second.Head % 10;
            bool sameSuit = first.Head / 10 == second.Head / 10;
            if (first.Kind == 's' && second.Kind == 's') {
                if (!sameSuit && a == b) { add("G1", "喜相逢", indexes); mirrors.Add(indexes); }
                if (!sameSuit) continue;
                if (a == b) { add("F1", "一般高", indexes); same.Add(indexes); }
                if (Math.Abs(a - b) == 1) { add("F2", "一般低", indexes); steps.Add(indexes); }
                if (Math.Abs(a - b) == 3) { add("F3", "连六", indexes); sixes.Add(indexes); }
                if (Math.Min(a, b) == 1 && Math.Max(a, b) == 7) add("F3", "老少副", indexes);
            } else if (first.Pung && second.Pung) {
                if (!sameSuit && a == b) { add("G1", "双同刻", indexes); mirrors.Add(indexes); }
                if (sameSuit && Math.Abs(a - b) == 1) { add("F4", "连刻", indexes); pungs.Add(indexes); }
            } else if (sameSuit && (first.Kind == 's' && second.Pung || second.Kind == 's' && first.Pung)) {
                int run = first.Kind == 's' ? i : j, pung = run == i ? j : i;
                int offset = units[pung].Head - units[run].Head;
                if (units[pung].Kind == 'k' && offset >= 0 && offset <= 2) {
                    add("F5", "四归一", indexes);
                    returns.Add((run, pung));
                }
                if (offset == -1 || offset == 3) { add("F6", "连丁", indexes); links.Add((run, pung)); }
            }
        }
        void Combine(List<int[]> source, string category, string name) {
            foreach (int[] pair in FourSeasSubsets(source.Count, 2)) {
                int[] indexes = source[pair[0]].Concat(source[pair[1]]).ToArray();
                if (indexes.Distinct().Count() == indexes.Length) add(category, name, indexes);
            }
        }
        Combine(same, "F1", "双般高");
        Combine(steps, "F2", "双般低");
        Combine(sixes, "F3", "双连六");
        Combine(pungs, "F4", "双连刻");
        Combine(returns.Select(item => new[] { item.run, item.pung }).ToList(), "F5", "双四归");

        foreach (int[] pair in FourSeasSubsets(sixes.Count, 2)) {
            int[] left = sixes[pair[0]], right = sixes[pair[1]];
            int a = left.Select(i => units[i].Head).Min(), b = right.Select(i => units[i].Head).Min();
            if (a / 10 != b / 10 && a % 10 == b % 10) add("F3", "镜连六", left.Concat(right).ToArray());
        }
        foreach (int[] pair in FourSeasSubsets(mirrors.Count, 2)) {
            int[] left = mirrors[pair[0]], right = mirrors[pair[1]];
            if (left.Intersect(right).Any()) continue;
            if (!left.Select(i => units[i].Head / 10).OrderBy(suit => suit)
                .SequenceEqual(right.Select(i => units[i].Head / 10).OrderBy(suit => suit))) continue;
            bool a = units[left[0]].Kind == 's', b = units[right[0]].Kind == 's';
            add("G1", a != b ? "镜同顺刻" : a ? "镜同" : "镜同刻", left.Concat(right).ToArray());
        }
        foreach (var group in returns.GroupBy(item => item.run)) {
            int[] repeats = group.Select(item => item.pung).ToArray();
            foreach (int[] pair in FourSeasSubsets(repeats.Length, 2)) add("F5", "八归", new[] { group.Key, repeats[pair[0]], repeats[pair[1]] });
            if (repeats.Length == 3) add("F5", "十二归", repeats.Append(group.Key).ToArray());
        }
        foreach (int[] pair in FourSeasSubsets(links.Count, 2)) {
            var left = links[pair[0]];
            var right = links[pair[1]];
            int a = units[left.run].Head, b = units[right.run].Head, k = units[left.pung].Head, m = units[right.pung].Head;
            bool sameSuit = a / 10 == b / 10;
            if (sameSuit && left.run == right.run) add("F6", "双边高", new[] { left.run, left.pung, right.pung });
            if (sameSuit && left.pung == right.pung && (a - k) * (b - m) < 0)
                add("F6", "双飞燕", new[] { left.run, left.pung, right.run });
            int[] used = {left.run, left.pung, right.run, right.pung};
            if (used.Distinct().Count() != 4) continue;
            add("F6", "双连丁", used);
            if (!sameSuit) continue;
            var usedRanks = Enumerable.Range(a, 3).Concat(Enumerable.Range(b, 3)).Append(k).Append(m).OrderBy(rank => rank).ToArray();
            if (usedRanks.SequenceEqual(Enumerable.Range(usedRanks[0], 8))) add("F6", "四连丁", used);
            if (k < a) { (a, b) = (b, a); (k, m) = (m, k); }
            if (k != a + 3 || m != b - 1) continue;
            int shift = m - a;
            if (shift >= 0 && shift <= 2) add("F6", "玉璧", used);
            if (shift == -1) {
                add("F6", "玉琮", used);
                for (int i = 0; i < units.Length; i++)
                    if (units[i].Kind == 'q' && units[i].Head == a + 1) add("F6", "大中华", used.Append(i).ToArray());
            }
        }
        for (int length = 3; length <= 4; length++) {
            foreach (int[] indexes in FourSeasSubsets(units.Length, length)) {
                var group = indexes.Select(i => units[i]).ToArray();
                if (group.Any(u => !Suited(u.Head))) continue;
                int[] ranks = group.Select(u => u.Head % 10).OrderBy(rank => rank).ToArray();
                int first = ranks[0], suit = group[0].Head / 10;
                int suitCount = group.Select(u => u.Head / 10).Distinct().Count();
                bool sequence = group.All(u => u.Kind == 's'), pung = group.All(u => u.Pung);
                bool continuous = ranks.SequenceEqual(Enumerable.Range(first, length));
                bool identical = ranks.All(rank => rank == first);
                if (suitCount == 1 && sequence) {
                    if (identical) add("F1", length == 3 ? "三同顺" : "四同顺", indexes);
                    if (continuous) {
                        add("F2", length == 3 ? "三步高" : "四步高", indexes);
                        if (length == 4) AddWithPair("F2", "银梯", suit * 10 + first - 1, suit * 10 + first + 6);
                    }
                    if (ranks.SequenceEqual(new[] { 1, 4, 7 })) add("F3", "一条龙", indexes);
                    if (ranks.SequenceEqual(new[] { 1, 3, 5, 7 })) add("F3", "连环龙", indexes);
                    if (ranks.SequenceEqual(new[] { 1, 1, 7, 7 })) AddWithPair("F3", "双龙会", suit * 10 + 5);
                }
                if (suitCount == 1 && pung && continuous) {
                    add("F4", length == 3 ? "三连刻" : "四连刻", indexes);
                    if (length == 4) AddWithPair("F4", "金梯", suit * 10 + first - 1, suit * 10 + first + 4);
                }
                bool twoPungsAndPair = group.Count(u => u.Pung) == 2 && group.Any(u => u.Kind == 'q');
                if (length == 3 && suitCount == 1 && twoPungsAndPair && continuous
                    && Math.Abs(group.First(u => u.Pung).Head - group.Last(u => u.Pung).Head) == 1)
                    add("F4", "小三连刻", indexes);
                if (length == 3 && suitCount == 3) {
                    if (identical && sequence) add("G1", "三色同顺", indexes);
                    if (identical && pung) add("G1", "三同刻", indexes);
                    if (identical && twoPungsAndPair) add("G1", "小三同刻", indexes);
                    if (sequence && ranks.SequenceEqual(new[] { 1, 4, 7 })) add("G2", "花龙", indexes);
                    if (pung && continuous) add("G2", "三色连刻", indexes);
                }
                void AddWithPair(string category, string name, params int[] faces) {
                    for (int i = 0; i < units.Length; i++)
                        if (units[i].Kind == 'q' && faces.Contains(units[i].Head)) add(category, name, indexes.Append(i).ToArray());
                }
            }
        }
    }
}
