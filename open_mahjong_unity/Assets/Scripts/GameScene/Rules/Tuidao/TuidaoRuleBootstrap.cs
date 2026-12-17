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
                "推倒和麻将（MIL 2024）是国际麻将联盟规则委员会于 2024 年审定试行的《推倒和麻将（推广）竞赛规则》，属于麻将运动技术等级评定体系中的推广项目。规则使用 136 张无花无癞子牌，可吃碰杠与可选报听，番种体系简明，无起和门槛。"), new RuleLobbySubRule(GuangdongMilRules.SubRule, "MIL 2023（花鬼）", GuangdongMilRules.Description),
                new RuleLobbySubRule(GuangdongMilRules.Doubles, "MIL 2023（2V2 双打）", GuangdongMilRules.DoublesDescription),
                new RuleLobbySubRule(GuangdongStandardHints.SubRule, GuangdongStandardHints.DisplayName,
                    "广东麻将（标准）是在广东通行的麻将规则，有别于mil的报听，并且小和限自摸，大和可点炮。番数经过了基本的平衡性调整，如在测试中发现设计问题或有任何建议，可以联系规则制作人Pride（Q号1371135404），提交bug可在群906497522提交。") },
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
                : null,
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
