using UnityEngine;
using System.Linq;
using System.Collections.Generic;

/// <summary>
/// 长沙麻将。对应服务端 game_changsha/ChangshaGameState。
/// 与标准骨架的差别：海底捞月（最后一张暗牌提示 + 海底切牌单独落位）、小胡/大胡分值配置（听牌提示用）。
/// </summary>
public class ChangshaGameState : TurnBasedGameState {
    public const string RuleId = "changsha";

    public static ChangshaGameState Active => RuleRegistry.ActiveGameState as ChangshaGameState;

    /// <summary>庄家不加底分。</summary>
    public bool BaseScoreNoDealer { get; private set; }
    public int SmallHuScore { get; private set; } = 2;
    public int BigHuScore { get; private set; } = 8;
    public ChangshaRuleSettings RuleSettings { get; private set; } = new ChangshaRuleSettings();
    public const string ExchangeSixSubRule = "changsha/exchange_six";
    public ChangshaExchangeSixState ExchangeSixSnapshot { get; private set; }

    public override bool TryHandleActionButtonClick(string actionType) {
        if (Session.SubRule == ExchangeSixSubRule && ChangshaExchangeSixActions.TrySelectHand(actionType, ExchangeSixSnapshot))
            return true;
        return base.TryHandleActionButtonClick(actionType);
    }

    public override bool TryChooseAction(string action) {
        if (Session.SubRule == ExchangeSixSubRule && ChangshaExchangeSixActions.TryChoose(action, ExchangeSixSnapshot)) return true;
        return base.TryChooseAction(action);
    }

    private ChangshaExchangeSixState EnsureExchangeSixView() {
        if (ExchangeSixSnapshot == null) {
            ExchangeSixSnapshot = new ChangshaExchangeSixState {
                phase = "playing",
                public_state = new ChangshaExchangeSixPublic {
                    open_hands = new Dictionary<int, int[]>(),
                    four_joy_revealed = new Dictionary<int, int[]>(),
                    hand_counts = new Dictionary<int, int>(),
                },
                private_state = new ChangshaExchangeSixPrivate {
                    targets = new Dictionary<string, int[]>(),
                },
            };
        }
        if (ExchangeSixSnapshot.public_state == null) ExchangeSixSnapshot.public_state = new ChangshaExchangeSixPublic();
        if (ExchangeSixSnapshot.public_state.open_hands == null) ExchangeSixSnapshot.public_state.open_hands = new Dictionary<int, int[]>();
        if (ExchangeSixSnapshot.public_state.four_joy_revealed == null) ExchangeSixSnapshot.public_state.four_joy_revealed = new Dictionary<int, int[]>();
        if (ExchangeSixSnapshot.private_state == null) ExchangeSixSnapshot.private_state = new ChangshaExchangeSixPrivate();
        if (ExchangeSixSnapshot.private_state.targets == null) ExchangeSixSnapshot.private_state.targets = new Dictionary<string, int[]>();
        return ExchangeSixSnapshot;
    }

