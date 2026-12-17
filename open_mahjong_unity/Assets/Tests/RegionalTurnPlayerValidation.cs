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
    private int flavorActions, starts;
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
        if (type == $"gamestate/{Family}/game_start") starts++;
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

    private static void CheckPose(Transform model, Vector3 surface, Vector3 normal, float elapsed) {
        var body = model.GetComponentInChildren<MeshFilter>();
        if ((elapsed < .15f && Mathf.Abs(Vector3.Dot(model.forward, normal)) > .01f) ||
            (elapsed > 1.15f && Vector3.Dot(model.forward, normal) < .99f) ||
            TileSurfacePlacement.MinimumProjection(body.sharedMesh.bounds, body.transform.localToWorldMatrix, normal)
                <= Vector3.Dot(surface, normal))
            throw new InvalidOperationException("Unexpected exchange pose or table intersection");
    }

    private IEnumerator SelectHandTarget(string action, int tile) {
        yield return null;
        var normalButton = (RectTransform)ButtonFor(action).transform;
        Vector2 ButtonSize(RectTransform rect) => Vector2.Scale(rect.rect.size, rect.lossyScale);
        var prefab = (ActionButton)typeof(GameCanvas).GetField("ActionButtonPrefab", Private).GetValue(GameCanvas.Instance);
        var expectedSize = Vector2.Scale(((RectTransform)prefab.transform).rect.size, GameCanvas.Instance.ActionButtonHost.lossyScale);
        normalButton.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
        var canvas = GameCanvas.Instance;
        Check(RiichiCutSelectionController.Instance.IsChoosingHandTarget, action + " hand selection");
        var selection = RiichiCutSelectionController.Instance;
        var prompt = canvas.HandCardsContainer.parent.Find("HandSelectionPrompt");
        Check(prompt && prompt.gameObject.activeInHierarchy &&
            prompt.GetComponentInChildren<TMP_Text>().text == $"请选择需要{ActionWords.LabelOf(action)}的手牌"
            && prompt.GetComponentsInChildren<UnityEngine.UI.Graphic>().All(g => !g.raycastTarget),
            action + " visible nonblocking prompt");
        var cancel = (UnityEngine.UI.Button)typeof(RiichiCutSelectionController).GetField("backButton", Private).GetValue(selection);
        Check(cancel.GetComponentsInChildren<TMP_Text>(true).Any(label => label.text == "返回"), "registered return caption");
        yield return null;
        var actualSize = ButtonSize((RectTransform)cancel.transform);
        Check(Vector2.Distance(actualSize, expectedSize) < .1f, $"return size {actualSize} standard {expectedSize}");
        cancel.onClick.Invoke();
        Check(!prompt.gameObject.activeSelf && !selection.IsActive, action + " cancel hides prompt");
        ButtonFor(action).GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
        yield return null;
        Check(canvas.ActionBlockContenter.childCount == 0, action + " no candidate buttons");
        var cards = canvas.HandCardsContainer.GetComponentsInChildren<TileCard>();
        Check(cards.Length == 14 && cards.Select(card => card.tileId).OrderBy(id => id)
            .SequenceEqual(TableMirror.Current.SelfHandTiles.OrderBy(id => id)), action + " single hand snapshot");
        Check(canvas.GetPinnedDrawTile()?.tileId == 47, action + " dealer draw slot");
        // 等开局理牌结束，再单独验证选牌上浮。
        yield return new WaitForSecondsRealtime(.45f);
        yield return new WaitForEndOfFrame();
        Capture(action);
        // 截图临时更改画布尺寸，待还原后记录基准。
        yield return null;
        yield return null;
        var hover = cards[0].GetComponent<HoverEventTrigger>();
        var atRest = prompt.localPosition;
        hover.SetArmedLift(true);
        yield return null;
        yield return null;
        Check(prompt.GetSiblingIndex() < canvas.HandCardsContainer.GetSiblingIndex() &&
              Vector3.Distance(prompt.localPosition, atRest) < .01f, $"raised tile covers stationary prompt {atRest} -> {prompt.localPosition}");
        Capture(action + "-raised");
        hover.SetArmedLift(false);
        var target = cards.First(card => card.tileId == tile);
        TileCard.TryCommitClick(target, Vector2.zero, true);
        yield return null;
        if (RiichiCutSelectionController.Instance.IsChoosingHandTarget)
            TileCard.TryCommitClick(target, Vector2.zero, true);
        Check(!RiichiCutSelectionController.Instance.IsChoosingHandTarget, action + " submitted");
        Check(!prompt.gameObject.activeSelf, action + " submit hides prompt");
    }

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

    private static void CheckWinAnnouncements() {
        var variants = (Dictionary<string, RuleManifest>)typeof(RuleRegistry)
            .GetField("SubRules", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        int checkedRules = 0;
        foreach (var manifest in RuleRegistry.All.Concat(variants.Values).Distinct()) {
            foreach (string word in new[] { "hu_self", "hu" }) {
                string native = SoundManager.VoiceKeyForRule(word, manifest);
                string display = TableActionVoice.Key(TableActionCatalog.Find(word), manifest.RuleId,
                    word == "hu_self" ? "自摸" : "和", manifest: manifest);
                if (SoundManager.AnnouncementGroup(native) != SoundManager.AnnouncementGroup(display))
                    throw new InvalidOperationException($"{manifest.RuleId} {word}: {native} / {display}");
            }
            checkedRules++;
        }
        Check(checkedRules > 0, $"win announcements matched for {checkedRules} rule manifests");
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
        CheckWinAnnouncements();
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
            yield return SelectHandTarget("four_seas_transfer", 46);
            var table = Game3DManager.Instance;
            yield return Until(() => table.transform.Find("SbrExchangeModels") != null, "public transfer started");
            table.GetDiceTablePlane(out var surface, out var normal);
            var flying = table.transform.Find("SbrExchangeModels");
            Check(flying && flying.childCount >= 2, "public transfer models");
            var started = Time.realtimeSinceStartup;
            bool captured = false;
            while (flying && flying.gameObject.activeInHierarchy) {
                foreach (Transform packet in flying) {
                    var model = packet.GetChild(0);
                    CheckPose(model, surface, normal, Time.realtimeSinceStartup - started);
                }
                if (!captured && Time.realtimeSinceStartup - started > 1.45f) {
                    yield return new WaitForEndOfFrame();
                    var frame = ScreenCapture.CaptureScreenshotAsTexture();
                    File.WriteAllBytes(Path.Combine(folder, "transfer-flight.png"), frame.EncodeToPNG());
                    Destroy(frame);
                    captured = true;
                }
                yield return null;
            }
            Check(captured && Mathf.Abs(Time.realtimeSinceStartup - started - 2.75f) < .25f,
                "transfer standing then face down above table for 2.75s");
            yield return Until(() => flavorActions >= 1 && ButtonFor("four_seas_bury") != null, "public transfer and bury action");
            foreach (var voice in new[] { 1, 2 }) {
                var clip = SoundManager.Instance.AnnouncementClip("self", "four_seas_bury", voice);
                Check(clip && clip.length > .3f, "burial voice " + voice);
            }
            var extra = (Transform)typeof(GameCanvas).GetField("ExtraActionButton", Private).GetValue(GameCanvas.Instance);
            Check(ButtonFor("four_seas_bury").transform == extra, "bury uses the quiet supplement slot");
            yield return SelectHandTarget("four_seas_bury", 47);
            yield return Until(() => flavorActions >= 2, "burial event");
            yield return new WaitForSecondsRealtime(.5f);
            Check(Game3DManager.Instance.GetPosPanel("self").buhuaPosition.childCount == 1, "burial in flower area");
            var calls = (Dictionary<string, double>)typeof(SoundManager).GetField("seatVoiceEnds", Private).GetValue(SoundManager.Instance);
            Check(calls.ContainsKey("self/four_seas_bury"), "burial voice played");
            var buried = Game3DManager.Instance.GetPosPanel("self").buhuaPosition.GetChild(0).GetComponent<Tile3D>();
            Check(buried.CanPeekOnHover && buried.GetTileId() == 47, "own burial private face");
            var peek = ConcealedTile3DPeekController.Instance;
            var camera = (Camera)typeof(ConcealedTile3DPeekController).GetField("raycastCamera", Private).GetValue(peek);
            var flipped = typeof(Tile3D).GetField("isPeekFaceUp", Private);
            peek.ProbePointer(camera.WorldToScreenPoint(buried.GetComponentInChildren<BoxCollider>().bounds.center));
            Check((bool)flipped.GetValue(buried), "pointer reveals own burial");
            Capture("burial-peek");
            peek.ProbePointer(Vector3.zero);
            Check(!(bool)flipped.GetValue(buried), "pointer exit hides burial");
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
        string expectedSelfDraw = kawuxing ? threePlayer ? "4点" : "6点" : fourSeas ? "自摸570点" : "自摸15点";
        yield return Until(() => TipsContainer.Instance.GetComponentsInChildren<TipsFanCount>()
            .SelectMany(cell => cell.GetComponentsInChildren<TMP_Text>()).Any(label => label.text == expectedSelfDraw), "live wait points");
        Capture("hint");
        TipsContainer.Instance.HideTips();
        GameStateNetworkManager.Instance.SendAction("hu_self", tile);
        yield return Until(() => settled && EndResultPanel.Instance.gameObject.activeInHierarchy, "live settlement");
        yield return new WaitForSecondsRealtime(.7f);
        if (fourSeas) {
            var voices = (Dictionary<string, double>)typeof(SoundManager).GetField("seatVoiceEnds", Private).GetValue(SoundManager.Instance);
            Check(voices.ContainsKey("self/zimo") && !voices.ContainsKey("self/hu"), "self draw uses zimo alone");
        }
        Capture("settlement");
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "--verify-next-hand") >= 0) {
            var button = (UnityEngine.UI.Button)typeof(EndResultPanel).GetField("EndButton", Private).GetValue(EndResultPanel.Instance);
            yield return Until(() => button.interactable, "settlement confirmation available");
            int previous = starts;
            float clicked = Time.realtimeSinceStartup;
            button.onClick.Invoke();
            yield return Until(() => starts > previous, "next hand received");
            float elapsed = Time.realtimeSinceStartup - clicked;
            Check(elapsed < 2f, $"confirmation to next hand in {elapsed:F3}s");
            socket.OnMessage -= Receive;
            yield break;
        }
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
        Check(scores[10000101] == (kawuxing ? threePlayer ? 4 : 6 : fourSeas ? 1570 : 15), "replay final score includes starting balance");
        Capture("replay");
        socket.OnMessage -= Receive;
    }
}
#endif
