using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// 麻将牌UI组件
/// 层级结构：
/// TileCard (空物体)
/// ├── fill（原槽位，仅点击出牌，不触发拖拽）
/// ├── FaceBackground（标准手牌的牌体底图）
/// ├── Image (花纹)
/// └── Button（拖拽与点牌面）
/// </summary>
public class TileCard : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler {
    [Header("UI Components")]
    [SerializeField] private Image tileImage;    // 牌面图片组件
    [SerializeField] private Image faceBackground; // 标准手牌的牌体底图
    [SerializeField] private Button tileButton;  // 按钮组件

    public Image BadgeBody => faceBackground != null && faceBackground.enabled ? faceBackground : tileImage;
    public Image FaceArtwork => tileImage;
    public Transform BadgeAnchor => TileFaceOverlay.Get(transform);

    // 将私有字段改为公共属性
    public int tileId;   // 牌的ID（如"11"表示一万）
    public bool currentGetTile;   // 摸牌标记：仅用于服务端摸切/手切判定（拖入手牌排序后仍需保留）
    public bool isDrawSlotPinned;   // 固定标记：是否固定显示在独立摸牌区（手动理牌拖入主列后清除，不影响 currentGetTile）
    internal int InitialHandIndex { get; set; } = -1;
    public int handSortIndex;   // 手牌排序位置，数值越大越靠右
    /// <summary>本地已发出切牌请求的实例标记；回包删牌优先认它，避免 sibling 收拢后误删。</summary>
    public bool pendingLocalCut;
    private bool handFaceDown;
    public void SetHandFaceDown(bool faceDown) {
        if (handFaceDown == faceDown) return;
        handFaceDown = faceDown;
        RefreshVisual();
    }

    private bool isHovering = false; // 是否正在悬停
    private bool isSelectable = true;
    private bool hasDangerOverlay;
    private bool xueliuSelected;
    private static readonly Color DangerOverlayColor = new Color(1f, 0.65f, 0.65f, 1f);
    private static int lastHandledPointerFrame = -1;
    private static int lastGlobalPointerUpFrame = -1;
    private static TileCard pointerDownCard;
    private static int pointerDownId = -1;
    private RectTransform slotHitRect;

    private void Awake() {
        TileInstances<TileCard>.Register(this);
        // 花纹图层仅用于显示，关闭射线拦截，避免缩放/偏移超出 Button 底边后挡住下层 fill 原槽位点击区。
        if (tileImage != null) {
            tileImage.raycastTarget = false;
        }
        if (tileButton != null) {
            TileCardDragRelay relay = tileButton.GetComponent<TileCardDragRelay>();
            if (relay == null) {
                relay = tileButton.gameObject.AddComponent<TileCardDragRelay>();
            }
            relay.Bind(this);
        }
        EnsureSlotHitArea();
    }

    private void EnsureSlotHitArea() {
        Transform slotTransform = transform.Find("fill");
        if (slotTransform == null) {
            slotTransform = transform.Find("SlotHitArea");
        }
        GameObject slotGo;
        if (slotTransform != null) {
            slotGo = slotTransform.gameObject;
            if (slotTransform.name == "fill") {
                Transform legacySlot = transform.Find("SlotHitArea");
                if (legacySlot != null) {
                    Destroy(legacySlot.gameObject);
                }
            }
        }
        else if (tileButton == null) {
            return;
        }
        else {
            RectTransform btnRt = tileButton.GetComponent<RectTransform>();
            slotGo = new GameObject("fill", typeof(RectTransform), typeof(Image), typeof(TileCardSlotClickRelay));
            slotGo.transform.SetParent(transform, false);
            slotGo.transform.SetAsFirstSibling();
            RectTransform slotRt = slotGo.GetComponent<RectTransform>();
            slotRt.anchorMin = btnRt.anchorMin;
            slotRt.anchorMax = btnRt.anchorMax;
            slotRt.pivot = btnRt.pivot;
            slotRt.sizeDelta = btnRt.sizeDelta;
            slotRt.anchoredPosition = btnRt.anchoredPosition;
            Image img = slotGo.GetComponent<Image>();
            img.color = Color.clear;
            img.raycastTarget = true;
        }
        Image slotImage = slotGo.GetComponent<Image>();
        if (slotImage == null) {
            slotImage = slotGo.AddComponent<Image>();
            slotImage.color = Color.clear;
        }
        slotImage.raycastTarget = true;
        slotHitRect = slotGo.GetComponent<RectTransform>();
        if (slotHitRect != null) {
            slotHitRect.anchorMin = new Vector2(0.5f, 0.5f);
            slotHitRect.anchorMax = new Vector2(0.5f, 0.5f);
            slotHitRect.pivot = new Vector2(0.5f, 0.5f);
            slotHitRect.anchoredPosition = Vector2.zero;
        }
        TileCardSlotClickRelay slotRelay = slotGo.GetComponent<TileCardSlotClickRelay>();
        if (slotRelay == null) {
            slotRelay = slotGo.AddComponent<TileCardSlotClickRelay>();
        }
        slotRelay.Bind(this);
    }

