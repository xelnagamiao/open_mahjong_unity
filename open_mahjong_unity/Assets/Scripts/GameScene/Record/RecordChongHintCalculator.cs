using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 牌谱铳牌/自摸提示：听牌计算、放铳危险牌、下一摸预测。
/// </summary>
public static class RecordChongHintCalculator {
  private static Dictionary<GameRecordManager.RecordPlayer, HashSet<int>> _stepRonWaitsCache;

  /// <summary>开启单步牌谱铳牌提示缓存，避免同一回放步内对每名玩家重复计算 4 次。</summary>
  public static void BeginStepCache() {
    _stepRonWaitsCache = new Dictionary<GameRecordManager.RecordPlayer, HashSet<int>>(4);
  }

  public static void EndStepCache() {
    _stepRonWaitsCache = null;
  }

  /// <summary>合并所有未退场玩家的普通点和待牌（用于牌山铳牌标红）。</summary>
  public static HashSet<int> ComputeDangerTiles(
    Dictionary<string, GameRecordManager.RecordPlayer> players,
    string roomRule,
    IDictionary<string, object> detailedConfig = null, string subRule = null,
    Func<GameRecordManager.RecordPlayer, RecordTipsContext> tipsContext = null) {
    var danger = new HashSet<int>();
    if (RuleRegistry.Resolve(roomRule, subRule)?.ShowsRonDangerHints == false) return danger;
    if (players == null || string.IsNullOrEmpty(roomRule)) return danger;

    foreach (var kv in players) {
      if (kv.Value == null || kv.Value.isHu || kv.Value.IsPeida) continue;
      foreach (int tileId in ComputeRonWaitingTilesForPlayer(kv.Value, roomRule, detailedConfig, subRule, tipsContext)) {
        danger.Add(tileId);
      }
    }
    return danger;
  }

  /// <summary>
  /// 某玩家手牌上的放铳危险牌：仅统计其他玩家的待牌（不含自身听牌，避免误标自摸张）。
  /// </summary>
  public static HashSet<int> ComputeRonDangerForHandOwner(
    Dictionary<string, GameRecordManager.RecordPlayer> players,
    string handOwnerPosition,
    string roomRule,
    IDictionary<string, object> detailedConfig = null, string subRule = null,
    Func<GameRecordManager.RecordPlayer, RecordTipsContext> tipsContext = null) {
    var danger = new HashSet<int>();
    if (RuleRegistry.Resolve(roomRule, subRule)?.ShowsRonDangerHints == false) return danger;
    if (players == null || string.IsNullOrEmpty(roomRule) || string.IsNullOrEmpty(handOwnerPosition)) {
      return danger;
    }

    foreach (var kv in players) {
      if (kv.Key == handOwnerPosition) continue;
      if (kv.Value == null || kv.Value.isHu || kv.Value.IsPeida) continue;
      foreach (int tileId in ComputeRonWaitingTilesForPlayer(kv.Value, roomRule, detailedConfig, subRule, tipsContext)) {
        danger.Add(tileId);
      }
    }
    return danger;
  }

  private static HashSet<int> ComputeRonWaitingTilesForPlayer(
    GameRecordManager.RecordPlayer player, string roomRule,
    IDictionary<string, object> detailedConfig, string subRule,
    Func<GameRecordManager.RecordPlayer, RecordTipsContext> tipsContext) {
    if (_stepRonWaitsCache != null && player != null && _stepRonWaitsCache.TryGetValue(player, out var cached)) {
      return cached;
    }
    var waiting = ComputeWaitingTilesForPlayer(player, roomRule, detailedConfig, subRule);
    RuleManifest manifest = RuleRegistry.Resolve(roomRule, subRule);
    if (waiting.Count == 0 || manifest?.RecordDangerUsesWaitHint != true) {
      if (_stepRonWaitsCache != null && player != null) _stepRonWaitsCache[player] = waiting;
      return waiting;
    }

    RecordTipsContext ctx = tipsContext?.Invoke(player) ?? new RecordTipsContext {
      RoomRule = roomRule, SubRule = subRule ?? manifest.DefaultSubRule,
      HepaiLimit = manifest.DefaultHepaiLimit, CurrentRound = 1,
      SelfPlayerIndex = player.playerIndex, SelfDingqueSuit = player.dingqueSuit,
      ReadyQualification = player.readyQualification,
      SelfHuapaiList = player.huapaiList, SelfCombinationMasks = player.combinationMasks,
      SelfTags = new List<string>(player.tagList ?? new List<string>()),
      DetailedConfig = detailedConfig != null ? new Dictionary<string, object>(detailedConfig) : null,
      PlayersByPosition = new Dictionary<string, RecordTipsPlayerVisible> {
        { "self", new RecordTipsPlayerVisible { DiscardTiles = player.discardTiles, CombinationTiles = player.combinationTiles } },
      },
    };
    var result = new HashSet<int>();
    foreach (WaitHintQuery query in RecordWaitHintCalculator.BuildQueries(
      ctx, NormalizeHandForTingpai(player, roomRule, subRule), new List<int>(waiting))) {
      if ((manifest.RecordDangerQualification?.Invoke(query) ?? true)
          && RuleTips.DescribeWaitingTile(manifest, query)?.CanRon == true) {
        result.Add(TileIdOrder.Normalize(query.HepaiTile));
      }
    }
    if (_stepRonWaitsCache != null && player != null) _stepRonWaitsCache[player] = result;
    return result;
  }

