using System;
using System.Collections.Generic;

public partial class GameRecordManager {
    private IRuleReplayHandler activeReplayHandler;
    private RuleReplayModule recordReplayModule;
    private RuleManifest recordReplayManifest;
    private string recordReplaySubRule;
    private int recordDeadWallCount;
    private string recordDeadWallMode;
    private string recordConsumedRonRiverPosition;

    private void DisposeActiveReplayHandler() {
        recordReplayModule?.Clear?.Invoke();
        activeReplayHandler?.Dispose();
        activeReplayHandler = null;
        recordReplayModule = null;
        recordReplayManifest = null;
        recordReplaySubRule = null;
    }

    private RuleManifest RecordRuleManifest => RuleRegistry.Resolve(
        ReadGameTitleString(gameRecord?.gameTitle, "rule", ""),
        ReadGameTitleString(gameRecord?.gameTitle, "sub_rule", ""));

    // The handler belongs to this manager, not RuleRegistry.Current (a live game
    // can coexist with a record). Changing rule/subrule releases the old caches.
    private RuleReplayModule RecordReplay {
        get {
            RuleManifest manifest = RecordRuleManifest;
            string subRule = ReadGameTitleString(gameRecord?.gameTitle, "sub_rule", "");
            if (recordReplayModule == null || recordReplayManifest != manifest || recordReplaySubRule != subRule) {
                recordReplayModule?.Clear?.Invoke();
                activeReplayHandler?.Dispose();
                activeReplayHandler = null;
                recordReplayManifest = manifest;
                recordReplaySubRule = subRule;
                if (manifest?.CreateReplayHandler != null) {
                    activeReplayHandler = manifest.CreateReplayHandler(this);
                    recordReplayModule = activeReplayHandler?.BuildModule() ?? CreateStandardReplayModule();
                } else {
                    recordReplayModule = manifest?.ReplayFactory?.Invoke(this) ?? CreateStandardReplayModule();
                }
            }
            return recordReplayModule;
        }
    }

    internal RuleReplayModule CreateStandardReplayModule(int reservedWallTiles = 0) =>
        new RuleReplayModule { ReservedWallTiles = reservedWallTiles };

    private void ResetRecordRuleState() {
        RuleReplayModule module = RecordReplay;
        recordDeadWallCount = module.ReservedWallTiles;
        recordDeadWallMode = "";
        recordConsumedRonRiverPosition = null;
        module.Reset?.Invoke();
        initialRecordReservedWallCount = System.Math.Max(0, currentTilesList.Count - GetRecordRemainTiles());
    }

    private List<string> NormalizeRecordRuleTick(List<string> tick) =>
        RecordReplay.NormalizeTick?.Invoke(tick) ?? tick;

    private bool ApplyRecordRuleActionBeforeMutation(IReadOnlyList<string> tick) {
        if (tick == null || tick.Count == 0) return false;
        if (RecordReplay.ApplyBeforeMutation?.Invoke(tick) == true) return true;
        if (RecordRuleManifest?.SupportsRobbedAddedKongSource == true
            || RecordRuleManifest?.PublicReadyStateReplay == true)
            RestoreTaiwanRobbedJiagangForRecord(tick);
        if (RecordRuleManifest?.PublicReadyStateReplay != true || tick[0] != "state") return false;
        ApplyTaiwanRecordStateTick(tick);
        return true;
    }

    private int ResolveRecordActingPlayerIndex(List<string> tick, string action, int fallback, int lastDiscard) {
        int actor = GameRecordJsonDecoder.ResolveRecordActingPlayerIndex(tick, action, fallback);
        return RecordReplay.ActingPlayer?.Invoke(tick, actor, lastDiscard) ?? actor;
    }

    private int ResolveRecordRuleNextPlayer(IReadOnlyList<string> tick, int fallback) =>
        RecordReplay.NextPlayer?.Invoke(tick, fallback) ?? fallback;

    private void ConsumeStandardRecordWallTile(string action) {
        if (currentTilesList.Count == 0) return;
        bool tail = action == "bd" || (action == "gd" && RecordRuleManifest?.KongReplacementFromFront != true);
        int position = 0;
        if (tail) {
            int depth = backwardTilesType == "double" && currentTilesList.Count > 1 ? 2 : 1;
            position = currentTilesList.Count - depth;
            consumedBackIndices.Add(currentOriginalIndices[position]);
            backwardTilesType = backwardTilesType == "double" ? "single" : "double";
        } else {
            consumedFromFront++;
        }
        currentTilesList.RemoveAt(position);
        currentOriginalIndices.RemoveAt(position);
    }

    private bool TryConsumeRecordRuleWallTile(string action) {
        if (RecordReplay.ConsumeWallTile?.Invoke(action) == true) return true;
        if (RecordRuleManifest?.ReplacementFromTailEnd != true) return false;
        ConsumeTaiwanRecordWallTile(action);
        return true;
    }

    private void RefreshRecordRulePlayerTags() {
        RecordReplay.RefreshPlayerTags?.Invoke();
        if (RecordRuleManifest?.PublicReadyStateReplay == true) SyncRecordPlayerTags();
    }

    private void SyncRecordPlayerTags() {
        if (GameCanvas.Instance == null) return;
        var tags = new Dictionary<int, string[]>();
        foreach (RecordPlayer player in recordPlayerList) {
            tags[player.playerIndex] = player.tagList.ToArray();
        }
        string rule = ReadGameTitleString(gameRecord?.gameTitle, "rule", "");
        GameCanvas.Instance.UpdatePlayerTagList(tags, indexToPosition, rule, recordGuangdongState?.ghost_discard_counts);
    }

    private int GetRecordRemainTiles() {
        if (RecordReplay.RemainingTiles != null) return RecordReplay.RemainingTiles();
        if (IsDuplicateReplay) return currentTilesList.Count;
        return Math.Max(0, currentTilesList.Count - recordDeadWallCount);
    }

    internal bool IsOriginalWallIndexNormalDrawable(int originalIndex) {
        if (IsShangraoRecord()) return originalIndex != recordShangraoIndicatorSlot && currentOriginalIndices.Contains(originalIndex);
        if (IsDuplicateReplay) return currentOriginalIndices.Contains(originalIndex);
        int currentPosition = currentOriginalIndices != null ? currentOriginalIndices.IndexOf(originalIndex) : -1;
        int normalDrawCount = RecordReplay.ForecastDrawCount?.Invoke() ?? GetRecordRemainTiles();
        return currentPosition >= 0 && currentPosition < normalDrawCount;
    }
}
