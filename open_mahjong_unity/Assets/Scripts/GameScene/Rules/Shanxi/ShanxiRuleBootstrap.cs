using System.Collections.Generic;
using UnityEngine;

internal static class ShanxiRuleBootstrap {
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Register() {
        RuleRegistry.Register(new RuleManifest {
            ReplayFactory = record => record.CreateShanxiReplayModule(),
            BuildRoom = ShanxiRoomBuilder.Build,
            RuleId = "shanxi", DefaultSubRule = "shanxi/mil2023", DisplayName = "山西麻将", LobbyOrder = 11,
            LobbySubRules = new[] { new RuleLobbySubRule("shanxi/mil2023", "MIL 2023",
                "山西麻将（MIL 2023）是国际麻将联盟规则委员会于 2023 年审定试行的《山西麻将（推广）竞赛规则》，属于麻将运动技术等级评定体系中的地方推广项目。规则使用 136 张无花无癞子牌，不吃牌，以暗扣一张牌报听（扣听）、未报听放铳包全桌以及和牌时统一结算全桌杠账为主要特点。") },
            CreateRoomDefaults = new Dictionary<string, object> {
                { CreateRoomKeys.SubRule, 0 }, { CreateRoomKeys.GameRound, 4 },
                { CreateRoomKeys.RoundTimer, 3 }, { CreateRoomKeys.StepTimer, 1 },
                { CreateRoomKeys.Tips, true }, { CreateRoomKeys.CountTips, false }, { CreateRoomKeys.PointerTips, true },
                { CreateRoomKeys.Password, false }, { CreateRoomKeys.RandomSeed, false },
                { CreateRoomKeys.TouristLimit, false }, { CreateRoomKeys.AllowSpectator, true },
            },
            GameStateFactory = () => new ShanxiGameState(),
            Tingpai = q => ShanxiHandCalculator.Waits(q.Hand, q.Melds),
            DescribeWaitingTile = ShanxiHandCalculator.Describe,
            RoundName = r => $"第{r}庄", RoundStatusText = q => $"第{q.current_round}庄",
            MaxRoundText = r => $"{r * 4}庄",
            FanNameText = FanName,
            FanValueText = FanValue,
            ScoreboardFanText = q => $"基本分 {q.HuScore}分",
            SettlementTotal = q => new SettlementTotalDisplay { FanText = "和牌基本分", ScoreText = $"{q.HuScore}分" },
            ActionCaption = word => word == "riichi" ? "听" : word == "riichi_cut" ? "报听"
                : null,
            // 六-2列出的有效报牌为“碰、杠、听、和”。操作按钮仍称“报听”。
            ActionVoice = word => word == "riichi" || word == "riichi_cut" ? "ting" : word == "hu_self" ? "hu" : null,
            HasFlowerReplacement = false,
            RonWinTileTravelsFromRiver = true,
            PeekAnkan = true, PublicReadyStateReplay = true, DefaultHepaiLimit = 0,
        });
    }
    private static bool TryWinningTilePoints(string name, out int points) {
        points = 0;
        const string prefix = "和牌张（";
        const string suffix = "分）";
        // 协议/旧牌谱保留这个带值键；表现分别交给名称栏和分值栏。
        return name != null && name.StartsWith(prefix, System.StringComparison.Ordinal)
            && name.EndsWith(suffix, System.StringComparison.Ordinal)
            && int.TryParse(name.Substring(prefix.Length, name.Length - prefix.Length - suffix.Length), out points)
            && points >= 3 && points <= 10;
    }
    private static string FanName(string rule, string name) {
        return TryWinningTilePoints(name, out _) ? "和牌张" : name;
    }
    private static string FanValue(string rule, string name) {
        if (TryWinningTilePoints(name, out int points)) return $"{points}分";
        switch (name) {
            case "一条龙": case "清一色": case "七对": return "20分";
            case "豪华七对": return "40分";
            case "十三幺": return "60分";
            case "平和": return "0分";
            default: return "";
        }
    }
}
