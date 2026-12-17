#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public sealed class NanchangStandardPlayerValidation : MonoBehaviour {
    static string folder;
    static bool verifyJingdiao;
    static string tacticalScenario;
    static bool verifyMil;
    static bool verifyNew, verifyJingOptions;
    static string ExpectedSubRule => verifyNew ? NanchangGameState.NewSubRule
        : verifyMil ? NanchangGameState.SubRule : NanchangGameState.StandardSubRule;
    int tacticalTick = -1;
    Response opening;
    bool roomCreated;
    bool settled;
    NativeWebSocket.WebSocket socket;
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Launch() {
        if (folder != null)
            new GameObject("Nanchang standard validation").AddComponent<NanchangStandardPlayerValidation>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void LocalServices() {
        var args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "--verify-nanchang-standard");
        if (index < 0) return;
        folder = Path.GetFullPath(args[index+1]);
        verifyJingdiao = Array.IndexOf(args, "--verify-jingdiao") >= 0;
        verifyMil = Array.IndexOf(args, "--verify-mil") >= 0;
        verifyNew = Array.IndexOf(args, "--verify-new-nanchang") >= 0;
        verifyJingOptions = Array.IndexOf(args, "--verify-jing-options") >= 0;
        int tactical = Array.IndexOf(args, "--verify-tactical");
        if (tactical >= 0) tacticalScenario = args[tactical + 1];
        var endpoint = new Uri(File.ReadAllText(Path.Combine(folder, "endpoint.txt")).Trim());
        if (!endpoint.IsLoopback || endpoint.Scheme != "ws")
            throw new InvalidOperationException("Nanchang player validation requires a loopback WebSocket");
        ConfigManager.SetLocalServices(true);
        ConfigManager.gameUrl = endpoint.AbsoluteUri;
        ConfigManager.BuildForSteam = false;
    }

    void Received(byte[] bytes) {
        var packet = JObject.Parse(Encoding.UTF8.GetString(bytes));
        switch ((string)packet["type"]) {
            case "room/create_room_done": roomCreated = (bool)packet["success"]; break;
            case "gamestate/nanchang/game_start": opening = packet.ToObject<Response>(); break;
            case "gamestate/nanchang/show_result": settled = true; break;
        }
        if (packet["ask_other_action_info"] is JObject ask && (bool?)ask["is_tactical_recheck"] == true
            && (ask["action_list"] as JArray)?.Values<string>().Contains("hu") == true)
            tacticalTick = (int)ask["action_tick"];
    }

    void Capture(string name) {
        var shot = PlayerTableSnapshot.Capture();
        try {
            Check(shot.GetPixels32().Select(p => (p.r << 16) | (p.g << 8) | p.b).Distinct().Take(32).Count() == 32,
                name + " rendered pixels");
            File.WriteAllBytes(Path.Combine(folder, name + ".png"), shot.EncodeToPNG());
        } finally { Destroy(shot); }
    }

    IEnumerator Start() {
        var run = Exercise();
        while (true) {
            bool more;
            try { more = run.MoveNext(); }
            catch (Exception e) {
                File.WriteAllText(Path.Combine(folder,"player-failure.txt"),e.ToString());
                Application.Quit(2);
                yield break;
            }
            if (!more) break;
            yield return run.Current;
        }
        File.WriteAllText(Path.Combine(folder,"player-pass.txt"),"MainScene room, table, hints, settlement and replay");
        Application.Quit();
    }
    static void Check(bool condition, string label) {
        if (!condition) throw new InvalidOperationException(label);
        Debug.Log("Nanchang standard verified " + label);
    }
    IEnumerator Exercise() {
        Application.runInBackground = true;
        float deadline = Time.realtimeSinceStartup + 30;
        while (!NetworkManager.Instance.IsWebSocketOpen && Time.realtimeSinceStartup < deadline) yield return null;
        Check(NetworkManager.Instance.IsWebSocketOpen, "loopback connected");
        socket = NetworkManager.Instance.GetWebSocket();
        socket.OnMessage += Received;
        UserDataManager.Instance.SetUserInfo("南昌验证", "qa-only", 10000101, false);
        WindowsManager.Instance.SwitchWindow("menu");
        yield return null;
        Check(SceneManager.GetActiveScene().name=="MainScene","MainScene");
        var panel = FindObjectsByType<CreatePanel>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .First(p=>!p.name.Contains("Venue"));
        panel.gameObject.SetActive(true);
        var type=typeof(CreatePanel);
        type.GetMethod("EnsureInitialized",Private).Invoke(panel,null);
        T Field<T>(string name) => (T)type.GetField(name,Private).GetValue(panel);
        var rules=Field<TMP_Dropdown>("chooseRule");
        int ri=rules.options.FindIndex(o=>o.text=="南昌麻将");
        Check(ri>=0,"room family");
        rules.SetValueWithoutNotify(ri);
        type.GetMethod("OnRuleDropdownChanged",Private).Invoke(panel,new object[]{ri});
        var subs=Field<TMP_Dropdown>("SubRuleDropdown");
        int si=subs.options.FindIndex(o=>o.text==(verifyNew ? "南昌麻将（新建）" : verifyMil ? "MIL 2026（单打）" : "南昌麻将（标准）"));
        Check(si>=0,"room subrule menu");
        subs.value=si;
        Field<TMP_InputField>("roomNameInput").text="南昌规则验证";
        var description = verifyNew ? NanchangRuleBootstrap.NewDescription : verifyMil ? NanchangRuleBootstrap.Description : NanchangRuleBootstrap.StandardDescription;
        Check(Field<TMP_Text>("SubRuleDescriptionText").text == description, "room description");
        var upper = Field<Toggle>("NanchangUpperLowerJingToggle");
        var buried = Field<Toggle>("NanchangBuriedMineToggle");
        var sameSong = Field<Toggle>("NanchangSameSongToggle");
        Check(upper.gameObject.activeSelf == !verifyNew && buried.gameObject.activeSelf == !verifyNew && sameSong.gameObject.activeSelf == !verifyNew, "jing options only for variants with jing");
        if (verifyJingOptions) {
            buried.isOn = true;
            sameSong.isOn = true;
            Check(upper.isOn, "buried mine enables upper and lower jing");
        }
        var request=panel.BuildRoomRequest();
        Check(request.IsValid,"room form");
        type.GetMethod("CreateRoom",Private).Invoke(panel,null);
        deadline = Time.realtimeSinceStartup + 20;
        while (!roomCreated && Time.realtimeSinceStartup < deadline) yield return null;
        Check(roomCreated, "server created standard room from form");
        panel.gameObject.SetActive(false);
        File.WriteAllText(Path.Combine(folder,"client-checks.json"),NanchangClientValidation.Run());
        _ = socket.SendText(new JObject { ["type"]="qa/start", ["jingdiao"]=verifyJingdiao, ["tactical"]=tacticalScenario }.ToString());
        deadline = Time.realtimeSinceStartup + 25;
        while (opening == null && Time.realtimeSinceStartup < deadline) yield return null;
        Check(opening != null, "game start received");
        yield return new WaitForSecondsRealtime(1.5f);
        Check(RuleRegistry.CurrentSubRule == ExpectedSubRule, "live subrule");
        Check(NanchangGameState.Active.Info.indicator == (verifyNew ? (int?)null : 45), "table indicator");
        if (verifyJingOptions)
            Check(NanchangGameState.Active.Info.buried_mine && NanchangGameState.Active.Info.same_song
                && !NanchangGameState.Active.Info.lower_indicator.HasValue, "buried indicator is hidden during play");
        var info = opening.game_info;
        var hand = info.self_hand_tiles;
        Check(hand.Length == 13, "concealed opening hand");
        var scenario = tacticalScenario != null ? ReviseClaim() : verifyJingdiao ? DeclareJingdiao() : CheckOpeningWait(info, hand);
        while (scenario.MoveNext()) yield return scenario.Current;
        if (tacticalScenario == null) {
            deadline = Time.realtimeSinceStartup + 25;
            while (!NormalGameStateManager.Instance.allowActionList.Contains("hu_self") &&
                   Time.realtimeSinceStartup < deadline) yield return null;
            Check(NormalGameStateManager.Instance.allowActionList.Contains("hu_self"), "offered self-draw");
            if (verifyJingdiao) {
                Check(NanchangGameState.Active.Info.declared_jingdiao[1], "generic declaration accepted");
                yield return new WaitForSecondsRealtime(.5f);
                var back = typeof(TileCard).GetField("handFaceDown",Private);
                var covered = GameCanvas.Instance.HandCardsContainer.GetComponentsInChildren<TileCard>()
                    .Where(c => (bool)back.GetValue(c)).ToArray();
                Check(covered.Length == 1 && !covered[0].currentGetTile
                      && covered[0].tileId == NanchangGameState.Active.Info.self_reserved_jing,
                      "one original jing face down beside the separate draw");
                Capture("declared");
            }
            yield return new WaitForSecondsRealtime(.25f);
            ClickTableButton(GameCanvas.Instance.GetComponentsInChildren<ActionButton>()
                .First(b => b.actionTypeList.Contains("hu_self")));
        }
        deadline = Time.realtimeSinceStartup + 30;
        while ((!settled || !EndResultPanel.Instance.gameObject.activeInHierarchy) &&
               Time.realtimeSinceStartup < deadline) yield return null;
        Check(settled && EndResultPanel.Instance.gameObject.activeInHierarchy, "settlement panel");
        yield return new WaitForSecondsRealtime(1);
        Capture("settlement");
        var fixture = JObject.Parse(File.ReadAllText(Path.Combine(folder, "replay.json")));
        NormalGameStateManager.Instance.ResetForExit();
        var detail=fixture["replay"].ToObject<RecordDetail>();
        Check(RecordPanel.OpenRecord(detail,true),"open archived replay");
        yield return new WaitForSecondsRealtime(1);
        var manager=GameRecordManager.Instance;
        manager.GotoSelectRound(1,false);
        if (tacticalScenario != null) {
            manager.GotoAction((int)fixture["decision_node"]);
            yield return null;
            var seats = (System.Collections.Generic.List<GameRecordManager.RecordPlayer>)
                typeof(GameRecordManager).GetField("recordPlayerList",Private).GetValue(manager);
            Check(seats.All(p => p.combinationTiles.Count == 0)
                  && seats.Single(p => p.playerIndex == 0).discardTiles.Last() == 13,
                  "replay keeps the original discard while the claim is pending");
            Check(manager.NanchangRecordInfo.declared_jingdiao[1] == (tacticalScenario == "jing"),
                  "replay declaration at the decision");
            Capture("replay-claim");
        }
        manager.GotoAction((int)fixture["last_node"]);
        yield return new WaitForSecondsRealtime(1);
        Check(manager.NanchangRecordInfo?.ledger!=null,"replay settlement");
        Check(RuleRegistry.CurrentSubRule==ExpectedSubRule,"replay profile");
        if (verifyNew)
            Check(manager.NanchangRecordInfo.new_rule && (string)manager.NanchangRecordInfo.ledger["score"]["score_unit"] == "子", "new variant replays child points with no jing");
        if (verifyJingOptions)
            Check(manager.NanchangRecordInfo.lower_indicator.HasValue
                && ((JArray)manager.NanchangRecordInfo.ledger["jing"]["groups"]).Any(group=>(string)group["name"]=="下精"), "buried indicator and its ledger appear at settlement in replay");
        if (verifyJingdiao)
            Check(manager.NanchangRecordInfo.declared_jingdiao[1] &&
                  (int)manager.NanchangRecordInfo.ledger["score"]["points"] == 47, "replay keeps declaration and highest win points");
        if (tacticalScenario != null) {
            int winner = tacticalScenario == "chow" ? 1 : 2;
            Check((int)manager.NanchangRecordInfo.ledger["winner"] == winner, "replay tactical winner");
            Check(manager.NanchangRecordInfo.declared_jingdiao[1] == (tacticalScenario == "jing"),
                  "replay declaration status");
        }
        Capture("replay");
        socket.OnMessage -= Received;
        _ = socket.SendText("{\"type\":\"qa/done\"}");
        yield return new WaitForSecondsRealtime(0.5f);
    }

    IEnumerator ReviseClaim() {
        _ = socket.SendText("{\"type\":\"qa/draw\"}");
        string first = tacticalScenario == "chow" ? "chi_left" : "pass";
        ActionButton Visible(string action) => GameCanvas.Instance.GetComponentsInChildren<ActionButton>()
            .FirstOrDefault(b => b.isActiveAndEnabled && b.actionTypeList.Contains(action));
        float deadline = Time.realtimeSinceStartup + 20;
        while (Visible(first) == null && Time.realtimeSinceStartup < deadline) yield return null;
        Check(Visible(first) != null && Visible("hu") != null, "original discard offers win and " + first);
        yield return new WaitForSecondsRealtime(.45f);
        Capture("first-claim");
        ClickTableButton(Visible(first));
        deadline = Time.realtimeSinceStartup + 15;
        bool RevisedWinVisible() => tacticalTick >= 0 && NormalGameStateManager.Instance.LastAskActionTick == tacticalTick
            && Visible("hu") != null && Visible("chi_left") == null;
        while (!RevisedWinVisible() && Time.realtimeSinceStartup < deadline) yield return null;
        Check(RevisedWinVisible(), "second offer to win the same discard");
        yield return new WaitForSecondsRealtime(.45f);
        Capture("recheck");
        ClickTableButton(Visible("hu"));
    }

    static void ClickTableButton(ActionButton action) {
        Canvas.ForceUpdateCanvases();
        var button = action.GetComponent<UnityEngine.UI.Button>();
        var rect = (RectTransform)button.transform;
        var canvas = rect.GetComponentInParent<Canvas>().rootCanvas;
        var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var pointer = new PointerEventData(EventSystem.current) {
            position = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center)),
            button = PointerEventData.InputButton.Left
        };
        var hits = new System.Collections.Generic.List<RaycastResult>();
        EventSystem.current.RaycastAll(pointer, hits);
        var target = hits.Count == 0 ? null : ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject);
        Check(button.IsInteractable() && target == button.gameObject,
              "pointer can reach " + string.Join("/", action.actionTypeList));
        ExecuteEvents.Execute(target,pointer,ExecuteEvents.pointerClickHandler);
    }

    IEnumerator DeclareJingdiao() {
        _ = socket.SendText("{\"type\":\"qa/draw\"}");
        float deadline = Time.realtimeSinceStartup + 20;
        ActionButton[] buttons;
        do {
            buttons = GameCanvas.Instance.GetComponentsInChildren<ActionButton>()
                .Where(button => button.actionTypeList.Any(action => action.StartsWith("nc_jingdiao"))).ToArray();
            if (buttons.Length > 0) break;
            yield return null;
        } while (Time.realtimeSinceStartup < deadline);
        var selected = buttons.Single();
        Check(selected.TextObject.text == "精吊" && selected.actionTypeList.SequenceEqual(new[] { "nc_jingdiao" }),
              "one shared jingdiao button");
        yield return new WaitForSecondsRealtime(.5f);
        Capture("jingdiao");
        ClickTableButton(selected);
    }

    IEnumerator CheckOpeningWait(GameInfo info, int[] hand) {
        NanchangWait row;
        float deadline = Time.realtimeSinceStartup + 20;
        do {
            row = NanchangGameState.LookupWaits(info.nanchang_hints, hand).FirstOrDefault(w => w.tile == 41);
            if (row != null) break;
            yield return null;
        } while (Time.realtimeSinceStartup < deadline);
        Check(row?.self_draw_points == (verifyNew ? 32 : 8) && NanchangGameState.DescribeRow(row).Kind == WaitTileHint.KindRon,
              "live opening wait for East and self-draw points");
        Capture("table");
        TipsBlock.Instance.ShowTipsBlock(hand.ToList(), new System.Collections.Generic.List<string>());
        TipsBlock.Instance.OnPointerEnter(null);
        deadline = Time.realtimeSinceStartup + 10;
        bool QuotesReady() {
            var labels = TipsContainer.Instance.GetComponentsInChildren<TipsFanCount>()
                .SelectMany(cell => cell.GetComponentsInChildren<TMP_Text>()).Select(label => label.text).ToArray();
            return labels.Any(label => label.Contains(verifyNew ? "子" : "分")) && !labels.Any(label => label.Contains("…") || label.Contains("..."));
        }
        while (!QuotesReady() && Time.realtimeSinceStartup < deadline) yield return null;
        Check(TipsContainer.Instance.gameObject.activeInHierarchy && QuotesReady(), "hover shows all waiting quotes");
        Capture("hints");
        TipsContainer.Instance.HideTips();
        _ = socket.SendText("{\"type\":\"qa/draw\"}");
    }
}
#endif
