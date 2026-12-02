using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 和牌倒牌策略入口：按规则与 hu_class 选择展示方式，委托 Game3DManager 执行 3D 演出。
/// </summary>
public static partial class HepaiRevealDirector {
    public static IEnumerator Play(
        int hepaiPlayerIndex,
        int[] hepaiPlayerHand,
        string huClass,
        string[] huFan,
        bool isQianggang = false,
        int? ronDiscarderIndex = null,
        int hepaiTile = 0,
        bool keepDiscardForLaterWinner = false) {
        if (hepaiPlayerHand == null || hepaiPlayerHand.Length == 0) {
            yield break;
        }
        if (!NormalGameStateManager.Instance.indexToPosition.TryGetValue(hepaiPlayerIndex, out string winnerPos)) {
            yield break;
        }

        string ruleKey = ResolveLiveRuleKey();
        if (ChangshaFanText.IsChangshaRule(ruleKey)) {
            // 长沙公开补牌与倒牌共用四张实体池，实时结算也要等队列回收后再展示。
            yield return Game3DManager.Instance.PrepareChangshaOpenKongHuReveal();
        }
        string discardPos = NormalGameStateManager.Instance.lastDiscardPlayerPosition;
        HepaiPresentationRequest request = BuildRequestCore(winnerPos, huClass, hepaiPlayerHand, huFan, ruleKey, discardPos);
        ConfigureHongqueWinningTile(request, hepaiTile);
        ConfigureRuleSpecificRonRequest(request, ruleKey, isQianggang, ronDiscarderIndex, hepaiTile);
        ConfigureScopedRonSource(request, isQianggang, keepDiscardForLaterWinner);
        ManifestOf(ruleKey)?.AdjustHepaiPresentation?.Invoke(request, isQianggang);
        ConfigureLiveHandHandoff(request);
        yield return Game3DManager.Instance.PlayHepaiHandReveal(request);
        // 错和续局的手牌恢复在 ready 结束后由 NormalGameStateManager.TryResumeAfterCuoheContinue 统一处理
    }

    public static IEnumerator PlayMany(Dictionary<int, int[]> playerHands, string huClass, bool isQianggang = false) {
        if (playerHands == null || playerHands.Count == 0) yield break;
        List<HepaiPresentationRequest> requests = new List<HepaiPresentationRequest>();
        foreach (KeyValuePair<int, int[]> item in playerHands) {
            if (item.Value == null || item.Value.Length == 0) continue;
            if (!NormalGameStateManager.Instance.indexToPosition.TryGetValue(item.Key, out string winnerPos)) continue;
            string ruleKey = ResolveLiveRuleKey();
            var request = BuildRequestCore(winnerPos, huClass, item.Value, null, ruleKey,
                NormalGameStateManager.Instance.lastDiscardPlayerPosition);
            ManifestOf(ruleKey)?.AdjustHepaiPresentation?.Invoke(request, isQianggang);
            ConfigureLiveHandHandoff(request);
            requests.Add(request);
        }
        yield return Game3DManager.Instance.PlayMultipleHepaiHandReveals(requests);
    }

    private static void ConfigureLiveHandHandoff(HepaiPresentationRequest request) {
        if (request.WinnerPosition == "self") {
            request.OnHandReady = () => RoundEndPresentation.Instance?.HideSelfGameplayControl(false);
        }
    }

    /// <summary>虹雀自摸张可以在宣和前入杠；剩余手牌没有该张时不能把其末张伪装成新摸入张。</summary>
    internal static bool HongqueDrawWasConsumed(string rule, string huClass, int[] hand, int actualWinningTile) {
        return actualWinningTile != 0 && huClass == "hu_self"
            && string.Equals(ManifestOf(rule)?.RuleId, "hongque", System.StringComparison.OrdinalIgnoreCase)
            && System.Array.IndexOf(hand ?? System.Array.Empty<int>(), actualWinningTile) < 0;
    }