    private Camera GetUICamera() {
        Canvas canvas = GetComponentInParent<Canvas>();
        if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay) {
            return canvas.worldCamera;
        }
        return null;
    }

    public bool IsSelectableForCut() {
        return isSelectable;
    }

    public void ForceExitHover() {
        if (!isHovering) {
            return;
        }
        isHovering = false;
        TipsContainer.Instance.EndCutPreviewTips();
        Card3DHoverManager.Instance.OnCardExit();
    }

    private void OnEnable()
    {
        if (tileImage != null && tileId >= 0) RefreshVisual();
        // EventSystem 每帧按最上层命中派发进入/离开事件，鼠标不动时新摸入的牌也适用。
        // 不在这里补设悬停：被遮挡或动画途中的牌可能收不到对应的离开事件，导致提示残留。
    }

    private void Update() {
        if (HandCardDragController.IsDragging || HandCardDragController.SuppressPointerHover) {
            return;
        }
        if (Input.touchCount == 0 && !WindowFocusClickProtection.MouseBlocked && Input.GetMouseButtonUp(0)) {
            HandleGlobalPointerUp(Input.mousePosition);
        }

        for (int i = 0; i < Input.touchCount; i++) {
            Touch touch = Input.GetTouch(i);
            if (touch.fingerId != pointerDownId) continue;
            if (touch.phase == TouchPhase.Canceled) {
                ClearPendingPointerState();
                continue;
            }
            if (touch.phase == TouchPhase.Ended) {
                HandleGlobalPointerUp(touch.position);
            }
        }
    }

    public static bool NotifyPointerDown(TileCard card, int pointerId) {
        // A second finger must not take over a pending discard or drag.
        if (pointerDownCard != null && pointerDownId != pointerId) return false;
        pointerDownCard = card;
        pointerDownId = pointerId;
        return true;
    }

    public static bool IsCanceledTouch(PointerEventData eventData) {
        if (eventData.pointerId < 0) return false;
        for (int i = 0; i < Input.touchCount; i++) {
            Touch touch = Input.GetTouch(i);
            if (touch.fingerId == eventData.pointerId) return touch.phase == TouchPhase.Canceled;
        }
        return false;
    }

    public static bool IsOtherPointer(PointerEventData eventData) =>
        pointerDownCard != null && pointerDownId != eventData.pointerId;

    public static void NotifyPointerUp(TileCard card) {
        if (pointerDownCard == card) {
            pointerDownCard = null;
        }
    }

    internal static void ClearPendingMousePress() {
        if (pointerDownId < 0) ClearPendingPointerState();
    }

    public static void ClearPendingPointerState() {
        if (pointerDownCard != null) {
            Debug.Log($"[HandInput] 清除跨回合左键按下缓存 | tileId={pointerDownCard.tileId}");
        }
        pointerDownCard = null;
    }

    /// <summary>
    /// 松手须仍在按下时的同一张牌上：命中该牌 UI，或落在该牌根节点手牌槽位内（含浮起下方的原位置）。
    /// skipSameCardCheck=true 供微点击路径使用：调用方已确认按下与松手在同一张牌上（悬停浮起已被拖拽会话清除，射线可能落空）。
    /// </summary>
    public static bool TryCommitClick(TileCard pressCard, Vector2 releaseScreenPos, bool skipSameCardCheck = false) {
        if (pressCard == null || !pressCard.IsSelectableForCut()) {
            return false;
        }
        if (lastHandledPointerFrame == Time.frameCount) {
            return false;
        }
        if (!skipSameCardCheck && !pressCard.IsSameCardReleasePoint(releaseScreenPos)) {
            return false;
        }
        // 换六张阶段点击手牌只调整选牌，不发送普通出牌请求。
        if (GameCanvas.Instance != null && GameCanvas.Instance.TryHandleChangshaExchangeTileClick(pressCard)) {
            lastHandledPointerFrame = Time.frameCount;
            return true;
        }
        // 血流开局选三张使用同一套手牌点击命中，但不发送普通 cut。
        if (GameCanvas.Instance != null && GameCanvas.Instance.TryHandleXueliuTileClick(pressCard)) {
            lastHandledPointerFrame = Time.frameCount;
            return true;
        }
        bool canCut = NormalGameStateManager.Instance.allowActionList.Contains("cut")
            || RiichiCutSelectionController.Instance.IsActive;

        if (ShouldUseHandCutConfirm()) {
            HandCardSelectionController selection = HandCardSelectionController.Instance;
            bool armed = selection != null && selection.IsArmed(pressCard);
            if (!armed) {
                // 自由立起：两次点击仅用于避免手机端误触，单击只是立起并显示该牌出牌提示，
                // 不论是否轮到自己、是否有 cut 权限都允许立起。
                selection?.Arm(pressCard);
                // 消费本帧：同一次松手会经由 Relay 与全局 Update 两条路径进入，
                // 否则第二条路径会把刚立起的牌当成"二次确认"直接打出。
                lastHandledPointerFrame = Time.frameCount;
                return false;
            }
            // 已立起，二次点击才真正出牌；无 cut 权限（非自己回合等）时取消立起。
            if (!canCut) {
                Debug.Log($"[HandInput] 二次点击但无cut权限，取消立起 | tileId={pressCard.tileId}");
                selection.DisarmAll();
                lastHandledPointerFrame = Time.frameCount;
                pointerDownCard = null;
                return false;
            }
            selection.CommitDiscard(pressCard);
            lastHandledPointerFrame = Time.frameCount;
            HandCardDragController.MarkTileClickHandledThisFrame();
            Debug.Log($"[HandInput] 左键出牌提交(确认) | tileId={pressCard.tileId} | moqie={pressCard.currentGetTile}");
            // 必须先出牌再做收拢预览：AnimateHandLayoutForDiscard 会即时重排兄弟节点索引，
            // 若在 TriggerClick 之前调用，OnTileClick 读取到的 GetSiblingIndex 会被打乱，导致服务端切牌位置错乱。
            pressCard.TriggerClick();
            GameCanvas.Instance.AnimateHandLayoutForDiscard(pressCard);
            return true;
        }

        // 非确认模式：单击直接出牌，必须有 cut 权限。
        if (!canCut) {
            Debug.LogWarning($"[HandInput] 左键出牌被拦截(无cut权限) | tileId={pressCard.tileId}");
            pointerDownCard = null;
            return false;
        }
        HandCardSelectionController.Instance.DisarmAll();
        lastHandledPointerFrame = Time.frameCount;
        HandCardDragController.MarkTileClickHandledThisFrame();
        Debug.Log($"[HandInput] 左键出牌提交 | tileId={pressCard.tileId} | moqie={pressCard.currentGetTile}");
        pressCard.TriggerClick();
        return true;
    }

    private static bool ShouldUseHandCutConfirm() {
        // 普通切牌、立直/报听候选切牌共用同一确认与提示流程；确认后才区分发送的动作。
        return GameSettings.Current.IsHandCutConfirmEnabled && !GameCanvas.Instance.IsHandRecordPlayback();
    }

    private bool IsSameCardReleasePoint(Vector2 screenPosition) {
        if (RaycastTopTileCard(screenPosition) == this) {
            return true;
        }
        return IsScreenPointInHandSlot(screenPosition);
    }

    private bool IsScreenPointInHandSlot(Vector2 screenPosition) {
        if (slotHitRect == null) {
            return false;
        }
        return RectTransformUtility.RectangleContainsScreenPoint(slotHitRect, screenPosition, GetUICamera());
    }

    private static void HandleGlobalPointerUp(Vector2 screenPosition) {
        if (pointerDownCard == null) {
            return;
        }
        if (Time.frameCount <= HandCardDragController.BlockTileClickUntilFrame) {
            pointerDownCard = null;
            return;
        }
        if (lastGlobalPointerUpFrame == Time.frameCount) {
            return;
        }
        lastGlobalPointerUpFrame = Time.frameCount;
        TileCard pressCard = pointerDownCard;
        pointerDownCard = null;
        TryCommitClick(pressCard, screenPosition);
    }

    private static TileCard RaycastTopTileCard(Vector2 screenPosition) {
        if (EventSystem.current == null) {
            return null;
        }
        PointerEventData pointerData = new PointerEventData(EventSystem.current) {
            position = screenPosition
        };
        List<RaycastResult> results = new List<RaycastResult>();
        EventSystem.current.RaycastAll(pointerData, results);
        foreach (RaycastResult result in results) {
            TileCard tileCard = result.gameObject.GetComponentInParent<TileCard>();
            if (tileCard != null) {
                return tileCard;
            }
        }
        return null;
    }

    /// <summary>
    /// 设置牌面图片
    /// </summary>
    public void SetTile(int id,bool isCurrentGetTile) {
        tileId = id;
        currentGetTile = isCurrentGetTile;
        isDrawSlotPinned = isCurrentGetTile;   // 新摸入牌默认固定在摸牌区，手动理牌时再清除

        RefreshVisual();
    }

    /// <summary>换牌面/背景时只刷新显示，保留理牌固定位置与对局提示状态。</summary>
    public void RefreshVisual() {
        RectTransform cardRect = transform as RectTransform;
        Vector2 previousSize = cardRect.rect.size;
        int displayId = handFaceDown ? ConfigManager.HandBackImageId : tileId;
        if (!TileFaceFit.ApplyHandLayers(cardRect, tileImage, ref faceBackground, displayId)) {
            Debug.LogError($"找不到牌面图片: {tileId}");
        }
        if (GameCanvas.Instance != null && transform.parent == GameCanvas.Instance.HandCardsContainer) {
            // 换成更高的牌体时向上扩展，保留左下边缘及拖拽中的相对位移。
            cardRect.anchoredPosition += Vector2.Scale(cardRect.rect.size - previousSize, cardRect.pivot);
        }
        ApplyDisplayColor();
        GuangdongMilTileVisual.Refresh(transform, tileId);
        RuleTileBadge.Apply(this, displayId);
        WenzhouJokerBadge.Refresh(this);
        TileCornerLabel.Apply(transform, displayId);
        DoraTileSheen.Apply(transform, displayId);
    }

    public void RefreshRuleBack() => DuocaiTileVisual.ApplyHandBack(tileId, faceBackground);

    /// OntileClick 是出牌方法 如果牌属性currentGetTile为flase则为手切，如果为true则为摸切
    private void OnTileClick()
    {
        if (NetworkManager.Instance?.TableInputHeld == true) return;
        Debug.Log($"点击了牌: {tileId},{currentGetTile}");
        if (!IsSelectableForCut()) {
            Debug.Log("该牌不可出（定缺/食替/立直限制）");
            return;
        }
        if (RiichiCutSelectionController.Instance.IsChoosingHandTarget) {
            RiichiCutSelectionController.Instance.SubmitHandTarget(tileId);
            return;
        }
        if (RiichiCutSelectionController.Instance.IsActive) {
            GameCanvas.Instance.MarkPendingLocalCut(this);
            int cutIndex = transform.GetSiblingIndex();
            GameStateNetworkManager.Instance.SendRiichiCut(currentGetTile, tileId, cutIndex);
            RiichiCutSelectionController.Instance.ExitRiichiCutMode();
            return;
        }
        // 如果切牌在允许操作列表中
        if (NormalGameStateManager.Instance.allowActionList.Contains("cut")){
            GameCanvas.Instance.MarkPendingLocalCut(this);
            // 有自己出站通道的族（如虹雀）自行发送出牌
            IGameState state = RuleRegistry.ActiveGameState;
            if (state != null && state.TryCutTile(tileId)) return;
            int cutIndex = transform.GetSiblingIndex();// 获取切牌是父物体的第几个子物体
            GameStateNetworkManager.Instance.SendChineseGameTile(currentGetTile,tileId,cutIndex); // 发送切牌请求
        } else {
            Debug.Log("没有权限出牌");
        }
    }

    /// <summary>
    /// 两次点击确认：选中立起/取消时由 HandCardSelectionController 回调。
    /// 立起时无论指针悬停与否都显示该牌的切牌听牌提示与同色 3D 高亮；
    /// 取消立起（点空白处等）时一并收起提示并恢复 3D 牌面。
    /// </summary>
    public void OnArmedStateChanged(bool armed) {
        if (armed) {
            CheckCutTileTips(ignoreHoverGate: true);
            if (ShouldUseHandCutConfirm() && tileId != -1) {
                Card3DHoverManager.Instance.OnCardHover(tileId);
            }
            return;
        }
        if (ShouldUseHandCutConfirm()) {
            isHovering = false;
            TipsContainer.Instance.EndCutPreviewTips();
            Card3DHoverManager.Instance.OnCardExit();
            return;
        }
        if (!isHovering) {
            TipsContainer.Instance.EndCutPreviewTips();
        }
    }

    /// <summary>
    /// 控制本卡牌是否可点击；不可选时整体调灰（保留 alpha=1，仅 RGB 调暗），用于立直选牌/食替禁切/立直锁定/四川定缺。
    /// 与日麻一致：只改 tileImage.color + Button.interactable，不碰 targetGraphic（否则牌面会变白不可见）。
    /// </summary>
    public void SetSelectable(bool selectable) {
        isSelectable = selectable;
        if (tileButton != null) tileButton.interactable = selectable;
        ApplyDisplayColor();
    }

    public void SetDangerOverlay(bool on) {
        hasDangerOverlay = on;
        ApplyDisplayColor();
    }

    public void SetXueliuSelected(bool selected) {
        xueliuSelected = selected;
        ApplyDisplayColor();
    }

    public void ClearDangerOverlay() {
        hasDangerOverlay = false;
        ApplyDisplayColor();
    }

    private bool exchangeReceipt;

    internal void SetExchangeReceipt(bool active) {
        exchangeReceipt = active;
        GetComponent<HoverEventTrigger>()?.SetReceiptLift(active ? .45f : 0f);
        ApplyDisplayColor();
    }

    private void ApplyDisplayColor() {
        if (tileImage == null) return;
        Color color = Color.white;
        if (!isSelectable) {
            color = new Color(0.55f, 0.55f, 0.55f, 1f);
        }
        else if (xueliuSelected) {
            color = new Color(0.55f, 0.85f, 1f, 1f);
        }
        else if (hasDangerOverlay) {
            color = DangerOverlayColor;
        }
        Color background = exchangeReceipt ? new Color(1f, .86f, .42f, 1f) : color;
        tileImage.color = faceBackground && faceBackground.enabled ? color : background;
        if (faceBackground != null && faceBackground.enabled) {
            faceBackground.color = background;
        }
        WashizuTile.ApplyHandVisual(transform, tileId, faceBackground, tileImage);
        RefreshRuleBack();
    }

    /// <summary>
    /// 公共方法：触发出牌（用于自动出牌功能）
    /// </summary>
    public void TriggerClick() {
        OnTileClick();
    }

    /// <summary>
    /// 鼠标进入时检测切牌后的听牌，并高亮所有相同tileId的3D卡牌
    /// </summary>
    public void OnPointerEnter(PointerEventData eventData)
    {
        if (HandCardDragController.IsDragging || HandCardDragController.SuppressPointerHover) {
            return;
        }
        isHovering = true;
        // 两次点击确认模式下提示由"单击立起"驱动，悬停不再显示提示（也不在摸牌后因悬停而固定显示）。
        if (!ShouldUseHandCutConfirm())
        {
            // 异步检测切牌后的听牌
            CheckCutTileTips();
        }
        // 高亮所有相同tileId的3D卡牌
        if (tileId != -1)
        {
            Card3DHoverManager.Instance.OnCardHover(tileId);
        }
    }

    /// <summary>
    /// 鼠标离开时隐藏提示，并恢复所有3D卡牌
    /// </summary>
    public void OnPointerExit(PointerEventData eventData)
    {
        isHovering = false;
        // 两次点击确认模式下提示完全由"立起态"驱动：立起后固定显示该牌的提示，
        // 鼠标移到/移出其它手牌都不改变提示（否则移开任意牌都会把立起牌的固定提示清掉）。
        if (!ShouldUseHandCutConfirm())
        {
            TipsContainer.Instance.EndCutPreviewTipsAfterPointerExit(eventData);
        }
        // 恢复所有3D卡牌
        Card3DHoverManager.Instance.OnCardExit();
    }

    /// <summary>
    /// 检测切牌后的听牌提示。ignoreHoverGate=true 用于两次点击确认的立起提示（不要求指针悬停）。
    /// </summary>
    private void CheckCutTileTips(bool ignoreHoverGate = false)
    {
        // 检查是否开启了提示功能
        if (!NormalGameStateManager.Instance.tips){
            return;
        }

        // 检查是否有切牌权限
        if (!NormalGameStateManager.Instance.allowActionList.Contains("cut")){
            return;
        }

        // 族自绘切牌预览（如虹雀）：由族计算并绘制，核心不走通用 TingpaiCheck 链
        IGameState tipsState = RuleRegistry.ActiveGameState;
        if (tipsState != null && tipsState.TryShowCutPreviewTips(tileId, isHovering || ignoreHoverGate)) {
            return;
        }

        // 临时移除当前牌，进行听牌检测
        List<int> tempHandTiles = new List<int>(NormalGameStateManager.Instance.selfHandTiles);
        tempHandTiles.Remove(tileId);

        // 执行听牌检测
        HashSet<int> waitingTiles = RuleTips.ComputeWaiting(RuleRegistry.Current, new TingpaiQuery {
            OnReady = () => {
                if (this != null && isActiveAndEnabled && (isHovering || ignoreHoverGate && HandCardSelectionController.Instance?.IsArmed(this) == true))
                    CheckCutTileTips(ignoreHoverGate);
            },
            SubRule = GameSession.Current.SubRule,
            Hand = tempHandTiles,
            Melds = NormalGameStateManager.Instance.player_to_info["self"].combination_tiles ?? new List<string>(),
            DetailedConfig = GameSession.Current.DetailedConfig,
            ExcludedSuit = tipsState?.ExcludedSuit ?? 0,
        });

        // 检查是否还在悬停状态（避免异步返回时已经离开）；立起提示不受悬停限制
        if (!isHovering && !ignoreHoverGate)
        {
            return;
        }

        // 如果听牌列表不为空，则显示提示
        if (waitingTiles.Count > 0)
        {
            Debug.Log($"显示切牌提示，听牌列表数量：{waitingTiles.Count}");
            // 这里传入“切掉当前牌后的手牌”tempHandTiles，避免多算一张牌
            TipsContainer.Instance.SetTipsWithHand(tempHandTiles, waitingTiles.ToList(), tileId);
            TipsContainer.Instance.hasTips = true;
            TipsContainer.Instance.ShowTips();
        }
        else
        {
            Debug.Log($"切牌后无听牌");
            TipsContainer.Instance.EndCutPreviewTips();
        }
    }

    private void OnDestroy()
    {
        TileInstances<TileCard>.Unregister(this);
        HandCardSelectionController.Instance?.OnCardDestroyed(this);
        // 隐藏提示（参照tips的设计模式）
        if (TipsContainer.Instance != null) TipsContainer.Instance.HideTips();
        // 清除3D卡牌高亮效果（如果正在悬停）
        if (isHovering)
        {
            Card3DHoverManager.Instance?.OnCardExit();
        }
    }
}

