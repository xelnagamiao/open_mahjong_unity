using System.Collections.Generic;
using System.Linq;

/// <summary>广东花鬼沿用回合制状态机，合法行动、提示和支付均由服务端裁定。</summary>
public sealed class GuangdongMilGameState : TurnBasedGameState {
    protected override bool AskBudgetAlreadyProjected => true;
    private readonly GuangdongAskClock askClock = new GuangdongAskClock();
    private Dictionary<int, int[]> revealedHands;
    private bool resumeAfterWin;
    public GuangdongPublicState Info { get; private set; }
    public GuangdongResult Result { get; private set; }
    private void Accept(GuangdongPublicState state, GuangdongTips tips) {
        if (state != null) Info = state;
        if (tips != null) GuangdongLocalTips.Accept(tips);
        RefreshAvatarTags();
    }
    private void RefreshAvatarTags() {
        var tags = new Dictionary<int, string[]>();
        foreach (var pair in Mirror.IndexToPosition) tags[pair.Key] = Mirror.Info(pair.Value)?.tag_list;
        GameCanvas.Instance?.UpdatePlayerTagList(tags);
    }
    protected override void OnGameStartMessage(Response response) {
        GuangdongLocalTips.Clear();
        if (response.game_info != null) GuangdongLocalTips.Accept(response.game_info.guangdong_tips);
        base.OnGameStartMessage(response);
    }
    protected override void OnRoundStarted(GameInfo info) {
        askClock.EnterRound(info?.gamestate_id ?? Session.GamestateId, info?.current_round ?? Mirror.CurrentRound,
            Session.IsRealtimeSpectator ? Session.SelfIndex : (int?)null);
        RoundEndPresentation.Instance?.StopActiveSequence();
        Info = null; Result = null; revealedHands = null;
        GuangdongLocalTips.Clear();
        Accept(info?.guangdong_state, info?.guangdong_tips);
        resumeAfterWin = false;
        if (info?.sub_rule == GuangdongMilRules.Doubles && info.players_info != null) {
            var teams = new int[4];
            System.Array.Fill(teams, -1);
            foreach (var p in info.players_info)
                if (p != null && p.player_index >= 0 && p.player_index < teams.Length && p.team_id.HasValue)
                    teams[p.player_index] = p.team_id.Value;
            GameCanvas.Instance?.UpdateSichuanTeams(teams);
            foreach (var p in info.players_info)
                if (p.is_hu == true && Mirror.IndexToPosition.TryGetValue(p.player_index, out string position))
                    Game3DManager.Instance?.RestoreBloodBattleWinMarker(position, p.blood_hu_tile ?? 0,
                        p.blood_hu_zimo == true, p.blood_hu_multi == true,
                        p.blood_hu_source.HasValue ? Mirror.SeatOf(p.blood_hu_source.Value) : null);
        }
        RefreshStableTips();
    }
    protected override void OnBeforeAsk() {
        if (!resumeAfterWin) return;
        resumeAfterWin = false;
        RoundEndPresentation.Instance?.StopActiveSequence();
        EndResultPanel.Instance?.ClearEndResultPanel();
        RoundEndPresentation.Instance?.ShowSelfGameplayControlAndResyncHand3D();
    }
    public override bool CanCutTile(int tileId) {
        if (Session.SubRule == GuangdongMilRules.Doubles && SeatHasTag("self", t => t == "gd_chicken" || t == "gd_non_chicken")) return false;
        return base.CanCutTile(tileId);
    }
    protected override void OnAskHandAction(Response response) {
        var info = response.ask_hand_action_info;
        bool ownAsk = info != null && info.action_list != null && info.action_list.Length > 0
            && info.player_index == Session.SelfIndex;
        if (ownAsk && askClock.IsClosed(info.action_tick)) return;
        Accept(response.game_info?.guangdong_state, info?.guangdong_tips ?? response.game_info?.guangdong_tips);
        if (!ownAsk) { base.OnAskHandAction(response); return; }
        int bank = info.remaining_time;
        int? step = info.step_remaining;
        askClock.ApplyHand(response, Session.RoomStepTime);
        try {
            base.OnAskHandAction(response);
            if (Clock.IsSelfActionRequired && !AutoActionPolicy.Current.TryResolveHand(info.deal_tile_type, out _, out _))
                ApplyExactTimer();
        } finally { info.remaining_time = bank; info.step_remaining = step; }
    }
    protected override void OnAskClaim(Response response) {
        var info = response.ask_other_action_info;
        if (info?.action_list == null || info.action_list.Length == 0 || askClock.IsClosed(info.action_tick)) return;
        if (info.guangdong_tips != null) {
            Accept(null, info.guangdong_tips);
            RefreshStableTips();
        }
        int bank = info.remaining_time;
        int? step = info.step_remaining;
        askClock.ApplyClaim(response, Session.RoomStepTime);
        try {
            base.OnAskClaim(response);
            if (Clock.IsSelfActionRequired && !AutoActionPolicy.Current.TryResolveClaim(out _, out _))
                ApplyExactTimer();
        } finally { info.remaining_time = bank; info.step_remaining = step; }
    }
    private void ApplyExactTimer() {
        askClock.Remaining(GuangdongAskClock.Now, out double bank, out double step);
        GameCanvas.Instance?.LoadingRemianTime(bank, step);
    }
    public override void OnAskWindowClosed(AskCloseReason reason) {
        askClock.Close();
        base.OnAskWindowClosed(reason);
    }
    protected override void OnDoAction(Response response) {
        OnBeforeAsk();
        Accept(response.do_action_info?.guangdong_state ?? response.game_info?.guangdong_state, response.do_action_info?.guangdong_tips ?? response.game_info?.guangdong_tips);
        base.OnDoAction(response);
        RefreshStableTips();
    }
    private static void RefreshStableTips() {
        // 初始化可能先绘制通用提示；权威快照就绪后重建，旧提示块为空时也能恢复。
        if (Session.Tips && Mirror.SelfHandTiles.Count + 3 * (Mirror.Self.combination_tiles?.Count ?? 0) == 13)
            TipsBlock.Instance?.ShowTipsBlock(Mirror.SelfHandTiles, Mirror.Self.combination_tiles);
    }
    protected override void OnActionPlayed(TableAction action) {
        if (action.Silent || !GameCanvas.HasNonZeroGangScoreChanges(action.GangScoreChanges)) return;
        Presenter.ApplyScoreDeltas(action.GangScoreChanges);
        GameCanvas.Instance?.ShowGangScoreFloats(action.GangScoreChanges);
    }
    protected override bool HandleExtraMessage(string suffix, Response response) {
        if (suffix != "adjudication") return base.HandleExtraMessage(suffix, response);
        var info = response.refresh_player_tag_list_info;
        if (info != null) {
            RefreshTags(info.player_to_tag_list);
            Presenter.ApplyScores(info.player_to_score);
            Accept(null, info.guangdong_tips);
            RefreshStableTips();
        }
        return true;
    }
    protected override void OnShowResult(Response response) {
        var info = response.show_result_info;
        if (info?.guangdong_chicken.HasValue == true && Mirror.IndexToPosition.TryGetValue(info.hepai_player_index, out string seat)) {
            var winner = Mirror.Info(seat);
            string tag = info.guangdong_chicken.Value ? "gd_chicken" : "gd_non_chicken";
            winner.tag_list = (winner.tag_list ?? System.Array.Empty<string>()).Append(tag).Distinct().ToArray();
            Accept(null, info.guangdong_tips);
            RefreshStableTips();
        }
        revealedHands = response.show_result_info?.revealed_hands;
        Result = response.show_result_info?.guangdong_result;
        base.OnShowResult(response);
    }
    protected override void PresentSettlement(SettlementEnvelope env) {
        if (env.BloodBattleStep != "mid_win") {
            resumeAfterWin = false;
            base.PresentSettlement(env);
            return;
        }
        Manager.BeginSettlement();
        Presenter.BeginLifecycle(env);
        Presenter.CloseTableForSettlement();
        resumeAfterWin = true;
        OnBeforeHuPresented(env);
        Presenter.PresentHu(env);
    }
    protected override void OnTableClosedForSettlement(SettlementEnvelope env) {
        if (revealedHands == null) return;
        var others = new Dictionary<int, int[]>(revealedHands);
        if (env.IsHu && Session.SubRule != GuangdongMilRules.Doubles) others.Remove(env.WinnerIndex);
        Game3DManager.Instance?.RevealSichuanLiujuAllHands(others);
    }
    protected override void AppendScoreboard(SettlementEnvelope env) {
        if (SettlementSync.IsRestoring || env.BloodBattleStep == "settle_hu" && !env.FinalPanel) return;
        var totals = GuangdongMilRules.RoundChanges(Result, env.ScoreChanges);
        if (totals == null) { base.AppendScoreboard(env); return; }
        string winnerName = Mirror.IndexToPosition.TryGetValue(env.WinnerIndex, out string winnerPosition)
            ? Mirror.Info(winnerPosition)?.username ?? "" : "";
        var byOriginal = new Dictionary<int,int>();
        foreach (var pair in Mirror.IndexToPosition) {
            var player = Mirror.Info(pair.Value);
            if (player != null && totals.TryGetValue(pair.Key, out int delta)) byOriginal[player.original_player_index] = delta;
        }
        var snapshot = ScoreHistorySettlementHelper.CreateFromShowResult(Session.SubRule,
            env.HuClass, env.WinnerIndex, winnerName, env.HuScore, env.FanLabels,
            env.WinnerHand, env.WinnerMelds, env.BaseFu, env.FuFanList, null, byOriginal);
        int snapshotRow = -1;
        foreach (var pair in Mirror.IndexToPosition) {
            var player = Mirror.Info(pair.Value);
            if (player == null) continue;
            player.score_history ??= new List<string>();
            player.round_number_history ??= new List<int>();
            ScoreHistorySettlementHelper.AlignRoundNumberHistory(player.score_history, player.round_number_history);
            int row = player.round_number_history.IndexOf(Mirror.CurrentRound);
            totals.TryGetValue(pair.Key, out int delta);
            string value = delta > 0 ? "+" + delta : delta.ToString();
            // A reconnect snapshot may already include this round. Replace its row, never append it twice.
            if (row >= 0 && row < player.score_history.Count) player.score_history[row] = value;
            else { row = player.score_history.Count; player.score_history.Add(value); player.round_number_history.Add(Mirror.CurrentRound); }
            snapshotRow = row;
        }
        if (snapshotRow >= 0) {
            while (Mirror.RoundSettlementHistory.Count <= snapshotRow) Mirror.RoundSettlementHistory.Add(null);
            Mirror.RoundSettlementHistory[snapshotRow] = snapshot;
        }
        // Kong deltas were applied at the actual action. Only restore the authoritative absolute total here.
        Presenter.ApplyScores(env.ScoresAfter);
        GameSceneUIManager.Instance?.UpdateScoreRecord();
    }
    protected override void OnBeforeHuPresented(SettlementEnvelope env) {
        if (!env.IsQianggang || !env.RonDiscarderIndex.HasValue || !Mirror.IndexToPosition.TryGetValue(env.RonDiscarderIndex.Value, out string source)) return;
        var player = Mirror.Info(source);
        if (player?.combination_tiles == null || player.combination_masks == null) return;
        int index = player.combination_tiles.IndexOf($"g{env.WinTile}");
        if (index < 0 || index >= player.combination_masks.Count || player.combination_masks[index] == null) return;
        var mask = new List<int>(player.combination_masks[index]);
        for (int i = 0; i + 1 < mask.Count; i += 2) {
            if (mask[i] != 3 || mask[i + 1] != env.WinTile) continue;
            mask.RemoveRange(i, 2); TableMirror.ReplaceMeldMaskAt(player, index, mask.ToArray());
            player.combination_tiles[index] = $"k{env.WinTile}"; break;
        }
    }
    protected override void OnSettlementPresented(SettlementEnvelope env, ShowResultInfo info) {
        if (env.IsLiuju) Presenter.ApplyScores(env.ScoresAfter);
        if (Session.SubRule == GuangdongMilRules.Doubles) RoundPanel.Instance?.UpdateSichuanSettlement(info);
    }
    public override void OnSessionReset() {
        askClock.Reset();
        resumeAfterWin = false;
        // Cancel a still-fading draw result before its panel is cleared for the next table.
        RoundEndPresentation.Instance?.StopActiveSequence();
        Info = null; Result = null; revealedHands = null; GuangdongLocalTips.Clear(); GuangdongLocalTips.Clear(true);
        RefreshAvatarTags();
    }
}
