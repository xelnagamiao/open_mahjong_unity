using System;
using System.Collections.Generic;
using Riichi;

/// <summary>
/// 吃碰杠组合掩码编解码与手牌删牌工具（对局 / 牌谱 / 四规则共用）。
/// 掩码格式：[flag, tileId, flag, tileId, ...]
/// flag=0 手牌侧 / flag=1 河牌来源 / flag=2 暗杠 / flag=3 加杠 / flag=4 空位。
/// 备用显示 sign=101 明面叠牌 / sign=102 暗面叠牌，参见 MeldStackLayout；现行规则不生成它们。
/// </summary>
public static class GameRecordMeldCodec {
    public static int HandTileCount(string recordAction) => recordAction == "g" ? 3 : 2;
    public const int AngangHandTileCount = 4;

    /// <summary>
    /// 暗杠 tick 解析并删牌：现行格式 [ag, norm, T|F, id0..id3]（可另附 gs 等延伸段）。
    /// 旧牌谱缺少真实 ID 时按归一化从手牌删 4 张。
    /// </summary>
    public static List<int> ResolveAngangRemovedTiles(
        IReadOnlyList<string> tick,
        List<int> tileList,
        int angangTileId,
        bool isMoGang) {
        if (tick == null || tick.Count < 3 + AngangHandTileCount) {
            // 旧牌谱无 4 张真实 ID：按归一化从手牌删 4 张，避免跳转/步进直接抛错。
            return RemoveNTilesByNormalized(tileList, angangTileId, AngangHandTileCount, preferDrawSlotFirst: isMoGang);
        }
        var stored = new List<int>(AngangHandTileCount);
        for (int i = 3; i < 3 + AngangHandTileCount; i++) {
            stored.Add(ParseTickInt(tick, i));
        }
        RemoveExactTilesFromList(tileList, stored);
        return stored;
    }

    public static void RemoveExactTilesFromList(List<int> tileList, IReadOnlyList<int> tileIds) {
        if (tileList == null || tileIds == null) return;
        foreach (int tid in tileIds) {
            int idx = tileList.IndexOf(tid);
            if (idx >= 0) tileList.RemoveAt(idx);
        }
    }

    /// <summary>从掩码提取须从手牌删除的真实牌 ID（跳过 flag=1 的河牌来源位）。</summary>
    public static List<int> ExtractHandTilesFromMask(int[] mask) {
        var handTiles = new List<int>();
        if (mask == null) return handTiles;
        for (int i = 0; i + 1 < mask.Length; i += 2) {
            if (mask[i] == 1 || MeldStackLayout.IsStack(mask[i])) continue;
            int tid = mask[i + 1];
            if (tid > 10) handTiles.Add(tid);
        }
        return handTiles;
    }

    /// <summary>取掩码中首个指定 flag 对应的 tileId；未找到返回 null。</summary>
    public static int? ExtractTileByFlag(int[] mask, int flag) {
        if (mask == null) return null;
        for (int i = 0; i + 1 < mask.Length; i += 2) {
            if (mask[i] == flag && mask[i + 1] > 10) return mask[i + 1];
        }
        return null;
    }

    /// <summary>副露 key（k/g/s/G + tileId）中的牌 id 归一化，赤 5 → 普通 5。</summary>
    public static int NormalizeCombinationTileId(string combinationKey) {
        if (string.IsNullOrEmpty(combinationKey) || combinationKey.Length < 2) return 0;
        if (!int.TryParse(combinationKey.Substring(1), out int tileId)) return 0;
        return RiichiTileUtil.Normalize(tileId);
    }

    public static string BuildCombinationKey(char prefix, int tileId) {
        return $"{prefix}{RiichiTileUtil.Normalize(tileId)}";
    }

