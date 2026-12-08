using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 四川血战牌谱/观战回放：仍是 GameRecordManager 的 partial（共用私有推演状态），
/// 文件放在族目录便于合并。拆程序集时再改成独立 SichuanReplay 助手。
/// </summary>
public partial class GameRecordManager {
    private readonly List<SichuanOpeningFrame> sichuanOpeningFrames = new List<SichuanOpeningFrame>();
    private TMP_Text sichuanOpeningTransfers;
    private SichuanOpeningFrame CurrentSichuanOpening => currentNode < 0 && currentNode >= FirstSichuanOpeningNode
        ? sichuanOpeningFrames[sichuanOpeningFrames.Count + currentNode] : null;
    private int FirstSichuanOpeningNode => -sichuanOpeningFrames.Count;

    private bool RecordUsesSichuanDingque() {
        if (ReadGameTitleString(gameRecord?.gameTitle, "rule", "") != "sichuan") return false;
        string subRule = ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "sichuan/standard");
        return subRule == "sichuan/standard" || subRule == SichuanLobby.SbrExchange || SichuanLobby.IsExchange(subRule);
    }

    private void PrepareSichuanOpening(Round round) {
        sichuanOpeningFrames.Clear();
        if (round == null || IsSpectatorSession || !RecordUsesSichuanDingque()) return;
        string subRule = ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "sichuan/standard");
        sichuanOpeningFrames.AddRange(SichuanOpeningFrame.Build(round, subRule));
    }

    private void ApplySichuanOpening() {
        var frame = CurrentSichuanOpening;
        if (frame == null) return;
        foreach (var player in recordPlayerList) {
            if (frame.Hands != null) player.tileList = new List<int>(frame.Hands[player.playerIndex]);
            player.dingqueSuit = 0;
        }
    }

    private void RefreshSichuanRecordOpening() {
        var frame = CurrentSichuanOpening;
        if (RecordUsesSichuanDingque()) {
            var recorded = gameRecord.gameRound.rounds[currentRoundIndex].dingqueSuits;
            int Suit(RecordPlayer player) {
                if (frame != null) return 0;
                if (IsSpectatorSession) return player.dingqueSuit;
                return recorded != null && recorded.TryGetValue(player.playerIndex, out int suit)
                    && suit >= 1 && suit <= 3 ? suit : -1;
            }
            GameCanvas.Instance.UpdatePlayerDingque(recordPlayerList.ToDictionary(p => p.playerIndex, Suit), indexToPosition);
        }
        string transfers = frame?.TransferText(recordPlayer_to_info["self"].playerIndex,
            RecordSetting.Instance != null && RecordSetting.Instance.IsShowCardsMode) ?? "";
        if (transfers.Length == 0) {
            if (sichuanOpeningTransfers) sichuanOpeningTransfers.transform.parent.gameObject.SetActive(false);
            return;
        }
        if (!sichuanOpeningTransfers) {
            var toolbar = currentXunmuText?.GetComponentInParent<Button>()?.transform.parent;
            if (!toolbar) return;
            var background = new GameObject("SichuanOpeningTransfers", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)background.transform;
            rect.SetParent(toolbar, false);
            rect.anchorMin = new Vector2(0, 1);
            rect.anchorMax = new Vector2(1, 1);
            rect.pivot = new Vector2(.5f, 0);
            rect.sizeDelta = new Vector2(-30, 38);
            rect.anchoredPosition = new Vector2(0, 4);
            var image = background.GetComponent<Image>();
            image.color = new Color(.075f, .12f, .19f, .93f);
            image.raycastTarget = false;
            var text = new GameObject("Transfers", typeof(RectTransform), typeof(TextMeshProUGUI));
            sichuanOpeningTransfers = text.GetComponent<TMP_Text>();
            var textRect = sichuanOpeningTransfers.rectTransform;
            textRect.SetParent(rect, false);
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(8, 2);
            textRect.offsetMax = new Vector2(-8, -2);
            TableHudTypography.Apply(sichuanOpeningTransfers);
            sichuanOpeningTransfers.fontStyle = FontStyles.Normal;
            sichuanOpeningTransfers.fontWeight = FontWeight.Regular;
            sichuanOpeningTransfers.alignment = TextAlignmentOptions.Center;
            sichuanOpeningTransfers.enableAutoSizing = true;
            sichuanOpeningTransfers.fontSizeMin = 14;
            sichuanOpeningTransfers.fontSizeMax = 24;
            sichuanOpeningTransfers.textWrappingMode = TextWrappingModes.NoWrap;
            sichuanOpeningTransfers.raycastTarget = false;
        }
        TableText.Set(sichuanOpeningTransfers, transfers);
        sichuanOpeningTransfers.transform.parent.gameObject.SetActive(true);
    }

    internal void RefreshSichuanOpeningVisibility() {
        if (CurrentSichuanOpening != null) RefreshSichuanRecordOpening();
    }

    private bool ApplySichuanSpectatorDingque(List<string> tick) {
        if (tick[0] != "sichuan_dingque") return false;
        int[] suits = ParseTickIntArray(tick, 1);
        if (suits?.Length == 4) {
            foreach (var player in recordPlayerList) player.dingqueSuit = suits[player.playerIndex];
        }
        return true;
    }

    internal RuleReplayModule CreateSichuanReplayModule() => new RuleReplayModule {
        Reset = () => sichuanRecordRevealHands = null,
        Clear = () => sichuanRecordRevealHands = null,
        IsRobKongWin = huClass => IsXueliuRecord() && huClass != "hu_self" && lastJiagangPlayerIndex >= 0,
        TryHandleCustomActionTick = tick => {
            if (tick[0] == "sichuan_kong_reveal") {
                ApplySichuanKongReveal(tick, true);
                StartCoroutine(NextAfterSichuanKongReveal());
                return true;
            }
            if (tick[0] == "blood" && IsBloodBattleRecord()) {
                HandleSichuanLiujuStepReplay(tick);
                return true;
            }
            return false;
        },
        PopulateRecordTipsContext = (ctx, selfPlayer, roundData) => {
            // 自定义起和番上线前的川麻牌谱固定写 1，但实际允许 0 番和牌。
            if (!gameRecord.gameTitle.ContainsKey("sichuan_hepai_limit_version"))
                ctx.HepaiLimit = 0;
            if (ctx.SubRule == SichuanLobby.SbrExchange) {
                ctx.SbrPassedFan = SbrExchangeTips.RecordedPassedFan(roundData, selfPlayer.playerIndex, currentNode);
                if (roundData != null) BuildGuobiaoRecordTiming(selfPlayer, roundData, ctx);
            }
        },
        OverrideDetailedConfigSnapshot = () => {
            // 旧换三张牌谱沿用旧番表，不能按当前规则重新解释听牌提示。
            if (ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "") != "sichuan/xueliu_exchange") return null;
            int version = 0;
            if (gameRecord.gameTitle.TryGetValue("xueliu_rule_profile", out object rawProfile) && rawProfile != null) {
                var profile = rawProfile as JObject ?? JObject.FromObject(rawProfile);
                version = profile["version"]?.Value<int>() ?? 0;
            }
            return new Dictionary<string, object> { { "xueliu_exchange_scoring", version >= 3 } };
        },
    };

    private void RefreshDoublesRecordTeams() {
        string subRule = ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "");
        if (WashizuDoubles.IsEnabled(subRule)) {
            if (!gameRecord.gameTitle.TryGetValue("team_by_player_index", out object teamValue)
                || !gameRecord.gameTitle.TryGetValue("team_role_by_player_index", out object roleValue)) return;
            int[] originalTeams = JArray.FromObject(teamValue).ToObject<int[]>();
            string[] originalRoles = JArray.FromObject(roleValue).ToObject<string[]>();
            if (originalTeams.Length != 4 || originalRoles.Length != 4) return;
            var teams = new int[4]; var roles = new string[4];
            foreach (var player in recordPlayerList) {
                if (player.playerIndex < 0 || player.playerIndex > 3 || player.originalPlayerIndex < 0 || player.originalPlayerIndex > 3) continue;
                teams[player.playerIndex] = originalTeams[player.originalPlayerIndex];
                roles[player.playerIndex] = originalRoles[player.originalPlayerIndex];
            }
            GameCanvas.Instance.UpdateWashizuRoles(teams, roles, indexToPosition);
            return;
        }
        if (!SichuanLobby.IsTeamMode(subRule)) return;
        var teamSnapshot = SichuanRoundScoreState.RecordSnapshot(gameRecord, currentRoundIndex);
        if (teamSnapshot != null)
            GameCanvas.Instance.UpdateSichuanTeams(teamSnapshot.team_by_player_index, indexToPosition, SichuanLobby.IsXueliuDoubles(subRule));
    }
    /// <summary>终局分步结算的分差累加（回放自己持有，不借用对局族实例）。</summary>
    private readonly SichuanEndgameLedger sichuanRecordLedger = new SichuanEndgameLedger();

    /// <summary>本局 <c>reveal_hu</c> 缓存的四家手牌，供随后 settle_hu 面板使用。</summary>
    private Dictionary<int, int[]> sichuanRecordRevealHands;

    private bool TryFlushSichuanRecordLedger() {
        return sichuanRecordLedger.TryFlushToHistory(
            NormalGameStateManager.Instance != null ? NormalGameStateManager.Instance.subRule : null,
            TableMirror.Current.RoundSettlementHistory);
    }

    /// <summary>四川规则牌谱（含血战/非血战）。杠后摸牌与普通摸牌同向从头取，不用倒序岭上。</summary>
    private bool IsSichuanRecord() {
        return ReadGameTitleString(gameRecord.gameTitle, "rule", "") == "sichuan"
            || RecordManifest()?.KongReplacementFromFront == true;
    }

    private bool IsXueliuRecord() => SichuanLobby.IsXueliu(ReadGameTitleString(gameRecord.gameTitle, "sub_rule", ""));

    private bool UsesSichuanSettlementRecord() => IsBloodBattleRecord() || IsXueliuRecord();

    private int RecordTurnAfterWin(int winner, int current, HashSet<int> retired = null) {
        bool continues = IsSichuanRecord() || ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "") == GuangdongMilRules.Doubles;
        return continues ? NextRecordPlayerIndex(winner, retired) : current;
    }

    // 血战续打跳过本局已和退场者。
    // 巡目索引用自己的退场集合，不能读取当前回放节点的 isHu。
    private int NextRecordPlayerIndex(int fromIndex, HashSet<int> huPlayers = null) {
        for (int offset = 1; offset <= RecordPlayerCount; offset++) {
            int next = (fromIndex + offset) % RecordPlayerCount;
            if (!IsBloodBattleRecord()) return next;
            bool isHu = huPlayers != null
                ? huPlayers.Contains(next)
                : indexToPosition.TryGetValue(next, out string position)
                    && recordPlayer_to_info.TryGetValue(position, out RecordPlayer player) && player.isHu;
            if (!isHu) return next;
        }
        return fromIndex;
    }

    // 血流保留听牌手牌，逐次和牌张累计到花区供连续播放和跳转重建。
    private void ApplyXueliuRecordWin(List<string> tick, string action) {
        int winner = ParseTickInt(tick, 1);
        if (!indexToPosition.TryGetValue(winner, out string position)) return;
        RecordPlayer player = recordPlayer_to_info[position];
        RecordHuHandBuilder.ParseSichuanHuExtras(tick, out int tile, out bool multi, out int? source, out bool recycle);
        if (action == "hu_self" && player.tileList.Count % 3 == 2) {
            player.tileList.RemoveAt(player.tileList.Count - 1);
        }
        player.showHandDrawSlotActive = false;
        if (tile >= 10) player.huapaiList.Add(tile);
        if (action == "hu_self") return;
        string sourcePosition = ResolveRecordRonDiscarderPosition(source);
        bool qianggang = lastJiagangPlayerIndex >= 0 && lastJiagangPlayerIndex == source;
        if (qianggang && recordPlayer_to_info.TryGetValue(sourcePosition ?? "", out RecordPlayer from)) {
            for (int i = 0; i < from.combinationTiles.Count; i++) {
                if (from.combinationTiles[i] != $"g{tile}") continue;
                var mask = new List<int>(from.combinationMasks[i]);
                for (int j = 0; j < mask.Count; j += 2) {
                    if (mask[j] != 3) continue;
                    mask.RemoveRange(j, 2);
                    from.combinationMasks[i] = mask.ToArray();
                    from.combinationTiles[i] = $"k{tile}";
                    break;
                }
            }
        } else if (recycle || !multi) {
            SyncRecordRonDiscardRemoved(sourcePosition, tile);
        }
    }

    private void PlayXueliuWinRecord(string action, int winner, int tile, bool multi, int? source, bool recycle, bool qianggang,
        Dictionary<int, int> after, Dictionary<int, int> changes) {
        BoardCanvas.Instance.UpdatePlayerScores(after, indexToPosition);
        GameCanvas.Instance.ShowGangScoreFloats(changes, indexToPosition);
        if (!indexToPosition.TryGetValue(winner, out string seat)) return;
        string from = ResolveRecordRonDiscarderPosition(source);
        if (action != "hu_self") Game3DManager.Instance.SyncRecordLastDiscardForRon(from, tile);
        if (seat == "self" && action == "hu_self") {
            TableMirror.Current.SelfHandTiles.Remove(tile);
            GameCanvas.Instance.ChangeHandCards("RemoveHuWinTile", tile, null, null);
        }
        GameCanvas.Instance.ShowActionDisplay(seat, action);
        SoundManager.Instance.PlayActionSound(seat, action);
        CancelRecordHuPresentation();
        _recordHuPresentationCoroutine = StartCoroutine(CoPlayXueliuWinRecord(seat, tile, action == "hu_self", multi, from, recycle, qianggang));
        if (!BuffersRecordStepInput()) StartCoroutine(AutoNextActionAfterDelay(0.5f));
    }

    private IEnumerator CoPlayXueliuWinRecord(string seat, int tile, bool zimo, bool multi, string source, bool recycle, bool qianggang) {
        int generation = RecordNavigationVersion, round = currentRoundIndex, nextNode = currentNode + 1;
        _recordHuPresentationActive = true;
        try {
            yield return Game3DManager.Instance.PlayXueliuWinTile(seat, tile, zimo, multi, source, recycle, qianggang, syncLiveState: false);
        } finally {
            EndRecordHuPresentation();
        }
        if (BuffersRecordStepInput()) ContinueRecordSettlementAfterHu(generation, round, nextNode);
    }

    private bool IsBloodBattleRecord() {
        if (IsXueliuRecord()) return false;
        string subRule = ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "");
        if (subRule == "zhongyong/nanque" || subRule == GuangdongMilRules.Doubles) return true;
        if (ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "") == GuobiaoGameState.BloodBattleSubRule) return true;
        if (!IsSichuanRecord()) return false;
        return ReadGameTitleBool(gameRecord.gameTitle, "blood_battle", true);
    }

    private bool TryParseGangScoreChangesFromTick(List<string> tick, out Dictionary<int, int> changes) {
        changes = null;
        if (!UsesSichuanSettlementRecord() && RecordManifest()?.RecordUsesInlineKongScores != true) return false;
        int[] arr = GameRecordJsonDecoder.ParseInlineGangScoreChanges(tick);
        if (arr == null) return false;
        changes = new Dictionary<int, int>();
        MapTickScoreChangesToDeltas(arr, changes);
        return true;
    }

    private void ApplyRecordGangScoreDeltasFromTick(List<string> tick) {
        if (!TryParseGangScoreChangesFromTick(tick, out Dictionary<int, int> changes)) return;
        ApplyScoreDeltas(changes, out _, out _);
    }

    private void PlayRecordGangScoreChanges(List<string> tick) {
        if (!TryParseGangScoreChangesFromTick(tick, out Dictionary<int, int> changes)) return;
        ApplyScoreDeltas(changes, out _, out Dictionary<int, int> after);
        BoardCanvas.Instance.UpdatePlayerScores(after, indexToPosition);
        GameCanvas.Instance.ShowGangScoreFloats(changes, indexToPosition);
    }

    private bool ApplyRecordGangRefundState(List<string> tick) {
        if (tick == null || tick.Count < 6 || tick[1] != "gs") return false;
        var arr = new int[4];
        for (int i = 0; i < 4; i++) {
            if (!int.TryParse(tick[2 + i]?.Trim(), out arr[i])) return false;
        }
        var changes = new Dictionary<int, int>();
        MapTickScoreChangesToDeltas(arr, changes);
        if (!GameCanvas.HasNonZeroGangScoreChanges(changes)) return false;
        ApplyScoreDeltas(changes, out _, out _);
        return true;
    }

    private void PlayRecordGangRefundTick(List<string> tick) {
        if (!ApplyRecordGangRefundState(tick)) return;
        Dictionary<int, int> after = new Dictionary<int, int>();
        foreach (var rp in recordPlayerList) {
            after[rp.playerIndex] = rp.score;
        }
        var changes = new Dictionary<int, int>();
        var arr = new int[4];
        for (int i = 0; i < 4; i++) {
            int.TryParse(tick[2 + i]?.Trim(), out arr[i]);
        }
        MapTickScoreChangesToDeltas(arr, changes);
        BoardCanvas.Instance.UpdatePlayerScores(after, indexToPosition);
        GameCanvas.Instance.ShowGangScoreFloats(changes, indexToPosition);
    }

    /// <summary>血战中途和牌：仅当 score_changes 全 0 时视为延迟入账。</summary>
    private static bool IsDeferredSichuanHuScore(double huScore, int[] scoreChanges) {
        if (scoreChanges == null) return true;
        foreach (int c in scoreChanges) {
            if (c != 0) return false;
        }
        return true;
    }

    private static bool ContainsSichuanQianggangFan(string[] huFan) {
        if (huFan == null) return false;
        for (int i = 0; i < huFan.Length; i++) {
            if (huFan[i] == "抢杠" || huFan[i] == "抢杠和" || huFan[i] == "chankan") return true;
            if (huFan[i]?.StartsWith("抢杠（") == true) return true;
            if (huFan[i]?.StartsWith("抢杠胡（") == true) return true;
            if (huFan[i]?.StartsWith("GD|") == true && huFan[i].EndsWith("|抢杠")) return true;
        }
        return false;
    }

    private int ResolveRecordHepaiTile(string action, int hepaiPlayerIndex, int parsedTile, RecordPlayer huPlayer) {
        if (parsedTile >= 10) return parsedTile;
        if (action != "hu_self" && lastWinnableTileId >= 10) return lastWinnableTileId;
        if (huPlayer?.tileList != null && huPlayer.tileList.Count > 0) {
            return huPlayer.tileList[huPlayer.tileList.Count - 1];
        }
        return parsedTile;
    }

    private void SyncRecordRonDiscardRemoved(string discarderPos, int tileId) {
        if (string.IsNullOrEmpty(discarderPos) || !recordPlayer_to_info.TryGetValue(discarderPos, out RecordPlayer rp)) return;
        // 荣和回收河牌与吃碰一致：末张优先 + 同步摸切/横置并行数组
        RemoveClaimedDiscardFromRecordRiver(rp, tileId, capturePendingRiichiHorizontal: false);
    }

    private string ResolveRecordRonDiscarderPosition(int? ronDiscarderIndex) {
        return indexToPosition.TryGetValue(ResolveRecordRonSourceIndex(ronDiscarderIndex), out var seat) ? seat : null;
    }

    private int ResolveRecordRonSourceIndex(int? source) {
        if (source.HasValue && indexToPosition.ContainsKey(source.Value)) return source.Value;
        return lastJiagangPlayerIndex >= 0 ? lastJiagangPlayerIndex : lastDiscardPlayerIndex;
    }

    private void PlaySichuanMidGameHuRecord(
        string action, int hepaiPlayerIndex, int hepaiTile, bool multiRon, int? ronDiscarderIndex,
        bool recycleDiscard, bool isQianggang) {
        if (!indexToPosition.TryGetValue(hepaiPlayerIndex, out string winnerPos)) return;
        GameCanvas.Instance.ShowActionDisplay(winnerPos, action);
        SoundManager.Instance.PlayActionSound(winnerPos, action);
        CancelRecordHuPresentation();
        _recordHuPresentationCoroutine = StartCoroutine(CoPlaySichuanMidGameHuRecord(
            action, hepaiPlayerIndex, hepaiTile, multiRon, ronDiscarderIndex, recycleDiscard, isQianggang));
    }

    private IEnumerator CoPlaySichuanMidGameHuRecord(
        string action, int hepaiPlayerIndex, int hepaiTile, bool multiRon,
        int? ronDiscarderIndex, bool recycleDiscard, bool isQianggang) {
        int presentationGeneration = _recordPlaybackGeneration;
        int presentationRound = currentRoundIndex;
        // NextAction 启动本协程时尚未执行公共收尾的 currentNode++。
        int nextNode = currentNode + 1;
        _recordHuPresentationActive = true;
        try {
            string discardPos = ResolveRecordRonDiscarderPosition(ronDiscarderIndex);
            if (action != "hu_self") {
                int syncTile = hepaiTile >= 10 ? hepaiTile : lastWinnableTileId;
                Game3DManager.Instance.SyncRecordLastDiscardForRon(discardPos, syncTile);
            }
            if (!indexToPosition.TryGetValue(hepaiPlayerIndex, out string winnerPos)) yield break;

            HepaiPresentationRequest request = HepaiRevealDirector.BuildSichuanMidGameRequest(
                winnerPos, action, hepaiTile, multiRon, ronDiscarderIndex, recycleDiscard, isQianggang);
            request.DiscardPlayerPosition = discardPos;
            yield return Game3DManager.Instance.PlaySichuanMidGameHu(request);
            if (action != "hu_self" && recycleDiscard && !isQianggang) {
                SyncRecordRonDiscardRemoved(discardPos, hepaiTile);
            }
            float revealUntil = Time.time + RoundEndTiming.RoundEndHandRevealSeconds;
            while (!HasPendingRecordStepInput && Time.time < revealUntil) yield return null;
        } finally {
            EndRecordHuPresentation();
        }

        ContinueRecordSettlementAfterHu(presentationGeneration, presentationRound, nextNode);
    }

    private void ContinueRecordSettlementAfterHu(int generation, int roundIndex, int nextNode) {
        if (IsSpectatorSession || (!IsSichuanRecord() && !BuffersRecordStepInput())
            || generation != RecordNavigationVersion
            || roundIndex != currentRoundIndex || currentNode != nextNode
            || gameRecord?.gameRound?.rounds == null
            || !gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round round)
            || round.actionTicks == null) return;
        int nextVisibleNode = currentNode;
        while (nextVisibleNode < round.actionTicks.Count && IsRecordSilentTick(round.actionTicks[nextVisibleNode])) {
            nextVisibleNode++;
        }
        if (nextVisibleNode >= round.actionTicks.Count) return;
        string nextAction = round.actionTicks[nextVisibleNode][0];
        // 局中摸打或同一炮的后续和牌仍需手动步进，不能因播完一次和牌就自动续打。
        if (nextAction == "liuju" || nextAction == "blood") NextAction();
    }

    /// <summary>跳转推演：只改分数，不播结算动画、不自动步进。</summary>
    private void ApplySichuanLiujuStepState(List<string> tick) {
        if (tick == null || tick.Count < 2) return;
        switch (tick[1]) {
            case "reveal_hu":
                if (IsBloodBattleRecord() && tick.Count > 2) {
                    bloodRecordRevealedHands = ParseRecordHuHandsJson(tick[2]);
                    sichuanRecordRevealHands = bloodRecordRevealedHands;
                }
                break;
            case "settle_hu":
                if (tick.Count < 7) return;
                ApplyScoreDeltasFromTickIndex(tick, 6);
                if (tick.Count > 7 && ParseTickInt(tick, 7) != 0) RefreshGuangdongRecordTeamScores();
                break;
            case "chajiao":
                if (tick.Count < 6) return;
                ApplyScoreDeltasFromTickIndex(tick, 5);
                break;
            case "settle_gang":
            case "cha_refund":
                if (tick.Count < 3) return;
                ApplyScoreDeltasFromTickIndex(tick, 2);
                break;
            case "final":
                HandleSichuanRecordFinal(tick);
                break;
        }
    }

    private void ApplyScoreDeltasFromTickIndex(List<string> tick, int scoreIndex) {
        int[] changesArr = ParseTickScoreChanges(tick, scoreIndex);
        var deltas = new Dictionary<int, int>();
        if (changesArr != null) MapTickScoreChangesToDeltas(changesArr, deltas);
        ApplyScoreDeltas(deltas, out _, out _);
    }

    private void HandleSichuanLiujuStepReplay(List<string> tick) {
        if (tick == null || tick.Count < 2) {
            RoundEndPresentation.Instance.PresentLiuju("流局", false);
            StartCoroutine(AutoNextActionAfterDelay(2f));
            return;
        }

        string step = tick[1];
        if (step == "board_summary" && tick.Count > 2) {
            var summary = Newtonsoft.Json.JsonConvert.DeserializeObject<SichuanBoardSettlementInfo>(tick[2]);
            if (!summary.dealer_seat.HasValue && gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round summaryRound))
                summary.dealer_seat = summaryRound.dealerIndex;
            RoundEndPresentation.Instance.PresentSichuanBoard(summary, null, true);
            return;
        }
        if (TryPresentGroupedSichuanRecord(tick)) return;
        switch (step) {
            case "reveal_hu":
                HandleSichuanRecordRevealHu(tick);
                StartCoroutine(AutoNextActionAfterDelay(RoundEndTiming.RoundEndHandRevealSeconds));
                break;
            case "settle_hu":
                HandleSichuanRecordSettleHu(tick);
                break;
            case "chajiao":
                HandleSichuanRecordChajiao(tick);
                break;
            case "settle_gang":
                HandleSichuanRecordKongSettlement(tick);
                break;
            case "cha_refund":
                HandleSichuanRecordChaRefund(tick);
                break;
            case "final":
                HandleSichuanRecordFinal(tick);
                StartCoroutine(AutoNextActionAfterDelay(RoundEndTiming.HuConfirmCountdownSeconds));
                break;
            default:
                RoundEndPresentation.Instance.PresentLiuju("流局", false);
                StartCoroutine(AutoNextActionAfterDelay(2f));
                break;
        }
    }

    private Dictionary<int, int[]> ParseRecordHuHandsJson(string json) {
        var result = new Dictionary<int, int[]>();
        if (string.IsNullOrEmpty(json)) return result;
        try {
            JObject obj = JObject.Parse(json);
            foreach (var prop in obj.Properties()) {
                if (!int.TryParse(prop.Name, out int idx)) continue;
                if (prop.Value is JArray arr) {
                    var tiles = new int[arr.Count];
                    for (int i = 0; i < arr.Count; i++) tiles[i] = arr[i].Value<int>();
                    result[idx] = tiles;
                }
            }
        } catch (Exception e) {
            Debug.LogWarning($"[GameRecord] reveal_hu hands parse failed: {e.Message}");
        }
        return result;
    }

    private void HandleSichuanRecordRevealHu(List<string> tick) {
        if (tick.Count < 3) return;
        sichuanRecordLedger.Begin();
        Dictionary<int, int[]> allHands = ParseRecordHuHandsJson(tick[2]);
        sichuanRecordRevealHands = allHands;
        if (IsBloodBattleRecord()) bloodRecordRevealedHands = allHands;
        if (allHands.Count > 0) {
            RoundEndPresentation.Instance.ResetSichuanEndgameQueue();
            RoundEndPresentation.Instance.EnqueueSichuanRevealHu(allHands);
        }
    }

    private void HandleSichuanRecordSettleHu(List<string> tick) {
        if (tick.Count < 7) return;
        string huClass = tick[2];
        int winner = ParseTickInt(tick, 3);
        int huScore = ParseTickInt(tick, 4);
        string[] huFan = ParseHuFanList(tick, 5);
        int[] changesArr = ParseTickScoreChanges(tick, 6);
        var deltas = new Dictionary<int, int>();
        if (changesArr != null) MapTickScoreChangesToDeltas(changesArr, deltas);
        ApplyScoreDeltas(deltas, out Dictionary<int, int> before, out Dictionary<int, int> after);
        BoardCanvas.Instance.UpdatePlayerScores(after, indexToPosition);

        sichuanRecordLedger.Accumulate(deltas);
        sichuanRecordLedger.RecordHu();
        bool isFinal = tick.Count > 7 && ParseTickInt(tick, 7) != 0;
        if (isFinal) RefreshGuangdongRecordTeamScores();
        if (isFinal && TryFlushSichuanRecordLedger()) {
            GameSceneUIManager.Instance?.UpdateScoreRecord();
        }

        int[] hand = ResolveSichuanRecordHuHand(winner);
        int[][] melds = ResolveRecordCombinationMasks(winner);
        RecordSettlementView recordView = BuildRecordSettlementView(before, after);
        bool waitForRecordConfirm = !(IsSpectating && IsLiveSpectatorMode);
        RoundEndPresentation.Instance.EnqueueSichuanSettleHu(
            winner, after, huScore, huFan, huClass,
            hand, melds, deltas, isFinalPanel: isFinal, recordView: recordView,
            waitForRecordConfirm: waitForRecordConfirm);
        if (!waitForRecordConfirm) {
            float wait = RoundEndTiming.GetSichuanSettleHuPanelDuration(huFan?.Length ?? 0, isFinalPanel: isFinal);
            StartCoroutine(AutoNextActionAfterDelay(wait));
        }
    }

    private void HandleSichuanRecordChajiao(List<string> tick) {
        if (tick.Count < 6) return;
        int focusIndex = ParseTickInt(tick, 2);
        string statusKey = tick[3];
        int[] hand = ParseRecordHandJson(tick[4]);
        int[] changesArr = ParseTickScoreChanges(tick, 5);
        var scoreChanges = new Dictionary<int, int>();
        if (changesArr != null) MapTickScoreChangesToDeltas(changesArr, scoreChanges);
        ApplyScoreDeltas(scoreChanges, out Dictionary<int, int> before, out Dictionary<int, int> after);
        BoardCanvas.Instance.UpdatePlayerScores(after, indexToPosition);
        bool isFinal = tick.Count > 6 && ParseTickInt(tick, 6) != 0;

        sichuanRecordLedger.MarkChajiaoStep();
        sichuanRecordLedger.Accumulate(scoreChanges);
        if (isFinal && TryFlushSichuanRecordLedger()) {
            GameSceneUIManager.Instance?.UpdateScoreRecord();
        }

        if (hand == null || hand.Length == 0) {
            hand = ResolveSichuanRecordHuHand(focusIndex);
        }
        int[][] melds = ResolveRecordCombinationMasks(focusIndex);
        RecordSettlementView recordView = BuildRecordSettlementView(before, after);
        RoundEndPresentation.Instance.EnqueueSichuanChajiao(
            focusIndex, statusKey, hand, melds, after, scoreChanges, isFinal, recordView: recordView);
        float wait = RoundEndTiming.GetSichuanChajiaoPanelDuration(isFinal);
        StartCoroutine(AutoNextActionAfterDelay(wait));
    }

    private static int[] ParseRecordHandJson(string json) {
        if (string.IsNullOrEmpty(json)) return null;
        try {
            JArray arr = JArray.Parse(json);
            var tiles = new int[arr.Count];
            for (int i = 0; i < arr.Count; i++) tiles[i] = arr[i].Value<int>();
            return tiles;
        } catch (Exception e) {
            Debug.LogWarning($"[GameRecord] chajiao hand parse failed: {e.Message}");
            return null;
        }
    }

    private IEnumerator NextAfterSichuanKongReveal() {
        while (Game3DManager.Instance.HasPendingSichuanKongAnimations) yield return null;
        yield return AutoNextActionAfterDelay(.1f);
    }

    private void ApplySichuanKongReveal(List<string> tick, bool animate) {
        if (tick.Count < 3) return;
        int seat = ParseTickInt(tick, 1), tile = ParseTickInt(tick, 2);
        if (!indexToPosition.TryGetValue(seat, out string position)
            || !recordPlayer_to_info.TryGetValue(position, out RecordPlayer player)) return;
        int index = player.combinationTiles.FindIndex(c => c == "g" + tile || c == "G" + tile);
        if (index < 0 || player.combinationMasks[index]?.Length != 8) return;
        if (animate) Game3DManager.Instance.RevealSichuanUnscoredKong(position, player.combinationMasks, index, tile);
        else player.combinationMasks[index] = new[] {0,tile,0,tile,0,tile,0,tile};
    }

    private void HandleSichuanRecordKongSettlement(List<string> tick) {
        if (tick.Count < 3) return;
        var changes = new Dictionary<int, int>();
        MapTickScoreChangesToDeltas(ParseTickScoreChanges(tick, 2), changes);
        ApplyScoreDeltas(changes, out var before, out var after);
        sichuanRecordLedger.Accumulate(changes);
        BoardCanvas.Instance.UpdatePlayerScores(after, indexToPosition);
        string[] labels = tick.Count > 3 ? JArray.Parse(tick[3]).ToObject<string[]>() : Array.Empty<string>();
        RoundEndPresentation.Instance.EnqueueSichuanKongSettlement(after, changes, labels, BuildRecordSettlementView(before, after));
        StartCoroutine(AutoNextActionAfterDelay(RoundEndTiming.RoundEndPresentationFadeSeconds + 2f));
    }

    private void HandleSichuanRecordChaRefund(List<string> tick) {
        if (tick.Count < 3) return;
        int[] changesArr = ParseTickScoreChanges(tick, 2);
        var scoreChanges = new Dictionary<int, int>();
        if (changesArr != null) MapTickScoreChangesToDeltas(changesArr, scoreChanges);
        ApplyScoreDeltas(scoreChanges, out Dictionary<int, int> before, out Dictionary<int, int> after);
        BoardCanvas.Instance.UpdatePlayerScores(after, indexToPosition);
        if (GameCanvas.HasNonZeroGangScoreChanges(scoreChanges)) {
            GameCanvas.Instance.ShowGangScoreFloats(scoreChanges, indexToPosition);
        }
        RecordSettlementView recordView = BuildRecordSettlementView(before, after);
        RoundEndPresentation.Instance.EnqueueSichuanChaRefund(after, scoreChanges, isFinalPanel: true, recordView: recordView);
        GameSceneUIManager.Instance?.UpdateScoreRecord();
        float wait = RoundEndTiming.RoundEndPresentationFadeSeconds + RoundEndTiming.HuConfirmCountdownSeconds;
        StartCoroutine(AutoNextActionAfterDelay(wait));
    }

    private RecordSettlementView BuildRecordSettlementView(Dictionary<int, int> before, Dictionary<int, int> after) {
        var names = new Dictionary<string, string>();
        foreach (var kv in recordPlayer_to_info) {
            int uid = kv.Value.userId;
            names[kv.Key] = userIdToUsername.TryGetValue(uid, out string name) ? name : uid.ToString();
        }
        return new RecordSettlementView {
            IndexToPosition = indexToPosition,
            PositionToUsername = names,
            ScoresBefore = before,
            ScoresAfter = after,
        };
    }

    private int[] ResolveSichuanRecordHuHand(int playerIndex) {
        if (sichuanRecordRevealHands != null
            && sichuanRecordRevealHands.TryGetValue(playerIndex, out int[] cached)
            && cached != null && cached.Length > 0) {
            return cached;
        }
        if (indexToPosition.TryGetValue(playerIndex, out string pos)
            && recordPlayer_to_info.TryGetValue(pos, out RecordPlayer rp)
            && rp.tileList != null && rp.tileList.Count > 0) {
            return rp.tileList.ToArray();
        }
        return null;
    }

    private int[][] ResolveRecordCombinationMasks(int playerIndex) {
        if (!indexToPosition.TryGetValue(playerIndex, out string pos)) return null;
        if (!recordPlayer_to_info.TryGetValue(pos, out RecordPlayer rp)) return null;
        if (rp.combinationMasks == null || rp.combinationMasks.Count == 0) return null;
        return rp.combinationMasks.ToArray();
    }

    private void HandleSichuanRecordFinal(List<string> tick) {
        if (tick.Count >= 3) {
            int[] scores = ParseTickScoreChanges(tick, 2);
            if (scores != null) {
                var after = new Dictionary<int, int>();
                for (int i = 0; i < scores.Length && i < 4; i++) after[i] = scores[i];
                foreach (var rp in recordPlayerList) {
                    if (after.TryGetValue(rp.playerIndex, out int score)) {
                        rp.score = score;
                        userIdToScore[rp.userId] = score;
                    }
                }
                BoardCanvas.Instance.UpdatePlayerScores(after, indexToPosition);
            }
        }
    }
}

