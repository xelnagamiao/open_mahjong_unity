#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

public static class NanchangClientValidation {
    public static string Run() {
        var checks=new List<string>();
        void Check(bool ok,string label) {if(!ok)throw new Exception("Nanchang: "+label);checks.Add(label);}
        foreach(var fixture in new[]{
            (new[]{11,11,11,11,12,12,12,41,42,43,44,45,46},47,11,47),
            (new[]{11,11,11,13,13,22,23,31,31,45,47,47,47},13,45,47),
            (new[]{11,11,11,21,21,21,31,31,31,41,41,41,45},22,45,79),
            (new[]{11,11,12,12,21,21,22,22,31,31,32,32,45},45,45,158),
            (new[]{11,12,13,21,22,23,31,32,33,45,45,45,47},47,45,62)
        }){
            var solver=new NanchangLocal(new List<string>(),new JObject{["indicator"]=fixture.Item3,["index"]=1,["declared_jingdiao"]=true});
            var quote=solver.Describe(fixture.Item1.Concat(new[]{fixture.Item2}).ToList(),fixture.Item2);
            Check((int)quote["self_draw_points"]==fixture.Item4,"eligible jingdiao hand type "+string.Join(",",fixture.Item1));
        }
        foreach(var (before, melds, indicator, win, seat, points) in new[]{
            (new[]{39,39,39,31,31,14,17,41,42,43,45,47,46},Array.Empty<string>(),39,11,1,31),
            (new[]{47,47,16,16,16,21,23},new[]{"k43","k34"},47,23,1,31),
            (new[]{47,47,16,16,16,21,23},new[]{"k43","k34"},47,22,1,62),
            (new[]{41,41,42,31,31,33,12,12,12,23,23,47,47},Array.Empty<string>(),41,31,1,47),
            (new[]{34,34,11,12,13,18,18,24,25,26,45,47,46},Array.Empty<string>(),33,18,0,78)
        }){
            var solver=new NanchangLocal(melds.ToList(),new JObject{["indicator"]=indicator,["index"]=seat,["declared_jingdiao"]=true});
            var quote=solver.Describe(before.Concat(new[]{win}).ToList(),win);
            Check((int)quote["self_draw_points"]==points,"declared jingdiao draw "+win+" in "+string.Join(",",before));
        }
        var standardContext = new JObject {["indicator"]=45,["index"]=1,["declared_jingdiao"]=true,
            ["declared_shape"]="seven_pairs",["rule_version"]=NanchangGameState.StandardVersion};
        var liveContext = (JObject)standardContext.DeepClone();
        liveContext.Remove("declared_shape");
        var doubleWait = new List<int> {11,11,12,12,13,13,24,24,25,25,26,26,45,41};
        var best = new NanchangLocal(new List<string>(), liveContext).Describe(doubleWait,41);
        Check((int)best["self_draw_points"]==47, "shared declaration takes higher seven pairs score");
        var locked = new NanchangLocal(new List<string>(), standardContext);
        var pairs = new List<int>{11,11,12,12,21,21,22,22,31,31,32,32,45,45};
        var standardQuote = locked.Describe(pairs,45);
        Check((int)standardQuote["self_draw_points"]==143 && (string)standardQuote["status"]=="self_draw_only","locked natural pairs and single payment bonus");
        NanchangRuleBootstrap.Register();
        Check(NanchangRuleBootstrap.StandardDescription.Contains(
            "天和，且手牌中存在一张精牌，在去除该牌后手牌符合精吊牌型的要求"),
            "standard heavenly jingdiao definition");
        var flat = new List<int> {11,12,13,14,15,16,22,23,24,31,32,47,41,41};
        Check((int)locked.Describe(flat,41)["self_draw_points"]==0,"locked pairs cannot switch to a flat hand");
        var manifest=RuleRegistry.Resolve("nanchang","nanchang/mil2026");
        var newManifest = RuleRegistry.Resolve(NanchangGameState.RuleId, NanchangGameState.NewSubRule);
        Check(newManifest.DefaultHepaiLimit == 0 && newManifest.MaxRoundText(2) == "8副", "new variant room rounds and minimum");
        var newContext = new JObject {["index"]=1,["rule_version"]=NanchangGameState.NewVersion};
        var newHand = new List<int> {11,12,13,14,15,16,22,23,24,31,32,33,41,41};
        var newQuote = new NanchangLocal(new List<string>(), newContext).Describe(newHand,41);
        Check((int)newQuote["self_draw_points"]==32 && (int)newQuote["points"]==16 && (string)newQuote["unit"]=="子", "new variant natural win and points hint");
        newContext["missed_fan"] = 8;
        Check((string)new NanchangLocal(new List<string>(), newContext).Describe(newHand,41)["status"]=="self_draw_only", "new variant missed win");
        Check(NanchangTableIndicators.FieldState(new NanchangInfo {new_rule=true}).Tiles.Count==0, "new variant has no jing indicators");
        Check(NanchangTableIndicators.FieldState(new NanchangInfo {indicator=16,secondary=17,lower_indicator=21}).Tiles.Last().TileId==21, "revealed lower jing indicator");
        Check(manifest?.OutboundChannel=="nanchang","registered rule and network channel");
        Check(manifest.GameStateFactory() is NanchangGameState,"independent state projection");
        Check(manifest.DefaultHepaiLimit==1 && !manifest.HasFlowerReplacement,"one fan and 136 physical tiles");
        Check(!manifest.ReplacementFromTailEnd,"upper/lower kong supplement sequence");
        Check(!manifest.SupportsRobbedAddedKongSource,"no invented rob-kong action");
        Check(manifest.MaxRoundText(3)=="12副","fixed hand count");
        Check(manifest.OpeningHandHasDrawSlot(new GameInfo {nanchang_info=new NanchangInfo {self_has_draw_slot=true}}),"opening draw slot preserved");
        Check(!manifest.OpeningHandHasDrawSlot(new GameInfo()),"no invented draw slot");
        Check(ActionWords.LabelOf("nc_jingdiao")=="精吊" && ActionWords.BlocksAutoCut("nc_jingdiao"),"jingdiao declaration requires a choice");
        Check(ActionWords.LabelOf("nc_draw")=="摸牌" && ActionWords.BlocksAutoCut("nc_draw"),"supplement choice before draw");
        var filter=typeof(NormalGameStateManager).GetMethod("BuildMingPaiAllowActionList",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
        var claims=(List<string>)filter.Invoke(null,new object[]{new[]{"nc_jingdiao","unknown_action","pass"}});
        Check(claims.SequenceEqual(new[]{"nc_jingdiao","pass"}),"claim window preserves registered declaration and rejects unknown action");
        var upgrade=(List<string>)filter.Invoke(null,new object[]{new[]{"hu","pass"}});
        Check(upgrade.SequenceEqual(new[]{"hu","pass"}),"a higher claim reopens the former chow applicant's win option");
        foreach(var code in new[]{"s414243","s414244","s414344","s424344","s454647"})
            Check(manifest.VisibleMeldTiles(code,true).Length==3,"honor sequence "+code);
        Check(manifest.VisibleMeldTiles("G11",false).Length==0,"concealed kong privacy");
        Check(GameRecordMeldCodec.BuildAngangMaskFromRemoved(new[]{11,11,11,11},"nanchang/mil2026").SequenceEqual(new[]{2,11,2,11,2,11,2,11}),"concealed replay masks");
        Check(NanchangText.FanName("NC|2|番|德国七对")=="德国七对" && NanchangText.FanValue("NC|2|番|德国七对")=="2番","fan labels in settlement");
        Check(NanchangText.FanName("NC|40|分|天和精吊")=="天和精吊"
            && NanchangText.FanValue("NC|40|分|天和精吊")=="40分"
            && NanchangText.FanName("NC|20|分|天和")=="天和"
            && NanchangText.FanValue("NC|20|分|天和")=="20分","opening settlement labels from the server");
        Check(NanchangText.FanName("NC|0|番|平和")=="平和"
            && NanchangText.FanName("NC|0|番|平胡")=="平和","current and archived zero-fan labels");
        foreach(var entry in new[]{("unmet","未满足",WaitTileHint.KindNone),("below_minimum","未起和",WaitTileHint.KindNone),("self_draw_only","仅自摸",WaitTileHint.KindTsumoOnly),("allowed","12分",WaitTileHint.KindRon)}) {
            var hint=NanchangGameState.DescribeRow(new NanchangWait {status=entry.Item1,points=12,self_draw=true,self_draw_points=24});
            Check(hint.Label==entry.Item2 && hint.Kind==entry.Item3,"hint priority "+entry.Item1);
        }
        Check(NanchangGameState.DescribeRow(new NanchangWait {status="allowed",points=16,ron_points=new Dictionary<int,int>{{0,16},{2,12},{3,0}}}).Label=="12～16分","payer-sensitive point range");
        Check(NanchangGameState.DescribeRow(new NanchangWait {status="allowed",points=15,points_min=15,points_max=46}).Label=="15～46分","unseen German bonus remains a range");
        Check(NanchangGameState.DescribeRow(new NanchangWait {status="allowed",points=0}).Label=="未满足","malformed quote never becomes zero point win");
        Check(NanchangGameState.DescribeRow(null).Label=="未满足","missing hint never invents score");
        var hand=new[]{11,12,13};var cache=new Dictionary<string,NanchangWait[]> {{"11,12,13",new[]{new NanchangWait {tile=45,status="self_draw_only"}}}};
        Check(NanchangGameState.LookupWaits(cache,hand.Reverse()).Single().tile==45,"hint keys are order-independent");
        Check(NanchangGameState.LookupWaits(cache,new[]{11,12,14}).Length==0,"changed hand rejects stale hint");
        var response=JsonConvert.DeserializeObject<Response>("{\"game_info\":{\"nanchang_info\":{\"indicator\":45,\"secondary\":47,\"self_has_draw_slot\":true,\"declared_jingdiao\":[false,true,false,false]},\"nanchang_hints\":{\"11,12,13\":[{\"tile\":45,\"status\":\"below_minimum\"}]}},\"ask_other_action_info\":{\"chi_candidates\":{\"chi_mid\":[[42,44]]}},\"show_result_info\":{\"nanchang_end_hands\":{\"0\":[11,12,13]}}}");
        Check(response.game_info.nanchang_info.indicator==45 && response.game_info.nanchang_info.secondary==47,"jing metadata codec");
        Check(response.game_info.nanchang_hints["11,12,13"][0].status=="below_minimum","hints codec");
        Check(response.ask_other_action_info.chi_candidates["chi_mid"][0].SequenceEqual(new[]{42,44}),"nonconsecutive honor chow choices");
        Check(response.show_result_info.nanchang_end_hands[0].Length==3,"final reveal codec");
        var room=manifest.BuildRoom(new RoomCreationInput {Rule="nanchang",SubRule="nanchang/mil2026",RoomName="南昌测试",GameRound=1,RoundTimer=20,StepTimer=5,Tips=true,CountTips=true,PointerTips=true,AllowSpectator=true});
        Check(room.IsValid,"room builder accepts singles defaults");
        var packet=JObject.FromObject(RoomNetworkManager.BuildNanchangRequest((Qingque_Create_RoomConfig)room.Configuration,"1"));
        Check((string)packet["sub_rule"]=="nanchang/mil2026" && (string)packet["detailed_config"]["rule_version"]=="mil-nanchang-2026","create request version contract");
        foreach (string subRule in new[]{NanchangGameState.SubRule,NanchangGameState.StandardSubRule,NanchangGameState.NewSubRule}) {
            var profile = RuleRegistry.Resolve(NanchangGameState.RuleId,subRule);
            Check((bool)profile.CreateRoomDefaults[CreateRoomKeys.TacticalCall],subRule+" defaults to tactical claims");
            foreach (bool tactical in new[]{true,false}) {
                var request=profile.BuildRoom(new RoomCreationInput {Rule=NanchangGameState.RuleId,SubRule=subRule,
                    RoomName="南昌测试",GameRound=4,RoundTimer=20,StepTimer=5,TacticalCall=tactical});
                var json=JObject.FromObject(RoomNetworkManager.BuildNanchangRequest((Qingque_Create_RoomConfig)request.Configuration,"1"));
                Check((bool)json["tactical_call"]==tactical,subRule+" sends tactical choice "+tactical);
            }
        }
        Check(PlayerInfoRuleCatalog.Supports("nanchang") && !PlayerInfoRuleCatalog.HasFanStats("nanchang"),"base statistics without fan statistics");
        var round=new Round();
        GameRecordJsonDecoder.ApplyRoundHeader(round,JObject.Parse("{\"dealer_index\":0,\"start_player_index\":0,\"seats\":[2,3,0,1],\"nanchang\":{\"indicator\":45,\"secondary\":47,\"start_scores\":[10,20,-20,-10]},\"nanchang_hints\":{\"0\":{\"11,12,13\":[{\"tile\":45}]}}}"),1);
        Check(round.nanchang.indicator==45 && round.nanchangHints[0]["11,12,13"][0].tile==45,"replay metadata and hints codec");
        GameRecordJsonDecoder.AccumulateScoreChangesFromTick(round,new List<string>{"nanchang","state","{}","[14,18,-17,-15]"});
        Check(round.scoreChanges.SequenceEqual(new[]{3,-5,4,-2}),"jing/kong inclusive score changes map back through rotated seats");
        var settlementInfo = new NanchangInfo { ledger = JObject.Parse("{\"winner\":0,\"win_changes\":[21,-13,-4,-4],\"jing_changes\":[11,-1,-5,-5],\"kong_changes\":[-2,6,-2,-2],\"changes\":[30,-8,-11,-11]}") };
        var settlement = NanchangSettlementDisplay.Build(settlementInfo);
        Check(settlement != null && settlement.Changes.SequenceEqual(new[]{30,-8,-11,-11}), "authoritative full settlement survives projection");
        var total = settlement.TotalDisplay(0);
        Check(total.FanText == "和牌 +21分" && total.FuText == "精分 +11分  杠分 -2分" && total.ScoreText == "本副合计 +30分", "win, jing, kong and net total are distinct");
        Check(settlement.TotalDisplay(1).ScoreText == "本副合计 -8分", "settlement can show another seat's loss");
        var winTick = new List<string>{"hu_first","0","21","[\"NC|1|番|德国\"]","[21,-13,-4,-4]","25"};
        var projectedTick = NanchangSettlementDisplay.NormalizeWinTick(settlementInfo, winTick);
        Check(projectedTick[4] == "[30,-8,-11,-11]" && projectedTick[2] == "21", "replay panel uses whole-hand net while keeping win points");
        Check(winTick[4] == "[21,-13,-4,-4]" && !ReferenceEquals(winTick,projectedTick), "saved replay ticks remain immutable");
        Check(NanchangSettlementDisplay.NormalizeWinTick(settlementInfo,projectedTick)[4] == projectedTick[4], "seeking or repeated normalization never doubles extras");
        Check(ReferenceEquals(winTick,NanchangSettlementDisplay.NormalizeWinTick(new NanchangInfo(),winTick)), "legacy records without a ledger keep their recorded score");
        Check(NanchangSettlementDisplay.Build(new NanchangInfo {ledger=JObject.Parse("{\"changes\":[0,0,0,0]}")}) == null, "missing breakdown is not presented as zero jing or kong");
        settlementInfo.ledger["winner"] = 2;
        Check(ReferenceEquals(winTick,NanchangSettlementDisplay.NormalizeWinTick(settlementInfo,winTick)), "a mismatched winner cannot borrow a stale ledger");
        var clock=new NanchangAskClock();
        clock.Project(1,5000,1000,10,10,out var bank,out var step);Check(bank==4 && step==1,"step plus bank projection");
        clock.Project(1,5000,1000,11,11,out bank,out step);Check(bank==4 && step==0,"duplicate ask cannot extend deadline");
        clock.Close();clock.Project(1,5000,1000,12,12,out bank,out step);Check(bank==0 && step==0,"closed action window stays closed");
        clock.Project(2,3000,0,15,15.5,out bank,out step);
        Check(bank==2.5 && step==0 && !clock.IsClosed(2) && clock.IsClosed(1),"new recheck opens after chow and old asks stay closed");
        var reservedInfo=JsonConvert.DeserializeObject<NanchangInfo>("{\"self_reserved_jing\":45,\"reserved_jings\":[null,45,null,null]}");
        Check(reservedInfo.self_reserved_jing==45 && !reservedInfo.reserved_jings[0].HasValue,"private reserved tile and nullable replay seats");
        var waitingState=new NanchangGameState();
        typeof(NanchangGameState).GetField("pendingSettlement",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).SetValue(waitingState,true);
        int oldTick=TurnClock.Current.LastAskActionTick;
        try {
            waitingState.HandleMessage("ready_status",new Response {ready_status_info=new ReadyStatusInfo {action_tick=57,player_to_ready=new Dictionary<int,bool>()}});
            Check(TurnClock.Current.LastAskActionTick==57,"ready window updates outgoing tick even before settlement animation completes");
        } finally {TurnClock.Current.LastAskActionTick=oldTick;}
        return JsonConvert.SerializeObject(new {passed=checks.Count,checks});
    }
}
#endif