    /// <summary>按归一化牌种匹配副露（k105 与 k15 视为同一刻子）。</summary>
    public static int FindCombinationIndex(IList<string> combinationTiles, string targetCombo) {
        if (combinationTiles == null || string.IsNullOrEmpty(targetCombo) || targetCombo.Length < 2) {
            return -1;
        }
        char wantPrefix = targetCombo[0];
        int wantNorm = NormalizeCombinationTileId(targetCombo);
        for (int i = 0; i < combinationTiles.Count; i++) {
            string combo = combinationTiles[i];
            if (string.IsNullOrEmpty(combo) || combo.Length < 2 || combo[0] != wantPrefix) continue;
            if (NormalizeCombinationTileId(combo) == wantNorm) return i;
        }
        return -1;
    }

    /// <summary>加杠 3D 位置字典 key：河牌/加杠牌 id 归一化后查表（105 与 15 等同）。</summary>
    public static int NormalizeMeldsLookupTileId(int tileId) {
        return RiichiTileUtil.Normalize(tileId);
    }

    /// <summary>按归一化点数统计手牌张数（日麻赤 5 与普通 5 合并计数）。</summary>
    public static int CountNormalizedTiles(IEnumerable<int> handTiles, int normalizedTile) {
        int norm = RiichiTileUtil.Normalize(normalizedTile);
        int count = 0;
        foreach (int t in handTiles) {
            if (RiichiTileUtil.Normalize(t) == norm) count++;
        }
        return count;
    }

    /// <summary>
    /// 从手牌列表移除 count 张归一化值为 normalizedTile 的牌，返回被移除的真实 ID 列表。
    /// preferDrawSlotFirst：摸杠时优先移除末张（与服务器 remove_angang_tiles / resolve_is_mo_gang 一致）。
    /// 删除顺序：先精确 ID，再赤宝归一化匹配（与服务器 _remove_by_normal 一致）。
    /// </summary>
    public static List<int> RemoveNTilesByNormalized(
        List<int> tileList,
        int normalizedTile,
        int count,
        bool preferDrawSlotFirst = false) {
        var removed = new List<int>();
        if (tileList == null || count <= 0) return removed;
        int norm = RiichiTileUtil.Normalize(normalizedTile);

        if (preferDrawSlotFirst && tileList.Count > 0
            && RiichiTileUtil.Normalize(tileList[tileList.Count - 1]) == norm) {
            removed.Add(tileList[tileList.Count - 1]);
            tileList.RemoveAt(tileList.Count - 1);
        }

        while (removed.Count < count) {
            int idx = FindRemoveIndex(tileList, norm, preferExact: true);
            if (idx < 0) idx = FindRemoveIndex(tileList, norm, preferExact: false);
            if (idx < 0) break;
            removed.Add(tileList[idx]);
            tileList.RemoveAt(idx);
        }
        return removed;
    }

    /// <summary>
    /// 加杠从手牌移除 1 张：优先 actualJia（mask flag=3 / 服务端 actual_jia，含赤宝 105），
    /// 再按归一化牌种匹配（105 与 15 等价）；摸杠时优先末张槽位。
    /// </summary>
    public static List<int> RemoveOneJiagangTile(
        List<int> tileList,
        int? actualJiaTileId,
        int normalizedHint,
        bool preferDrawSlotFirst = false) {
        var removed = new List<int>();
        if (tileList == null || tileList.Count == 0) return removed;
        int norm = RiichiTileUtil.Normalize(normalizedHint);

        if (preferDrawSlotFirst && tileList.Count > 0) {
            int last = tileList[tileList.Count - 1];
            if ((actualJiaTileId.HasValue && last == actualJiaTileId.Value)
                || RiichiTileUtil.Normalize(last) == norm) {
                removed.Add(last);
                tileList.RemoveAt(tileList.Count - 1);
                return removed;
            }
        }

        if (actualJiaTileId.HasValue) {
            int idx = tileList.IndexOf(actualJiaTileId.Value);
            if (idx >= 0) {
                removed.Add(tileList[idx]);
                tileList.RemoveAt(idx);
                return removed;
            }
        }

        return RemoveNTilesByNormalized(tileList, norm, 1, preferDrawSlotFirst: false);
    }