internal sealed class SichuanOpeningFrame {
    private static readonly string[] SeatNames = { "东", "南", "西", "北" };
    private static readonly string[] SuitNames = { "", "万", "筒", "条" };
    public readonly string Label;
    public readonly int[][] Hands;
    private readonly int[] senders;
    private readonly Dictionary<int, int[]> outgoing;
    private readonly int direction;

    private SichuanOpeningFrame(string label, int[][] hands = null, int[] senders = null,
        Dictionary<int, int[]> outgoing = null, int direction = 0) {
        Label = label;
        Hands = hands;
        this.senders = senders;
        this.outgoing = outgoing;
        this.direction = direction;
    }

    public string TransferText(int viewer, bool reveal) => senders == null ? "" : string.Join("　", senders.Select(from => {
        string tiles = reveal || from == viewer
            ? " " + string.Join(" ", outgoing[from].Select(tile => $"{tile % 10}{SuitNames[tile / 10]}"))
            : "";
        return $"{SeatNames[from]}→{SeatNames[(from + direction) % 4]}{tiles}";
    }));

    internal static IEnumerable<SichuanOpeningFrame> Build(Round round, string subRule) {
        bool hasDingque = round.dingqueSuits?.Values.Any(suit => suit >= 1 && suit <= 3) == true;
        if (TryGetExchange(round, subRule, out int[][] before, out int[][] groups)) {
            yield return new SichuanOpeningFrame("换牌前", before);
            var dice = round.sichuanExchangeDice;
            if (dice?.Length == 2 && dice.All(value => value >= 1 && value <= 6))
                yield return new SichuanOpeningFrame($"掷骰 {dice[0]}、{dice[1]}", before);
            for (int i = 0; i < groups.Length; i++) {
                string label = groups.Length == 1 ? "换三张" : $"第{i + 1}组换三张";
                yield return new SichuanOpeningFrame(label, before, groups[i], round.sichuanExchangeOutgoing, round.sichuanExchangeDirection);
            }
            if (!hasDingque) yield return new SichuanOpeningFrame("换牌后");
        }
        if (hasDingque) yield return new SichuanOpeningFrame("选定缺");
    }

