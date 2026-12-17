using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

internal static class RegionalTurnRuleBootstrap {
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    internal static void Register() => RegionalTurnGameState.Register();
}

internal sealed class RegionalTurnGameState : TurnBasedGameState {
    internal const string Xiangshan = "xiangshan/standard";
    internal const string FourSeas = "new_chinese/four_seas";
    internal const string Kawuxing = "kawuxing/standard";
    internal const string KawuxingThree = "kawuxing/three_player";
    internal static bool IsKawuxing(string subRule) => subRule == Kawuxing || subRule == KawuxingThree;
    internal const string Transfer = "four_seas_transfer";
    internal const string Bury = "four_seas_bury";
    internal const string KawuxingDescription = "卡五星又称掐五星、卡五心，由随州拳打脚踢发展演变而来，起源于湖北省随州市随县三里岗，后在大悟县四姑镇北山村发展出三人打法，以和牌时持有4和6、和卡5即可翻倍而得名。";
    internal const string XiangshanDescription = "象山麻将是由【firebland】整理提交的一款浙江宁波象山地区传统地方麻将规则。游戏在144张牌的基础上，引入了极具特色的“做生意”（吃碰三下双向包赔）、“拉杠”与“送杠”机制，使得牌局在传统防守之外更添高倍率的刺激与博弈。如在测试中发现规则bug或有任何建议，可以联系规则提供者Q【1700822060】，也可在开发群1084537740反馈。";
    internal const string FourSeasDescription = "四海麻将是基于造牌理念发展而来的一种易上手、且兼具娱乐性和竞技性的麻将规则。\n四海秉承的造牌理念，是通过合理的规则设计，鼓励玩家在基本和牌型的基础上，进一步构建更具美感和难度的大牌，而不是一昧的小牌抢快和。";
    public override bool IsSelfLocked => IsKawuxing(Session.SubRule) && current?.declared_ready?.Contains(Session.SelfIndex) == true;
    internal static RegionalTurnInfo Info => (RuleRegistry.ActiveGameState as RegionalTurnGameState)?.current;
    private RegionalTurnInfo current;

    internal static void Register() {
        RuleRecordCodecRegistry.RegisterRoundProperty("regional_turn", (round, token) =>
            round.regionalTurn = (token as Newtonsoft.Json.Linq.JObject)?.ToObject<RegionalTurnInfo>());
        RuleRecordCodecRegistry.RegisterTickScoreHandler("kawuxing", (round, tick) => {
            if (tick.Count < 3 || (tick[1] != "kong" && tick[1] != "ready_payment")) return false;
            RuleRecordCodecRegistry.AddSeatScoreChanges(round, RuleRecordCodecRegistry.ParseScoreChangesArray(tick, tick.Count - 1));
            return true;
        });
        RuleNameDictionary.WholeName["xiangshan"] = RuleNameDictionary.WholeName[Xiangshan] = "象山麻将";
        RuleNameDictionary.ShortName["xiangshan"] = RuleNameDictionary.ShortName[Xiangshan] = "象山";
        RuleNameDictionary.WholeName[FourSeas] = "四海麻将";
        RuleNameDictionary.WholeName["kawuxing"] = RuleNameDictionary.WholeName[Kawuxing] = "卡五星麻将";
        RuleNameDictionary.WholeName[KawuxingThree] = "卡五星麻将（三人）";
        RuleNameDictionary.ShortName["kawuxing"] = RuleNameDictionary.ShortName[Kawuxing] = "卡五星";
        RuleNameDictionary.ShortName[KawuxingThree] = "卡五星（三人）";
        RuleNameDictionary.ShortName[FourSeas] = "四海";
        var xiangshan = Manifest("xiangshan", Xiangshan, "象山麻将", true);
        xiangshan.LobbyName = "象山麻将";
        xiangshan.LobbyOrder = 36;
        xiangshan.LobbySubRules = new[] { new RuleLobbySubRule(Xiangshan, "象山麻将", XiangshanDescription) };
        xiangshan.CreateRoomDefaults = new Dictionary<string, object> {
            { CreateRoomKeys.SubRule, 0 }, { CreateRoomKeys.RoundTimer, 3 }, { CreateRoomKeys.StepTimer, 1 },
            { CreateRoomKeys.Tips, true }, { CreateRoomKeys.CountTips, false }, { CreateRoomKeys.PointerTips, true },
            { CreateRoomKeys.Password, false }, { CreateRoomKeys.RandomSeed, false }, { CreateRoomKeys.TouristLimit, false },
            { CreateRoomKeys.AllowSpectator, true }
        };
        RuleRegistry.Register(xiangshan);
        RuleRegistry.RegisterSubRule(FourSeas, Manifest("new_chinese", FourSeas, "四海麻将", false));
        var kawuxing = Manifest("kawuxing", Kawuxing, "卡五星麻将", false, true);
        kawuxing.LobbyName = "卡五星麻将"; kawuxing.LobbyOrder = 37;
        kawuxing.LobbySubRules = new[] {
            new RuleLobbySubRule(Kawuxing, "四人制", KawuxingDescription),
            new RuleLobbySubRule(KawuxingThree, "三人制", KawuxingDescription)
        };
        kawuxing.CreateRoomDefaults = new Dictionary<string, object> { { CreateRoomKeys.SubRule, 0 }, { CreateRoomKeys.RoundTimer, 3 }, { CreateRoomKeys.StepTimer, 1 }, { CreateRoomKeys.Tips, true }, { CreateRoomKeys.CountTips, false }, { CreateRoomKeys.PointerTips, true }, { CreateRoomKeys.Password, false }, { CreateRoomKeys.RandomSeed, false }, { CreateRoomKeys.TouristLimit, false }, { CreateRoomKeys.AllowSpectator, true } };
        RuleRegistry.Register(kawuxing);
        RuleRegistry.RegisterSubRule(KawuxingThree, Manifest("kawuxing", KawuxingThree, "卡五星麻将（三人）", false, true));
        ActionWords.Register(new ActionWordSpec { Word = Transfer, Label = _ => "传牌",
            RequiresManualChoice = true, BlocksAutoCut = true, Expand = TileChoices });
        ActionWords.Register(new ActionWordSpec { Word = "four_seas_pass", Label = _ => "不传",
            Kind = ActionWordKind.Pass });
        ActionWords.Register(new ActionWordSpec { Word = Bury, Label = _ => "埋牌", BlocksAutoCut = true,
            Expand = TileChoices });
        ActionWords.Register(new ActionWordSpec { Word = "kawuxing_liangdao", Label = _ => "亮倒",
            RequiresManualChoice = true, BlocksAutoCut = true,
            Expand = word => (Info?.ready_discards ?? Array.Empty<int>())
                .Select(tile => new ActionCandidate(word, new[] { tile }, tile)).ToArray() });
        ActionWords.Register(new ActionWordSpec { Word = "xiangshan_visible_kong", Label = _ => "亮暗杠",
            Expand = action => Mirror.SelfHandTiles.GroupBy(tile => tile).Where(group => group.Count() == 4)
                .Select(group => new ActionCandidate(action, group.ToArray(), group.Key)).ToArray() });
    }