  public static HashSet<int> ComputeWaitingTilesForPlayer(
    GameRecordManager.RecordPlayer player,
    string roomRule,
    IDictionary<string, object> detailedConfig = null, string subRule = null) {
    if (player == null) return new HashSet<int>();

    List<int> handForCheck = NormalizeHandForTingpai(player, roomRule, subRule);
    if (handForCheck == null) return new HashSet<int>();

    List<string> combinations = player.combinationTiles ?? new List<string>();
    HashSet<int> waitingTiles = RuleTips.ComputeWaiting(roomRule, subRule, new TingpaiQuery {
      Hand = handForCheck,
      PlayerIndex = player.playerIndex,
      Melds = combinations,
      MeldMasks = player.combinationMasks,
      DetailedConfig = detailedConfig as Dictionary<string, object>
        ?? (detailedConfig != null ? new Dictionary<string, object>(detailedConfig) : null),
      ExcludedSuit = player.dingqueSuit,
      RecordPlayerIndex = player.playerIndex,
    });

    if (roomRule == "duocai" || subRule?.StartsWith("duocai/") == true) return waitingTiles;
    var normalized = new HashSet<int>();
    foreach (int tileId in waitingTiles) {
      normalized.Add(TileIdOrder.Normalize(tileId));
    }
    return normalized;
  }

  public static List<int> NormalizeHandForTingpai(
    GameRecordManager.RecordPlayer player, string roomRule, string subRule = null) {
    if (player == null) return null;
    var manifest = RuleRegistry.Resolve(roomRule, subRule);
    return manifest?.RecordTipsHand != null ? manifest.RecordTipsHand(player)
      : NormalizeHandForTingpai(player.tileList);
  }

  /// <summary>
  /// 听牌 API 需要不含和牌张的手牌；刚摸牌未切时去掉最后一张（摸牌位）。
  /// </summary>
  public static List<int> NormalizeHandForTingpai(List<int> handTiles) {
    if (handTiles == null || handTiles.Count == 0) return null;

    int count = handTiles.Count;
    if ((count - 1) % 3 == 0) {
      return new List<int>(handTiles);
    }
    if (count % 3 == 2) {
      var trimmed = new List<int>(handTiles);
      trimmed.RemoveAt(trimmed.Count - 1);
      return trimmed;
    }
    return null;
  }

  /// <summary>摸切预测使用当前规则的有效座位、实际剩余牌序及保留牌尾；不预演未来鸣牌或补花。</summary>
  public static void ComputeMoqieZimoDrawOriginalIndices(GameRecordManager mgr, ICollection<int> outIndices) {
    outIndices?.Clear();
    if (mgr == null || outIndices == null) return;
    mgr.ComputeRecordDrawForecast(outIndices, 6);
  }

  public static void TryInferRecordDingqueSuit(GameRecordManager.RecordPlayer player) {
    if (player == null || player.dingqueSuit != 0) return;

    int missingSuit = 0;
    int missingCount = 0;
    for (int suit = 1; suit <= 3; suit++) {
      if (!PlayerHasSuit(player, suit)) {
        missingCount++;
        missingSuit = suit;
      }
    }
    if (missingCount == 1) {
      player.dingqueSuit = missingSuit;
    }
  }

  private static bool PlayerHasSuit(GameRecordManager.RecordPlayer player, int suit) {
    foreach (int tileId in player.tileList) {
      if (tileId / 10 == suit) return true;
    }
    foreach (string combo in player.combinationTiles) {
      if (GameRecordMeldCodec.NormalizeCombinationTileId(combo) / 10 == suit) return true;
    }
    return false;
  }
}
