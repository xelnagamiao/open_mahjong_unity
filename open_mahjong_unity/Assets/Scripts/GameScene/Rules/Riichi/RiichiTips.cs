using System.Collections.Generic;
using Riichi;
using System.Linq;
using UnityEngine;

/// <summary>
/// 日麻听牌与和牌张提示：本地完整计番，先按荣和上下文算，不成立再按自摸重算；
/// 标签只展示番数（役满直接显示"役满 / x倍役满"）。
/// </summary>
internal static class RiichiTips {
    public static HashSet<int> Tingpai(TingpaiQuery q) {
        bool countMelds = q.DetailedConfig != null && q.DetailedConfig.TryGetValue("tenpai_owned_tiles", out var scope)
            && scope?.ToString() == "all";
        var waits = RiichiExternal.TingpaiCheck(q.Hand, q.Melds ?? new List<string>(), false, countMelds);
        string rule = q.SubRule ?? GameSession.Current.SubRule;
        if (rule == "riichi/kansai" && q.Hand.Count == 13) {
            var odd = q.Hand.GroupBy(RiichiTileUtil.Normalize).Where(g => g.Count() % 2 == 1).ToList();
            if (odd.Count == 1) waits.Add(odd[0].Key);
        }
        if (rule == "riichi/sanma" || rule == "riichi/kansai") waits.RemoveWhere(tile => tile >= 12 && tile <= 18);
        return waits;
    }

    public static WaitTileHint Describe(WaitHintQuery q) {
        var ronContext = BuildContext(q, isTsumo: false);
        RiichiHandResult ron = RiichiExternal.WaitHintHepaiCheck(
            q.HandWithWin, q.Melds, q.HepaiTile, ronContext);
        if (ron.MeetsWinRequirements(q.HepaiLimit, ronContext.MinimumWinScore)) {
            return WaitTileHint.Ron(FormatLabel(ron, ronContext));
        }
        var tsumoContext = BuildContext(q, isTsumo: true);
        RiichiHandResult tsumo = RiichiExternal.WaitHintHepaiCheck(
            q.HandWithWin, q.Melds, q.HepaiTile, tsumoContext);
        return tsumo.MeetsWinRequirements(q.HepaiLimit, ronContext.MinimumWinScore)
            ? WaitTileHint.TsumoOnly(FormatLabel(tsumo, tsumoContext))
            : WaitTileHint.None(ron.Score > 0 || tsumo.Score > 0 ? "未起和" : "无役");
    }

    private static RiichiHandContext BuildContext(WaitHintQuery q, bool isTsumo) {
        string subRule = q.SubRule ?? GameSession.Current.SubRule;
        bool kansai = subRule == "riichi/kansai";
        var ctx = new RiichiHandContext {
            IsKansai = kansai,
            IsAotenjou = subRule == "riichi/aotenjou",
            ExtractedNorth = q.Record?.SelfHuapaiList ?? q.SelfFlowers,
            IsTsumo = isTsumo,
            HasOpenTanyao = true,
            CombinationMasks = q.MeldMasks,
            PlayerWind = RiichiTileUtil.East + q.SelfIndex,
            RoundWind = RiichiTileUtil.East + Mathf.Max(0, (q.CurrentRound - 1) / (kansai || q.SubRule == "riichi/sanma" ? 3 : 4)) % 4,
            IsSanma = kansai || q.SubRule == "riichi/sanma",
            NukiCount = (q.Record?.SelfHuapaiList ?? q.SelfFlowers)?.Count ?? 0,
            MinimumYakuHan = q.HepaiLimit,
            // 里宝仅立直者在和牌时才能看到；提示阶段不计（服务端仍以结算为准）
            UraDoraIndicators = new List<int>(),
        };
        ctx.ApplyRuleOptions(q.DetailedConfig);
        if (kansai) {
            ctx.DoubleYakuman = false;
            ctx.MultipleYakuman = true;
            ctx.IsSanma = true;
            ctx.MinimumWinScore = 0;
        }

        if (q.Record != null) {
            if (kansai) {
                var seats = q.Record.PlayersByPosition;
                ctx.IsIppatsu = q.Record.SelfTags?.Contains("ippatsu") == true;
                ctx.IsRenhou = !isTsumo && q.SelfIndex != 0 && !q.PendingCutTileId.HasValue &&
                    seats != null && seats.TryGetValue("self", out var self) &&
                    self.DiscardTiles?.Count == 0 && seats.Values.All(p =>
                        !(p?.HuapaiTiles?.Count > 0) && !(p?.CombinationTiles?.Count > 0));
            }
            ctx.IsRiichi = q.Record.SelfIsRiichi;
            ctx.IsDaburuRiichi = q.Record.SelfIsDaburuRiichi;
            ctx.RedDora = q.Record.RedDora;
            ctx.DoraIndicators = q.Record.DoraIndicators != null ? new List<int>(q.Record.DoraIndicators) : new List<int>();
            return ctx;
        }

        TableMirror mirror = TableMirror.Current;
        ctx.IsRenhou = kansai && !isTsumo && q.SelfIndex != 0 && !q.PendingCutTileId.HasValue
            && IsDaburuRiichiCandidate(mirror);
        string[] selfTags = mirror.Info("self")?.tag_list;
        if (selfTags != null) {
            foreach (string tag in selfTags) {
                if (tag == "riichi") ctx.IsRiichi = true;
                else if (tag == "daburu_riichi") { ctx.IsDaburuRiichi = true; ctx.IsRiichi = true; }
                else if (tag == "ippatsu") ctx.IsIppatsu = true;
            }
        }
        if (RiichiCutSelectionController.Instance != null && RiichiCutSelectionController.Instance.IsActive) {
            ctx.IsPendingRiichi = true;
            if (!ctx.IsRiichi) {
                ctx.IsRiichi = true;
                ctx.IsDaburuRiichi = IsDaburuRiichiCandidate(mirror);
            }
        }

        RiichiGameState state = RiichiGameState.Active;
        ctx.DoraIndicators = new List<int>();
        if (state != null) {
            ctx.RedDora = state.RedDora;
            ctx.DoraIndicators.AddRange(state.DoraIndicators);
            ctx.DoraIndicators.AddRange(state.KanDoraIndicators);
        }
        return ctx;
    }

    /// <summary>两立直条件：自家尚无理论弃牌，且其他玩家均无吃碰明杠。</summary>
    private static bool IsDaburuRiichiCandidate(TableMirror mirror) {
        var selfOrigin = mirror.Info("self")?.discard_origin_tiles;
        if (selfOrigin != null && selfOrigin.Count > 0) return false;
        foreach (string pos in new[] { "self", "left", "top", "right" }) {
            if (mirror.Info(pos)?.huapai_list?.Count > 0) return false;
            var combos = mirror.Info(pos)?.combination_tiles;
            if (combos == null) continue;
            foreach (string combo in combos) {
                if (combo.Length == 0) continue;
                char sign = combo[0];
                if (sign == 's' || sign == 'k' || sign == 'g' || sign == 'G') return false;
            }
        }
        return true;
    }

    private static string FormatLabel(RiichiHandResult result, RiichiHandContext context = null) {
        if (result == null || !result.IsValid) return "无役";
        if (context != null && context.IsAotenjou) {
            return result.Han > 0 ? $"{result.Han}番" : "无役";
        }
        if (result.YakumanMultiplier >= 2) return $"{result.YakumanMultiplier}倍役满";
        if (result.YakumanMultiplier == 1) return "役满";
        if (result.Han <= 0) return "无役";
        return $"{result.Han}番";
    }
}