    private void ApplyExchangeSixRestore(Newtonsoft.Json.Linq.JObject restore) {
        if (restore == null) return;
        var view = EnsureExchangeSixView();
        var pub = view.public_state;
        var priv = view.private_state;
        view.restoring = true;
        ExitButtonManager.Instance?.SetRedealAvailable((bool?)restore["can_redeal"] == true, (int?)restore["deal_id"] ?? 0);
        pub.early_birds = restore["early_birds"]?.ToObject<int[]>();
        view.phase = (string)restore["phase"] ?? "playing";
        pub.rule_version = (int?)restore["rule_version"] ?? pub.rule_version;
        pub.deal_dice = restore["deal_dice"]?.ToObject<int[]>() ?? pub.deal_dice;
        pub.small_hu_forbidden_seat = (int?)restore["small_hu_forbidden_seat"];
        pub.dice = restore["dice"]?.ToObject<int[]>() ?? pub.dice;
        pub.source_offset = (int?)restore["source_offset"] ?? 0;
        pub.exchange_round = (int?)restore["exchange_round"] ?? 0;
        pub.completed_exchange_rounds = (int?)restore["completed_exchange_rounds"] ?? 0;
        pub.exchange_selection_seconds = (int?)restore["exchange_selection_seconds"] ?? 30;
        pub.exchange_choice_seconds = (int?)restore["exchange_choice_seconds"] ?? 2;
        pub.exchange_choice = restore["exchange_choice"]?.ToObject<ChangshaExchangeSixChoice>();
        pub.submitted_seats = restore["submitted_seats"]?.ToObject<int[]>() ?? new int[0];
        pub.disqualified_seats = restore["disqualified_seats"]?.ToObject<int[]>() ?? new int[0];
        pub.reported_ready_seats = restore["reported_ready_seats"]?.ToObject<int[]>() ?? new int[0];
        pub.open_hand_seats = restore["open_hand_seats"]?.ToObject<int[]>() ?? new int[0];
        pub.open_hands = restore["open_hands"]?.ToObject<Dictionary<int, int[]>>() ?? new Dictionary<int, int[]>();
        pub.four_joy_revealed = restore["four_joy_revealed"]?.ToObject<Dictionary<int, int[]>>() ?? new Dictionary<int, int[]>();
        pub.claim_tiles = restore["claim_tiles"]?.ToObject<int[]>() ?? new int[0];
        pub.kong_tiles = restore["kong_tiles"]?.ToObject<int[]>() ?? new int[0];
        pub.pending_kong = restore["pending_kong"]?.ToObject<ChangshaExchangeSixPendingKong>();
        pub.blind_kong = (bool?)restore["blind_kong"] ?? false;
        pub.kong_dice = restore["kong_dice"]?.ToObject<int[]>() ?? new int[0];
        pub.kong_positions = restore["kong_positions"]?.ToObject<int[]>() ?? new int[0];
        pub.hidden_draw_pending = (bool?)restore["hidden_draw_pending"] ?? false;
        priv.received_tiles = restore["received_tiles"]?.ToObject<int[]>();
        priv.selected_tiles = restore["selected_tiles"]?.ToObject<int[]>() ?? new int[0];
        priv.local_hint_context = restore["local_hint_context"] as Newtonsoft.Json.Linq.JObject;
        priv.open_hand_pass_hint = (bool?)restore["open_hand_pass_hint"] ?? false;
        GameCanvas.Instance?.ShowExchangeSixState(view, false);
        Game3DManager.Instance?.SyncChangshaExchangeHands(pub);
        Game3DManager.Instance?.SyncChangshaExchangeClaims(view);
        view.restoring = false;
    }

    private void SyncExchangeSixClockAndUi(ChangshaExchangeSixState view, double receivedAt,
        string dealTileType = null, bool robKong = false) {
        var auto = AutoActionPolicy.Current;
        auto.Cancel("换六张询问更新");
        bool claim = view.phase == "claims" || view.phase == "claims_recheck";
        bool hand = view.phase == "hand" || view.phase == "sea_self_win";
        var tiles = view.public_state.claim_tiles;
        Clock.IsQiangGangAsk = claim && robKong;
        // 同批多张不能仅因第一张在跳过列表里就放弃整批。
        Clock.CurrentAskCutTileId = claim && tiles?.Length == 1 ? tiles[0] : 0;
        Clock.LastAskActionTick = view.action_tick;
        Clock.AllowActionList = new List<string>(view.private_state.action_list ?? new string[0]);
        if (claim || hand) {
            // 保留服务器原始列表供候选校验，自动决策与手动按钮使用同一套带目标牌的动作词。
            bool canCut = Clock.AllowActionList.Contains("cut");
            Clock.AllowActionList = ChangshaExchangeSixActions.DisplayWords(view);
            if (canCut) Clock.AllowActionList.Add("cut");
        }
        Clock.IsSelfActionRequired = Clock.AllowActionList.Count > 0 && !Session.IsRealtimeSpectator;
        Clock.ForbiddenCutTiles.Clear();
        Clock.ForcedCutTiles.Clear();
        Clock.ApplyCurrentPlayerIndicator(Mirror.SeatOf(view.public_state.current_player_index));
        GameSceneMouseInputController.Instance?.SetActionInputPhase(!Clock.IsSelfActionRequired
            ? GameSceneMouseInputController.InputPhaseNone
            : Clock.AllowActionList.Contains("cut") || view.phase == "exchange"
                ? GameSceneMouseInputController.InputPhaseAskHand : GameSceneMouseInputController.InputPhaseAskOther);
        if (Clock.IsSelfActionRequired) {
            double elapsed = receivedAt > 0 ? Time.realtimeSinceStartupAsDouble - receivedAt : 0;
            double step = System.Math.Max(0, view.step_remaining - elapsed);
            double bank = System.Math.Max(0, view.remaining_time - System.Math.Max(0, elapsed - view.step_remaining));
            GameCanvas.Instance?.LoadingRemianTime(bank, step);
        } else {
            GameCanvas.Instance?.StopTimeRunning();
        }
        GameCanvas.Instance?.ShowExchangeSixState(view, false);
        Game3DManager.Instance?.SyncChangshaExchangeClaims(view);
        if (!Clock.IsSelfActionRequired || (!claim && !hand)) return;
        string word;
        float delay;
        bool resolved = claim ? auto.TryResolveClaim(out word, out delay)
                              : auto.TryResolveHand(dealTileType, out word, out delay);
        if (resolved && Clock.AllowActionList.Contains(word)) {
            auto.StartDelayedAutoChoose(word, delay);
        } else if (hand && Clock.AllowActionList.Count == 1 && auto.ShouldStartAutoCut(dealTileType)) {
            // 吃碰后没有摸牌，不能让通用摸切回退到手牌最右侧。
            var draw = GameCanvas.Instance?.GetDrawTile();
            if (draw != null && CanCutTile(draw.tileId)) auto.StartWaitAutoCut();
        }
    }