    internal static void ConfigureHongqueWinningTile(HepaiPresentationRequest request, int actualWinningTile) {
        if (request == null || request.HuClass != "hu_self" || actualWinningTile == 0
            || !string.Equals(ManifestOf(request.RecordRule)?.RuleId, "hongque", System.StringComparison.OrdinalIgnoreCase)) return;
        int index = System.Array.LastIndexOf(request.HepaiPlayerHand ?? System.Array.Empty<int>(), actualWinningTile);
        request.HepaiTile = actualWinningTile;
        if (HongqueDrawWasConsumed(request.RecordRule, request.HuClass, request.HepaiPlayerHand, actualWinningTile)) {
            request.WinTileMode = HepaiWinTilePresentMode.WholeHandReveal;
            return;
        }
        if (index != request.HepaiPlayerHand.Length - 1) {
            var hand = new List<int>(request.HepaiPlayerHand);
            hand.RemoveAt(index);
            hand.Add(actualWinningTile);
            request.HepaiPlayerHand = hand.ToArray();
        }
    }

    public static HepaiPresentationRequest BuildRequest(string winnerPosition, string huClass, int[] hand, string[] huFan) {
        string ruleKey = ResolveLiveRuleKey();
        string discardPos = NormalGameStateManager.Instance.lastDiscardPlayerPosition;
        return BuildRequestCore(winnerPosition, huClass, hand, huFan, ruleKey, discardPos);
    }

    internal static HepaiPresentationRequest BuildRequestCore(
        string winnerPosition,
        string huClass,
        int[] hand,
        string[] huFan,
        string ruleKey,
        string discardPlayerPosition) {
        bool isCuohe = ContainsCuohe(huFan);
        bool travelsFromRiver = RonWinTileTravelsFromRiver(ruleKey);
        bool isSelfDraw = huClass == "hu_self";

        HepaiWinTilePresentMode mode;
        var source = ManifestOf(ruleKey)?.SpecialWinTileSource?.Invoke(huFan) ?? RuleManifest.WinTileSource.Ordinary;
        int hepaiTile = source != RuleManifest.WinTileSource.NoTile && hand != null && hand.Length > 0
            ? hand[hand.Length - 1] : 0;
        if (isSelfDraw && source != RuleManifest.WinTileSource.Ordinary) {
            // 冲宝的结算快照末张是独立指示牌；桌面只推倒实际持有的牌。起手四飞的快照全是暗手。
            if (source == RuleManifest.WinTileSource.Indicator && hand != null && hand.Length > 0)
                System.Array.Resize(ref hand, hand.Length - 1);
            mode = HepaiWinTilePresentMode.WholeHandReveal;
        }
        else if (ManifestOf(ruleKey)?.SettlementHasNoWinTile?.Invoke(huFan) == true) {
            mode = HepaiWinTilePresentMode.RonInstantThenPause;
        }
        else if (isSelfDraw) {
            mode = HepaiWinTilePresentMode.TsumoTravel;
        }
        else if (travelsFromRiver && !isCuohe) {
            mode = HepaiWinTilePresentMode.GuobiaoRonTravelFromRiver;
        }
        else {
            mode = HepaiWinTilePresentMode.RonInstantThenPause;
        }

        return new HepaiPresentationRequest {
            HepaiPlayerIndex = -1,
            WinnerPosition = winnerPosition,
            HuClass = huClass,
            HepaiPlayerHand = hand,
            WinTileMode = mode,
            RestoreMidGameAfterReveal = false,
            DiscardPlayerPosition = discardPlayerPosition,
            HepaiTile = hepaiTile,
            IsCuoheRon = isCuohe,
            RecordRule = ruleKey,
        };
    }

    private static string ResolveLiveRuleKey() {
        var gsm = NormalGameStateManager.Instance;
        if (gsm == null) return "";
        if (ManifestOf(gsm.roomRule)?.RonDiscardTravelSubRule != null) {
            string subRule = gsm.subRule;
            if (string.IsNullOrEmpty(subRule) && RuleRegistry.Current?.RuleId == gsm.roomRule)
                subRule = RuleRegistry.CurrentSubRule;
            if (ManifestOf(subRule)?.RuleId == gsm.roomRule) return subRule;
        }
        if (!string.IsNullOrEmpty(gsm.roomRule)) return gsm.roomRule;
        return gsm.subRule ?? "";
    }

    /// <summary>ruleKey 可能是 room_rule（"guobiao"）也可能是 sub_rule（"guobiao/standard"），两种都按清单解析。</summary>
    internal static RuleManifest ManifestOf(string ruleKey) {
        if (string.IsNullOrEmpty(ruleKey)) return null;
        ruleKey = ruleKey.ToLowerInvariant();
        return RuleRegistry.Resolve(ruleKey, ruleKey);
    }

