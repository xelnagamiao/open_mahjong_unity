using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

/// <summary>
/// 立直麻将牌谱回放：宝牌/场供。仍是 GameRecordManager partial，文件在族目录。
/// </summary>
public partial class GameRecordManager {
    internal RuleReplayModule CreateRiichiReplayModule() => new RuleReplayModule {
        ReservedWallTiles = 14,
        Reset = () => washizuRecordOrders.Clear(),
        Clear = () => washizuRecordOrders.Clear(),
        InitializePlayers = InitializeWashizuRecordOrders,
        ApplyBeforeMutation = ApplyWashizuOrderTick,
        AfterVisibleMutation = RefreshWashizuOrderTick,
        AfterSilentMutation = RefreshWashizuOrderTick,
        StateActions = { "wo" },
        SilentActions = { "wo" },
        ConsumeWallTile = action => {
            if (IsKansaiRecord() && (action == "gd" || action == "nd")) recordDeadWallCount--;
            if (!IsWashizuRecord()) return false;
            // Washizu kan replacements share the front pool with ordinary draws.
            if (currentTilesList.Count > 0) {
                consumedFromFront++; currentTilesList.RemoveAt(0); currentOriginalIndices.RemoveAt(0);
            }
            return true;
        },
        GetVisibleIndicators = () => recordRiichiDoraIndicators,
    };

    private bool IsKansaiRecord() => ReadGameTitleString(gameRecord?.gameTitle, "sub_rule", "") == "riichi/kansai";
    private bool IsSanmaRecord() => ReadGameTitleString(gameRecord?.gameTitle, "sub_rule", "") == "riichi/sanma";
    private int RecordPlayerCount => MahjongPlayerCount.ForSubRule(ReadGameTitleString(gameRecord?.gameTitle, "sub_rule", ""));
    /// <summary>当前推演节点对应的场供立直棒数（开局值 + 宣告立直 - 和牌收走）。</summary>
    private int recordRiichiSticks;
    private int recordInitialRiichiSticks;

    /// <summary>是否已在本局推演中经过「和牌收走场供」节点（用于 3D 立直棒与场供计数一致）。</summary>
    private bool recordRiichiTenbousClearedAfterHu;

    private bool IsRiichiRuleRecord() {
        return RecordManifest()?.RecordTracksRiichiField == true;
    }

    public bool IsVisibleRecordDora(int tile) {
        if (gameRecord?.gameTitle != null && !ReadGameTitleBool(gameRecord.gameTitle, "dora_tips", true))
            return false;
        if (RecordRuleManifest?.RuleId == DuocaiGameState.RuleId) {
            bool isDuocaiRiichi = recordDuocaiInfo?.variant == "riichi"
                || (string.IsNullOrEmpty(recordDuocaiInfo?.variant) && ReadGameTitleString(gameRecord?.gameTitle, "sub_rule", "") == "duocai/riichi");
            return isDuocaiRiichi && RiichiDoraHints.MatchesDuocai(tile, recordDuocaiInfo?.indicators);
        }
        if (!IsRiichiRuleRecord() || gameRecord?.gameTitle == null) return false;
        bool red = !gameRecord.gameTitle.TryGetValue("red_dora", out object value)
            || !bool.TryParse(value?.ToString(), out bool enabled) || enabled;
        if (IsKansaiRecord() && (tile == 44 || Riichi.RiichiTileUtil.IsKansaiColor(tile))) return true;
        return RiichiDoraHints.Matches(tile, recordRiichiDoraIndicators, IsSanmaRecord() || IsKansaiRecord(), red);
    }

    /// <summary>采用起手分的规则由牌谱读取原始座位分数。</summary>
    private int[] GetRecordStartingScoresByOriginal() {
        var scores = new int[4];
        bool fourSeas = ReadGameTitleString(gameRecord?.gameTitle, "sub_rule", "") == RegionalTurnGameState.FourSeas;
        if ((!IsRiichiRuleRecord() && !IsHongKongRecord() && !fourSeas && RecordRuleManifest?.RuleId != "vietnamese"
            && RecordRuleManifest?.RuleId != "duocai") || gameRecord?.gameTitle == null) return scores;
        var gt = gameRecord.gameTitle;
        if (gt.TryGetValue("starting_scores", out object arrObj)) {
            if (arrObj is JArray arr && arr.Count >= RecordPlayerCount) {
                for (int i = 0; i < RecordPlayerCount; i++) scores[i] = Convert.ToInt32(arr[i]);
                return scores;
            }
            if (arrObj is IList<object> list && list.Count >= RecordPlayerCount) {
                for (int i = 0; i < RecordPlayerCount; i++) scores[i] = Convert.ToInt32(list[i]);
                return scores;
            }
        }
        int uniform = ReadRecordStartingScoreUniform(gt);
        for (int i = 0; i < RecordPlayerCount; i++) scores[i] = uniform;
        return scores;
    }

    /// <summary>牌谱统一起手分；须写入 starting_score，缺失返回 0。</summary>
    private static int ReadRecordStartingScoreUniform(Dictionary<string, object> gt) {
        int explicitScore = ReadGameTitleInt(gt, "starting_score", -1);
        return explicitScore >= 0 ? explicitScore : 0;
    }