    /// <summary>用实际移除的 4 张牌构建暗杠掩码（含赤宝真实 ID）。</summary>
    public static int[] BuildAngangMaskFromRemoved(IReadOnlyList<int> removedTiles, string rule, IReadOnlyList<string> tick = null) {
        var custom=RuleRegistry.Resolve(rule,rule)?.ReplayConcealedKongMask;
        if (custom!=null && removedTiles!=null && removedTiles.Count==4) return custom(rule,removedTiles);
        int r0 = removedTiles != null && removedTiles.Count > 0 ? removedTiles[0] : 0;
        int r1 = removedTiles != null && removedTiles.Count > 1 ? removedTiles[1] : r0;
        int r2 = removedTiles != null && removedTiles.Count > 2 ? removedTiles[2] : r0;
        int r3 = removedTiles != null && removedTiles.Count > 3 ? removedTiles[3] : r0;
        if (tick?.Count > 7 && tick[7] == "visible" && RuleRegistry.Resolve(rule, rule)?.RuleId == "xiangshan")
            return new[] { 2, r0, 0, r1, 0, r2, 2, r3 };
        if (!string.IsNullOrEmpty(rule) && RuleRegistry.Resolve(rule, rule)?.FaceDownAnkan == true) {
            return new[] { 0, r0, 0, r1, 0, r2, 0, r3 };
        }
        if (RuleRegistry.Resolve(rule, rule)?.PeekAnkan == true) {
            return new[] { 2, r0, 0, r1, 0, r2, 2, r3 };
        }
        return new[] { 2, r0, 2, r1, 2, r2, 2, r3 };
    }

    /// <summary>
    /// 从 tick 解析手牌侧真实 ID。
    /// 格式：吃/碰 [code, mingpai, player, h1, h2]；杠 [code, mingpai, player, h1, h2, h3]
    /// </summary>
    public static List<int> ResolveHandTiles(IReadOnlyList<string> tick, string recordAction, int mingpaiTileId) {
        if (!DuocaiTileVisual.IsCurrent(mingpaiTileId) && HongqueTileVisual.IsHongqueId(mingpaiTileId)) {
            // 虹雀允许任意长度的合法组；当前 tick 的余下字段都是实际手牌 ID。
            var stored = new List<int>();
            if (tick == null || tick.Count < 5)
                throw new System.InvalidOperationException("虹雀鸣牌记录缺少完整手牌。");
            for (int i = 3; i < tick.Count; i++) {
                int tile = ParseTickInt(tick, i);
                if (!HongqueTileVisual.IsHongqueId(tile))
                    throw new System.InvalidOperationException("虹雀鸣牌记录包含无效牌 ID。");
                stored.Add(tile);
            }
            return stored;
        }
        int expected = HandTileCount(recordAction);
        if (tick != null && tick.Count >= 3 + expected) {
            var stored = new List<int>(expected);
            for (int i = 3; i < 3 + expected; i++) {
                stored.Add(ParseTickInt(tick, i));
            }
            return stored;
        }
        // 旧牌谱无手牌真实 ID：按被鸣牌归一化推断（赤 5 可能对不齐，仅用于回放兼容）。
        var fallback = new List<int>(expected);
        for (int i = 0; i < expected; i++) {
            fallback.Add(mingpaiTileId);
        }
        return fallback;
    }

    public static string BuildCombinationTarget(string recordAction, int mingpaiTileId) {
        int norm = RiichiTileUtil.Normalize(mingpaiTileId);
        if (recordAction == "cl") return $"s{norm - 1}";
        if (recordAction == "cm") return $"s{norm}";
        if (recordAction == "cr") return $"s{norm + 1}";
        if (recordAction == "p") return $"k{norm}";
        return $"g{norm}";
    }

