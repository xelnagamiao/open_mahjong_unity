using System.Collections.Generic;

/// <summary>长沙番文本：小胡/大胡分类 + 鸟牌/中鸟条目的牌名格式化。</summary>
internal static class ChangshaFanText {
    public static readonly Dictionary<string, string> FanToDisplayChangsha = new Dictionary<string, string> {
        {"小胡", "基础"},
        {"碰碰胡", "大胡"},
        {"将将胡", "大胡"},
        {"清一色", "大胡"},
        {"全求人", "大胡"},
        {"七小对", "大胡"},
        {"豪华七小对", "大胡"},
        {"天胡", "大胡"},
        {"地胡", "大胡"},
        {"海底", "大胡"},
        {"杠上开花", "大胡"},
        {"杠上炮", "大胡"},
        {"抢杠胡", "大胡"},
    };

    public static string FormatChangshaTileName(int tileId) {
        int suit = tileId / 10;
        int rank = tileId % 10;
        string rankName = rank switch {
            1 => "一",
            2 => "二",
            3 => "三",
            4 => "四",
            5 => "五",
            6 => "六",
            7 => "七",
            8 => "八",
            9 => "九",
            _ => null,
        };
        string suitName = suit switch {
            1 => "万",
            2 => "筒",
            3 => "条",
            _ => null,
        };
        return rankName != null && suitName != null ? $"{rankName}{suitName}" : tileId.ToString();
    }

    public static bool IsChangshaTileId(int tileId) {
        int suit = tileId / 10;
        int rank = tileId % 10;
        return suit >= 1 && suit <= 3 && rank >= 1 && rank <= 9;
    }

    public static bool IsChangshaRule(string rule) {
        return !string.IsNullOrEmpty(rule)
            && rule.StartsWith("changsha", System.StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryParseChangshaTileId(string text, out int tileId) {
        tileId = 0;
        if (string.IsNullOrEmpty(text)) return false;
        string item = text.Trim();
        int equalsIndex = item.IndexOf('=');
        if (equalsIndex >= 0) item = item.Substring(0, equalsIndex);
        if (int.TryParse(item, out int parsed) && IsChangshaTileId(parsed)) {
            tileId = parsed;
            return true;
        }
        if (item.Length != 2) return false;
        int rank = item[0] switch {
            '一' => 1, '二' => 2, '三' => 3, '四' => 4, '五' => 5,
            '六' => 6, '七' => 7, '八' => 8, '九' => 9, _ => 0,
        };
        int suit = item[1] switch {
            '万' => 1, '筒' => 2, '条' => 3, _ => 0,
        };
        if (rank == 0 || suit == 0) return false;
        tileId = suit * 10 + rank;
        return true;
    }

    /// <summary>长沙扎鸟指示牌：只读协议 / 牌谱 tick 里的 ID，不再从「鸟牌:」番种反解。</summary>
    public static int[] ResolveBirdTiles(IReadOnlyList<int> recordedBirds) {
        List<int> birds = CopyValidBirds(recordedBirds);
        return birds.Count == 0 ? null : birds.ToArray();
    }

    private static List<int> CopyValidBirds(IReadOnlyList<int> tiles) {
        var result = new List<int>();
        if (tiles == null) return result;
        for (int i = 0; i < tiles.Count; i++) {
            if (IsChangshaTileId(tiles[i])) result.Add(tiles[i]);
        }
        return result;
    }

    public static string FormatChangshaBirdFanName(string fanName) {
        if (string.IsNullOrEmpty(fanName)) return fanName;
        string prefix = null;
        string payload = null;
        if (fanName.StartsWith("鸟牌:")) {
            prefix = "鸟牌:";
            payload = fanName.Substring("鸟牌:".Length);
        } else if (fanName.StartsWith("中鸟:")) {
            prefix = "中鸟:";
            payload = fanName.Substring("中鸟:".Length);
        }
        if (prefix == null || string.IsNullOrEmpty(payload) || payload == "无") return fanName;

        string[] parts = payload.Split(',');
        for (int i = 0; i < parts.Length; i++) {
            string item = parts[i].Trim();
            int equalsIndex = item.IndexOf('=');
            if (equalsIndex >= 0) item = item.Substring(0, equalsIndex);
            if (int.TryParse(item, out int tileId)) {
                parts[i] = FormatChangshaTileName(tileId);
            } else {
                parts[i] = item;
            }
        }
        return prefix + string.Join(",", parts);
    }

    public static bool IsBirdEntry(string fanName) {
        return !string.IsNullOrEmpty(fanName)
            && (fanName.StartsWith("鸟牌:")
                || fanName.StartsWith("中鸟:")
                || fanName.StartsWith("中鸟x")
                || fanName.StartsWith("扎鸟倍数:"));
    }

    public static string FanName(string subRule, string fanName) => FormatChangshaBirdFanName(fanName);

    /// <summary>总计栏：长沙按分计，两栏都是"x分"。</summary>
    public static SettlementTotalDisplay SettlementTotal(SettlementTotalQuery q) {
        return new SettlementTotalDisplay { FanText = $"{q.HuScore}分", ScoreText = $"{q.HuScore}分" };
    }

    public static string FanValue(string subRule, string fanName) {
        if (IsBirdEntry(fanName)) return "结算";
        if (subRule == ChangshaGameState.ExchangeSixSubRule) {
            if (fanName == "小胡" || fanName == "四喜") return "2分";
            if (fanName == "豪华七小对" || fanName == "无对十三将" || fanName == "全幺九") return "2大";
            if (fanName == "双豪华七小对") return "3大";
            if (fanName == "三豪华七小对") return "4大";
            if (FanToDisplayChangsha.ContainsKey(fanName) || fanName == "报听" || fanName == "明牌"
                || fanName == "十三将" || fanName == "闷杠") return "1大";
            // 整组说明与逐付款分解已经含实际底分和鸟倍数，不再当成未知单番名显示0番。
            return "按组结算";
        }
        return FanToDisplayChangsha.TryGetValue(fanName, out string display) ? display : "0番";
    }

    public static string ScoreboardFanText(SettlementTotalQuery q) => $"{q.HuScore}分";

    public static string RoundName(int round) => $"第{round}局";

    /// <summary>长沙房间 game_round 为风圈数，展示成实际局数。</summary>
    public static string MaxRoundText(int gameRound) {
        switch (gameRound) {
            case 1: return "4局";
            case 2: return "8局";
            case 4: return "16局";
            default: return $"未知({gameRound})";
        }
    }

    /// <summary>换六张携带自定义局数时直接展示实际局数，否则沿用风圈换算。</summary>
    public static string MaxRoundText(RoomInfo room) {
        if (room != null && room.sub_rule == ChangshaGameState.ExchangeSixSubRule
            && room.exchange_round_count.HasValue && room.exchange_round_count.Value > 0) {
            return $"{room.exchange_round_count.Value}局";
        }
        return MaxRoundText(room != null ? room.game_round : 0);
    }

    /// <summary>局内与回放统一从 GameInfo.detailed_config 读取换六张自定义局数。</summary>
    public static string MaxRoundInfoText(GameInfo info) {
        if (info != null && info.sub_rule == ChangshaGameState.ExchangeSixSubRule) {
            var settings = ChangshaRuleSettings.FromGameInfo(info);
            if (settings.exchange_round_count.HasValue && settings.exchange_round_count.Value > 0) {
                return $"{settings.exchange_round_count.Value}局";
            }
        }
        return MaxRoundText(info != null ? info.max_round : 0);
    }
}
