using UnityEngine;

internal static class QingqueRuleBootstrap {
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Register() {
        RuleRegistry.Register(new RuleManifest {
            // The record keeps the claimed tile at its source. The settlement row adds it separately.
            ReplayFactory = record => new RuleReplayModule {
                TryBuildRecordWinningHand = (winner, tile) => true
            },
            AdjustHepaiPresentation = (request, robbed) => {
                if (request.HuClass != "hu_self")
                    request.WinTileMode = HepaiWinTilePresentMode.RonRevealClosedHand;
            },
            BuildRoom = QingqueRoomBuilder.Build,
            RuleId = QingqueGameState.RuleId,
            DefaultSubRule = "qingque/standard",
            DisplayName = "青雀",
            LobbyOrder = 2,
            LobbySubRules = QingqueLobby.SubRules,
            CreateRoomDefaults = QingqueLobby.Defaults(),
            DefaultHepaiLimit = 1,
            PeekAnkan = true,
            StatsFanNames = RankConfig.QingqueFanTranslation,
            GameStateFactory = () => new QingqueGameState(),
            Tingpai = QingqueTips.Tingpai,
            DescribeWaitingTile = QingqueTips.Describe,
            DeferWaitingTileHints = true,
            FanValueText = QingqueFanText.FanValue,
            PlaysGongHuSound = (rule, fans, score) => score > 18.5,
            SettlementTotal = QingqueFanText.SettlementTotal,
            ScoreboardFanText = QingqueFanText.ScoreboardFanText,
            ScoreboardShowsFanValues = false,
            ScoreboardMainFanRank = QingqueFanText.ScoreboardMainFanRank,
            RoundName = RoundTextDictionary.WindNumberRoundName,
            MaxRoundInfoText = info => info.unlimited_rounds ? "无固定时限" : RoundTextDictionary.GetMaxRoundText(info.max_round),
        });
    }
}
