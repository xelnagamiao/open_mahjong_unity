using System.Collections.Generic;
using UnityEngine;

internal static class TuidaoRuleBootstrap {
    internal const string RuleId = "guangdong";
    internal const string SubRule = "guangdong/tuidao_mil2024";
    internal const string PingjiZimoNoChowKey = "pingji_zimo_no_chow";
    internal const string DisableDiscardWinKey = "disable_discard_win";
    internal const string DisableReadyKey = "disable_ready";

    internal static Dictionary<string, object> Detail(bool pingjiZimoNoChow = false, bool disableDiscardWin = false,
            bool disableReady = false) => new Dictionary<string, object> {
        { "edition", "mil-tuidao-2024-om1" }, { "fan_cap", 32 }, { "wildcards", false },
        { PingjiZimoNoChowKey, pingjiZimoNoChow },
        { DisableDiscardWinKey, disableDiscardWin }, { DisableReadyKey, disableReady },
    };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Register() {
        RuleNameDictionary.WholeName[GuangdongMilRules.SubRule] = "广东麻将（MIL 2023，花鬼）";
        RuleNameDictionary.WholeName[GuangdongMilRules.Doubles] = "广东麻将（推广）2V2 双打";
        RuleNameDictionary.ShortName[GuangdongMilRules.Doubles] = "广东双打";
        RuleNameDictionary.ShortName[GuangdongMilRules.SubRule] = "广东花鬼";
        RuleNameDictionary.WholeName[GuangdongStandardHints.SubRule] = GuangdongStandardHints.DisplayName;
        RuleNameDictionary.ShortName[GuangdongStandardHints.SubRule] = GuangdongStandardHints.DisplayName;
        GuangdongRecordSettlementCodec.RegisterRecordCodecs();
        RuleRegistry.Register(new RuleManifest {
            ReplayFactory = record => record.CreateTuidaoReplayModule(),
            CreateSettlementCodec = () => new GuangdongRecordSettlementCodec(),
            BuildRoom = TuidaoRoomBuilder.Build,
            RuleId = RuleId, DefaultSubRule = SubRule, DisplayName = "广东麻将", LobbyOrder = 15,
            LobbySubRules = new[] { new RuleLobbySubRule(SubRule, "MIL 2024（推倒和）",
                "MIL《推倒和麻将（推广）竞赛规则（试行2024版）》：136张、十三张手牌，无花无癞子。可以吃碰杠，报听可选，头跳；番数相加32封顶，另加2底分，自摸三家付，点和一家付双份。杠分即时结算。战术鸣牌默认开启，有机器人时关闭；普通询问按房间步时加剩余局时，抢断再问独立5秒，允许升级申请。"), new RuleLobbySubRule(GuangdongMilRules.SubRule, "MIL 2023（花鬼）", GuangdongMilRules.Description),
                new RuleLobbySubRule(GuangdongMilRules.Doubles, "MIL 2023（2V2 双打）", GuangdongMilRules.DoublesDescription),
                new RuleLobbySubRule(GuangdongStandardHints.SubRule, GuangdongStandardHints.DisplayName, "") },
            CreateRoomDefaults = new Dictionary<string, object> {
                { CreateRoomKeys.SubRule, 0 }, { CreateRoomKeys.GameRound, 4 },
                { CreateRoomKeys.RoundTimer, 3 }, { CreateRoomKeys.StepTimer, 1 },
                { CreateRoomKeys.Tips, true }, { CreateRoomKeys.CountTips, false },
                { CreateRoomKeys.PointerTips, true }, { CreateRoomKeys.Password, false },
                { CreateRoomKeys.RandomSeed, false }, { CreateRoomKeys.TouristLimit, false },
                { CreateRoomKeys.AllowSpectator, true },
                { CreateRoomKeys.TacticalCall, true },
                { GuangdongMilRules.MinimumScoreKey, true },
                { PingjiZimoNoChowKey, false },
                { DisableDiscardWinKey, false }, { DisableReadyKey, false },
            },
            OpeningHandHasDrawSlot = info => info?.sub_rule == GuangdongMilRules.Doubles && info.players_info != null
                && System.Array.Exists(info.players_info, p => p.hand_tiles != null && p.has_draw_slot == true),
            GameStateFactory = () => new TuidaoGameState(), OutboundChannel = "guangdong",
            SubRuleGameStateFactory = subRule => GuangdongMilRules.UsesGuangdongProtocol(subRule) ? (IGameState)new GuangdongMilGameState() : new TuidaoGameState(),
            Tingpai = query => GuangdongMilRules.UsesGuangdongProtocol(query.SubRule) ? GuangdongLocalTips.Waiting(query) : TuidaoHandCalculator.Waits(query.Hand, query.Melds),
            DescribeWaitingTile = query => GuangdongMilRules.UsesGuangdongProtocol(query.SubRule) ? GuangdongLocalTips.Describe(query) : TuidaoHandCalculator.Describe(query),
            HintCellWidth = sub => GuangdongMilRules.UsesGuangdongProtocol(sub) ? 100f : 84f,
            TileCopiesForSubRule = (sub, tile) => GuangdongMilRules.IsMil(sub) && GuangdongMilRules.IsGhost(tile) ? 1 : 4,
            RoundName = round => $"第{round}局", MaxRoundText = rounds => $"{rounds * 4}局",
            RoundSupplementText = info => GuangdongMilRules.IsMil(info.sub_rule) ? "花鬼" : "无癞子",
            HandJokerTiles = subRule => GuangdongMilRules.IsMil(subRule) ? new[] {55,56,57,58} : System.Array.Empty<int>(),
            FanNameText = (rule, name) => GuangdongMilRules.UsesGuangdongProtocol(rule) ? GuangdongMilRules.FanName(name) : name,
            FanValueText = (rule, name) => rule == GuangdongStandardHints.SubRule ? name?.Split('|').Length == 4 ? name.Split('|')[2] + "分" : ""
                : GuangdongMilRules.IsMil(rule) ? GuangdongMilRules.FanValue(name) : TuidaoHandCalculator.FanValues.TryGetValue(name, out int value) ? $"{value}番" : "",
            ScoreboardFanText = query => GuangdongMilRules.UsesGuangdongProtocol(query.Rule) ? $"基本分{query.HuScore}分" : $"{query.HuScore}番",
            SettlementTotal = query => query.Rule == GuangdongStandardHints.SubRule ? new SettlementTotalDisplay { ScoreText = $"基本分 {query.HuScore}分" }
                : GuangdongMilRules.IsMil(query.Rule) ? GuangdongMilRules.Total(query) : new SettlementTotalDisplay {
                FanText = $"{query.HuScore}番", ScoreText = $"{2 + query.HuScore}分"
            },
            ActionCaption = word => word == "riichi" || word == "riichi_cut" ? "报听"
                : word == "riichi_cut_cancel" ? "取消报听" : null,
            ActionVoice = ActionVoice,
            HasFlowerReplacement = false, DefaultHepaiLimit = 0,
            RonDiscardTravelSubRule = SubRule,
            SupportsRobbedAddedKongSource = true,
            PublicReadyStateReplay = true, PeekAnkan = true,
            RulebookPath = (subRule, detail) => "/rulebook/guangdong?sub_rule=" + System.Uri.EscapeDataString(GuangdongMilRules.UsesGuangdongProtocol(subRule) ? subRule : SubRule),
        });
    }

    private static string ActionVoice(string word) {
        if (word == "hu_self") return "hu";
        if (word != "riichi" && word != "riichi_cut") return null;
        GameRecordManager.ResolveActionRuleContext(null, null, out _, out string subRule);
        // 推倒和六-2报“听”；同族的花鬼规则没有报听动作。
        return GuangdongMilRules.IsMil(subRule) ? null : "ting";
    }
}
