using System;
using System.Collections.Generic;
using UnityEngine;

internal static class NanchangRuleBootstrap {
    public const string StandardDescription = "《南昌麻将地方规则》是有花有清香月有阴根据地方实际玩法结合MIL《南昌麻将竞赛规则》改良的规则，根据本地人的习惯，调整为按顺序上庄，可连庄，允许平胡，无封顶限制，无飘精加番。如对本规则感兴趣或有任何建议都可以添加906497522官方群进行交流讨论。";
    public const string Description="MIL《南昌麻将（推广）竞赛规则（试行2026版）》四人单打：136张，翻正副精，精牌可作任意牌；可吃数牌、三种风牌或中发白。支持十三烂、七对、精吊、德国、德中德及冲关、霸王精。1番起和、6番封顶，精分、杠分、和牌分分别结算，流局也结算精分和杠分。";
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    internal static void Register() {
        RuleNameDictionary.WholeName[NanchangGameState.RuleId]="南昌麻将";
        RuleNameDictionary.WholeName[NanchangGameState.SubRule]="南昌麻将（MIL 2026）";
        RuleNameDictionary.ShortName[NanchangGameState.RuleId]="南昌";
        RuleNameDictionary.ShortName[NanchangGameState.SubRule]="南昌";
        RuleNameDictionary.WholeName[NanchangGameState.StandardSubRule]="南昌麻将（标准）";
        RuleNameDictionary.ShortName[NanchangGameState.StandardSubRule]="南昌麻将（标准）";
        NanchangRecordSettlementCodec.RegisterRecordCodecs();
        RuleManifest CreateManifest(bool standard) => new RuleManifest {
            CreateSettlementCodec=()=>new NanchangRecordSettlementCodec(),
            RuleId=NanchangGameState.RuleId,DefaultSubRule=standard ? NanchangGameState.StandardSubRule : NanchangGameState.SubRule,
            DisplayName="南昌麻将",LobbyName="南昌麻将",LobbyOrder=24,
            LobbySubRules=new[]{new RuleLobbySubRule(NanchangGameState.SubRule,"MIL 2026（单打）",Description),
                new RuleLobbySubRule(NanchangGameState.StandardSubRule,"南昌麻将（标准）",StandardDescription)},
            BuildRoom=NanchangRoomBuilder.Build,ReplayFactory=record=>record.CreateNanchangReplayModule(),
            GameStateFactory=()=>new NanchangGameState(),OutboundChannel="nanchang",
            CreateRoomDefaults=new Dictionary<string,object> {
                {CreateRoomKeys.GameRound,4},{CreateRoomKeys.RoundTimer,3},{CreateRoomKeys.StepTimer,1},
                {CreateRoomKeys.Tips,true},{CreateRoomKeys.CountTips,false},{CreateRoomKeys.PointerTips,true},{CreateRoomKeys.TacticalCall,true},
                {CreateRoomKeys.Password,false},{CreateRoomKeys.RandomSeed,false},
                {CreateRoomKeys.TouristLimit,false},{CreateRoomKeys.AllowSpectator,true},
            },
            OpeningHandHasDrawSlot=info=>info?.nanchang_info?.self_has_draw_slot==true,
            Tingpai=NanchangGameState.Waiting,DescribeWaitingTile=NanchangGameState.Describe,
            TileBadgeText=NanchangTableIndicators.Badge,VisibleMeldTiles=VisibleMeld,
            HandJokerTiles=_=>NanchangTableIndicators.DisplayedInfo is NanchangInfo info
                ? new[]{info.indicator,info.secondary} : Array.Empty<int>(),
            PrepareHandDisplay=info=>NanchangTableIndicators.Refresh(info?.nanchang_info),
            RecordHandJokerTiles=round=>round?.nanchang is NanchangInfo info
                ? new[]{info.indicator,info.secondary} : Array.Empty<int>(),
            FanNameText=(rule,label)=>NanchangText.FanName(label),FanValueText=(rule,label)=>NanchangText.FanValue(label),
            SettlementTotal=q=>new SettlementTotalDisplay {FanText=$"和牌 {q.HuScore}分",ScoreText=q.WinnerPointDelta.HasValue?$"本次变化 {q.WinnerPointDelta.Value:+#;-#;0}分":""},
            ScoreboardFanText=q=>$"{q.HuScore}分",
            ActionVoice=word=>word=="nc_jingdiao"?"ting":word=="hu_self"?"hu":null,RoundName=round=>standard ? RoundTextDictionary.WindSeatRoundName(round) : $"第{round}副",
            RoundStatusText=info=>standard ? RoundTextDictionary.WindSeatRoundName(info.current_round) : $"第{info.current_round}副",
            MaxRoundInfoText=info=>standard ? "四圈" : $"{info.max_round*4}副",
            MaxRoundText=round=>standard ? "四圈" : $"{round*4}副",
            RoundIndicators=info=>NanchangTableIndicators.FieldState(info?.nanchang_info),
            DefaultHepaiLimit=standard ? 0 : 1,HasFlowerReplacement=false,RonWinTileTravelsFromRiver=true,
            ReplayConcealedKongMask=(rule,tiles)=>new[]{2,tiles[0],2,tiles[1],2,tiles[2],2,tiles[3]},
            RecordDangerUsesWaitHint=true,RulebookKey="nanchang",
            RulebookPath=(sub,config)=>standard ? "/rulebook/nanchang?sub_rule=nanchang%2Fstandard" : "/rulebook/nanchang",
        };
        RuleRegistry.Register(CreateManifest(false));
        RuleRegistry.RegisterSubRule(NanchangGameState.StandardSubRule, CreateManifest(true));
        ActionWords.Register(new ActionWordSpec {Word="nc_jingdiao",Kind=ActionWordKind.Other,BlocksAutoCut=true,Label=_=>"精吊"});
        ActionWords.Register(new ActionWordSpec {Word="nc_draw",Kind=ActionWordKind.Other,BlocksAutoCut=true,Label=_=>"摸牌"});
    }
    internal static int[] VisibleMeld(string code,bool self) {
        if(!self && code?.StartsWith("G")==true)return Array.Empty<int>();
        if(code?.Length==7 && code[0]=='s')return new[]{int.Parse(code.Substring(1,2)),int.Parse(code.Substring(3,2)),int.Parse(code.Substring(5,2))};
        return null;
    }
}
public static class NanchangText {
    public static string FanName(string label) {var p=label?.Split('|');return p?.Length>=4 && p[0]=="NC"?p[3]:label;}
    public static string FanValue(string label) {var p=label?.Split('|');return p?.Length>=4 && p[0]=="NC"?p[1]+p[2]:"";}
    public static string Tile(int tile)=>WenzhouText.Tile(tile);
}
