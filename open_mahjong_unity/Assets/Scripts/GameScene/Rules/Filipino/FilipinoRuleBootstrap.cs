using UnityEngine;
internal static class FilipinoRuleBootstrap {
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Register() {
        var defaults=TaiwanLobby.Defaults(); defaults[CreateRoomKeys.SubRule]=0;
        defaults.Remove(CreateRoomKeys.Cuohe); defaults.Remove(CreateRoomKeys.CuoheType);
        RuleRecordCodecRegistry.RegisterTickScoreHandler("filipino", (round, tick) => {
            if (tick.Count >= 5 && tick[1] == "score") {
                RuleRecordCodecRegistry.AddSeatScoreChanges(round, RuleRecordCodecRegistry.ParseScoreChangesArray(tick, 4));
                return true;
            }
            return false;
        });
        RuleRegistry.Register(new RuleManifest {
            RuleId=FilipinoGameState.RuleId, DefaultSubRule=FilipinoGameState.Classic16,
            DisplayName="菲律宾麻将", LobbyName="菲律宾麻将", LobbyOrder=34,
            LobbySubRules=new[]{new RuleLobbySubRule(FilipinoGameState.Classic16,"经典十六张","菲律宾麻将（经典十六张）是参照 Ging 于 2010 年记录的菲律宾民间打法整理的十六张规则。规则使用 144 张牌，将全部字牌与花牌均作为奖励花牌补牌，仅用 108 张序数牌组成五组面子加一对将牌（十七张和牌），以开杠即时收分与和牌者掷骰定庄为主要特点。")},
            CreateRoomDefaults=defaults, LobbyHasDetailedConfig=true,
            BuildRoom=FilipinoRoomBuilder.Build, GameStateFactory=()=>new FilipinoGameState(), OutboundChannel="filipino",
            RulebookPath=(sub,config)=>"https://gingsbrain.blogspot.com/2010/10/how-to-play-filipino-mahjong.html",
            ReplayFactory=record=>record.CreateFilipinoReplayModule(),
            Tingpai=FilipinoShape.Waiting, DescribeWaitingTile=FilipinoTips.Describe,
            OpeningHandHasDrawSlot=info=>info.filipino_info?.self_has_draw_slot==true,
            HasFlowerReplacement=true, PublicReadyStateReplay=true,
            RoundName=n=>$"第{n}局", RoundStatusText=info=>$"第{info.current_round}局",
            MaxRoundText=n=>$"{n*4}局", RoundSupplementText=info=>"16张",
            FanNameText=(rule,label)=>FilipinoScoreText.Name(label), FanValueText=(rule,label)=>FilipinoScoreText.Value(label),
            SettlementTotal=q=>new SettlementTotalDisplay { FanText=$"{q.HuScore}点", ScoreText=q.WinnerPointDelta.HasValue?$"{q.WinnerPointDelta.Value:+#;-#;0}点":"" },
            ScoreboardFanText=q=>$"{q.HuScore}点", DefaultHepaiLimit=0,
        });
    }
}

internal static class FilipinoScoreText {
    public static string Name(string label) {var p=label?.Split('|');return p?.Length>=3 && p[0]=="PH"?p[1]:label;}
    public static string Value(string label) {var p=label?.Split('|');return p?.Length>=3 && p[0]=="PH" && int.TryParse(p[2],out int n)?$"{n}点":"";}
}
