using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

internal static class NanchangRuleBootstrap {
    public const string StandardDescription = "《南昌麻将地方规则》是有花有清香月有阴根据地方实际玩法结合MIL《南昌麻将竞赛规则》改良的规则，根据本地人的习惯，调整为按顺序上庄，可连庄，允许平和，无封顶限制，无飘精加番。天和精吊是指天和，且手牌中存在一张精牌，在去除该牌后手牌符合精吊牌型的要求。如对本规则感兴趣或有任何建议都可以添加906497522官方群进行交流讨论。";
    public const string Description="MIL《南昌麻将（推广）竞赛规则（试行2026版）》四人单打：136张，翻正副精，精牌可作任意牌；可吃数牌、三种风牌或中发白。支持十三烂、七对、精吊、德国、德中德及冲关、霸王精。1番起和、6番封顶，精分、杠分、和牌分分别结算，流局也结算精分和杠分。";
    public const string NewDescription = "新建麻将在南昌基本麻将的基础上去掉精牌功能，不含精吊、德国和其他精牌牌型。只可碰、杠，不可吃，可点炮或自摸和。平和、小七对、大七对、十三烂和七星烂按算子表结算，底分2子起，底子乘牌型倍分；庄家、自摸、抢杠、杠开分别翻倍，平和单家封顶16子，天和、地和固定20子。暗杠奖励2子，明杠奖励1子。";
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    internal static void Register() {
        RuleNameDictionary.WholeName[NanchangGameState.RuleId]="南昌麻将";
        RuleNameDictionary.WholeName[NanchangGameState.SubRule]="南昌麻将（MIL 2026）";
        RuleNameDictionary.ShortName[NanchangGameState.RuleId]="南昌";
        RuleNameDictionary.ShortName[NanchangGameState.SubRule]="南昌";
        RuleNameDictionary.WholeName[NanchangGameState.StandardSubRule]="南昌麻将（标准）";
        RuleNameDictionary.ShortName[NanchangGameState.StandardSubRule]="南昌麻将（标准）";
        RuleNameDictionary.WholeName[NanchangGameState.NewSubRule]="南昌麻将（新建）";
        RuleNameDictionary.ShortName[NanchangGameState.NewSubRule]="南昌麻将（新建）";
        NanchangRecordSettlementCodec.RegisterRecordCodecs();
        RuleManifest CreateManifest(string subRule) {
            bool standard = subRule == NanchangGameState.StandardSubRule;
            bool newRule = subRule == NanchangGameState.NewSubRule;
            bool fixedFourRounds = standard;
            string scoreUnit = newRule ? "子" : "分";
            return new RuleManifest {
            CreateSettlementCodec=()=>new NanchangRecordSettlementCodec(),
            RuleId=NanchangGameState.RuleId,DefaultSubRule=subRule,
            DisplayName="南昌麻将",LobbyName="南昌麻将",LobbyOrder=24,
            LobbySubRules=new[]{new RuleLobbySubRule(NanchangGameState.SubRule,"MIL 2026（单打）",Description),
                new RuleLobbySubRule(NanchangGameState.StandardSubRule,"南昌麻将（标准）",StandardDescription),
                new RuleLobbySubRule(NanchangGameState.NewSubRule,"南昌麻将（新建）",NewDescription)},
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
            HandJokerTiles=_=>NanchangTableIndicators.DisplayedInfo is NanchangInfo info && !info.new_rule
                ? new[]{info.indicator,info.secondary}.Where(tile=>tile.HasValue).Select(tile=>tile.Value).ToArray() : Array.Empty<int>(),
            PrepareHandDisplay=info=>NanchangTableIndicators.Refresh(info?.nanchang_info),
            RecordHandJokerTiles=round=>round?.nanchang is NanchangInfo info && !info.new_rule
                ? new[]{info.indicator,info.secondary}.Where(tile=>tile.HasValue).Select(tile=>tile.Value).ToArray() : Array.Empty<int>(),
            FanNameText=(rule,label)=>NanchangText.FanName(label),FanValueText=(rule,label)=>NanchangText.FanValue(label),
            SettlementTotal=q=>new SettlementTotalDisplay {FanText=$"和牌 {q.HuScore}{scoreUnit}",ScoreText=q.WinnerPointDelta.HasValue?$"本次变化 {q.WinnerPointDelta.Value:+#;-#;0}{scoreUnit}":""},
            ScoreboardFanText=q=>$"{q.HuScore}{scoreUnit}",
            ActionVoice=word=>word=="nc_jingdiao"?"ting":word=="hu_self"?"hu":null,RoundName=round=>fixedFourRounds ? RoundTextDictionary.WindSeatRoundName(round) : $"第{round}副",
            RoundStatusText=info=>fixedFourRounds ? RoundTextDictionary.WindSeatRoundName(info.current_round) : $"第{info.current_round}副",
            MaxRoundInfoText=info=>fixedFourRounds ? "四圈" : $"{info.max_round*4}副",
            MaxRoundText=round=>fixedFourRounds ? "四圈" : $"{round*4}副",
            RoundIndicators=info=>NanchangTableIndicators.FieldState(info?.nanchang_info),
            DefaultHepaiLimit=standard || newRule ? 0 : 1,HasFlowerReplacement=false,RonWinTileTravelsFromRiver=true,
            ReplayConcealedKongMask=(rule,tiles)=>new[]{2,tiles[0],2,tiles[1],2,tiles[2],2,tiles[3]},
            RecordDangerUsesWaitHint=true,RulebookKey="nanchang",
            RulebookPath=(sub,config)=>sub == NanchangGameState.NewSubRule ? "/rulebook/nanchang?sub_rule=nanchang%2Fnew"
                : sub == NanchangGameState.StandardSubRule ? "/rulebook/nanchang?sub_rule=nanchang%2Fstandard" : "/rulebook/nanchang",
        };
        }
        RuleRegistry.Register(CreateManifest(NanchangGameState.SubRule));
        RuleRegistry.RegisterSubRule(NanchangGameState.StandardSubRule, CreateManifest(NanchangGameState.StandardSubRule));
        RuleRegistry.RegisterSubRule(NanchangGameState.NewSubRule, CreateManifest(NanchangGameState.NewSubRule));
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
    public static string FanName(string label) {
        var fields = label?.Split('|');
        string name = fields?.Length >= 4 && fields[0] == "NC" ? fields[3] : label;
        return name == "平胡" ? "平和" : name;
    }
    public static string FanValue(string label) {var p=label?.Split('|');return p?.Length>=4 && p[0]=="NC"?p[1]+p[2]:"";}
    public static string Tile(int tile)=>WenzhouText.Tile(tile);
}
