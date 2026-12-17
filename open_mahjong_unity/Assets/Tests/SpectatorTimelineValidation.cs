#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public static class SpectatorTimelineValidation {
    static void Check(bool ok, string name) {
        if (!ok) throw new InvalidOperationException(name);
        Debug.Log("Spectator validation passed: " + name);
    }

    public static void CheckClock() {
        var source = JObject.Parse(@"{'released_at_ms':10500,'round_starts_ms':{'1':1000},
            'game_round':{'round_index_1':{'action_ticks':[['d'],['ask_hand'],['c'],['d']],
            'action_times_ms':[2000,2001,10000,10000]}}}");
        var clock = new SpectatorTimeline(source, 500);
        Check(clock.NodeAt(1,clock.Target(499)) == 1, "preserve thinking time");
        Check(clock.NodeAt(1,clock.Target(500)) == 3 && clock.At(1,1) == 10000, "same-time order and ask filtering");
        clock.Observe(10600,1000);
        Check(clock.Target(1000) == 10500, "network jitter cannot rewind the clock");
        Check(double.IsInfinity(clock.NextStart(1)), "no predicted start without a server timestamp");
        source["round_timing"]=JObject.Parse("{'type':'round_timing','round_index':1,'next_round_start_ms':14900}");
        clock=new SpectatorTimeline(source,500);
        Check(clock.NextStart(1)==14900 && clock.RoundAt(16000)==1,"join during settlement only previews start time");
        clock.AddRound(2,15000,new JObject());
        clock.AnnounceNextRound(source["round_timing"]);
        Check(clock.NextStart(1)==15000 && double.IsInfinity(clock.NextStart(2)), "actual hand supersedes preview");
        Check(clock.RoundAt(14999) == 1 && clock.RoundAt(15000) == 2, "cut over at actual hand start");
        clock.Append(2,JArray.Parse("[['ask_other'],['c']]"),JArray.Parse("[15001,15003]"));
        Check(clock.At(2,0) == 15003 && clock.NodeAt(2,15002) == 0, "delta timestamps");
        Check(SpectatorTimeline.Speed(0) == 1 && SpectatorTimeline.Speed(11000) == 2, "bounded catch-up");
    }

    // MainScene Play Mode. Use a one-board duplicate record with both real tables.
    public static IEnumerator RunPaired(JObject archive) {
        WindowsManager.Instance.SwitchWindow("game");
        yield return null;
        var manager = GameRecordManager.Instance;
        var session = new MatchRecordSession((string)archive["match_id"], true);
        var manifest = (JObject)archive.DeepClone();
        manifest.Remove("tables");
        manifest["sync_mode"] = true;
        var open = (JObject)archive["tables"]["open"];
        const string key = "round_index_1";
        var hand = (JObject)open["payload"]["game_round"][key];
        var ticks = (JArray)hand["action_ticks"];
        var meta = (JObject)open["round_meta"][key];
        int n = ticks.Count - 2;
        Check((string)ticks[n][1]=="board_summary", "paired fixture ends with board settlement");
        JObject Table(string id, int count, bool final=false) {
            var table=(JObject)archive["tables"][id].DeepClone();
            var rd=table["payload"]["game_round"][key];
            var info=table["round_meta"][key];
            rd["action_ticks"]=new JArray(rd["action_ticks"].Take(count));
            rd["action_times_ms"]=new JArray(Enumerable.Range(0,count).Select(i=>i<n?1000+i*200:100000));
            info["action_meta"]=new JArray(info["action_meta"].Take(count));
            if(!final) table["record_state"]="partial";
            return new JObject{["table_id"]=id,["table_record"]=table};
        }
        void Send(string id, int seq, JObject data, int time=90000, bool delta=false, int hint=0, bool second=false) {
            var packet=new JObject{["match_id"]=session.MatchId,["protocol_version"]=2,["stream_id"]=id,
                ["stream_epoch"]=id,["type"]=delta?"spectator/stream_delta":"spectator/stream_snapshot"};
            if(delta) {
                packet["events"]=new JArray(data);
                packet["from_seq"]=packet["to_seq"]=seq;
            } else {
                packet["body"]=data;
                packet["at_seq"]=seq;
            }
            if(id!="match") {
                var starts=new JObject{["1"]=1000};
                if(second) starts["2"]=110000;
                var timing=new JObject{["released_at_ms"]=time,["round_starts_ms"]=starts};
                if(hint>0) timing["round_timing"]=new JObject{["round_index"]=1,["next_round_start_ms"]=hint};
                packet["playback"]=timing;
            }
            Check(session.ApplyPacket(packet,Time.realtimeSinceStartupAsDouble*1000)=="applied", $"paired {id} seq {seq}");
            if(manager.MatchSession==session) manager.RefreshMatchStream(id);
        }
        Send("match",0,manifest);
        Send("open",0,Table("open",n));
        Send("closed",0,Table("closed",20),5000);
        manager.LoadMatchSession(session);
        manager.SwitchMatchTable("closed");
        Check(manager.currentNode==20,"switch uses shared time, not stale packet clock");
        manager.SwitchToRecordMode();
        manager.GotoAction(8);
        manager.SwitchMatchTable("open");
        manager.SwitchMatchTable("closed");
        Check(manager.currentNode==8,"independent review keeps its cursor");
        var toggle=(Toggle)typeof(GameRecordManager).GetField("compareWallToggle",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(manager);
        toggle.isOn=true;
        var anchor=session.AnchorAt(1,manager.currentNode,"after_draw",manager.selectedPlayerOriginalIndex);
        manager.SwitchMatchTable("open");
        Check(session.ActiveTable=="open" && session.Mode==MatchRecordSession.PlaybackMode.Compare
            && MatchRecordSession.SameOrigin(anchor,session.AnchorAt(1,manager.currentNode,"after_draw",manager.selectedPlayerOriginalIndex)),
            "manual comparison stays on the same wall tile");
        toggle.isOn=false;
        manager.SwitchMatchTable("closed");
        Check(manager.currentNode==8,"leaving comparison restores the independent cursor");
        manager.SwitchToLiveMode();
        manager.SwitchMatchTable("open");
        Check(manager.currentNode==n && !EndResultPanel.Instance.IsSichuanBoardVisible,"live returns without inventing a partial settlement");
        var origins=new JArray(meta["action_meta"].Skip(n));
        foreach(var origin in origins) origin["occurred_at_ms"]=100000;
        Send("open",1,new JObject{["kind"]="actions_appended",["table_round_id"]=meta["table_round_id"],
            ["start_node"]=n,["ticks"]=new JArray(ticks.Skip(n)),["action_meta"]=origins},100000,true);
        yield return new WaitForSecondsRealtime(.1f);
        Check(manager.currentNode==n,"paired append respects the playback buffer");
        bool faded=false;
        var panel=EndResultPanel.Instance;
        double deadline=Time.realtimeSinceStartupAsDouble+2;
        while(Time.realtimeSinceStartupAsDouble<deadline) {
            float alpha=RoundEndPresentation.Instance.GetComponent<CanvasGroup>().alpha;
            if(panel.IsSichuanBoardVisible && alpha>0 && alpha<1) faded=true;
            yield return null;
        }
        Check(faded && manager.currentNode==n+1,"paired board fades before end");
        var button=panel.GetComponentInChildren<SichuanSettlementPanel>().GetComponentsInChildren<Button>().First(b=>b.name=="Confirm");
        var caption=button.GetComponentInChildren<TMP_Text>();
        Check(!button.interactable && caption.text==PlatformText.Get("等待另一桌结算"),"paired wait caption");
        Send("open",2,new JObject{["kind"]="round_timing"},106000,true,110000);
        yield return new WaitForSecondsRealtime(.2f);
        Check(caption.text.Contains("下一局") && manager.gameRecord.gameRound.rounds.Count==1,"paired preview without next hand");
        var second=(JObject)hand.DeepClone();
        second["action_ticks"]=second["action_times_ms"]=new JArray();
        second["current_round"]=2;
        var next=(JObject)meta.DeepClone();
        next["round_index"]=2;
        next["table_round_id"]="second";
        next["action_meta"]=new JArray();
        Send("open",3,new JObject{["kind"]="round_opened",["round_key"]="round_index_2",
            ["round_header"]=second,["round_meta"]=next},110000,true,second:true);
        yield return new WaitForSecondsRealtime(1.2f);
        Check(manager.currentRoundIndex==2 && !panel.IsSichuanBoardVisible,"paired board switches at release");
        manager.SwitchMatchTable("closed");
        Check(manager.currentRoundIndex==1 && manager.currentNode==20,"slower table stays on its own released board");
        manager.SwitchMatchTable("open");
        Check(manager.currentRoundIndex==2,"returning to faster table restores the new board");
        manager.ResetForSessionEnd();

        session=new MatchRecordSession((string)archive["match_id"],true);
        manifest["sync_mode"]=false;
        Send("match",0,manifest);
        Send("open",0,Table("open",n));
        Send("closed",0,Table("closed",20));
        manager.LoadMatchSession(session);
        manifest["final_streams"]=JObject.Parse("{'open':{'stream_epoch':'open','applied_seq':1},'closed':{'stream_epoch':'closed','applied_seq':1}}");
        Send("match",1,manifest);
        Send("open",1,Table("open",ticks.Count,true),100000);
        yield return new WaitForSecondsRealtime(1);
        Check(manager.IsSpectating && panel.IsSichuanBoardVisible && caption.text==PlatformText.Get("等待中"),"async waits without a sync prompt");
        Send("closed",1,Table("closed",((JArray)archive["tables"]["closed"]["payload"]["game_round"][key]["action_ticks"]).Count,true),101000);
        Check(manager.IsSpectating && !manager.IsRecordMatchResultVisible,"both final streams do not cut short the board");
        yield return new WaitForSecondsRealtime(3);
        Check(!manager.IsSpectating && manager.IsRecordMatchResultVisible && manager.currentNode==n+2,"paired total after final end");
        manager.ResetForSessionEnd();
    }

    public static IEnumerator RunPairedXueliu(JObject archive) {
        WindowsManager.Instance.SwitchWindow("game");
        yield return null;
        var manager=GameRecordManager.Instance;
        var session=new MatchRecordSession((string)archive["match_id"],true);
        var table=(JObject)archive["tables"]["open"].DeepClone();
        const string key="round_index_1";
        var hand=table["payload"]["game_round"][key];
        int n=((JArray)hand["action_ticks"]).Count;
        long end=(long)hand["action_times_ms"].Last;
        table["payload"]["game_round"]=new JObject{[key]=hand};
        table["round_meta"]=new JObject{[key]=table["round_meta"][key]};
        table["record_state"]="partial";
        var manifest=(JObject)archive.DeepClone();
        manifest.Remove("tables");
        var packet=new JObject{["match_id"]=session.MatchId,["protocol_version"]=2,["stream_id"]="match",
            ["stream_epoch"]="test",["type"]="spectator/stream_snapshot",["at_seq"]=0,["body"]=manifest};
        Check(session.ApplyPacket(packet)=="applied","xueliu paired manifest");
        packet["stream_id"]="open";
        packet["body"]=new JObject{["table_id"]="open",["table_record"]=table};
        packet["playback"]=new JObject{["released_at_ms"]=end+600,["round_starts_ms"]=new JObject{["1"]=(long)hand["action_times_ms"].First},
            ["round_timing"]=new JObject{["round_index"]=1,["next_round_start_ms"]=end+10000}};
        Check(session.ApplyPacket(packet,Time.realtimeSinceStartupAsDouble*1000)=="applied","xueliu paired snapshot");
        manager.LoadMatchSession(session);
        Check(manager.currentNode==n-2,"xueliu preserves the final payment on join");
        yield return new WaitForSecondsRealtime(2);
        var panel=EndResultPanel.Instance;
        var button=(Button)typeof(EndResultPanel).GetField("EndButton",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(panel);
        Check(manager.currentNode==n-1 && !button.interactable && button.gameObject.activeInHierarchy
            && button.GetComponentInChildren<TMP_Text>().text.Contains("下一局"),"xueliu last payment shows the announced countdown");
        manager.ResetForSessionEnd();
    }

    // MainScene Play Mode. Supply a four-hand Guobiao table with a discard win in hand 1.
    public static IEnumerator Run(JObject table) {
        CheckClock();
        WindowsManager.Instance.SwitchWindow("game");
        yield return null;
        var manager = GameRecordManager.Instance;
        var archive = (JObject)table["payload"].DeepClone();
        archive["players_settings"] = table["players"];
        var live = (JObject)archive.DeepClone();
        live.Remove("match_result");
        live["released_at_ms"] = 100000;
        live["round_starts_ms"] = JObject.Parse("{'1':1000}");
        var first = (JObject)live["game_round"]["round_index_1"].DeepClone();
        live["game_round"] = new JObject { ["round_index_1"] = first };
        var ticks = (JArray)first["action_ticks"];
        int count = ticks.Count;
        var end = new JArray(ticks.Skip(count-3).Select(t=>t.DeepClone()));
        first["action_ticks"] = new JArray(ticks.Take(count-3));
        first["action_times_ms"] = new JArray(Enumerable.Range(0,count-3).Select(i=>1000+i*500));
        GameRecordManager.PrepareDelayedSpectatorSession("clock-test");
        manager.StartSpectating(live.ToString());
        Check(manager.currentNode == count-3, "entry restores the last draw");
        manager.SwitchToRecordMode();
        manager.GotoAction(count-5);
        manager.SwitchToLiveMode();
        Check(manager.currentNode == count-3, "return to delayed live cursor");
        manager.AppendSpectatorTicks(new JArray(new JObject { ["type"]="ticks", ["round_index"]=1,
            ["new_ticks"]=end, ["action_times_ms"]=new JArray(110000,110150,110150), ["released_at_ms"]=110200 }).ToString());
        yield return new WaitForSecondsRealtime(.1f);
        Check(manager.currentNode == count-3, "thinking pause still visible");
        bool faded=false;
        var panel=EndResultPanel.Instance;
        while (panel.SpectatorResultReadyAt<=0 || double.IsInfinity(panel.SpectatorResultReadyAt)
                || Time.realtimeSinceStartupAsDouble < panel.SpectatorResultReadyAt + .5) {
            float a=RoundEndPresentation.Instance.GetComponent<CanvasGroup>().alpha;
            if(panel.gameObject.activeSelf && a>0 && a<1) faded=true;
            yield return null;
        }
        Check(faded && manager.currentNode==count-1,"win fades before end");
        var button=(Button)typeof(EndResultPanel).GetField("EndButton",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(panel);
        Check(!button.interactable && button.gameObject.activeInHierarchy,"passive transition label");
        var second=(JObject)archive["game_round"]["round_index_2"].DeepClone();
        second["action_ticks"]=new JArray();
        manager.AppendSpectatorTicks(new JArray(new JObject { ["type"]="round_timing",["round_index"]=1,
            ["next_round_start_ms"]=150000,["released_at_ms"]=144000 }).ToString());
        yield return new WaitForSecondsRealtime(1);
        var caption=button.GetComponentInChildren<TMP_Text>(true);
        Check(caption.text.Contains("6") && !manager.gameRecord.gameRound.rounds.ContainsKey(2),
            "full countdown before any next hand data");
        yield return new WaitForSecondsRealtime(5);
        Check(caption.text.Contains("1") && manager.currentRoundIndex==1, "last second remains readable");
        yield return new WaitForSecondsRealtime(1);
        Check(manager.currentRoundIndex==1 && panel.gameObject.activeSelf && caption.text==PlatformText.Get("等待中"),
            "late hand stays on results without a frozen zero");
        manager.AppendSpectatorTicks(new JArray(new JObject { ["type"]="new_round",["round_index"]=2,
            ["round_start_ms"]=150000,["released_at_ms"]=150000,["round_data"]=second }).ToString());
        yield return new WaitForSecondsRealtime(.15f);
        Check(manager.currentRoundIndex==2 && manager.currentNode==0 && !panel.gameObject.activeSelf,"scheduled transition");
        var draw = new JArray(new JArray("liuju"),new JArray("end"));
        manager.AppendSpectatorTicks(new JArray(new JObject { ["type"]="ticks", ["round_index"]=2,
            ["new_ticks"]=draw, ["action_times_ms"]=new JArray(151000,151000), ["released_at_ms"]=151000 }).ToString());
        archive["final_at_ms"]=151000;
        archive["game_round"]=new JObject {["round_index_1"]=archive["game_round"]["round_index_1"].DeepClone(),
            ["round_index_2"]=second};
        archive["game_round"]["round_index_2"]["action_ticks"]=draw;
        manager.CompleteSpectatorStream(archive.ToString());
        GameRecordManager.ClearDelayedSpectatorSession();
        Check(manager.IsSpectating && manager.currentRoundIndex==2,"terminal packet doesn't skip queued actions");
        yield return new WaitForSecondsRealtime(1.6f);
        Check(manager.IsSpectating && EndLiujuPanel.Instance.gameObject.activeInHierarchy,"draw caption remains visible");
        yield return new WaitForSecondsRealtime(2.4f);
        Check(!manager.IsSpectating && manager.IsRecordMatchResultVisible,"final result after drain");

        // Simulate resuming a stalled connection. 20 overdue events, then
        // 12 real draw/discard actions at 80 ms intervals, then a thinking pause.
        first["action_ticks"] = new JArray(ticks.Take(20));
        first["action_times_ms"] = new JArray(Enumerable.Range(0,20).Select(i=>1000+i*500));
        GameRecordManager.PrepareDelayedSpectatorSession("catch-up-test");
        manager.StartSpectating(live.ToString());
        Check(manager.currentNode==20,"reconnect starts at the received prefix");
        manager.AppendSpectatorTicks(new JArray(new JObject { ["type"]="ticks", ["round_index"]=1,
            ["new_ticks"]=new JArray(ticks.Skip(20).Take(20)),
            ["action_times_ms"]=new JArray(Enumerable.Range(0,20).Select(i=>30000+i*200)),
            ["released_at_ms"]=100000 }).ToString());
        yield return new WaitForSecondsRealtime(.2f);
        Check(manager.currentNode==40,"long backlog rebuilt within the same hand");
        for (int i=0;i<12;i+=3) {
            manager.AppendSpectatorTicks(new JArray(new JObject { ["type"]="ticks", ["round_index"]=1,
                ["new_ticks"]=new JArray(ticks.Skip(40+i).Take(3)),
                ["action_times_ms"]=new JArray(Enumerable.Range(i,3).Select(j=>101000+j*80)),
                ["released_at_ms"]=101000+(i+2)*80 }).ToString());
            yield return new WaitForSecondsRealtime(.24f);
            if (i==6) Check(manager.currentNode>40 && manager.currentNode<49,"burst plays progressively on the short buffer");
        }
        yield return new WaitForSecondsRealtime(.95f);
        Check(manager.currentNode==52,"all twelve actions finish before the next packet");
        manager.AppendSpectatorTicks(new JArray(new JObject { ["type"]="ticks", ["round_index"]=1,
            ["new_ticks"]=new JArray(ticks.Skip(52).Take(1)), ["action_times_ms"]=new JArray(110000),
            ["released_at_ms"]=110000 }).ToString());
        yield return new WaitForSecondsRealtime(.1f);
        Check(manager.currentNode==52,"fast burst catches up without consuming the next draw, node=" + manager.currentNode);
        string[] Hands() => ((System.Collections.Generic.List<GameRecordManager.RecordPlayer>)typeof(GameRecordManager)
            .GetField("recordPlayerList",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(manager))
            .Select(p=>string.Join(",",p.tileList)).ToArray();
        var hands=Hands();
        manager.SwitchToRecordMode();
        manager.GotoAction(52);
        Check(hands.SequenceEqual(Hands()),
            "all four hands agree with direct replay");
        manager.ResetForSessionEnd();
    }
}
#endif