/// <summary>
/// 将 Button 上的指针事件转发给父级 TileCard，供手牌拖拽使用。
/// </summary>
public class TileCardDragRelay : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler, IPointerClickHandler {
    private TileCard owner;
    private int pressPointerId = int.MinValue;
    private void OnDisable() => pressPointerId = int.MinValue;

    public void Bind(TileCard card) {
        owner = card;
    }

    public void OnPointerDown(PointerEventData eventData) {
        if (owner == null) {
            return;
        }
        if (eventData.button == PointerEventData.InputButton.Right) {
            GameSceneMouseInputController.Instance.NotifyHandCardRightPointerDown();
            return;
        }
        if (eventData.button != PointerEventData.InputButton.Left) {
            return;
        }
        if (!TileCard.NotifyPointerDown(owner, eventData.pointerId)) return;
        pressPointerId = eventData.pointerId;
        HandCardDragController.Instance.OnPointerDown(owner, eventData);
    }

    public void OnDrag(PointerEventData eventData) {
        if (owner == null || eventData.button != PointerEventData.InputButton.Left) {
            return;
        }
        if (pressPointerId != eventData.pointerId || TileCard.IsOtherPointer(eventData)) return;
        HandCardDragController.Instance.OnDrag(owner, eventData);
    }

    public void OnPointerUp(PointerEventData eventData) {
        // 手牌只接受左键的拖拽与点击出牌；右键/中键交由快捷键控制器处理，手牌本身不出牌。
        if (owner == null || eventData.button != PointerEventData.InputButton.Left) {
            return;
        }
        if (pressPointerId != eventData.pointerId || TileCard.IsOtherPointer(eventData)) return;
        pressPointerId = int.MinValue;
        if (WindowFocusClickProtection.Blocks(eventData)) return;
        // uGUI sends PointerUp for canceled touches too. Cancellation is not a discard.
        if (TileCard.IsCanceledTouch(eventData)) {
            HandCardDragController.Instance.AbortActivePress("触摸已取消");
            TileCard.NotifyPointerUp(owner);
            return;
        }
        bool dragHandled = HandCardDragController.Instance.OnPointerUp(owner, eventData);
        if (!dragHandled) {
            TileCard.TryCommitClick(owner, eventData.position);
        }
        TileCard.NotifyPointerUp(owner);
    }