    /// <summary>和牌张是否从河里飘回手（RuleManifest.RonWinTileTravelsFromRiver）。</summary>
    internal static bool RonWinTileTravelsFromRiver(string ruleKey) {
        var manifest = ManifestOf(ruleKey);
        if (manifest == null) return false;
        string subRule = ruleKey == manifest.RuleId ? manifest.DefaultSubRule : ruleKey;
        return manifest.RonWinTileTravelsFromRiver
            || (manifest.RonDiscardTravelSubRule != null && manifest.RonDiscardTravelSubRule == subRule);
    }

    internal static void ConfigureScopedRonSource(HepaiPresentationRequest request, bool isQianggang, bool keepDiscardForLaterWinner) {
        if (request.WinTileMode != HepaiWinTilePresentMode.GuobiaoRonTravelFromRiver
            || ManifestOf(request.RecordRule)?.RonDiscardTravelSubRule == null) return;
        if (isQianggang || keepDiscardForLaterWinner) {
            request.WinTileMode = HepaiWinTilePresentMode.RonInstantThenPause;
            request.KeepRonDiscardForLaterWinner = !isQianggang && keepDiscardForLaterWinner;
        }
    }

    private static bool ContainsCuohe(string[] huFan) {
        if (huFan == null) return false;
        for (int i = 0; i < huFan.Length; i++) {
            if (huFan[i] == "错和") return true;
        }
        return false;
    }

    /// <summary>四川血战·中途和牌：按 hu_class / multiRon / 抢杠 选择补花区摆牌策略。</summary>
    public static HepaiPresentationRequest BuildSichuanMidGameRequest(
        string winnerPosition,
        string huClass,
        int hepaiTile,
        bool multiRon,
        int? ronDiscarderIndex,
        bool recycleDiscard,
        bool isQianggang = false) {
        HepaiWinTilePresentMode mode;
        if (huClass == "hu_self") {
            mode = HepaiWinTilePresentMode.SichuanZimoToBuhuaFaceDown;
        } else if (multiRon) {
            // 一炮多响：透明克隆，保留河牌/加杠牌直至最后回收
            mode = HepaiWinTilePresentMode.SichuanRonMultiToBuhua;
        } else {
            mode = HepaiWinTilePresentMode.SichuanRonSingleToBuhua;
        }

        return new HepaiPresentationRequest {
            WinnerPosition = winnerPosition,
            HuClass = huClass,
            HepaiTile = hepaiTile,
            WinTileMode = mode,
            RecycleDiscardAfterPresent = recycleDiscard,
            IsQianggang = isQianggang,
            DiscardPlayerPosition = TableMirror.Current.ResolveRonDiscarderSeat(ronDiscarderIndex),
        };
    }

    public static IEnumerator PlaySichuanMidGame(
        int hepaiPlayerIndex,
        string huClass,
        int hepaiTile,
        bool multiRon,
        int? ronDiscarderIndex,
        bool recycleDiscard,
        bool isQianggang = false) {
        if (!NormalGameStateManager.Instance.indexToPosition.TryGetValue(hepaiPlayerIndex, out string winnerPos)) {
            yield break;
        }

        HepaiPresentationRequest request = BuildSichuanMidGameRequest(
            winnerPos, huClass, hepaiTile, multiRon, ronDiscarderIndex, recycleDiscard, isQianggang);
        yield return Game3DManager.Instance.PlaySichuanMidGameHu(request);
    }

    /// <summary>
    /// 花胡的最终结算仍使用 hu_self、hu_first 等普通 hu_class，以保留自摸、付款关系和倒牌语义，本身只属于动作文字与音效的展示差异。
    /// 现场结算与牌谱复现共用此入口，因此在这里按规则分派到台湾模块，可以避免修改结算协议与牌谱格式，也避免两个调用方各自重复判断。
    /// 具体花胡条件仍由 TaiwanExternal 负责，通用流程不解释台湾馆规。
    /// </summary>
    public static string ResolveHuPresentationAction(
        string ruleKey,
        string huClass,
        IList<string> fanNames,
        IDictionary<string, object> detailedConfig) {
        var hook = ManifestOf(ruleKey)?.HuPresentationAction;
        return hook != null ? hook(huClass, fanNames, detailedConfig) : huClass;
    }
}
