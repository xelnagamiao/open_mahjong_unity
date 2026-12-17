using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>Presentation of public spectator metadata; never infers teams from seating.</summary>
public static class SpectatorRoomPresentation {
    public static SpectatorInfo[] GroupMatches(IEnumerable<SpectatorInfo> source) {
        var all = (source ?? Array.Empty<SpectatorInfo>()).Where(item => item != null).ToArray();
        foreach (var item in all) item.paired_tables = null;
        return all.GroupBy(item => string.IsNullOrEmpty(item.match_id) ? "game:" + item.gamestate_id : "match:" + item.match_id)
            .Select(group => {
                var ordered = group.OrderBy(item => item.table_id == "open" ? 0 : 1).ToArray();
                var first = ordered[0];
                if (!string.IsNullOrEmpty(first.match_id)) first.paired_tables = ordered;
                return first;
            }).ToArray();
    }
    public enum RoomFilter { All, Custom, Ranked }
    public enum FormatFilter { All, Individual, Doubles }
    public static readonly string[] TierKeys = { "", "mcrpl", "advanced", "intermediate", "beginner", "elo" };

    public static string RoundProgress(SpectatorInfo info) {
        if (info?.current_round == null || info.current_round <= 0) return "—/—";
        string total = !info.total_rounds.HasValue || info.total_rounds < 0 ? "—"
            : info.total_rounds == 0 ? "不限" : info.total_rounds.Value.ToString();
        string rule = !string.IsNullOrEmpty(info.sub_rule) ? info.sub_rule : info.rule ?? "";
        // These families' general hooks read the active game. Use this row's explicit variant instead.
        if (rule == "guobiao" || rule.StartsWith("guobiao/", StringComparison.Ordinal))
            rule = rule == "guobiao/sanma" ? rule : "guobiao/standard";
        else if (rule == "riichi" || rule.StartsWith("riichi/", StringComparison.Ordinal))
            rule = (rule == "riichi/sanma" || rule == "riichi/kansai") ? rule : "riichi/standard";
        string round = RoundTextDictionary.GetRoundName(rule, info.current_round.Value);
        if (round.StartsWith("第", StringComparison.Ordinal))
            return $"第{info.current_round.Value}/{total}{round[round.Length - 1]}";

        if (round.EndsWith("局", StringComparison.Ordinal)) round = round.Substring(0, round.Length - 1);
        string match = total;
        if (info.total_rounds > 0) {
            int players = MahjongPlayerCount.ForSubRule(rule);
            match = info.total_rounds.Value % players == 0 &&
                RoundTextDictionary.MaxRoundText.TryGetValue(info.total_rounds.Value / players, out string name)
                ? name : $"{total}副";
        }
        return $"{round}/{match}";
    }

    public static bool IsRanked(SpectatorInfo info) => info != null &&
        (string.Equals(info.room_type, "match", StringComparison.OrdinalIgnoreCase) ||
         string.IsNullOrEmpty(info.room_type) && !string.IsNullOrEmpty(info.match_queue_type));

    public static string Tier(SpectatorInfo info) {
        if (!IsRanked(info)) return "";
        foreach (string key in TierKeys) {
            if (key.Length == 0) continue;
            if (string.Equals(info.match_tier, key, StringComparison.OrdinalIgnoreCase)) return key;
        }
        foreach (string token in (info.match_queue_type ?? "").ToLowerInvariant().Split('_'))
            foreach (string key in TierKeys) if (key.Length > 0 && token == key) return key;
        return "";
    }

    public static bool IsDoubles(SpectatorInfo info) => info != null &&
        (info.sub_rule == "sichuan/doubles" || info.sub_rule == "sichuan/xueliu_doubles" ||
         info.sub_rule == "sichuan/doubles_duplicate" || info.sub_rule == "sichuan/xueliu_doubles_duplicate");

    public static Color32 TeamBackground(int team) =>
        team == 0 ? new Color32(38, 60, 83, 255) : new Color32(78, 40, 45, 255);

    public static bool HasTeams(SpectatorInfo info) {
        if (!IsDoubles(info) || info.team_by_player_index == null || info.team_by_player_index.Length != 4) return false;
        int blue = 0, red = 0;
        foreach (int team in info.team_by_player_index) { if (team == 0) blue++; else if (team == 1) red++; }
        return blue == 2 && red == 2;
    }

    public static int Priority(SpectatorInfo info) {
        if (!IsRanked(info)) return -1;
        switch (Tier(info)) {
            case "mcrpl": return 5;
            case "advanced": return 4;
            case "intermediate": return 3;
            case "beginner": return 2;
            case "elo": return 1;
            default: return 0;
        }
    }

    public static bool Matches(SpectatorInfo info, RoomFilter room, string tier, FormatFilter format) {
        if (info == null) return false;
        if (room == RoomFilter.Ranked && !IsRanked(info) || room == RoomFilter.Custom && IsRanked(info)) return false;
        if (!string.IsNullOrEmpty(tier) && Tier(info) != tier) return false;
        return format == FormatFilter.All || (format == FormatFilter.Doubles ? IsDoubles(info) : !IsDoubles(info));
    }

    // Same hues as the authored ranked lobby cards.
    public static Color Accent(SpectatorInfo info) {
        switch (Tier(info)) {
            case "mcrpl": return new Color32(255, 3, 0, 255);
            case "advanced": return new Color32(255, 143, 0, 255);
            case "intermediate": return new Color32(56, 162, 176, 255);
            case "beginner": case "elo": return new Color32(85, 144, 98, 255);
            default: return new Color32(144, 144, 144, 255);
        }
    }
}