    public void OnPointerClick(PointerEventData eventData) {
        // 右键转发至快捷键控制器（摸切/Pass），不触发出牌。
        if (eventData.button != PointerEventData.InputButton.Right) {
            return;
        }
        GameSceneMouseInputController.Instance.HandleExternalPointerClick(eventData);
    }
}

/// <summary>
/// 固定在原槽位的透明点击区：仅记录按下/松手并出牌，不转发拖拽。
/// </summary>
public class TileCardSlotClickRelay : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler {
    private TileCard owner;
    private int pressPointerId = int.MinValue;
    private void OnDisable() => pressPointerId = int.MinValue;

    public void Bind(TileCard card) {
        owner = card;
    }

    public void OnPointerDown(PointerEventData eventData) {
        if (owner == null) {
            return;
        }
        if (eventData.button == PointerEventData.InputButton.Right) {
            GameSceneMouseInputController.Instance.NotifyHandCardRightPointerDown();
            return;
        }
        if (eventData.button == PointerEventData.InputButton.Left) {
            if (TileCard.NotifyPointerDown(owner, eventData.pointerId)) pressPointerId = eventData.pointerId;
        }
    }

    public void OnPointerUp(PointerEventData eventData) {
        // 槽位点击区同样只接受左键出牌；右键不触发任何出牌。
        if (owner == null || eventData.button != PointerEventData.InputButton.Left) {
            return;
        }
        if (pressPointerId != eventData.pointerId || TileCard.IsOtherPointer(eventData)) return;
        pressPointerId = int.MinValue;
        if (WindowFocusClickProtection.Blocks(eventData)) return;
        if (TileCard.IsCanceledTouch(eventData)) {
            TileCard.NotifyPointerUp(owner);
            return;
        }
        if (Time.frameCount > HandCardDragController.BlockTileClickUntilFrame) {
            TileCard.TryCommitClick(owner, eventData.position);
        }
        TileCard.NotifyPointerUp(owner);
    }

    public void OnPointerClick(PointerEventData eventData) {
        if (eventData.button != PointerEventData.InputButton.Right) {
            return;
        }
        GameSceneMouseInputController.Instance.HandleExternalPointerClick(eventData);
    }
}
