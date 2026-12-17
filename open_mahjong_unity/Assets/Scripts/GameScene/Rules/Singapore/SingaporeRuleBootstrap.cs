using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

internal static class SingaporeRuleBootstrap {
    public const string Description = "新加坡四人麻将（SPGG 2024）是参照新加坡工艺学院毕业生协会（SPGG）2024 年发布的竞赛规则整理的新加坡四人玩法。规则在 136 张基础牌之外加入四季、四君子以及猫、鼠、鸡、蜈蚣四张动物牌，共 148 张，以动物牌与花季成对即时结算以及按台计分为主要特点。";
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Register() {
        RuleNameDictionary.WholeName[SingaporeGameState.RuleId] = "新加坡四人麻将";
        RuleNameDictionary.WholeName[SingaporeGameState.SubRule] = "新加坡 · SPGG 2024";
        RuleNameDictionary.ShortName[SingaporeGameState.RuleId] = "新加坡";
        RuleNameDictionary.ShortName[SingaporeGameState.SubRule] = "新加坡";
        SingaporeRecordSettlementCodec.RegisterRecordCodecs();
        RuleRegistry.Register(new RuleManifest {
            CreateSettlementCodec=()=>new SingaporeRecordSettlementCodec(),
            RuleId=SingaporeGameState.RuleId,DefaultSubRule=SingaporeGameState.SubRule,
            DisplayName="新加坡四人麻将",LobbyName="新加坡四人麻将",LobbyOrder=30,OutboundChannel="singapore",
            BuildRoom=SingaporeRoomBuilder.Build,ReplayFactory=r=>r.CreateSingaporeReplayModule(),
            LobbySubRules=new[]{new RuleLobbySubRule(SingaporeGameState.SubRule,"SPGG 2024",Description)},
            CreateRoomDefaults=new Dictionary<string,object> {
                {CreateRoomKeys.SubRule,0},{CreateRoomKeys.GameRound,1},{CreateRoomKeys.RoundTimer,3},{CreateRoomKeys.StepTimer,1},
                {CreateRoomKeys.Tips,true},{CreateRoomKeys.CountTips,false},{CreateRoomKeys.PointerTips,true},
                {CreateRoomKeys.Password,false},{CreateRoomKeys.RandomSeed,false},{CreateRoomKeys.TouristLimit,false},{CreateRoomKeys.AllowSpectator,true},
            },
            GameStateFactory=()=>new SingaporeGameState(),
            OpeningHandHasDrawSlot=i=>i?.singapore_info?.self_has_draw_slot==true,
            Tingpai=q=>GameRecordManager.Instance?.ShouldShowRecordTips()==true
                ? GameRecordManager.Instance.SingaporeWaiting(q) : SingaporeGameState.Active?.Hints.Waiting(q) ?? new HashSet<int>(),
            DescribeWaitingTile=q=>q.Record!=null ? GameRecordManager.Instance?.DescribeSingaporeWaiting(q) : SingaporeGameState.Active?.Hints.Describe(q),
            FanNameText=(r,n)=>FanName(n),FanValueText=(r,n)=>FanValue(n),
            SettlementTotal=q=>new SettlementTotalDisplay {FanText=$"{q.HuScore}台",ScoreText=""},
            ScoreboardFanText=q=>$"{q.HuScore}台",
            RoundName=RoundTextDictionary.WindNumberRoundName,
            RoundSupplementText=q=>"1台起和·5台封顶",
            ActionCaption=a=>a=="buhua" ? "补花" : null,
            ActionVoice=a=>a=="hu_self" ? "hu" : null,
            VisibleMeldTiles=(code,self)=>!self && code?.StartsWith("G")==true ? Array.Empty<int>() : null,
            HasFlowerReplacement=true,PeekAnkan=false,
            SupportsRobbedAddedKongSource=true,RonWinTileTravelsFromRiver=true,RecordDangerUsesWaitHint=true,
            RecordFlowerWin=tick=>tick!=null && tick.Count>3 && (tick[3].Contains("自动和") || tick[3].Contains("八花和")),
            SettlementHasNoWinTile=NoWinTile,
            HuPresentationAction=(word,fans,config)=>fans?.Any(x=>x.Contains("八花和"))==true ? "hu_flower" : word,
            DefaultHepaiLimit=1,RulebookKey="singapore",
        });
        ActionWords.Register(new ActionWordSpec {Word="singapore_payment",Kind=ActionWordKind.Other,Label=_=>""});
    }
    internal static bool NoWinTile(IList<string> labels) => labels?.Any(x=>x.Contains("自动和") || x.Contains("八花和"))==true;
    internal static string FanName(string name) {
        int start=name?.LastIndexOf('（')??-1;
        return start<0 ? name : name.Substring(0,start);
    }
    internal static string FanValue(string name) {
        int start=name?.LastIndexOf('（')??-1;
        return start>=0 && name.EndsWith("台）") ? name.Substring(start+1,name.Length-start-2) : "";
    }
}
