using System.Collections;
using UnityEngine;

/// <summary>牌谱/观战回放和牌 3D 演出入口。</summary>
public static partial class HepaiRevealDirector {
    public static bool IsRecordShowCardsExpanded(string winnerPosition) {
        return RecordSetting.Instance.IsShowCardsMode;
    }

    public static HepaiPresentationRequest BuildRecordRequest(
        string winnerPosition,
        string huClass,
        int[] hand,
        string[] huFan,
        string recordRule,
        bool showCardsExpanded,
        int hepaiTile,
        string discardPlayerPosition) {
        HepaiPresentationRequest request = BuildRequestCore(
            winnerPosition, huClass, hand, huFan, recordRule, discardPlayerPosition);
        request.IsRecordShowCardsExpanded = showCardsExpanded;
        request.RecordRule = recordRule;
        if (hepaiTile > 0 && (request.WinTileMode != HepaiWinTilePresentMode.WholeHandReveal || request.HepaiTile > 0))
            request.HepaiTile = hepaiTile;
        ConfigureHongqueWinningTile(request, hepaiTile);
        ConfigureRuleSpecificRecordRequest(request, recordRule, huFan);
        if (ChangshaFanText.IsChangshaRule(recordRule)) {
            // 展开模式重建权威和牌快照，显示可胡补牌，并替换同一赢家上一张荣和牌。
            request.RestoreRecordHandFromSnapshot = true;
        }
        return request;
    }

    public static IEnumerator PlayRecord(HepaiPresentationRequest request) {
        if (request == null) {
            yield break;
        }
        // Replay may add its authoritative rob-kong flag after BuildRecordRequest.
        ConfigureScopedRonSource(request, request.IsQianggang, request.KeepRonDiscardForLaterWinner);
        ManifestOf(request.RecordRule)?.AdjustHepaiPresentation?.Invoke(request, request.IsQianggang);
        yield return Game3DManager.Instance.PlayRecordHepaiReveal(request);
    }
}