    private static RuleManifest Manifest(string rule, string subRule, string name, bool flowers, bool kawuxing = false) {
        return new RuleManifest {
            RuleId = rule, DefaultSubRule = subRule, DisplayName = name, OutboundChannel = rule,
            GameStateFactory = () => new RegionalTurnGameState(), BuildRoom = BuildRoom,
            ReplayFactory = record => record.CreateRegionalTurnReplay(flowers, kawuxing),
            RulebookKey = flowers ? "xiangshan" : kawuxing ? "kawuxing" : "custom",
            RulebookPath = (s, c) => flowers ? "/rulebooks/象山麻将规则书.docx" : kawuxing ? "/rulebooks/卡五星/卡五星麻将规则书.docx" : "/rulebook/custom?sub_rule=new_chinese%2Ffour_seas",
            HasFlowerReplacement = flowers, FaceDownAnkan = flowers, PeekAnkan = false,
            OpeningHandHasDrawSlot = info => info?.regional_turn?.self_has_draw_slot == true,
            RonWinTileTravelsFromRiver = true, SupportsRobbedAddedKongSource = true,
            DefaultHepaiLimit = flowers || kawuxing ? 1 : 20, RoundName = RoundTextDictionary.WindNumberRoundName,
            MaxRoundText = rounds => $"{rounds * (subRule == KawuxingThree ? 3 : 4)}局",
            MaxRoundInfoText = kawuxing ? info => $"{info.max_round * MahjongPlayerCount.ForSubRule(info.sub_rule)}局" : null,
            Tingpai = RegionalTurnHints.Waiting, DescribeWaitingTile = RegionalTurnHints.Describe,
            FanValueText = (r, label) => RegionalTurnHints.FanValue(label, flowers, kawuxing),
            ScoreboardFanText = q => kawuxing ? $"×{q.HuScore}" : $"{q.HuScore}{(flowers ? "番" : "分")}",
            SettlementTotal = q => new SettlementTotalDisplay {
                FanText = kawuxing ? $"×{q.HuScore}" : $"{q.HuScore}{(flowers ? "番" : "分")}",
                ScoreText = q.WinnerPointDelta.HasValue ? $"+{q.WinnerPointDelta.Value}点" : ""
            },
            StatsFanNames = RegionalTurnHints.FanNames(flowers, kawuxing)
        };
    }