    protected override void OnAskHandAction(Response response) {
        if (Session.SubRule != ExchangeSixSubRule) {
            base.OnAskHandAction(response);
            return;
        }
        var info = response.ask_hand_action_info;
        var extra = info?.exchange_six_info;
        if (info == null || extra == null) {
            base.OnAskHandAction(response);
            return;
        }
        var view = EnsureExchangeSixView();
        view.phase = (string)extra["phase"] ?? "hand";
        view.action_tick = info.action_tick;
        view.remaining_time = info.remaining_time;
        view.step_remaining = info.step_remaining ?? 0;
        view.public_state.current_player_index = info.player_index;
        view.public_state.remaining_tiles = info.remain_tiles;
        Mirror.RemainTiles = info.remain_tiles;
        view.private_state.action_list = info.action_list ?? new string[0];
        view.private_state.targets = extra["targets"]?.ToObject<Dictionary<string, int[]>>() ?? new Dictionary<string, int[]>();
        view.private_state.cut_tiles = extra["cut_tiles"]?.ToObject<int[]>() ?? new int[0];
        if (extra["local_hint_context"] != null)
            view.private_state.local_hint_context = extra["local_hint_context"] as Newtonsoft.Json.Linq.JObject;
        if (extra["open_hand_pass_hint"] != null)
            view.private_state.open_hand_pass_hint = (bool)extra["open_hand_pass_hint"];
        SyncExchangeSixClockAndUi(view, response.received_monotonic ?? 0, info.deal_tile_type);
    }

    protected override void OnAskClaim(Response response) {
        if (Session.SubRule != ExchangeSixSubRule) {
            base.OnAskClaim(response);
            return;
        }
        var info = response.ask_other_action_info;
        var extra = info?.exchange_six_info;
        if (info == null || extra == null) {
            base.OnAskClaim(response);
            return;
        }
        var view = EnsureExchangeSixView();
        view.phase = (string)extra["phase"] ?? "claims";
        view.action_tick = info.action_tick;
        view.remaining_time = info.remaining_time;
        view.step_remaining = info.step_remaining ?? 0;
        view.public_state.claim_tiles = extra["claim_tiles"]?.ToObject<int[]>() ?? new int[0];
        if (extra["exchange_round"] != null) view.public_state.exchange_round = (int)extra["exchange_round"];
        if (extra["exchange_selection_seconds"] != null) view.public_state.exchange_selection_seconds = (int)extra["exchange_selection_seconds"];
        if (extra["exchange_choice_seconds"] != null) view.public_state.exchange_choice_seconds = (int)extra["exchange_choice_seconds"];
        view.public_state.exchange_choice = extra["exchange_choice"]?.ToObject<ChangshaExchangeSixChoice>();
        if (extra["submitted_seats"] != null) view.public_state.submitted_seats = extra["submitted_seats"].ToObject<int[]>();
        view.private_state.action_list = info.action_list ?? new string[0];
        view.private_state.targets = extra["targets"]?.ToObject<Dictionary<string, int[]>>() ?? new Dictionary<string, int[]>();
        if (extra["selected_tiles"] != null) view.private_state.selected_tiles = extra["selected_tiles"].ToObject<int[]>();
        if (extra["local_hint_context"] != null)
            view.private_state.local_hint_context = extra["local_hint_context"] as Newtonsoft.Json.Linq.JObject;
        if (extra["open_hand_pass_hint"] != null)
            view.private_state.open_hand_pass_hint = (bool)extra["open_hand_pass_hint"];
        SyncExchangeSixClockAndUi(view, response.received_monotonic ?? 0, robKong: (bool?)extra["is_rob_kong"] == true);
    }