    /// <summary>截至指定局开始前各 original 座位的累计分（含起手分）。</summary>
    private int[] BuildCumulativeScoresBeforeRound(int roundIndex) {
        int[] cumulativeByOrig = GetRecordStartingScoresByOriginal();
        if (gameRecord?.gameRound?.rounds == null) return cumulativeByOrig;
        for (int r = 1; r < roundIndex; r++) {
            if (gameRecord.gameRound.rounds.TryGetValue(r, out Round prevRound) &&
                prevRound.scoreChanges != null && prevRound.scoreChanges.Count >= RecordPlayerCount) {
                for (int p = 0; p < RecordPlayerCount; p++) cumulativeByOrig[p] += prevRound.scoreChanges[p];
            }
        }
        return cumulativeByOrig;
    }

    /// <summary>
    /// 将宝牌/场供重置为本局开局状态：首张宝牌由牌山倒数第 6 张推导，场供取自 round.riichi 元数据。
    /// </summary>
    private void ResetRecordRiichiFieldState(Round roundData) {
        recordRiichiDoraIndicators.Clear();
        recordRiichiSticks = 0;
        recordInitialRiichiSticks = 0;
        recordRiichiTenbousClearedAfterHu = false;
        // 所有规则的初始化/跳转都会调用这里；非日麻不能把暗牌山当作公开宝牌。
        if (!IsRiichiRuleRecord()) return;
        if (IsKansaiRecord()) recordDeadWallCount = 10;
        if (IsWashizuRecord()) {
            if (roundData?.washizu?.dora_indicators != null)
                recordRiichiDoraIndicators.AddRange(roundData.washizu.dora_indicators);
            recordDeadWallCount = roundData?.washizu?.dead_wall_count ?? 13;
        } else if (roundData?.riichi?.doraMarker >= 10) {
            recordRiichiDoraIndicators.Add(roundData.riichi.doraMarker);
        } else if (roundData?.tilesList != null && roundData.tilesList.Count >= 6) {
            recordRiichiDoraIndicators.Add(roundData.tilesList[roundData.tilesList.Count - (IsKansaiRecord() ? 10 : 6)]);
        }
        recordRiichiSticks = roundData?.riichi?.riichiSticks ?? 0;
        recordInitialRiichiSticks = recordRiichiSticks;
    }

    private void ApplyRecordRiichiDoraTick(int doraTile) {
        if (IsKansaiRecord()) recordDeadWallCount += 2;
        if (IsWashizuRecord() && currentTilesList.Count > 0) {
            int index = currentTilesList.Count-1;
            consumedBackIndices.Add(currentOriginalIndices[index]);
            currentTilesList.RemoveAt(index);currentOriginalIndices.RemoveAt(index);
            recordDeadWallCount--;
        }
        recordRiichiDoraIndicators.Add(doraTile);
    }

    private void ApplyRecordRiichiFinalScores() {
        if (!IsRiichiRuleRecord() || gameRecord?.gameTitle == null) return;
        foreach (int round in gameRecord.gameRound.rounds.Keys) if (round > currentRoundIndex) return;
        if (!gameRecord.gameTitle.TryGetValue("riichi_final_scores", out object raw)) return;
        JArray scores = raw as JArray;
        if (scores == null || scores.Count != RecordPlayerCount) return;
        var deltas = new Dictionary<int, int>();
        foreach (var player in recordPlayerList) {
            deltas[player.playerIndex] = (int)scores[player.originalPlayerIndex] - player.score;
        }
        ApplyScoreDeltas(deltas, out _, out _);
        recordRiichiSticks = ReadGameTitleInt(gameRecord.gameTitle, "riichi_final_sticks", recordRiichiSticks);
        recordRiichiTenbousClearedAfterHu = true;
    }

    private void ApplyRecordRiichiDeclare(int playerIndex) {
        recordRiichiSticks++;
        ApplyScoreDeltas(new Dictionary<int, int> { [playerIndex] = -1000 }, out _, out _);
    }

    private void ApplyRecordRiichiSettlement(List<string> tick) {
        if (HuFanContainsCuohe(ParseHuFanList(tick, 5))) {
            recordRiichiSticks = recordInitialRiichiSticks;
            recordRiichiTenbousClearedAfterHu = true;
        } else {
            ApplyRecordRiichiSticksCollected(tick.Count > 11 ? ParseTickInt(tick, 11) : 0);
        }
    }

    private void ApplyRecordRiichiSticksCollected(int collected) {
        if (collected > 0) {
            recordRiichiSticks = 0;
            recordRiichiTenbousClearedAfterHu = true;
        }
    }

    /// <summary>将推演后的宝牌/本场/场供同步到 RoundPanel。</summary>
    private void RefreshRecordRiichiIndicators() {
        DoraTileSheen.RefreshAll();
        if (!IsRiichiRuleRecord() || RoundPanel.Instance == null) return;
        if (!gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundData)) return;

        int honba = roundData.riichi?.honba ?? 0;
        RoundPanel.Instance.RefreshIndicators(RiichiGameState.RuleId,
            RoundIndicatorDisplay.Riichi(honba, recordRiichiSticks, recordRiichiDoraIndicators));
    }
}
