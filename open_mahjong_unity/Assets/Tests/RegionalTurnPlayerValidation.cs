#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class RegionalTurnPlayerValidation : MonoBehaviour {
    private static string folder;
    private static bool fourSeas;
    private static bool kawuxing;
    private static bool threePlayer;
    private static string Family => kawuxing ? "kawuxing" : fourSeas ? "new_chinese" : "xiangshan";
    private static string Variant => kawuxing
        ? threePlayer ? RegionalTurnGameState.KawuxingThree : RegionalTurnGameState.Kawuxing
        : fourSeas ? RegionalTurnGameState.FourSeas : RegionalTurnGameState.Xiangshan;
    private bool roomCreated, settled;
    private int flavorActions;
    private JObject archive;
    private NativeWebSocket.WebSocket socket;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void SelectEndpoint() {
        var args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "--verify-regional-turn");
        if (index < 0) return;
        folder = Path.GetFullPath(args[index + 1]);
        fourSeas = Array.IndexOf(args, "--four-seas") >= 0;
        kawuxing = Array.IndexOf(args, "--kawuxing") >= 0;
        threePlayer = Array.IndexOf(args, "--kawuxing-three") >= 0;
        kawuxing |= threePlayer;
        var endpoint = new Uri(File.ReadAllText(Path.Combine(folder, "endpoint.txt")).Trim());
        if (!endpoint.IsLoopback || endpoint.Scheme != "ws")
            throw new InvalidOperationException("Regional validation requires a loopback WebSocket");
        ConfigManager.SetLocalServices(true);
        ConfigManager.gameUrl = endpoint.AbsoluteUri;
        ConfigManager.BuildForSteam = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Launch() {
        if (folder != null) new GameObject("Regional validation").AddComponent<RegionalTurnPlayerValidation>();
    }

    private void Receive(byte[] bytes) {
        var packet = JObject.Parse(Encoding.UTF8.GetString(bytes));
        string type = (string)packet["type"];
        if (type == "room/create_room_done") roomCreated = (bool)packet["success"];
        if (type == $"gamestate/{Family}/show_result") settled = true;
        if (!kawuxing && type == "qa/archive") archive = packet;
        string action = (string)packet["action"];
        if (action == "buhua" || action == "four_seas_transferred" || action == "four_seas_buried")
            flavorActions++;
    }

    private IEnumerator Start() {
        var checks = new Stack<IEnumerator>();
        checks.Push(Exercise());
        while (checks.Count > 0) {
            object next = null;
            try {
                if (checks.Peek().MoveNext()) next = checks.Peek().Current;
                else { checks.Pop(); continue; }
            }
            catch (Exception exception) {
                File.WriteAllText(Path.Combine(folder, "player-failure.txt"), exception.ToString());
                Application.Quit(2);
                yield break;
            }
            if (next is IEnumerator child) checks.Push(child);
            else yield return next;
        }
        File.WriteAllText(Path.Combine(folder, "player-pass.txt"), Variant);
        Application.Quit();
    }

    private static void Check(bool valid, string label) {
        if (!valid) throw new InvalidOperationException(label);
        Debug.Log("Regional validation: " + label);
    }

    private static IEnumerator Until(Func<bool> ready, string label) {
        var deadline = Time.realtimeSinceStartup + 35;
        while (!ready() && Time.realtimeSinceStartup < deadline) yield return null;
        Check(ready(), label);
    }

    private void Capture(string name) {
        var shot = PlayerTableSnapshot.Capture();
        try {
            Check(shot.GetPixels32().Select(p => (p.r << 16) | (p.g << 8) | p.b).Distinct().Take(32).Count() == 32,
                name + " rendered");
            File.WriteAllBytes(Path.Combine(folder, name + ".png"), shot.EncodeToPNG());
        } finally { Destroy(shot); }
    }

    private static ActionButton ButtonFor(string word) => GameCanvas.Instance.GetComponentsInChildren<ActionButton>()
        .FirstOrDefault(button => button.isActiveAndEnabled && button.actionTypeList.Contains(word));

    private static void CheckXiangshanScoring() {
        var context = new RecordTipsContext {
            RemainTiles = 20,
            RegionalTurn = new RegionalTurnInfo {
                dealings = new[] { new[] { 0, 0, 3, 0 }, new int[4], new int[4], new int[4] }
            }
        };
        var query = new WaitHintQuery {
            SubRule = RegionalTurnGameState.Xiangshan, SelfIndex = 0, CurrentRound = 5, HepaiTile = 38,
            HandWithWin = new List<int> { 14, 15, 16, 23, 24, 25, 36, 37, 43, 43, 38 },
            Melds = new List<string> { "s11" }, Record = context
        };
        Check(RegionalTurnHints.Describe(query).CanRon, "guest wind pair qualifies for flat hand");
        query.HandWithWin[8] = query.HandWithWin[9] = 42;
        context.RegionalTurn.payer = 1;
        context.RegionalTurn.claim_tile = 38;
        context.RegionalTurn.phase = "waiting_action_after_cut";
        context.RegionalTurn.sent_kong = new[] { 1, 0 };
        Check(RegionalTurnHints.Describe(query).Label == "未起和", "sent kong still needs a fan");
        context.RegionalTurn.phase = "waiting_action_qianggang";
        var rob = RegionalTurnHints.Describe(query);
        Check(rob.Kind == WaitTileHint.KindRonOnly && rob.Label == "仅点和\n10点", "robbing kong fan and joint payment");
    }

    private IEnumerator Exercise() {
        Application.runInBackground = true;
        yield return Until(() => NetworkManager.Instance != null && NetworkManager.Instance.IsWebSocketOpen, "loopback connected");
        socket = NetworkManager.Instance.GetWebSocket();
        socket.OnMessage += Receive;
        UserDataManager.Instance.SetUserInfo("规则验证", "qa-only", 10000101, false);
        WindowsManager.Instance.SwitchWindow("menu");
        yield return null;
        Check(SceneManager.GetActiveScene().name == "MainScene", "MainScene");
        if (!fourSeas && !kawuxing) CheckXiangshanScoring();
        var panel = FindObjectsByType<CreatePanel>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .First(p => !p.name.Contains("Venue"));
        panel.gameObject.SetActive(true);
        var panelType = typeof(CreatePanel);
        panelType.GetMethod("EnsureInitialized", Private).Invoke(panel, null);
        T Field<T>(string name) => (T)panelType.GetField(name, Private).GetValue(panel);
        var rules = Field<TMP_Dropdown>("chooseRule");
        int family = rules.options.FindIndex(o => o.text == (kawuxing ? "卡五星麻将" : fourSeas ? "自定义规则" : "象山麻将"));
        Check(family >= 0, "room family");
        rules.SetValueWithoutNotify(family);
        panelType.GetMethod("OnRuleDropdownChanged", Private).Invoke(panel, new object[] { family });
        var variants = Field<TMP_Dropdown>("SubRuleDropdown");
        int variant = variants.options.FindIndex(o => o.text == (kawuxing ? threePlayer ? "三人制" : "四人制" : fourSeas ? "四海麻将" : "象山麻将"));
        Check(variant >= 0, "room variant");
        variants.value = variant;
        Field<TMP_InputField>("roomNameInput").text = "地区规则验证";
        Check(Field<TMP_Text>("SubRuleDescriptionText").text == (kawuxing ? RegionalTurnGameState.KawuxingDescription : fourSeas ? RegionalTurnGameState.FourSeasDescription
            : RegionalTurnGameState.XiangshanDescription), "room description");
        Check(panel.BuildRoomRequest().IsValid, "room form");
        panelType.GetMethod("CreateRoom", Private).Invoke(panel, null);
        yield return Until(() => roomCreated, "production room route accepted");
        panel.gameObject.SetActive(false);
        _ = socket.SendText("{\"type\":\"qa/start\"}");
        yield return Until(() => RuleRegistry.CurrentSubRule == Variant && GameSession.Current.GamestateId != null, "live variant");

        if (fourSeas) {
            yield return Until(() => ButtonFor("four_seas_transfer") != null, "transfer action button");
            GameStateNetworkManager.Instance.SendAction("four_seas_transfer", 46);
            yield return Until(() => flavorActions >= 1 && ButtonFor("four_seas_bury") != null, "public transfer and bury action");
            GameStateNetworkManager.Instance.SendAction("four_seas_bury", 47);
            yield return Until(() => flavorActions >= 2, "burial event");
            yield return new WaitForSecondsRealtime(.5f);
            Check(Game3DManager.Instance.GetPosPanel("self").buhuaPosition.childCount == 1, "burial in flower area");
            Capture("burial");
        }
        yield return Until(() => ButtonFor("hu_self") != null, "self-draw action");
        if (!kawuxing) Check(flavorActions >= (fourSeas ? 2 : 1), "rule-specific actions received");
        var hand = TableMirror.Current.SelfHandTiles.ToList();
        Check(hand.Count == 14, "live hand with separate draw");
        hand.RemoveAt(hand.Count - 1);
        var melds = new List<string>();
        var waiting = RuleRegistry.Current.Tingpai(new TingpaiQuery { SubRule = Variant, Hand = hand, Melds = melds });
        int tile = kawuxing ? 25 : fourSeas ? 45 : 41;
        Check(waiting.Contains(tile), "C# wait calculation");
        TipsBlock.Instance.ShowTipsBlock(hand, melds);
        TipsBlock.Instance.OnPointerEnter(null);
        string expectedSelfDraw = kawuxing ? threePlayer ? "4点" : "6点" : fourSeas ? "自摸570点" : "自摸12点";
        yield return Until(() => TipsContainer.Instance.GetComponentsInChildren<TipsFanCount>()
            .SelectMany(cell => cell.GetComponentsInChildren<TMP_Text>()).Any(label => label.text == expectedSelfDraw), "live wait points");
        Capture("hint");
        TipsContainer.Instance.HideTips();
        GameStateNetworkManager.Instance.SendAction("hu_self", tile);
        yield return Until(() => settled && EndResultPanel.Instance.gameObject.activeInHierarchy, "live settlement");
        yield return new WaitForSecondsRealtime(.7f);
        Capture("settlement");
        if (kawuxing) {
            string path = Path.Combine(folder, "replay.json");
            yield return Until(() => File.Exists(path), "server replay archive");
            archive = JObject.Parse(File.ReadAllText(path));
        } else {
            yield return Until(() => archive != null, "server replay archive");
        }
        NormalGameStateManager.Instance.ResetForExit();
        Check(RecordPanel.OpenRecord(archive["detail"].ToObject<RecordDetail>(), true), "replay opened");
        yield return new WaitForSecondsRealtime(.7f);
        var replay = GameRecordManager.Instance;
        replay.GotoSelectRound(1, false);
        replay.GotoAction((int)archive["last_node"]);
        yield return new WaitForSecondsRealtime(1f);
        Check(RuleRegistry.CurrentSubRule == Variant && replay.currentRoundIndex == 1, "replay sought to completed hand");
        var scores = (Dictionary<int, int>)typeof(GameRecordManager).GetField("userIdToScore", Private).GetValue(replay);
        Check(scores[10000101] == (kawuxing ? threePlayer ? 4 : 6 : fourSeas ? 1570 : 12), "replay final score includes starting balance");
        Capture("replay");
        socket.OnMessage -= Receive;
    }
}
#endif