    protected override bool HandleExtraMessage(string suffix, Response response) {
        if (suffix != "exchange_six_event") return base.HandleExtraMessage(suffix, response);
        if (response.gamestate_id != Session.GamestateId || Session.SubRule != ExchangeSixSubRule) return true;
        var ev = response.exchange_six_event;
        if (ev == null) return true;
        ApplyExchangeSixEvent(ev);
        return true;
    }

    private void ApplyExchangeSixEvent(Newtonsoft.Json.Linq.JObject ev) {
        string kind = (string)ev["event"];
        var view = EnsureExchangeSixView();
        var pub = view.public_state;
        var priv = view.private_state;
        switch (kind) {
            case "redeal_window":
                ExitButtonManager.Instance?.SetRedealAvailable(!GameSession.Current.IsRealtimeSpectator && (bool?)ev["available"] == true, (int?)ev["deal_id"] ?? 0);
                break;
            case "early_hands":
                view.phase = "early_hands";
                priv.action_list = new string[0];
                pub.open_hands = ev["open_hands"].ToObject<Dictionary<int, int[]>>();
                Game3DManager.Instance?.SyncChangshaExchangeHands(pub);
                GameCanvas.Instance?.ShowExchangeSixState(view, false);
                break;
            case "early_birds":
                view.phase = "early_birds";
                pub.early_birds = ev["birds"].ToObject<int[]>();
                GameCanvas.Instance?.ShowExchangeSixState(view, false);
                break;
            case "deal_dice":
                pub.early_birds = null;
                ExitButtonManager.Instance?.SetRedealAvailable(false);
                view.phase = "deal_dice";
                pub.deal_dice = ev["deal_dice"]?.ToObject<int[]>() ?? new int[0];
                pub.small_hu_forbidden_seat = (int?)ev["small_hu_forbidden_seat"];
                priv.action_list = new string[0];
                GameCanvas.Instance?.PlayExchangeSixDealDiceEvent(view);
                break;
            case "exchange_choice_decided":
                pub.exchange_choice = ev.ToObject<ChangshaExchangeSixChoice>();
                priv.action_list = new string[0];
                SyncExchangeSixClockAndUi(view, 0);
                break;
            case "exchange_submitted":
                pub.submitted_seats = ev["submitted_seats"]?.ToObject<int[]>() ?? pub.submitted_seats;
                if (ev["selected_tiles"] != null) priv.selected_tiles = ev["selected_tiles"].ToObject<int[]>();
                if ((int?)ev["seat"] == Session.SelfIndex) priv.action_list = new string[0];
                SyncExchangeSixClockAndUi(view, 0);
                break;
            case "exchange_roll":
                view.phase = "exchange_dice";
                pub.exchange_round = (int?)ev["exchange_round"] ?? pub.exchange_round;
                pub.dice = ev["dice"]?.ToObject<int[]>() ?? new int[0];
                pub.source_offset = (int?)ev["source_offset"] ?? 0;
                priv.action_list = new string[0];
                GameCanvas.Instance?.StopTimeRunning();
                GameCanvas.Instance?.PlayExchangeSixRollEvent(view);
                break;
            case "exchange_commit": {
                view.phase = "exchange_dice";
                pub.exchange_round = (int?)ev["exchange_round"] ?? pub.exchange_round;
                pub.completed_exchange_rounds = (int?)ev["completed_exchange_rounds"] ?? pub.completed_exchange_rounds;
                pub.dice = ev["dice"]?.ToObject<int[]>() ?? pub.dice;
                pub.source_offset = (int?)ev["source_offset"] ?? pub.source_offset;
                pub.disqualified_seats = ev["disqualified_seats"]?.ToObject<int[]>() ?? new int[0];
                var newHand = ev["hand_tiles"]?.ToObject<int[]>() ?? new int[0];
                priv.hand_tiles = newHand;
                priv.has_draw_slot = (bool?)ev["has_draw_slot"] ?? false;
                priv.received_tiles = ev["received_tiles"]?.ToObject<int[]>();
                if (ev["local_hint_context"] != null)
                    priv.local_hint_context = ev["local_hint_context"] as Newtonsoft.Json.Linq.JObject;
                Mirror.SelfHandTiles = new List<int>(newHand);
                Mirror.Self.hand_tiles = newHand;
                Mirror.Self.hand_tiles_count = newHand.Length;
                GameCanvas.Instance?.ApplyExchangeSixCommitEvent(view);
                break;
            }
            case "declaration_applied": {
                int seat = (int?)ev["seat"] ?? -1;
                string action = (string)ev["action"] ?? "";
                pub.reported_ready_seats = ev["reported_ready_seats"]?.ToObject<int[]>() ?? pub.reported_ready_seats;
                pub.open_hand_seats = ev["open_hand_seats"]?.ToObject<int[]>() ?? pub.open_hand_seats;
                if (ev["open_hand"] != null && seat >= 0) {
                    pub.open_hands[seat] = ev["open_hand"].ToObject<int[]>();
                    Game3DManager.Instance?.SyncChangshaExchangeHands(pub);
                }
                if (seat == Session.SelfIndex) priv.action_list = new string[0];
                if (seat >= 0) GameCanvas.Instance?.ShowChangshaDeclarationEvent(seat, action);
                SyncExchangeSixClockAndUi(view, 0);
                break;
            }
            case "four_joy_revealed": {
                int seat = (int?)ev["seat"] ?? -1;
                if (seat >= 0 && ev["tiles"] != null) pub.four_joy_revealed[seat] = ev["tiles"].ToObject<int[]>();
                break;
            }
            case "kong_public": {
                priv.action_list = new string[0];
                priv.targets?.Clear();
                priv.local_hint_context = null;
                string kPhase = (string)ev["phase"] ?? "open_kong_public";
                view.phase = kPhase;
                pub.current_player_index = (int?)ev["player_index"] ?? pub.current_player_index;
                pub.blind_kong = (bool?)ev["blind_kong"] ?? false;
                pub.hidden_draw_pending = (bool?)ev["hidden_draw_pending"] ?? false;
                if (ev["remaining_tiles"] != null) {
                    pub.remaining_tiles = (int)ev["remaining_tiles"];
                    Mirror.RemainTiles = pub.remaining_tiles;
                }
                if (ev["kong_tiles"] != null) pub.kong_tiles = ev["kong_tiles"].ToObject<int[]>();
                if (ev["kong_dice"] != null) pub.kong_dice = ev["kong_dice"].ToObject<int[]>();
                if (ev["kong_positions"] != null) pub.kong_positions = ev["kong_positions"].ToObject<int[]>();
                if (ev["pending_kong"] != null) pub.pending_kong = ev["pending_kong"].ToObject<ChangshaExchangeSixPendingKong>();
                if (kPhase == "blind_kong_declared") GameCanvas.Instance?.ShowChangshaBlindKongEvent(pub.current_player_index);
                GameCanvas.Instance?.ShowExchangeSixState(view, false);
                Game3DManager.Instance?.SyncChangshaExchangeClaims(view);
                break;
            }
            case "kong_clear":
                priv.action_list = new string[0];
                priv.targets?.Clear();
                pub.pending_kong = null;
                pub.kong_tiles = new int[0];
                if (ev["remaining_tiles"] != null) {
                    pub.remaining_tiles = (int)ev["remaining_tiles"];
                    Mirror.RemainTiles = pub.remaining_tiles;
                }
                GameCanvas.Instance?.ShowExchangeSixState(view, false);
                Game3DManager.Instance?.SyncChangshaExchangeClaims(view);
                break;
            case "blind_kong_revealed": {
                priv.action_list = new string[0];
                priv.targets?.Clear();
                view.phase = "blind_kong_revealed";
                pub.hidden_draw_pending = false;
                int seat = (int?)ev["seat"] ?? -1;
                if (seat >= 0 && ev["open_hand"] != null) {
                    pub.open_hands[seat] = ev["open_hand"].ToObject<int[]>();
                    Game3DManager.Instance?.SyncChangshaExchangeHands(pub);
                }
                GameCanvas.Instance?.ShowExchangeSixState(view, false);
                break;
            }
            case "open_hand_sync": {
                int seat = (int?)ev["seat"] ?? -1;
                if (seat >= 0 && ev["hand_tiles"] != null) {
                    pub.open_hands[seat] = ev["hand_tiles"].ToObject<int[]>();
                    Game3DManager.Instance?.SyncChangshaExchangeHands(pub);
                }
                break;
            }
            case "phase_idle":
                view.phase = "playing";
                pub.claim_tiles = new int[0];
                pub.current_player_index = (int?)ev["current_player_index"] ?? pub.current_player_index;
                if (ev["remaining_tiles"] != null) {
                    pub.remaining_tiles = (int)ev["remaining_tiles"];
                    Mirror.RemainTiles = pub.remaining_tiles;
                }
                priv.action_list = new string[0];
                priv.targets = new Dictionary<string, int[]>();
                if (ev["local_hint_context"] != null)
                    priv.local_hint_context = ev["local_hint_context"] as Newtonsoft.Json.Linq.JObject;
                if (ev["open_hand_pass_hint"] != null)
                    priv.open_hand_pass_hint = (bool)ev["open_hand_pass_hint"];
                SyncExchangeSixClockAndUi(view, 0);
                break;
        }
    }

