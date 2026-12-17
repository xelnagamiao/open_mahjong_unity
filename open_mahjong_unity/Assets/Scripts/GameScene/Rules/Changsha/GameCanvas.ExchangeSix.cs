using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class GameCanvas {
    private GameObject exchangeSixPanel;
    private TMP_Text exchangeSixStatus;
    private TMP_Text exchangeSixPrivateNotice;
    private ChangshaTableDice exchangeSixDice;
    private int[] exchangeSixDiceFaces;
    private float exchangeSixDiceProgress;
    private RectTransform exchangeSixNoticeShade;
    private TMP_Text exchangeSixNoticeTitle, exchangeSixNoticeText;
    private ChangshaExchangeSixState exchangeSixState;
    private readonly List<TileCard> exchangeSixSelection = new List<TileCard>();
    private Coroutine exchangeSixEventAnim;
    private Coroutine exchangeSixRecordTransfer;
    public bool IsChangshaRecordExchangePlaying => exchangeSixRecordTransfer != null;
    private bool exchangeSixDealDiceShown;
    private bool exchangeSixDealDicePlaying;
    private RectTransform exchangeSixReceiptNotice;
    private int renderedExchangeTick = -1;
    private int exchangeSixAnimatedRound, exchangeSixLiftedRound, exchangeSixSubmittedTick = -1;
    private bool exchangeSixControlsVisible, exchangeSixTableActive;

    public void PlayExchangeSixDealDiceEvent(ChangshaExchangeSixState view) {
        if (view?.public_state == null || exchangeSixDealDiceShown) return;
        exchangeSixDealDiceShown = true;
        exchangeSixDealDicePlaying = true;
        ShowExchangeSixState(view, false);
        if (exchangeSixEventAnim != null) StopCoroutine(exchangeSixEventAnim);
        exchangeSixEventAnim = StartCoroutine(RunDealDiceEvent(view.public_state));
    }

    private IEnumerator RunDealDiceEvent(ChangshaExchangeSixPublic data) {
        yield return PlayChangshaDealDice(data);
        exchangeSixDealDicePlaying = false;
        exchangeSixEventAnim = null;
    }

    public void PlayExchangeSixRollEvent(ChangshaExchangeSixState view) {
        if (view?.public_state == null) return;
        ShowExchangeSixState(view, false);
        if (view.public_state.exchange_round <= exchangeSixAnimatedRound) return;
        exchangeSixAnimatedRound = view.public_state.exchange_round;
        if (exchangeSixEventAnim != null) StopCoroutine(exchangeSixEventAnim);
        exchangeSixEventAnim = StartCoroutine(RunRollEvent(view.public_state, view.private_state?.selected_tiles));
    }

    private IEnumerator RunRollEvent(ChangshaExchangeSixPublic data, int[] outgoing) {
        yield return PlayChangshaTableExchange(data, TableMirror.Current.IndexToPosition, outgoing);
        exchangeSixEventAnim = null;
    }

    public void ApplyExchangeSixCommitEvent(ChangshaExchangeSixState view) {
        if (view?.public_state == null || view.private_state == null) return;
        FinishChangshaTableExchange();
        var hand = view.private_state.hand_tiles ?? new int[0];
        if (hand.Length > 0) {
            ChangeHandCards(view.private_state.has_draw_slot ? "SyncHandCardsWithDrawSlot" : "SyncHandCards", 0, hand, null);
        }
        ShowExchangeSixState(view, true);
        if (!GameSession.Current.IsRealtimeSpectator
            && view.public_state.completed_exchange_rounds > exchangeSixLiftedRound
            && view.private_state.received_tiles?.Length == 6) {
            exchangeSixLiftedRound = view.public_state.completed_exchange_rounds;
            if (exchangeSixLiftedRound == 1) ShowFirstReceipt(view.private_state.received_tiles);
            else ShowTableReceived(view.private_state.received_tiles, 0);
        }
    }

    private Coroutine firstReceipt;
    private readonly List<TileCard> receiptHighlights = new List<TileCard>();

    private void ShowFirstReceipt(int[] tiles) {
        ClearFirstReceipt();
        firstReceipt = StartCoroutine(HighlightFirstReceipt(tiles));
    }

    private IEnumerator HighlightFirstReceipt(int[] tiles) {
        yield return new WaitUntil(() => !IsChangeHandCardProcessing);
        // 服务端按保留牌、换入牌的顺序构建手牌。自动排序和拖拽只改变显示位置。
        var received = handCardsContainer.GetComponentsInChildren<TileCard>()
            .OrderByDescending(card => card.InitialHandIndex).Take(tiles.Length).ToArray();
        if (!received.Select(card => card.tileId).OrderBy(id => id).SequenceEqual(tiles.OrderBy(id => id)))
            received = MatchSbrTiles(tiles).ToArray();
        CancelCompetingHandReflowAnimations("换入六张");
        var ordered = GetMainHandCardsOrdered();
        TileIdOrder.SortHand(ordered, card => card.tileId);
        var draw = GetPinnedDrawTile();
        ApplyHandLayoutPositions(BuildHandLayoutPositions(ordered, draw), ordered, draw);
        foreach (var card in received) {
            card.SetExchangeReceipt(true);
            receiptHighlights.Add(card);
        }
        firstReceipt = null;
    }

    private void ClearFirstReceipt() {
        if (firstReceipt != null) StopCoroutine(firstReceipt);
        firstReceipt = null;
        foreach (var card in receiptHighlights) if (card) card.SetExchangeReceipt(false);
        receiptHighlights.Clear();
    }

    private IEnumerator PlayChangshaTableExchange(ChangshaExchangeSixPublic data, Dictionary<int, string> positions, int[] outgoing) {
        if (data.source_offset < 1 || data.source_offset > 3 || data.dice?.Length != 2 ||
            positions == null || positions.Count != 4 || !CreateExchangeRoot()) yield break;
        exchangeSixTableActive = true;
        int localSeat = positions.First(entry => entry.Value == "self").Key;
        BeginSbrTableHand(outgoing);
        HideChangshaDice();
        SetChangshaNotice("换牌掷骰", "掷骰确定本轮换牌方向");
        bool settled = false;
        void Pose(float roll) {
            if (roll >= 1f && !settled) {
                settled = true;
                SetChangshaNotice("换牌掷骰", ChangshaExchangeDirectionText(data));
            }
            PoseChangshaDice(data.dice, roll);
        }
        yield return AnimateTableExchangeDice(data.dice, SbrDiceSeconds, positions, 6, localSeat, outgoing, Pose);
        HideChangshaDice();
        SetChangshaNotice(null);
        ClearXueliuExchangeCards();
        if (!CreateExchangeRoot()) yield break;
        int[] receivers = System.Array.ConvertAll(SbrSeats, seat => (seat + 4 - data.source_offset) % 4);
        float duration = SbrExchangeSeconds - SbrPacketDownSeconds;
        yield return AnimateTableExchange(positions, SbrSeats, receivers, ChangshaExchangeDirectionText(data),
            duration, duration, localSeat, outgoing, tileCount: 6, cardsFaceDown: true);
    }

    private static string ChangshaExchangeDirectionText(ChangshaExchangeSixPublic data) {
        string source = data.source_offset == 1 ? "下家" : data.source_offset == 3 ? "上家" : "对家";
        return $"合计{data.dice.Sum()}点，本局与{source}交换";
    }

    private void FinishChangshaTableExchange() {
        if (!exchangeSixTableActive) return;
        exchangeSixTableActive = false;
        HideChangshaDice();
        SetChangshaNotice(null);
        ClearXueliuExchangeCards();
        ResetSbrSelection();
    }

    public void PlayChangshaRecordTransfer(Dictionary<int, string> positions, int[] outgoing) {
        if (exchangeSixState?.phase != "exchange_dice" || !isActiveAndEnabled) return;
        StopChangshaRecordTransfer();
        exchangeSixRecordTransfer = StartCoroutine(PlayChangshaRecordTransferAfterHand(positions, outgoing));
    }

    private IEnumerator PlayChangshaRecordTransferAfterHand(Dictionary<int, string> positions, int[] outgoing) {
        yield return null;
        while (IsChangeHandCardProcessing) yield return null;
        exchangeSixPanel.SetActive(false);
        yield return PlayChangshaTableExchange(exchangeSixState.public_state, positions, outgoing);
        exchangeSixRecordTransfer = null;
    }

    public void PlayChangshaRecordDealDice() {
        if (exchangeSixState?.phase != "deal_dice" || !isActiveAndEnabled) return;
        StopChangshaRecordTransfer();
        exchangeSixRecordTransfer = StartCoroutine(PlayChangshaRecordDeal());
    }

    private IEnumerator PlayChangshaRecordDeal() {
        exchangeSixDealDicePlaying = true;
        yield return PlayChangshaDealDice(exchangeSixState.public_state);
        exchangeSixDealDicePlaying = false;
        exchangeSixRecordTransfer = null;
    }

    public void StopChangshaRecordTransfer() {
        if (exchangeSixRecordTransfer != null) {
            StopCoroutine(exchangeSixRecordTransfer);
            exchangeSixRecordTransfer = null;
            exchangeSixDealDicePlaying = false;
            HideChangshaDice();
        }
        FinishChangshaTableExchange();
    }

    private void EnsureExchangeSixPanel() {
        if (exchangeSixPanel != null) return;
        exchangeSixPanel = new GameObject("ChangshaExchangeSix", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter), typeof(CanvasGroup));
        exchangeSixPanel.transform.SetParent(GetRuleHintOverlayRoot(), false);
        var rect = exchangeSixPanel.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, .82f);
        rect.pivot = new Vector2(.5f, 1);
        rect.sizeDelta = new Vector2(700, 0);
        var panelGroup = exchangeSixPanel.GetComponent<CanvasGroup>();
        panelGroup.blocksRaycasts = false;
        panelGroup.interactable = false;
        var panelImage = exchangeSixPanel.GetComponent<Image>();
        panelImage.color = new Color(.96f, .97f, .98f, .96f);
        panelImage.raycastTarget = false;
        var layout = exchangeSixPanel.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(16, 16, 12, 12);
        layout.spacing = 8;
        layout.childForceExpandHeight = false;
        exchangeSixPanel.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        exchangeSixStatus = ExchangeSixLabel("Status", exchangeSixPanel.transform);
        exchangeSixStatus.raycastTarget = false;
        exchangeSixStatus.gameObject.AddComponent<LayoutElement>().preferredHeight = 76;
    }

    private void SetChangshaNotice(string title, string detail = null) {
        if (title == null) {
            if (exchangeSixReceiptNotice) exchangeSixReceiptNotice.gameObject.SetActive(false);
            return;
        }
        if (!exchangeSixReceiptNotice) {
            exchangeSixReceiptNotice = SbrNode(GetRuleHintOverlayRoot(), "ChangshaTableNotice", new Vector2(747, 420));
            exchangeSixNoticeShade = SbrGraphic(exchangeSixReceiptNotice, "Shade", Vector2.zero, Vector2.zero,
                SbrExchangeGraphic.Shape.Shade).rectTransform;
            exchangeSixNoticeTitle = SbrLabel(exchangeSixReceiptNotice, "Title", "", new Vector2(278, 27),
                new Vector2(0, 10), 18, new Color(1f, .84f, .29f), FontStyles.Normal, TableHudTypography.Emphasis);
            exchangeSixNoticeText = SbrLabel(exchangeSixReceiptNotice, "Prompt", "", new Vector2(278, 26),
                Vector2.zero, 15, Color.white);
        }
        exchangeSixReceiptNotice.gameObject.SetActive(true);
        if (exchangeSixNoticeTitle.text != title) TableText.Set(exchangeSixNoticeTitle, title);
        exchangeSixNoticeTitle.rectTransform.anchoredPosition = detail == null ? Vector2.zero : new Vector2(0, 10);
        exchangeSixNoticeText.gameObject.SetActive(detail != null);
        if (detail != null && exchangeSixNoticeText.text != detail) TableText.Set(exchangeSixNoticeText, detail);
        exchangeSixNoticeText.rectTransform.anchoredPosition = new Vector2(0, -13);
        exchangeSixNoticeShade.sizeDelta = new Vector2(290, detail == null ? 39 : 56);
        PlaceSbrReference(exchangeSixReceiptNotice, (RectTransform)transform);
    }

    private void PoseChangshaDice(int[] faces, float progress) {
        if (!ChangshaTableDice.HasFaces(faces) || !exchangeSixReceiptNotice) return;
        if (!exchangeSixDice) exchangeSixDice = ChangshaTableDice.Create(exchangeSixReceiptNotice);
        exchangeSixDiceFaces = faces;
        exchangeSixDiceProgress = progress;
        if (exchangeSixDice) exchangeSixDice.Pose(exchangeSixReceiptNotice, faces, progress);
    }

    private void HideChangshaDice() {
        if (!exchangeSixDice) return;
        exchangeSixDice.gameObject.SetActive(false);
        Destroy(exchangeSixDice.gameObject);
        exchangeSixDice = null;
        exchangeSixDiceFaces = null;
    }

    private void ShowDealDiceResult(ChangshaExchangeSixPublic data) {
        var seats = GameRecordManager.Instance != null && GameRecordManager.Instance.gameObject.activeSelf
            ? GameRecordManager.Instance.indexToPosition : TableMirror.Current.IndexToPosition;
        string seat = null;
        if (data.small_hu_forbidden_seat.HasValue) seats?.TryGetValue(data.small_hu_forbidden_seat.Value, out seat);
        string who = seat == "self" ? "本家" : seat == "top" ? "对家" : seat == "left" ? "上家" : seat == "right" ? "下家" : null;
        string result = ChangshaTableDice.HasFaces(data.deal_dice) ? $"合计{data.deal_dice.Sum()}点" : "开局掷骰";
        if (who != null) result += $"，{who}本局禁小胡";
        SetChangshaNotice(result);
        PoseChangshaDice(data.deal_dice, 1f);
    }

    private IEnumerator PlayChangshaDealDice(ChangshaExchangeSixPublic data) {
        if (!ChangshaTableDice.HasFaces(data.deal_dice)) yield break;
        SetChangshaNotice("开局掷骰", "掷骰确定本局禁小胡座位");
        float elapsed = 0f;
        while (elapsed < SbrDiceRollSeconds) {
            PoseChangshaDice(data.deal_dice, elapsed / SbrDiceRollSeconds);
            yield return null;
            elapsed += Time.unscaledDeltaTime;
        }
        exchangeSixDealDicePlaying = false;
        ShowDealDiceResult(data);
        ShowExchangeSixDeclarations(data, GameRecordManager.Instance != null && GameRecordManager.Instance.gameObject.activeSelf
            ? GameRecordManager.Instance.indexToPosition : TableMirror.Current.IndexToPosition);
        yield return new WaitForSecondsRealtime(1f);
        HideChangshaDice();
        SetChangshaNotice(null);
    }

    private void OnExchangeSixHostDisabled() {
        if (exchangeSixState != null) HideExchangeSixState();
    }

    private void OnExchangeSixLateTick() {
        if (exchangeSixReceiptNotice && exchangeSixReceiptNotice.gameObject.activeSelf) {
            PlaceSbrReference(exchangeSixReceiptNotice, (RectTransform)transform);
            if (exchangeSixDice) exchangeSixDice.Pose(exchangeSixReceiptNotice, exchangeSixDiceFaces, exchangeSixDiceProgress);
        }
        if (exchangeSixPrivateNotice != null && exchangeSixPrivateNotice.gameObject.activeSelf) {
            var handBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(transform, handCardsContainer);
            var canvasBounds = ((RectTransform)transform).rect;
            exchangeSixPrivateNotice.rectTransform.anchoredPosition = new Vector2(handBounds.center.x - canvasBounds.center.x, handBounds.max.y - canvasBounds.yMin + 106);
        }
        if (exchangeSixPanel == null || !exchangeSixPanel.activeSelf || exchangeSixState == null) return;
        if (exchangeSixState.phase != "exchange"
            && exchangeSixState.phase != "exchange_start_choice" && exchangeSixState.phase != "exchange_repeat_choice"
            && exchangeSixState.phase != "exchange_decision" && exchangeSixState.public_state.pending_kong == null
            && exchangeSixState.phase != "claims" && exchangeSixState.phase != "claims_recheck") return;
        // 以实际手牌上沿定位，选中牌抬起及窗口缩放后仍留出间距。
        var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(transform, handCardsContainer);
        var canvasRect = ((RectTransform)transform).rect;
        var rect = (RectTransform)exchangeSixPanel.transform;
        float top = bounds.max.y;
        if (exchangeSixState.public_state.pending_kong != null || exchangeSixState.phase == "claims"
            || exchangeSixState.phase == "claims_recheck") {
            if (ActionButtonHost != null && ActionButtonHost.gameObject.activeInHierarchy)
                top = Mathf.Max(top, RectTransformUtility.CalculateRelativeRectTransformBounds(transform, ActionButtonHost).max.y);
            if (ActionBlockContenter != null && ActionBlockContenter.gameObject.activeInHierarchy && ActionBlockContenter.childCount > 0)
                top = Mathf.Max(top, RectTransformUtility.CalculateRelativeRectTransformBounds(transform, ActionBlockContenter).max.y);
            if (exchangeSixPrivateNotice != null && exchangeSixPrivateNotice.gameObject.activeInHierarchy)
                top = Mathf.Max(top, RectTransformUtility.CalculateRelativeRectTransformBounds(transform, exchangeSixPrivateNotice.transform).max.y);
        }
        rect.anchoredPosition = new Vector2(bounds.center.x - canvasRect.center.x, top - canvasRect.yMin + 14);
    }

    private TMP_Text ExchangeSixLabel(string name, Transform parent) {
        var template = GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(text => text.font != null);
        var label = DynamicTextRow.SingleLabel(parent, name);
        if (template != null) label.font = template.font;
        label.fontSize = 24;
        label.color = Color.black;
        label.textWrappingMode = TextWrappingModes.Normal;
        return label;
    }

    private static void ExchangeSixButton(Button button, string action, string caption, UnityEngine.Events.UnityAction clicked) {
        button.gameObject.SetActive(clicked != null);
        if (clicked == null) return;
        SetDingqueButtonLabel(button, caption, action);
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(clicked);
    }

    private void ShowChangshaExchangeControls(bool selecting, bool readOnly) {
        exchangeSixControlsVisible = true;
        var snapshot = exchangeSixState;
        var actions = snapshot.private_state.action_list ?? System.Array.Empty<string>();
        bool waiting = exchangeSixSubmittedTick == snapshot.action_tick || actions.Length == 0 || readOnly;
        bool repeat = snapshot.phase == "exchange_repeat_choice";
        if (!selecting && waiting && !readOnly) {
            ClearChangshaExchangeControls();
            HideDingqueSelection();
            StopTimeRunning();
            return;
        }
        string prompt = selecting ? $"第{snapshot.public_state.exchange_round}轮 · 请选择六张手牌交换"
            : repeat ? "是否再换一轮？" : "首轮换六张，任意一人可选择不换";
        bool threeSuits = exchangeSixSelection.Select(card => card.tileId / 10).Distinct().Count() == 3;
        string detail = readOnly ? "" : selecting ? waiting ? "等待其他玩家…" : threeSuits
            ? $"已选 {exchangeSixSelection.Count}/6 张 · 三门判相公" : $"已选 {exchangeSixSelection.Count}/6 张 · 最多两门"
            : repeat ? "两秒内最先提交生效，超时不再换牌" : "两秒内无人选择则开始换牌";
        SetTableExchangeHud(prompt, detail, promptY: -36f);
        SetDingqueTip(string.Empty);
        if (dingqueCountdownText) dingqueCountdownText.text = string.Empty;
        bool submit = !waiting && selecting && exchangeSixSelection.Count == 6;
        bool again = !waiting && actions.Contains("changsha_exchange_again");
        bool pass = !waiting && actions.Contains("changsha_no_exchange");
        ExchangeSixButton(dingqueWanButton, selecting ? "changsha_exchange_six" : "changsha_exchange_again", selecting ? "确认" : "再换一轮", submit ? SubmitExchangeSixSelection
            : again ? () => SendChangshaExchangeChoice("changsha_exchange_again") : (UnityEngine.Events.UnityAction)null);
        ExchangeSixButton(dingqueBingButton, "changsha_no_exchange", repeat ? "不换了" : "不换", pass
            ? () => SendChangshaExchangeChoice("changsha_no_exchange") : (UnityEngine.Events.UnityAction)null);
        dingqueTiaoButton.gameObject.SetActive(false);
        dingqueSelectionPanel.SetActive(submit || again || pass);
        if (waiting) StopTimeRunning();
        if (!selecting) return;
        foreach (TileCard card in handCardsContainer.GetComponentsInChildren<TileCard>()) {
            bool selected = exchangeSixSelection.Contains(card);
            card.SetSelectable(!waiting && (selected || exchangeSixSelection.Count < 6));
            card.GetComponent<HoverEventTrigger>()?.SetSbrLift(true, selected);
        }
    }

    private void SendChangshaExchangeChoice(string action) {
        exchangeSixSubmittedTick = exchangeSixState.action_tick;
        ChangshaExchangeSixInput.Send(action, exchangeSixSubmittedTick);
        ShowChangshaExchangeControls(false, false);
    }

    private void ClearChangshaExchangeControls() {
        if (!exchangeSixControlsVisible) return;
        exchangeSixControlsVisible = false;
        ClearSbrExchangeHud();
        foreach (var card in handCardsContainer.GetComponentsInChildren<TileCard>()) {
            card.GetComponent<HoverEventTrigger>()?.SetSbrLift(false, false);
            card.SetSelectable(true);
        }
    }

    public void ShowExchangeSixState(ChangshaExchangeSixState snapshot, bool handChanged) {
        EnsureExchangeSixPanel();
        bool newWindow = exchangeSixState == null || renderedExchangeTick != snapshot.action_tick;
        renderedExchangeTick = snapshot.action_tick;
        if (snapshot.phase != "exchange_dice") FinishChangshaTableExchange();
        if (snapshot.phase != "exchange_dice" && exchangeSixLiftedRound > 0 && sbrReceive != null) ClearSbrReceived();
        if (newWindow || handChanged) ClearExchangeSixSelection();
        exchangeSixState = snapshot;
        if (snapshot.phase == "exchange_repeat_choice" && snapshot.public_state.exchange_choice == null) {
            if (!GameSession.Current.IsRealtimeSpectator && firstReceipt == null && receiptHighlights.Count == 0
                && snapshot.private_state.received_tiles?.Length == 6)
                ShowFirstReceipt(snapshot.private_state.received_tiles);
        } else if (snapshot.phase != "exchange_dice") ClearFirstReceipt();
        if (snapshot.phase == "exchange" && snapshot.private_state.selected_tiles?.Length == 6
            && exchangeSixSelection.Count == 0) exchangeSixSelection.AddRange(MatchSbrTiles(snapshot.private_state.selected_tiles));
        ShowExchangeSixPrivateNotice(snapshot.private_state.open_hand_pass_hint);
        RefreshHandTileSelectability();
        RenderExchangeSixState();
    }

    private void ShowExchangeSixPrivateNotice(bool visible) {
        // 私人规则提示不放在公开座位标签上，观战和回放都不展示。
        visible = visible && !NormalGameStateManager.Instance.IsRealtimeSpectator
            && !(GameRecordManager.Instance != null && GameRecordManager.Instance.gameObject.activeSelf);
        if (exchangeSixPrivateNotice == null && visible) {
            exchangeSixPrivateNotice = ExchangeSixLabel("ChangshaOpenHandPassNotice", GetRuleHintOverlayRoot());
            exchangeSixPrivateNotice.fontSize = 24;
            exchangeSixPrivateNotice.color = Color.white;
            exchangeSixPrivateNotice.outlineWidth = .2f;
            exchangeSixPrivateNotice.outlineColor = Color.black;
            exchangeSixPrivateNotice.alignment = TextAlignmentOptions.Center;
            exchangeSixPrivateNotice.raycastTarget = false;
            var rect = exchangeSixPrivateNotice.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 0);
            rect.pivot = new Vector2(.5f, 0);
            rect.sizeDelta = new Vector2(940, 72);
        }
        if (exchangeSixPrivateNotice == null) return;
        exchangeSixPrivateNotice.text = "已过胡：听牌不变时，同牌型须升番才能再接炮。\n改变听牌后解除；自摸不受影响。";
        exchangeSixPrivateNotice.gameObject.SetActive(visible);
    }

    internal static string EarlyBirdNames(int[] tiles) =>
        string.Join("   ", tiles.Select(tile => (tile % 10).ToString() + " 万筒条"[tile / 10]));

    private void RenderExchangeSixState() {
        var snapshot = exchangeSixState;
        var data = snapshot.public_state;
        var own = snapshot.private_state;
        bool isRecordPlayback = GameRecordManager.Instance != null && GameRecordManager.Instance.gameObject.activeSelf;
        bool readOnly = NormalGameStateManager.Instance.IsRealtimeSpectator || isRecordPlayback;
        string phase = snapshot.phase;
        if (phase == "deal_dice") {
            if (exchangeSixDealDicePlaying) SetChangshaNotice("开局掷骰", "掷骰确定本局禁小胡座位");
            else if (isRecordPlayback || snapshot.restoring) ShowDealDiceResult(data);
        } else if (phase == "exchange_dice" && data.exchange_round > data.completed_exchange_rounds) {
            if (!exchangeSixTableActive) {
                if ((isRecordPlayback || snapshot.restoring) && ChangshaTableDice.HasFaces(data.dice)) {
                    SetChangshaNotice("换牌掷骰", ChangshaExchangeDirectionText(data));
                    PoseChangshaDice(data.dice, 1f);
                } else {
                    HideChangshaDice();
                    SetChangshaNotice("换牌掷骰", "掷骰确定本轮换牌方向");
                }
            }
        } else {
            HideChangshaDice();
            SetChangshaNotice(null);
        }
        if (data.early_birds?.Length == 3) {
            SetChangshaNotice("提前看鸟", EarlyBirdNames(data.early_birds));
        } else if (phase == "early_bird_choice") {
            SetChangshaNotice("已确认开杠", "选择过或投票未通过，照常开杠");
        }
        bool isChoice = phase == "exchange_start_choice" || phase == "exchange_repeat_choice";
        bool isExchange = phase == "exchange_decision" || isChoice || phase == "exchange";
        bool aboveHand = isExchange;
        var panelRect = (RectTransform)exchangeSixPanel.transform;
        panelRect.anchorMin = panelRect.anchorMax = aboveHand ? new Vector2(.5f, 0) : new Vector2(.5f, .82f);
        panelRect.pivot = new Vector2(.5f, aboveHand ? 0 : 1);
        if (!aboveHand) panelRect.anchoredPosition = Vector2.zero;
        var background = exchangeSixPanel.GetComponent<Image>();
        background.color = isExchange ? Color.clear : new Color(.96f, .97f, .98f, .96f);
        background.raycastTarget = false;
        exchangeSixStatus.color = isExchange ? Color.white : Color.black;
        exchangeSixStatus.outlineWidth = isExchange ? .2f : 0;
        exchangeSixStatus.outlineColor = Color.black;
        exchangeSixStatus.alignment = isExchange ? TextAlignmentOptions.Center : TextAlignmentOptions.TopLeft;
        exchangeSixStatus.fontSize = isExchange ? 30 : 24;
        string title = phase == "exchange_start_choice" ? $"{snapshot.remaining_time}秒内可选不换，任意一人选择后全桌跳过换牌"
            : phase == "exchange_decision" ? "换牌决定"
            : phase == "exchange_repeat_choice" ? $"是否再换一轮？最先提交的选择生效，{snapshot.remaining_time}秒无人选择则不换"
            : phase == "exchange" ? "第" + data.exchange_round + "轮换六张" : phase == "four_joy" ? "四喜" : phase == "declarations" ? "开局声明"
            : phase == "before_draw" ? "摸牌前选择闷杠" : phase == "blind_kong_declared" ? "已声明闷杠，即将开牌"
            : phase == "blind_kong_view" ? "闷杠本家查看摸牌" : phase == "claims_recheck" ? "战术鸣牌：可重新选择优先操作"
            : phase == "claims" ? "胡牌或鸣牌"
            : phase.StartsWith("sea_") || phase == "sea_bottom" ? "海底" : phase.Contains("kong") ? "开杠" : "换六张固定玩法";
        exchangeSixStatus.text = title + (phase == "exchange" ? "\n已选 " + exchangeSixSelection.Count + "/6，最多两种花色；选定后掷骰" : "")
            + (readOnly ? "\n回放" : "");
        if (phase.Contains("kong") && data.kong_dice?.Length == 2)
            exchangeSixStatus.text += $"\n骰子 {data.kong_dice[0]}、{data.kong_dice[1]}，合计 {data.kong_dice.Sum()}";
        var positions = isRecordPlayback
            ? GameRecordManager.Instance.indexToPosition : TableMirror.Current.IndexToPosition;
        if (phase == "exchange_decision" && data.exchange_choice != null) {
            var choice = data.exchange_choice;
            string actor = "超时默认";
            if (choice.seat.HasValue && positions.TryGetValue(choice.seat.Value, out string choicePosition))
                actor = choicePosition == "self" ? "你选择" : choicePosition == "left" ? "左侧玩家选择"
                    : choicePosition == "top" ? "对家选择" : "右侧玩家选择";
            string decision = choice.action == "changsha_exchange_again" ? "再换一轮"
                : choice.action == "changsha_begin_exchange" ? "开始换牌" : choice.round == 0 ? "全桌不换" : "不再换牌";
            exchangeSixStatus.text += "\n" + actor + "：" + decision;
        }
        ShowExchangeSixDeclarations(data, positions);
        if (phase == "exchange" && exchangeSixSelection.Select(card => card.tileId / 10).Distinct().Count() == 3)
            exchangeSixStatus.text = title + "\n三门：提交后判相公，本局不能胡\n已选 " + exchangeSixSelection.Count + "/6";
        if (phase == "exchange" && own.selected_tiles != null && own.selected_tiles.Length == 6)
            exchangeSixStatus.text = title + "\n已提交六张，等待其他玩家";
        exchangeSixStatus.GetComponent<LayoutElement>().preferredHeight = Mathf.Max(76,
            exchangeSixStatus.GetPreferredValues(exchangeSixStatus.text, 668, Mathf.Infinity).y);
        bool nativeControls = !isRecordPlayback && (phase == "exchange" || isChoice);
        if (!nativeControls) ClearChangshaExchangeControls();
        if (!readOnly && !nativeControls) {
            var words = ChangshaExchangeSixActions.DisplayWords(snapshot);
            string buttonSignature = snapshot.action_tick + "|" + string.Join(",", words);
            bool hasRenderedButtons = ActionButtonContainer != null && ActionButtonContainer.childCount > 0;
            if (words.Count == 0) {
                ClearActionButton();
                exchangeSixButtonSignature = null;
            } else if (!hasRenderedButtons || exchangeSixButtonSignature != buttonSignature) {
                SetActionButton(words);
                exchangeSixButtonSignature = buttonSignature;
            }
        } else {
            ClearActionButton();
            exchangeSixButtonSignature = null;
        }
        // 换牌提示与确认跟随手牌；鸣牌/声明继续走原生操作条。
        exchangeSixPanel.SetActive(isExchange && !nativeControls);
        RefreshHandTileSelectability();
        if (nativeControls) ShowChangshaExchangeControls(phase == "exchange", readOnly);
    }

    public bool TryHandleChangshaExchangeTileClick(TileCard card) {
        if (exchangeSixState == null || exchangeSixState.phase != "exchange") return false;
        if (exchangeSixSubmittedTick == exchangeSixState.action_tick || GameSession.Current.IsRealtimeSpectator ||
            !(exchangeSixState.private_state.action_list ?? new string[0]).Contains("changsha_exchange_six")) return true;
        if (!exchangeSixSelection.Remove(card) && exchangeSixSelection.Count < 6) exchangeSixSelection.Add(card);
        RenderExchangeSixState();
        return true;
    }

    private void SubmitExchangeSixSelection() {
        if (exchangeSixSelection.Count != 6) { RenderExchangeSixState(); NotificationManager.Instance.ShowTip("换六张", false, "请选择六张牌"); return; }
        if (exchangeSixSubmittedTick == exchangeSixState.action_tick) return;
        exchangeSixSubmittedTick = exchangeSixState.action_tick;
        var selected = exchangeSixSelection.Select(card => card.tileId).ToArray();
        ChangshaExchangeSixInput.Send("changsha_exchange_six", exchangeSixState.action_tick, selected: selected);
        ShowChangshaExchangeControls(true, false);
    }

    internal static string ExchangeSixCaption(string action) {
        switch (action) {
            case "changsha_four_joy": return "四喜";
            case "changsha_report_ready": return "报听";
            case "changsha_open_hand_ready": return "明牌\n+报听";
            case "changsha_open_hand": return "明牌";
            case "changsha_blind_kong": return "闷杠";
            case "changsha_early_birds": return "提前看鸟";
            case "changsha_blind_reveal": return "查看后继续";
            case "angang": case "jiagang": case "gang": return "开杠";
            case "buzhang": return "补张";
            case "peng": return "碰";
            case "chi_left": case "chi_mid": case "chi_right": return "吃";
            case "sea_bottom": return "要海底";
            case "hu_self": case "hu_first": case "hu_second": case "hu_third": return "胡";
            default: return "过";
        }
    }

    private void ClearExchangeSixSelection() {
        foreach (var card in exchangeSixSelection) if (card != null) card.GetComponent<HoverEventTrigger>()?.SetSbrLift(false, false);
        exchangeSixSelection.Clear();
    }

    private string exchangeSixButtonSignature;

    public void HideExchangeSixState(bool keepDeclarations = false) {
        exchangeSixButtonSignature = null;
        Game3DManager.Instance?.ClearChangshaExchangeClaims();
        if (!keepDeclarations) ClearChangshaDeclarations();
        ClearChangshaExchangeControls();
        StopChangshaRecordTransfer();
        ClearFirstReceipt();
        if (exchangeSixLiftedRound > 0) ClearSbrReceived();
        if (exchangeSixEventAnim != null) { StopCoroutine(exchangeSixEventAnim); exchangeSixEventAnim = null; }
        ClearExchangeSixSelection();
        exchangeSixState = null;
        exchangeSixDealDiceShown = false;
        exchangeSixDealDicePlaying = false;
        HideChangshaDice();
        if (exchangeSixPrivateNotice != null) exchangeSixPrivateNotice.gameObject.SetActive(false);
        SetChangshaNotice(null);
        exchangeSixAnimatedRound = exchangeSixLiftedRound = 0;
        exchangeSixSubmittedTick = -1;
        if (exchangeSixPanel != null) exchangeSixPanel.SetActive(false);
        foreach (var panel in new[] {PlayerSelfPanel, PlayerLeftPanel, PlayerTopPanel, PlayerRightPanel}) panel?.SetChangshaDeclarations(null, -1, false);
    }

    private void ShowExchangeSixDeclarations(ChangshaExchangeSixPublic data, Dictionary<int, string> positions) {
        foreach (var entry in positions) {
            GetPlayerPanel(entry.Value)?.SetChangshaDeclarations(data, entry.Key, !exchangeSixDealDicePlaying);
        }
    }
}
