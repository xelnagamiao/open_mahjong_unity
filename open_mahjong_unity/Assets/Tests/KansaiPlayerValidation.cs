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

public sealed class KansaiPlayerValidation : MonoBehaviour {
    private static string output;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Setup() {
        var args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "--verify-kansai");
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
            new GameObject(nameof(KansaiPlayerValidation)).AddComponent<KansaiPlayerValidation>();
    }

    private static void Check(bool passed, string name) {
        if (!passed) throw new InvalidOperationException(name);
        Debug.Log("[Kansai] " + name);
    }

    public static void VerifyScoring() {
        var hand = new List<int>{21,22,23,24,205,26,32,7033,34,36,37,43,43};
        Check(RiichiTips.Tingpai(new TingpaiQuery { SubRule="riichi/kansai", Hand=hand })
            .SetEquals(new[]{35,38}), "colored wait");
        var query = new WaitHintQuery { SubRule="riichi/kansai", HandWithWin=hand.Concat(new[]{38}).ToList(),
            HepaiTile=38, HepaiLimit=1, CurrentRound=1, Melds=new List<string>(),
            Record=new RecordTipsContext { SelfHuapaiList=new List<int>{44} } };
        var hint = RiichiTips.Describe(query);
        Check(hint.CanRon && hint.Label=="4番", "blue replay hint " + hint.Label);
        query.HandWithWin[7] = 33;
        query.HandWithWin[9] = 8036;
        query.Record.SelfIsRiichi = true;
        hint = RiichiTips.Describe(query);
        Check(hint.CanRon && hint.Label=="5番", "gold riichi hint " + hint.Label);
        var calc = new Riichi.RiichiHandCalculator();
        var ctx = new Riichi.RiichiHandContext { IsKansai=true, IsSanma=true, IsTsumo=true,
            PlayerWind=41, RoundWind=41, RedDora=true, ExtractedNorth=new List<int>{44}, NukiCount=1 };
        var win=calc.Calculate(hand.Concat(new[]{38}).ToList(), null, 38, ctx);
        Check(win.IsValid && win.Han==4 && win.Fu==30, $"pinfu {win.Han} / {win.Fu} {string.Join(",",win.Yaku)}");
        var gold = new Riichi.RiichiHandContext { IsKansai=true, IsSanma=true, PlayerWind=42,
            RoundWind=41, IsRiichi=true, RedDora=true, ExtractedNorth=new List<int>{8044}, NukiCount=1,
            DoraIndicators=new List<int>{43,24}, UraDoraIndicators=new List<int>{43} };
        var extra=calc.Calculate(hand.Concat(new[]{38}).ToList(),null,38,gold);
        Check(extra.Han==9 && extra.YakuHan==2 && extra.Score==16000, $"gold and stacked bonuses {extra.Han} / {extra.Score}");
        var openHand=hand.Skip(3).Concat(new[]{38}).ToList();
        Check(!calc.Calculate(openHand,new List<string>{"k11"},38,ctx).IsValid,"bonus alone cannot win");
        var pairs=new List<int>{22,22,22,22,23,23,25,25,26,26,27,27,28};
        Check(RiichiTips.Tingpai(new TingpaiQuery { SubRule="riichi/kansai", Hand=pairs }).Contains(28),"quad pairs");
        Check(calc.Calculate(pairs.Concat(new[]{28}).ToList(),null,28,ctx).YakumanMultiplier==1, "daisharin");
    }

    private static void Capture(string name) {
        var image = PlayerTableSnapshot.Capture();
        File.WriteAllBytes(Path.Combine(output,name+".png"),image.EncodeToPNG());
        Destroy(image);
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
            if ((string)json["type"] == "gamestate/riichi/show_result") settled = true;
        };
        UserDataManager.Instance.SetUserInfo("关西验证", "qa-only", 10000101, false);
        WindowsManager.Instance.SwitchWindow("menu");
        yield return new WaitForSecondsRealtime(1);
        RoomWindowsManager.Instance.SwitchRoomWindow("createRoom");
        WindowsManager.Instance.SwitchWindow("room");
        yield return new WaitForSecondsRealtime(.8f);
        var panel = FindObjectsByType<CreatePanel>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Single(p => p.name == "CreateRoomPanel");
        Check(panel.isActiveAndEnabled, "room window");
        var type = typeof(CreatePanel);
        type.GetMethod("EnsureInitialized", Private).Invoke(panel, null);
        T Field<T>(string name) => (T)type.GetField(name, Private).GetValue(panel);
        var rules = Field<TMP_Dropdown>("chooseRule");
        int family = rules.options.FindIndex(o => o.text == "立直麻将");
        Check(family >= 0, "room family");
        rules.SetValueWithoutNotify(family);
        type.GetMethod("OnRuleDropdownChanged", Private).Invoke(panel, new object[] { family });
        var profiles = Field<TMP_Dropdown>("SubRuleDropdown");
        int standard = profiles.options.FindIndex(o => o.text == "关西三人麻将");
        Check(standard >= 0, "room subrule");
        profiles.value = standard;
        Check(Field<TMP_Text>("SubRuleDescriptionText").text == "关西三人麻将以日本大阪一带的雀庄打法为基础，融合了关西各地的三人立直麻将规则。使用 108 张麻将牌，以彩色宝牌和祝仪制为特色。牌局波动较大，更考验玩家对场况的细致判断和对攻守时机的把握。", "room description");
        Check(PlayerInfoRuleCatalog.FanNames("riichi_kansai")?.Count > 10, "statistics catalog");
        yield return new WaitForSecondsRealtime(.7f);
        Field<UnityEngine.UI.Toggle>("tipsToggle").isOn = true;
        yield return null;
        Capture("room");
        type.GetMethod("ShowDetailedConfigPanel", Private).Invoke(panel, new object[] { "riichi" });
        var state = type.GetMethod("GetDetailedConfigState", Private).Invoke(panel, new object[] { "riichi" });
        var panelField = state.GetType().GetField("Panel");
        deadline = Time.realtimeSinceStartup + 15;
        while ((panelField.GetValue(state) as GameObject)?.activeInHierarchy != true &&
               Time.realtimeSinceStartup < deadline) yield return null;
        yield return new WaitForSecondsRealtime(1);
        var choices = (Dictionary<string,TMP_Dropdown>)state.GetType().GetField("Dropdowns").GetValue(state);
        Check(choices.ContainsKey("kansai_color") && choices.ContainsKey("kansai_tile"), "color and tile controls");
        var color = choices["kansai_color"];
        var tile = choices["kansai_tile"];
        Check(color.gameObject.activeInHierarchy && tile.gameObject.activeInHierarchy &&
            color.options[color.value].text=="蓝色" && tile.options[tile.value].text=="三索", "blue three defaults");
        if (Environment.GetCommandLineArgs().Contains("--gold")) {
            color.value = color.options.FindIndex(o=>o.text=="金色");
            tile.value = tile.options.FindIndex(o=>o.text=="六索");
        }
        yield return new WaitForSecondsRealtime(.4f);
        Capture("options");
        type.GetMethod("ConfirmDetailedConfigChanges",Private).Invoke(panel,new object[]{state});
        yield return new WaitForSecondsRealtime(.5f);
        Field<TMP_InputField>("roomNameInput").text = "关西三人验证";
        Check(panel.BuildRoomRequest().IsValid, "room form");
        type.GetMethod("CreateRoom", Private).Invoke(panel, null);
        deadline = Time.realtimeSinceStartup + 25;
        while (!created && Time.realtimeSinceStartup < deadline) yield return null;
        Check(created, "normal room creation");
        panel.gameObject.SetActive(false);
        _ = socket.SendText("{\"type\":\"qa/start\"}");
        deadline = Time.realtimeSinceStartup + 25;
        while (!(NormalGameStateManager.Instance.allowActionList?.Contains("nuki") ?? false)
               && Time.realtimeSinceStartup < deadline) yield return null;
        yield return new WaitForSecondsRealtime(1);
        Capture("north");
        GameCanvas.Instance.GetComponentsInChildren<ActionButton>().First(b => b.actionTypeList.Contains("nuki"))
            .GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
        while (!(NormalGameStateManager.Instance.allowActionList?.Contains("hu_self") ?? false)
               && Time.realtimeSinceStartup < deadline) yield return null;
        Check(RuleRegistry.CurrentSubRule == "riichi/kansai", "live subrule");
        Check(NormalGameStateManager.Instance.allowActionList.Contains("hu_self"), "offered winning action");
        yield return new WaitForSecondsRealtime(1);
        Capture("hand");
        var action = GameCanvas.Instance.GetComponentsInChildren<ActionButton>()
            .First(b => b.actionTypeList.Contains("hu_self"));
        action.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
        deadline = Time.realtimeSinceStartup + 30;
        while ((!settled || !EndResultPanel.Instance.gameObject.activeInHierarchy)
               && Time.realtimeSinceStartup < deadline) yield return null;
        Check(settled && EndResultPanel.Instance.gameObject.activeInHierarchy, "live settlement");
        yield return new WaitForSecondsRealtime(6);
        Capture("result");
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
        Capture("replay");
        Check(RuleRegistry.CurrentSubRule == "riichi/kansai", "replay subrule");
        _ = socket.SendText("{\"type\":\"qa/done\"}");
        yield return new WaitForSecondsRealtime(.5f);
    }
}
#endif