    private static IReadOnlyList<ActionCandidate> TileChoices(string action) =>
        Mirror.SelfHandTiles.Distinct().OrderBy(tile => tile)
            .Select(tile => new ActionCandidate(action, new[] { tile }, tile)).ToArray();

    internal static RoomCreationRequest BuildRoom(RoomCreationInput input) {
        bool flowers = input.SubRule == Xiangshan || input.Rule == "xiangshan";
        bool kawuxing = input.SubRule == Kawuxing || input.SubRule == KawuxingThree || input.Rule == "kawuxing";
        bool high = !flowers && input.DetailedConfig.TryGetValue("high_minimum", out var raw) && raw is bool enabled && enabled;
        if (kawuxing) {
            var cardFiveConfig = new Qingque_Create_RoomConfig {
                Rule = "kawuxing", SubRule = input.SubRule, RoomName = input.RoomName, GameRound = input.GameRound,
                Password = input.PasswordEnabled ? input.Password : "", RandomSeed = input.RandomSeedEnabled ? input.RandomSeed : "",
                RoundTimer = input.RoundTimer, StepTimer = input.StepTimer, Tips = input.Tips, CountTips = input.CountTips,
                PointerTips = input.PointerTips, TouristLimit = input.TouristLimit, AllowSpectator = input.AllowSpectator, EventId = input.EventId
            };
            return cardFiveConfig.Validate(out string kawuxingError, input.PasswordEnabled, input.RandomSeedEnabled)
                ? RoomCreationRequest.Valid(cardFiveConfig, network => network.CreateKawuxingRoom(cardFiveConfig))
                : RoomCreationRequest.Invalid(kawuxingError);
        }
        var config = new Qingque_Create_RoomConfig {
            Rule = flowers ? "xiangshan" : "new_chinese", SubRule = flowers ? Xiangshan : FourSeas,
            RoomName = input.RoomName, GameRound = flowers ? 4 : input.GameRound == 4 ? 4 : 2,
            Password = input.PasswordEnabled ? input.Password : "", RandomSeed = input.RandomSeedEnabled ? input.RandomSeed : "",
            RoundTimer = input.RoundTimer, StepTimer = input.StepTimer, Tips = input.Tips,
            CountTips = input.CountTips, PointerTips = input.PointerTips, TouristLimit = input.TouristLimit,
            AllowSpectator = input.AllowSpectator, EventId = input.EventId
        };
        return config.Validate(out string error, input.PasswordEnabled, input.RandomSeedEnabled)
            ? RoomCreationRequest.Valid(config, network => network.CreateRegionalTurnRoom(config, high))
            : RoomCreationRequest.Invalid(error);
    }

    protected override void OnRoundStarted(GameInfo info) {
        current = info?.regional_turn;
        if (IsKawuxing(Session.SubRule) && current?.ready_hands != null) {
            foreach (var ready in current.ready_hands)
                ShowReadyHand(ready.Key, ready.Value);
        }
        if (Session.SubRule != FourSeas || current?.buried == null) return;
        foreach (int[] entry in current.buried) {
            if (entry?.Length != 2) continue;
            string seat = Mirror.SeatOf(entry[0]);
            Game3DManager.Instance?.Change3DTile("SetBuhuacardWithoutAnimation", 0, 0, seat, false, null);
        }
    }

    protected override void OnAskHandAction(Response response) {
        current = response.game_info?.regional_turn ?? current;
        base.OnAskHandAction(response);
    }

    protected override void OnAskClaim(Response response) {
        current = response.game_info?.regional_turn ?? current;
        base.OnAskClaim(response);
    }

