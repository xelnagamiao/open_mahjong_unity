#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class GuangdongStandardPlayerValidation : MonoBehaviour {
    private static string output;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Setup() {
        var args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "--verify-guangdong-standard");
        if (index < 0) return;
        output = Path.GetFullPath(args[index + 1]);
        var endpoint = new Uri(File.ReadAllText(Path.Combine(output, "endpoint.txt")).Trim());
        Check(endpoint.IsLoopback && endpoint.Scheme == "ws", "loopback endpoint");
        ConfigManager.SetLocalServices(true);
        ConfigManager.gameUrl = endpoint.AbsoluteUri;
        ConfigManager.BuildForSteam = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Launch() {
        if (output != null && SceneManager.GetActiveScene().name == "MainScene")
            new GameObject(nameof(GuangdongStandardPlayerValidation)).AddComponent<GuangdongStandardPlayerValidation>();
    }

    private static void Check(bool passed, string name) {
        if (!passed) throw new InvalidOperationException(name);
        Debug.Log("[Guangdong Standard] " + name);
    }

    public static void VerifyScoring() {
        var before = new List<int> { 41, 41, 14, 14, 14, 37, 38 };
        var melds = new List<string> { "s32", "s35" };
        var chicken = before.Concat(new[] { 36 }).ToList();
        Check(GuangdongStandardHints.Waiting(before, melds).SetEquals(new[] { 36, 39 }), "document wait");
        Check(GuangdongStandardHints.Describe(chicken, melds, 36, null).Label == "仅自摸\n2分", "chicken gate");
        var blocked = JObject.FromObject(GuangdongStandardHints.Detail(chicken:true, disableDiscardWin:true));
        Check(!GuangdongStandardHints.Describe(chicken, melds, 36, blocked).CanRon, "禁点优先于鸡和可点炮");
        Check(!GuangdongStandardHints.Describe(before.Concat(new[] {39}).ToList(), melds, 39, blocked).CanRon, "禁点覆盖有番牌");
        blocked["rob_kong"] = true;
        Check(GuangdongStandardHints.Describe(chicken, melds, 36, blocked).CanRon, "禁点仍可抢杠");
        Check(GuangdongStandardHints.Describe(chicken, melds, 36, new JObject { ["passed_win"] = true }).Label == "未起和", "missed win");
        Check(GuangdongStandardHints.Score(chicken, melds, 36, new GuangdongStandardHints.Context(robKong: true)).Points == 8, "rob added kong");
        Check(GuangdongStandardHints.Score(chicken, melds, 36, new GuangdongStandardHints.Context(lastTile: true)).Fans.SequenceEqual(new[] { "last_discard" }), "last discard");
        Check(GuangdongStandardHints.Score(chicken, melds, 36, new GuangdongStandardHints.Context(selfDraw: true, lastTile: true)).Fans.SequenceEqual(new[] { "last_tile" }), "last draw");
        Check(GuangdongStandardHints.Score(before.Concat(new[] { 39 }).ToList(), melds, 39).Points == 8, "straight");
        var closed = new List<int> { 12, 12, 12, 12, 13, 14, 35, 36, 37, 22, 23, 24, 25, 25 };
        Check(GuangdongStandardHints.Score(closed, null, 25, new GuangdongStandardHints.Context(selfDraw: true, kongFlower: true)).Points == 12, "closed replacement win");
    }

    private IEnumerator Start() {
        var test = Exercise();
        while (true) {
            bool more;
            try { more = test.MoveNext(); }
            catch (Exception failure) {
                File.WriteAllText(Path.Combine(output, "player-failure.txt"), failure.ToString());
                Application.Quit(2);
                yield break;
            }
            if (!more) break;
            yield return test.Current;
        }
        File.WriteAllText(Path.Combine(output, "player-pass.txt"), "MainScene room, play, scoring, settlement and replay");
        Application.Quit();
    }

    private IEnumerator Exercise() {
        VerifyScoring();
        Application.runInBackground = true;
        float deadline = Time.realtimeSinceStartup + 30;
        while (!NetworkManager.Instance.IsWebSocketOpen && Time.realtimeSinceStartup < deadline) yield return null;
        Check(NetworkManager.Instance.IsWebSocketOpen, "connected");
        var socket = NetworkManager.Instance.GetWebSocket();
        bool created = false, settled = false;
        socket.OnMessage += bytes => {
            var json = JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes));
            if ((string)json["type"] == "room/create_room_done") created = (bool)json["success"];
            if ((string)json["type"] == "gamestate/guangdong/show_result") settled = true;
        };
        UserDataManager.Instance.SetUserInfo("广东验证", "qa-only", 10000101, false);
        WindowsManager.Instance.SwitchWindow("menu");
        yield return null;
        var panel = FindObjectsByType<CreatePanel>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .First(p => !p.name.Contains("Venue"));
        panel.gameObject.SetActive(true);
        var type = typeof(CreatePanel);
        type.GetMethod("EnsureInitialized", Private).Invoke(panel, null);
        T Field<T>(string name) => (T)type.GetField(name, Private).GetValue(panel);
        var rules = Field<TMP_Dropdown>("chooseRule");
        int family = rules.options.FindIndex(o => o.text == "广东麻将");
        Check(family >= 0, "room family");
        rules.SetValueWithoutNotify(family);
        type.GetMethod("OnRuleDropdownChanged", Private).Invoke(panel, new object[] { family });
        var profiles = Field<TMP_Dropdown>("SubRuleDropdown");
        int standard = profiles.options.FindIndex(o => o.text == GuangdongStandardHints.DisplayName);
        Check(standard >= 0, "room subrule");
        profiles.value = standard;
        Check(Field<TMP_Text>("SubRuleDescriptionText").text ==
            "广东麻将（标准）是在广东通行的麻将规则，有别于mil的报听，并且小和限自摸，大和可点炮。番数经过了基本的平衡性调整，如在测试中发现设计问题或有任何建议，可以联系规则制作人Pride（Q号1371135404），提交bug可在群906497522提交。", "standard room description");
        Check(Field<TMP_Dropdown>("guangdongHorseCount").value == 0, "default horses");
        Check(PlayerInfoRuleCatalog.FanNames("guangdong_standard")?.Count == 30
            && PlayerInfoRuleCatalog.FanNames("guangdong_standard").ContainsKey("海底炮")
            && !PlayerInfoRuleCatalog.FanNames("guangdong_standard").ContainsKey("四鬼和"),
            "separate statistics catalog");
        Field<TMP_InputField>("roomNameInput").text = "广东标准验证";
        Check(panel.BuildRoomRequest().IsValid, "room form");
        type.GetMethod("CreateRoom", Private).Invoke(panel, null);
        deadline = Time.realtimeSinceStartup + 25;
        while (!created && Time.realtimeSinceStartup < deadline) yield return null;
        Check(created, "normal room creation");
        panel.gameObject.SetActive(false);
        _ = socket.SendText("{\"type\":\"qa/start\"}");
        deadline = Time.realtimeSinceStartup + 25;
        while (!(NormalGameStateManager.Instance.allowActionList?.Contains("hu_self") ?? false)
               && Time.realtimeSinceStartup < deadline) yield return null;
        Check(RuleRegistry.CurrentSubRule == GuangdongStandardHints.SubRule, "live subrule");
        Check(NormalGameStateManager.Instance.allowActionList.Contains("hu_self"), "offered winning action");
        yield return new WaitForSecondsRealtime(1);
        var action = GameCanvas.Instance.GetComponentsInChildren<ActionButton>()
            .First(b => b.actionTypeList.Contains("hu_self"));
        action.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
        deadline = Time.realtimeSinceStartup + 30;
        while ((!settled || !EndResultPanel.Instance.gameObject.activeInHierarchy)
               && Time.realtimeSinceStartup < deadline) yield return null;
        Check(settled && EndResultPanel.Instance.gameObject.activeInHierarchy, "live settlement");
        var fixture = JObject.Parse(File.ReadAllText(Path.Combine(output, "replay.json")));
        NormalGameStateManager.Instance.ResetForExit();
        Check(RecordPanel.OpenRecord(fixture["replay"].ToObject<RecordDetail>(), true), "open server replay");
        yield return new WaitForSecondsRealtime(1);
        var replay = GameRecordManager.Instance;
        replay.GotoSelectRound(1, false);
        int last = (int)fixture["last_node"];
        replay.GotoAction(0);
        yield return null;
        replay.GotoAction(last);
        yield return new WaitForSecondsRealtime(1);
        Check(RuleRegistry.CurrentSubRule == GuangdongStandardHints.SubRule, "replay subrule");
        _ = socket.SendText("{\"type\":\"qa/done\"}");
        yield return new WaitForSecondsRealtime(.5f);
    }
}
#endif