    public override bool CanCutTile(int tileId) {
        if (Session.SubRule != ExchangeSixSubRule || ExchangeSixSnapshot == null) return base.CanCutTile(tileId);
        var own = ExchangeSixSnapshot.private_state;
        if (ExchangeSixSnapshot.phase == "exchange") return (own.action_list ?? new string[0]).Contains("changsha_exchange_six");
        if ((own.action_list ?? new string[0]).Contains("cut")) return (own.cut_tiles ?? new int[0]).Contains(tileId);
        // 等待别人行动不等于禁牌；允许查看、理牌。实际发切仍由allowActionList拦住。
        var context = own.local_hint_context?["context"];
        bool locked = context?["locked_patterns"] is Newtonsoft.Json.Linq.JObject
            || context?["reported_ready"]?.ToObject<bool>() == true;
        return !locked;
    }

    internal static string EarlyFailureCaption(IEnumerable<string> lines, int[] birds) =>
        "<size=34>" + string.Join("\n", lines) + "\n" + GameCanvas.EarlyBirdNames(birds) + "</size>";

    protected override void PresentSettlement(SettlementEnvelope env) {
        if (env.HuClass != "initial_hu") {
            if (Session.SubRule == ExchangeSixSubRule) {
                AutoActionPolicy.Current.Cancel("换六张结算");
                Clock.AllowActionList.Clear();
                Clock.IsSelfActionRequired = false;
                GameSceneMouseInputController.Instance?.SetActionInputPhase(GameSceneMouseInputController.InputPhaseNone);
                GameCanvas.Instance?.StopTimeRunning();
                GameCanvas.Instance?.HideExchangeSixState(keepDeclarations: true);
            }
            if (Session.SubRule == ExchangeSixSubRule && env.IsLiuju && env.BirdTiles?.Length == 3) {
                Manager.BeginSettlement();
                Presenter.BeginLifecycle(env);
                Presenter.CloseTableForSettlement();
                OnTableClosedForSettlement(env);
                AppendScoreboard(env);
                Presenter.ApplyScores(env.ScoresAfter);
                Presenter.PresentLiuju(EarlyFailureCaption(env.FanLabels, env.BirdTiles));
                return;
            }
            base.PresentSettlement(env);
            return;
        }
        // 起手胡在局中收分。提示独立排队，不被紧随的摸牌或鸣牌覆盖。
        Presenter.ApplyScores(env.ScoresAfter);
        if (!env.Silent && Mirror.IndexToPosition.TryGetValue(env.WinnerIndex, out string seat)) {
            string caption = "四喜";
            if (Session.SubRule != ExchangeSixSubRule) {
                var fans = env.FanLabels?.TakeWhile(fan => fan != "起手胡");
                caption = fans == null ? "起手胡" : string.Join("、", fans);
                if (string.IsNullOrEmpty(caption)) caption = "起手胡";
            }
            GameCanvas.Instance?.QueueChangshaDeclaration(seat, caption, env.WinnerHand,
                actionId:Session.SubRule == ExchangeSixSubRule ? "changsha_four_joy" : "initial_hu");
        }
        if (GameCanvas.HasNonZeroGangScoreChanges(env.ScoreChanges))
            GameCanvas.Instance?.ShowGangScoreFloats(env.ScoreChanges, 0f);
    }