    private static bool TryGetExchange(Round round, string subRule, out int[][] before, out int[][] groups) {
        before = null;
        groups = null;
        if (subRule != SichuanLobby.SbrExchange && !SichuanLobby.IsExchange(subRule)) return false;
        int direction = round.sichuanExchangeDirection;
        var outgoing = round.sichuanExchangeOutgoing;
        var seats = new[] { 0, 1, 2, 3 };
        var after = new[] { round.p0Tiles, round.p1Tiles, round.p2Tiles, round.p3Tiles };
        if (direction < 1 || direction > 3 || outgoing == null || after.Any(hand => hand == null) ||
            seats.Any(seat => !outgoing.TryGetValue(seat, out int[] tiles) || tiles?.Length != 3 ||
                tiles.Any(tile => tile < 11 || tile > 39 || tile % 10 == 0 || tile / 10 != tiles[0] / 10))) return false;
        before = new int[4][];
        foreach (int seat in seats) {
            var restored = new List<int>(after[seat]);
            foreach (int tile in outgoing[(seat - direction + 4) % 4])
                if (!restored.Remove(tile)) return false;
            restored.AddRange(outgoing[seat]);
            int[] recorded = round.sichuanExchangeStartHands?.ElementAtOrDefault(seat);
            if (recorded != null && !recorded.OrderBy(tile => tile).SequenceEqual(restored.OrderBy(tile => tile)))
                return false;
            before[seat] = recorded ?? restored.ToArray();
        }
        bool teams = SichuanLobby.IsXueliuDoubles(subRule);
        int first = (Math.Max(1, round.currentRound > 0 ? round.currentRound : round.roundIndex) - 1) % 4;
        groups = teams ? round.sichuanExchangeGroups ?? new[] {
            new[] { first, (first + 1) % 4 }, new[] { (first + 2) % 4, (first + 3) % 4 }
        } : new[] { seats };
        return groups.All(group => group?.Length == (teams ? 2 : 4)) &&
            groups.SelectMany(group => group).OrderBy(seat => seat).SequenceEqual(seats);
    }
}