    protected override void OnDoAction(Response response) {
        var previousReady = current?.declared_ready;
        current = response.game_info?.regional_turn ?? current;
        var info = response.do_action_info;
        if (info?.action_list == null) return;
        if (info.action_list.Contains("four_seas_transferred")) {
            var snapshot = response.game_info;
            var tiles = snapshot?.self_hand_tiles;
            bool drawSlot = current?.self_has_draw_slot == true;
            void ApplyExchange() {
                if (tiles == null || !ReferenceEquals(RuleRegistry.ActiveGameState, this)) return;
                Mirror.SelfHandTiles = tiles.ToList();
                GameCanvas.Instance?.ChangeHandCards(drawSlot ? "InitHandCardsWithDrawSlot" : "InitHandCards",
                    0, tiles, null);
                Game3DManager.Instance?.Change3DTile("InitHandCards", 0, 0, null, false, null);
            }
            GameCanvas.Instance?.ClearActionButton();
            if (GameCanvas.Instance?.PlayPublicSingleTileExchange(current?.transfer, Mirror.IndexToPosition, ApplyExchange) != true)
                ApplyExchange();
            return;
        }
        if (info.action_list.Contains("four_seas_buried")) {
            string seat = Mirror.SeatOf(info.action_player);
            if (info.silent != true && !TableCatchupMode.IsFastForwarding)
                GameCanvas.Instance?.ShowActionDisplay(seat, Bury, Session.RoomRule);
            int tile = info.cut_tile ?? 0;
            if (seat == "self" && tile > 0) {
                Mirror.SelfHandTiles.Remove(tile);
                Mirror.LastDealTileId = 0;
                GameCanvas.Instance?.ChangeHandCards("RemoveBuhuaCard", tile, Mirror.SelfHandTiles.ToArray(), null);
                GameCanvas.Instance?.ConsolidateHand(false);
            }
            else if (Mirror.Info(seat) is PlayerInfoClass player)
                player.hand_tiles_count = Math.Max(0, player.hand_tiles_count - 1);
            Game3DManager.Instance?.Change3DTile("Buhua", tile, 0, seat, info.cut_class == true, null, concealedDiscard: true);
            GameCanvas.Instance?.ClearActionButton();
            return;
        }
        if (info.action_list.Contains("four_seas_reveal") && info.cut_tile.HasValue) {
            string seat = Mirror.SeatOf(info.action_player);
            Mirror.LastCutCardID = info.cut_tile.Value;
            Mirror.LastDiscardPlayerPosition = seat;
            Mirror.Info(seat)?.discard_tiles.Add(info.cut_tile.Value);
            var table = Game3DManager.Instance;
            if (table != null) table.StartCoroutine(RevealBurial(table, seat, info.cut_tile.Value));
            return;
        }
        base.OnDoAction(response);
        if (IsKawuxing(Session.SubRule) && info.action_list.Contains("cut")
            && current?.ready_hands?.TryGetValue(info.action_player, out var hand) == true) {
            if (previousReady?.Contains(info.action_player) != true && info.silent != true && !TableCatchupMode.IsFastForwarding)
                GameCanvas.Instance?.ShowActionDisplay(Mirror.SeatOf(info.action_player), "kawuxing_liangdao", Session.RoomRule);
            ShowReadyHand(info.action_player, hand);
        }
        if (Session.SubRule == Xiangshan && current?.kong_reveals?.Length > 0
            && Mirror.Info(Mirror.SeatOf(info.action_player)) is PlayerInfoClass actor) {
            ApplyKongReveals(actor.combination_tiles, actor.combination_masks, current.kong_reveals);
            var table = Game3DManager.Instance;
            if (table != null) table.StartCoroutine(RefreshRevealedKongs(table, Mirror.SeatOf(info.action_player)));
        }
    }

    private void ShowReadyHand(int playerIndex, int[] hand) {
        var table = Game3DManager.Instance;
        if (table != null && playerIndex != Session.SelfIndex)
            table.StartCoroutine(RevealReadyHand(table, playerIndex, hand));
    }

    private IEnumerator RevealReadyHand(Game3DManager table, int playerIndex, int[] hand) {
        string seat = Mirror.SeatOf(playerIndex);
        while (IsActive && table.HasPendingRecordStepAnimations(seat)) yield return null;
        if (!IsActive || current?.ready_hands?.ContainsKey(playerIndex) != true) yield break;
        yield return table.PlayHepaiHandReveal(new HepaiPresentationRequest {
            HepaiPlayerIndex = playerIndex, WinnerPosition = seat, HepaiPlayerHand = hand,
            WinTileMode = HepaiWinTilePresentMode.RonInstantThenPause
        });
    }

    internal static void ApplyKongReveals(List<string> codes, List<int[]> masks, int[][] reveals) {
        foreach (int[] entry in reveals) {
            if (entry?.Length != 2 || entry[0] < 0 || entry[0] >= masks.Count || entry[0] >= codes.Count) continue;
            int tile = entry[1];
            codes[entry[0]] = $"G{tile}";
            masks[entry[0]] = new[] { 2, tile, 0, tile, 0, tile, 2, tile };
        }
    }

    internal static IEnumerator RefreshRevealedKongs(Game3DManager table, string seat) {
        while (table.HasPendingRecordStepAnimations(seat)) yield return null;
        table.RebuildPlayerMelds(seat);
    }

    private static IEnumerator RevealBurial(Game3DManager table, string seat, int tile) {
        while (table.HasPendingRecordStepAnimations(seat)) yield return null;
        var flowers = table.GetPosPanel(seat)?.buhuaPosition;
        if (flowers != null && flowers.childCount > 0)
            MahjongObjectPool.Instance?.Return(-1, flowers.GetChild(flowers.childCount - 1).gameObject);
        table.Change3DTile("SetDiscardWithoutAnimation", tile, 0, seat, false, null);
    }

    public override void OnSessionReset() {
        if (Session.SubRule == FourSeas) GameCanvas.Instance?.ClearXueliuExchangePresentation();
        current = null;
        base.OnSessionReset();
    }
}