    protected override void OnRoundStarted(GameInfo gameInfo) {
        ExchangeSixSnapshot = null;
        GameCanvas.Instance?.HideExchangeSixState();
        Game3DManager.Instance?.ClearChangshaExchangeHands();
        BaseScoreNoDealer = gameInfo.base_score_no_dealer ?? false;
        SmallHuScore = Mathf.Max(gameInfo.small_hu_score ?? 2, 1);
        BigHuScore = Mathf.Max(gameInfo.big_hu_score ?? 8, 1);
        RuleSettings = ChangshaRuleSettings.FromGameInfo(gameInfo);
        Game3DManager.Instance?.ClearChangshaOpenKongTilesImmediate();
        if (RuleSettings.open_kong_player.HasValue && RuleSettings.open_kong_tiles != null
            && RuleSettings.open_kong_tiles.Length > 0
            && Manager.indexToPosition.TryGetValue(RuleSettings.open_kong_player.Value, out string seat)) {
            Game3DManager.Instance?.ShowChangshaOpenKongTiles(seat, RuleSettings.open_kong_tiles, restore: true);
        }
        if (Session.SubRule == ExchangeSixSubRule && gameInfo.exchange_six_info != null) {
            ApplyExchangeSixRestore(gameInfo.exchange_six_info);
        }
    }

