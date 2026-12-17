using System.Collections.Generic;

/// <summary>Use only currently public indicators. Ura indicators and future replay ticks never enter here.</summary>
public static class RiichiDoraHints {
    public static bool Matches(int physicalTile, IEnumerable<int> indicators, bool sanma, bool redDora) {
        int tile = TileIdOrder.Normalize(physicalTile);
        if (tile < 11 || tile > 47 || tile % 10 == 0) return false;
        if (redDora && Riichi.RiichiTileUtil.IsRedFive(physicalTile)) return true;
        if (indicators == null) return false;
        foreach (int physicalIndicator in indicators) {
            int indicator = TileIdOrder.Normalize(physicalIndicator);
            if (indicator < 11 || indicator > 47 || indicator % 10 == 0) continue;
            int dora = sanma && indicator == 11 ? 19 : Riichi.RiichiTileUtil.DoraFromIndicator(indicator);
            if (dora == tile) return true;
        }
        return false;
    }

    public static bool MatchesDuocai(int physicalTile, IEnumerable<int> indicators) {
        if (indicators == null) return false;
        if (DuocaiTiles.Joker(physicalTile)) {
            foreach (int indicator in indicators) if (DuocaiTiles.Joker(indicator)) return true;
            return false;
        }
        int tile = DuocaiTiles.Face(physicalTile);
        if (tile < 11 || tile > 47 || tile % 10 == 0) return false;
        foreach (int indicator in indicators) {
            if (DuocaiTiles.Joker(indicator)) continue;
            int indFace = DuocaiTiles.Face(indicator);
            if (indFace < 11 || indFace > 47 || indFace % 10 == 0) continue;
            if (DuocaiTiles.Dora(indicator) == tile) return true;
        }
        return false;
    }

    public static bool IsDora(int tile) {
        var record = GameRecordManager.Instance;
        if (record && record.isActiveAndEnabled) return record.IsVisibleRecordDora(tile);
        if (!GameSession.Current.DoraTips) return false;
        string ruleId = RuleRegistry.Current?.RuleId;
        if (ruleId == DuocaiGameState.RuleId) {
            var info = DuocaiGameState.Active?.Info ?? DuocaiTableIndicators.DisplayedInfo;
            bool isDuocaiRiichi = info?.variant == "riichi"
                || (string.IsNullOrEmpty(info?.variant) && RuleRegistry.CurrentSubRule == "duocai/riichi");
            return isDuocaiRiichi && MatchesDuocai(tile, info?.indicators);
        }
        if (ruleId != RiichiGameState.RuleId) return false;
        var state = RiichiGameState.Active;
        if (state == null) return false;
        bool kansai = RuleRegistry.CurrentSubRule == "riichi/kansai";
        if (kansai && (Riichi.RiichiTileUtil.IsKansaiColor(tile) || tile == 44)) return true;
        bool sanma = kansai || RuleRegistry.CurrentSubRule == "riichi/sanma";
        return Matches(tile, state.DoraIndicators, sanma, state.RedDora)
            || Matches(tile, state.KanDoraIndicators, sanma, false);
    }
}