    public static int[] BuildMingpaiMask(string recordAction, int mingpaiTileId,
        IReadOnlyList<int> handTiles, string relativeToDiscardPlayer) {
        if (!DuocaiTileVisual.IsCurrent(mingpaiTileId) && HongqueTileVisual.IsHongqueId(mingpaiTileId)) {
            var mask = new List<int> { 1, mingpaiTileId };
            foreach (int tile in handTiles) { mask.Add(0); mask.Add(tile); }
            return mask.ToArray();
        }
        int r1 = handTiles[0];
        int r2 = handTiles[1];
        if (recordAction == "p" || recordAction == "cl" || recordAction == "cm" || recordAction == "cr") {
            if (relativeToDiscardPlayer == "left") return new[] { 1, mingpaiTileId, 0, r1, 0, r2 };
            if (relativeToDiscardPlayer == "right") return new[] { 0, r1, 0, r2, 1, mingpaiTileId };
            return new[] { 0, r1, 1, mingpaiTileId, 0, r2 };
        }

        int r3 = handTiles[2];
        if (relativeToDiscardPlayer == "left") {
            return new[] { 1, mingpaiTileId, 0, r1, 0, r2, 0, r3 };
        }
        if (relativeToDiscardPlayer == "right") {
            return new[] { 0, r1, 0, r2, 0, r3, 1, mingpaiTileId };
        }
        return new[] { 0, r1, 1, mingpaiTileId, 0, r2, 0, r3 };
    }

    /// <summary>
    /// 三人桌左右两家在几何上正对。协议/牌谱仍按行牌顺序保存来源，只有桌面摆牌时
    /// 将两家互鸣的来源牌移到中间；不改权威 mask，也不改和牌面板中的本家视角副露。
    /// </summary>
    public static int[] ForTableDisplay(int[] mask, string callerPosition, int playerCount) {
        if (playerCount != 3 || mask == null || mask.Length % 2 != 0
                || (callerPosition != "left" && callerPosition != "right")) return mask;
        var hand = new List<int>();
        var claimed = new List<int>();
        var added = new List<int>();
        int sourceSlot = -1;
        for (int i = 0; i < mask.Length; i += 2) {
            switch (mask[i]) {
                case 0: hand.Add(0); hand.Add(mask[i + 1]); break;
                case 1:
                    if (sourceSlot >= 0) return mask;
                    sourceSlot = hand.Count / 2;
                    claimed.Add(1); claimed.Add(mask[i + 1]);
                    break;
                case 3: added.Add(3); added.Add(mask[i + 1]); break;
                default: return mask; // 暗杠和特殊规则的显示 sign 保持原样。
            }
        }
        if (claimed.Count != 2 || (hand.Count != 4 && hand.Count != 6)
                || added.Count > 2 || (added.Count > 0 && hand.Count != 4)) return mask;
        bool acrossEmptySeat = callerPosition == "right" ? sourceSlot == hand.Count / 2 : sourceSlot == 0;
        if (!acrossEmptySeat) return mask;
        added.AddRange(claimed); // 加杠牌始终跟随原碰的来源牌。
        hand.InsertRange(2, added);
        return hand.ToArray();
    }

    private static int FindRemoveIndex(List<int> tileList, int norm, bool preferExact) {
        if (preferExact) {
            for (int i = 0; i < tileList.Count; i++) {
                if (tileList[i] == norm) return i;
            }
            return -1;
        }
        for (int i = 0; i < tileList.Count; i++) {
            if (RiichiTileUtil.Normalize(tileList[i]) == norm) return i;
        }
        return -1;
    }

    private static int ParseTickInt(IReadOnlyList<string> tick, int index) {
        if (tick == null || index < 0 || index >= tick.Count || string.IsNullOrEmpty(tick[index])) {
            return 0;
        }
        return int.TryParse(tick[index].Trim(), out int value) ? value : 0;
    }
}