    /// <summary>剩一张时亮出海底暗牌提示，否则收起。</summary>
    protected override void OnHandAskReceived(AskHandActionGBInfo info) {
        if (info.remain_tiles == 1) {
            Game3DManager.Instance?.ShowChangshaSeaBottomConcealedTile();
        } else {
            Game3DManager.Instance?.ClearChangshaSeaBottomConcealedTile();
        }
    }

    /// <summary>海底切牌：不走普通弃牌落位，单独摆到海底位置并记入镜像。</summary>
    protected override bool TryApplyFamilyWord(TableAction action, string word) {
        if (Session.SubRule == ExchangeSixSubRule && word == "buzhang"
            && action.CombinationTarget?.StartsWith("G") == true) {
            // 暗杠补张的操作名是补张，实体仍须进入暗杠串行队列，先移手牌再建立四张副露。
            var player = Mirror.Info(action.Seat);
            TableMirror.AppendMeld(player, action.CombinationTarget, action.CombinationMask);
            var removed = GameRecordMeldCodec.ExtractHandTilesFromMask(action.CombinationMask);
            int drawTile = action.Seat == "self" ? Mirror.LastDealTileId : action.CombinationMask[1];
            if (action.Seat == "self") {
                if (action.IsMoGang && removed.Remove(drawTile)) {
                    Mirror.SelfHandTiles.Remove(drawTile);
                    GameCanvas.Instance.ChangeHandCards("RemoveGetCard", drawTile, null, null);
                }
                foreach (int removedTile in removed) Mirror.SelfHandTiles.Remove(removedTile);
                GameCanvas.Instance.ChangeHandCards("RemoveCombinationCard", 0, removed.ToArray(), null);
            } else player.hand_tiles_count -= 4;
            Game3DManager.Instance.Change3DTile("angang", drawTile, 4, action.Seat, false,
                action.CombinationMask, isMoGang: action.IsMoGang);
            return true;
        }
        if (Session.SubRule == ExchangeSixSubRule && word == "changsha_batch_claim") {
            Game3DManager.Instance?.PrepareChangshaBatchClaim(Mirror.SeatOf(action.CutFromPlayer.Value), action.CutTile.Value, action.Seat);
            return true;
        }
        if (Session.SubRule == ExchangeSixSubRule && word == "changsha_kong_continue") {
            int continuationTile = action.CutTile.Value;
            Mirror.RemoveClaimedDiscard(action.Seat, continuationTile);
            Game3DManager.Instance?.ReturnChangshaContinuationTile(action.Seat, continuationTile);
            if (action.Seat == "self") {
                Mirror.SelfHandTiles.Add(continuationTile);
                GameCanvas.Instance?.ChangeHandCards("GetCard", continuationTile, null, null);
            } else {
                Mirror.Info(action.Seat).hand_tiles_count++;
                Game3DManager.Instance?.Change3DTile("GetCard", continuationTile, 0, action.Seat, false, null);
            }
            return true;
        }
        if (Session.SubRule == ExchangeSixSubRule && word == "cut" && action.CutTiles != null && action.CutTiles.Length > 0) {
            foreach (int replacementTile in action.CutTiles) {
                Mirror.AddDiscard(action.Seat, replacementTile, false);
                Game3DManager.Instance?.Change3DTile("SetDiscardWithoutAnimation", replacementTile, 0, action.Seat, true, null);
            }
            Mirror.LastCutCardID = action.CutTiles[action.CutTiles.Length - 1];
            Mirror.LastDiscardPlayerPosition = action.Seat;
            return true;
        }
        if (word == "deal_gang_tile" && action.DealTiles != null && action.DealTiles.Length > 0
            && System.Array.TrueForAll(action.DealTiles, ChangshaFanText.IsChangshaTileId)) {
            // 服务端仅对公开开杠发送真实数组；普通补张本家用标量，他家数组为0。
            Game3DManager.Instance?.ShowChangshaOpenKongTiles(action.Seat, action.DealTiles);
            if (action.Seat != "self") {
                Mirror.RemainTiles -= action.DealTiles.Length;
                Mirror.Info(action.Seat).hand_tiles_count += action.DealTiles.Length;
                return true;
            }
        }
        if (word != "cut" || !action.SeaBottomDiscard) return false;
        if (!action.CutTile.HasValue || action.CutTile.Value <= 0) {
            Debug.LogError("长沙海底弃牌缺少牌值");
            return true;
        }
        int tile = action.CutTile.Value;
        Game3DManager.Instance?.PlaceChangshaSeaBottomDiscardTile(tile, action.Seat, action.CutClass, action.IsRiichiHorizontal);
        Mirror.LastCutCardID = tile;
        Mirror.LastDiscardPlayerPosition = action.Seat;
        PlayerInfoClass info = Mirror.Info(action.Seat);
        if (info != null) {
            info.discard_tiles.Add(tile);
            info.discard_riichi_flags.Add(action.IsRiichiHorizontal);
        }
        return true;
    }

    protected override void OnTableClosedForSettlement(SettlementEnvelope env) {
        if (Session.SubRule == ExchangeSixSubRule && env.IsHu && env.HuClass != "hu_self" && env.RonDiscarderIndex.HasValue)
            Game3DManager.Instance?.RegisterChangshaPublicRiverTile(Mirror.SeatOf(env.RonDiscarderIndex.Value), env.WinTile);
        Game3DManager.Instance?.ClearChangshaExchangeHands();
        Game3DManager.Instance?.ClearChangshaSeaBottomConcealedTile();
        Game3DManager.Instance?.ClearChangshaOpenKongTiles();
    }

    protected override SettlementEnvelope BuildEnvelope(ShowResultInfo info) {
        SettlementEnvelope env = base.BuildEnvelope(info);
        if (info.big_hu_points != null && Session.SubRule == ExchangeSixSubRule) {
            if (BoardCanvas.Instance) BoardCanvas.Instance.BigHuPoints = info.big_hu_points;
            for (int seat = 0; seat < info.big_hu_points.Length; seat++) {
                if (Mirror.PlayerToInfo.TryGetValue(Mirror.SeatOf(seat), out var player))
                    player.bigHuPoints = info.big_hu_points[seat];
            }
        }
        env.BirdTiles = ChangshaFanText.ResolveBirdTiles(info.bird_tiles);
        env.Extras = null;
        return env;
    }

    protected override void AppendScoreboard(SettlementEnvelope env) {
        if (SettlementSync.IsRestoring) return;
        if (Session.SubRule != ExchangeSixSubRule) {
            base.AppendScoreboard(env);
            return;
        }
        // 四喜已经即时刷分。历史记完整局差，账面分数按服务端绝对分写入，不能再加一次。
        Presenter.AppendScoreboard(env, null, env.ScoreChanges);
    }

    public override void OnSessionReset() {
        ExchangeSixSnapshot = null;
        GameCanvas.Instance?.HideExchangeSixState();
        Game3DManager.Instance?.ClearChangshaExchangeHands();
        Game3DManager.Instance?.ClearChangshaSeaBottomConcealedTile();
        BaseScoreNoDealer = false;
        SmallHuScore = 2;
        BigHuScore = 8;
        RuleSettings = new ChangshaRuleSettings();
        Game3DManager.Instance?.ClearChangshaOpenKongTilesImmediate();
    }
}
