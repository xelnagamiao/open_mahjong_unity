// GameCanvas 手牌处理

using System.Collections;
using System.Collections.Generic;
using System;
using UnityEngine;

public partial class GameCanvas{

    // 手牌处理
    public void ChangeHandCards(string ChangeType,int tileId,int[] TilesList,int? cut_tile_index){
        // 所有手牌增删（含连续摸牌与补花）严格入队顺序执行，避免旁路并发导致漏删花牌/多一张牌（大相公）。
        EnqueueHandChange(() => {
            return StartCoroutine(ChangeHandCardsCoroutine(ChangeType,tileId,TilesList,cut_tile_index));
        });
    }

    private void EnqueueHandChange(System.Func<Coroutine> change) {
        changeHandCardQueue.Enqueue(change);
        // 未启动执行队列则启动
        if (!isChangeHandCardProcessing){
            _processChangeHandCardQueueCoroutine = StartCoroutine(ProcessChangeHandCardQueue());
        }
    }

    /// <summary>Explicit phase boundary: merge the visual draw slot, independently of its discard source.</summary>
    public void ConsolidateHand(bool preserveDrawSource) {
        EnqueueHandChange(() => StartCoroutine(ConsolidateHandCoroutine(preserveDrawSource)));
    }

    private IEnumerator ConsolidateHandCoroutine(bool preserveDrawSource) {
        handCardDragController?.AbortForHandChange("阶段结束收拢手牌");
        StopDrawReflowAnimation(finish: true);
        ConsolidateWashizuDrawSlot(preserveDrawSource);
        isArranged = true;
        yield return RearrangeHandCardsWithAnimation(clearMoqieMark: !preserveDrawSource);
    }

    // 处理手牌队列
    private IEnumerator ProcessChangeHandCardQueue(){
        // 手牌处理运行
        isChangeHandCardProcessing = true;
        try {
            // 不在此无条件 Abort：空跑的 ReSetHandCards（他家换人且已理牌）不应打断进行中的拖拽。
            // 真正增删/重排由 ChangeHandCardsCoroutine 按类型调用 AbortForHandChange。
            while (changeHandCardQueue.Count > 0){
                // 拿取下一个任务
                System.Func<Coroutine> changeHandCardAction = changeHandCardQueue.Dequeue();
                Coroutine changeHandCardCoroutine = null;
                try {
                    changeHandCardCoroutine = changeHandCardAction.Invoke();
                } catch (Exception ex) {
                    Debug.LogError($"[GameCanvas] ProcessChangeHandCardQueue task failed: {ex}");
                }
                if (changeHandCardCoroutine != null) {
                    yield return changeHandCardCoroutine;
                }
            }
        } finally {
            // 手牌处理结束（即使发生异常也不永久卡死队列）
            _processChangeHandCardQueueCoroutine = null;
            isChangeHandCardProcessing = false;
        }
    }

    /// <summary>
    /// 本条手牌变更是否会增删或真重排（需强制结束拖拽）。
    /// ReSetHandCards 在已 isArranged 时为空跑，保留拖拽。
    /// </summary>
    private bool ShouldAbortDragForHandChange(string changeType) {
        if (changeType == "ReSetHandCards") {
            return !isArranged;
        }
        // 摸牌只新增独立摸牌张的规则（RuleManifest.PreserveDragOnDraw）允许继续抓着原手牌：
        // 不应把玩家正在进行的拖拽当成需要强制提交的冲突变更。
        if (changeType == "GetCard"
                && !ShouldUseDrawReflow(changeType)
                && RuleRegistry.Current != null
                && RuleRegistry.Current.PreserveDragOnDraw
                && handCardDragController != null
                && handCardDragController.CanPreserveActivePressForIncomingDraw()) {
            return false;
        }
        return true;
    }

    // 手牌处理
    public IEnumerator ChangeHandCardsCoroutine(string ChangeType,int tileId,int[] TilesList,int? cut_tile_index){

        if (ChangeType == "InitHandCardsFromRecord") {
            ReplayFrameLoader.Finish(BuildRecordSelfHand(TilesList));
            yield break;
        }
        Debug.Log($"手牌处理: {ChangeType}");

        // 续打广播并不代表本家手牌发生了变化。此检查必须在队列执行时进行，
        // 等前面的和牌张移除完成，且在中止拖拽/理牌动画之前返回。
        if (ChangeType == "SyncHandCardsPreservingOrder") {
            if (TilesList == null || HandCardsMatchSnapshot(TilesList)) yield break;
            handCardDragController?.AbortForHandChange("续打手牌内容校正");
            StopDrawReflowAnimation(finish: true);
            ReconcileHandCardsPreservingOrder(TilesList);
            yield break;
        }

        if (ShouldAbortDragForHandChange(ChangeType)) {
            handCardDragController?.AbortForHandChange($"手牌变更:{ChangeType}");
        }

        if (ShouldUseDrawReflow(ChangeType)) {
            ApplyDrawReflow(tileId, ChangeType == "GetCard");
            yield break;
        }
        // 删牌/重建等结构变更先结束这段短动画，不能让旧动画继续写新手牌的位置。
        StopDrawReflowAnimation(finish: true);

        // 续打快照与后续摸牌沿用同一队列，避免旧和牌张残留或覆盖新摸牌。
        if (ChangeType == "SyncHandCards") {
            for (int i = handCardsContainer.childCount - 1; i >= 0; i--) {
                Destroyer.Instance.AddToDestroyer(handCardsContainer.GetChild(i));
            }
            ChangeType = "InitHandCards";
        }

        if (ChangeType == "SortMainHandCards") {
            yield return SortMainHandByTileIdWrapped();
            yield break;
        }

        // 初始化手牌（全部直接创建）
        if (ChangeType == "InitHandCards" || ChangeType == "InitHandCardsWithDrawSlot"){
            if (TilesList == null){
                yield break;
            }
            for (int i = 0; i < TilesList.Length; i++){
                GameObject cardObj = Instantiate(tileCardPrefab, handCardsContainer);
                TileCard tileCard = cardObj.GetComponent<TileCard>();
                tileCard.SetTile(TilesList[i], ChangeType == "InitHandCardsWithDrawSlot" && i == TilesList.Length - 1);
                tileCard.handSortIndex = i;
            }
            LayoutHandCardsFromCurrentOrder();
            RefreshHandTileSelectability();
            if (WashizuTile.IsRealtimeHandOrder && TryApplyWashizuSelfLayout()) {
                washizuApplySelfLayout = false;
                yield break;
            }
            if (ChangeType == "InitHandCardsWithDrawSlot") {
                // 独立摸牌区在首次建手牌时就确定，不先整手排序再删牌/重建。
                if (AutoAction.Instance.IsAutoArrangeHandCards) yield return SortMainHandByTileIdWrapped();
                isArranged = true;
                RefreshHandTileSelectability();
                yield break;
            }
        }

        // 起手补花后仍未取得行牌张：补回主列，不冒充独立摸牌张。
        else if (ChangeType == "GetCardIntoMainHand") {
            GameObject cardObj = Instantiate(tileCardPrefab, handCardsContainer);
            TileCard tileCard = cardObj.GetComponent<TileCard>();
            tileCard.SetTile(tileId, false);
            tileCard.handSortIndex = handCardsContainer.childCount - 1;
            LayoutHandCardsFromCurrentOrder();
            RefreshHandTileSelectability();
            if (AutoAction.Instance.IsAutoArrangeHandCards) yield return SortMainHandByTileIdWrapped();
            isArranged = true;
            RefreshHandTileSelectability();
            yield break;
        }

        // 摸牌 添加摸牌区手牌
        else if (ChangeType == "GetCard"){
            GameObject cardObj = Instantiate(tileCardPrefab, handCardsContainer);
            TileCard tileCard = cardObj.GetComponent<TileCard>();
            // 同一时刻最多一张摸切语义牌：先清旧标再给新张打标
            ClearHandDrawMarks(except: tileCard);
            tileCard.SetTile(tileId, true);
            int handCardCount = handCardsContainer.childCount - 1;
            tileCard.handSortIndex = handCardCount;
            // 新张创建后立即同步可点遮罩与铳张遮罩，避免 AnimateGetCard 动画期间遮罩缺失
            RefreshHandTileSelectability();
            GameRecordManager.Instance?.ReapplySelf2DHandChongOverlay();
            List<TileCard> main = GetMainHandCardsOrdered(tileCard);
            RectTransform cardRect = cardObj.GetComponent<RectTransform>();
            Vector2 targetPosition = GetDrawTileTargetPosition(main);
            // 若国标摸牌到达时玩家仍抓着旧牌，把新摸牌补入按下快照；
            // 这样松手复位/换位时仍会保留这张摸牌及其独立摸牌区位置。
            handCardDragController?.RegisterIncomingDrawDuringActivePress(tileCard, targetPosition.x);
            yield return StartCoroutine(AnimateGetCard(cardRect, targetPosition));
            RefreshHandTileSelectability();
        }

            // 摸牌 添加摸牌区手牌
        else if (ChangeType == "GetCardNoAnimation"){
            GameObject cardObj = Instantiate(tileCardPrefab, handCardsContainer);
            TileCard tileCard = cardObj.GetComponent<TileCard>();
            ClearHandDrawMarks(except: tileCard);
            tileCard.SetTile(tileId, true);
            int handCardCount = handCardsContainer.childCount - 1;
            tileCard.handSortIndex = handCardCount;
            LayoutHandCardsFromCurrentOrder();
            GameRecordManager.Instance?.ReapplySelf2DHandChongOverlay();
            RefreshHandTileSelectability();
        }

        else if (ChangeType == "GetGangReplacementCardNoLayout"){
            GameObject cardObj = Instantiate(tileCardPrefab, handCardsContainer);
            TileCard tileCard = cardObj.GetComponent<TileCard>();
            ClearHandDrawMarks(except: tileCard);
            tileCard.SetTile(tileId, true);
            int handCardCount = handCardsContainer.childCount - 1;
            tileCard.handSortIndex = handCardCount;
            cardObj.transform.SetSiblingIndex(handCardCount);
            RectTransform cardRect = cardObj.GetComponent<RectTransform>();
            float rightEdge = 0f;
            for (int i = 0; i < handCardsContainer.childCount; i++){
                Transform child = handCardsContainer.GetChild(i);
                if (child == cardObj.transform) continue;
                RectTransform childRect = child.GetComponent<RectTransform>();
                if (childRect == null) continue;
                rightEdge = Mathf.Max(rightEdge, childRect.anchoredPosition.x
                    + childRect.rect.width * (1f - childRect.pivot.x));
            }
            cardRect.anchoredPosition = GetHandCardPosition(cardRect, rightEdge);
            GameRecordManager.Instance?.ReapplySelf2DHandChongOverlay();
            RefreshHandTileSelectability();
        }

        // 摸切 删除摸牌区手牌
        else if (ChangeType == "RemoveGetCard"){
            TryRemoveCutHandCard(tileId, isMoqie: true, cutTileIndex: null);
        }

        else if (ChangeType == "RemoveGetCards"){
            if (TilesList == null){
                yield break;
            }
            foreach (int tileToRemove in TilesList){
                TryRemoveCutHandCard(tileToRemove, isMoqie: true, cutTileIndex: null);
            }
        }

        // 四川血战自摸和牌：仅移除和牌张，不触发全手重排（避免 2D 手牌区闪烁）
        else if (ChangeType == "RemoveHuWinTile"){
            TryRemoveCutHandCard(tileId, isMoqie: true, cutTileIndex: null);
            isArranged = true;
            yield break;
        }

        // 牌谱/观战手切：按 tileId 删一张，摸切区/主列兜底与对局 RemoveHandCard 相同
        else if (ChangeType == "RemoveHandCardRecord"){
            TryRemoveCutHandCard(tileId, isMoqie: false, cutTileIndex: cut_tile_index);
        }

        // 手切 删除手牌区手牌（对局模式用 cut_tile_index）
        else if (ChangeType == "RemoveHandCard"){
            TryRemoveCutHandCard(tileId, isMoqie: false, cutTileIndex: cut_tile_index);
        }

        // 补花 删除手牌区手牌（只删一张：判空 + 命中即停，避免理牌期间非 TileCard 子物体触发空引用中断、或边遍历边 SetParent 改集合导致补花牌残留手牌）
        else if (ChangeType == "RemoveBuhuaCard"){
            // 摸补优先删摸牌区标记牌，避免误删主列同 id 牌并触发全手收拢
            TileCard drawBuhua = GetDrawTile();
            if (drawBuhua != null && drawBuhua.tileId == tileId) {
                ChangeType = "RemoveBuhuaGetCard";
                Destroyer.Instance.AddToDestroyer(drawBuhua.transform);
            }
            else {
                for (int i = 0; i < handCardsContainer.childCount; i++){
                    TileCard needToRemoveTileCard = handCardsContainer.GetChild(i).GetComponent<TileCard>();
                    if (needToRemoveTileCard != null && needToRemoveTileCard.tileId == tileId){
                        if (needToRemoveTileCard.currentGetTile){
                            ChangeType = "RemoveBuhuaGetCard";
                        }
                        Destroyer.Instance.AddToDestroyer(needToRemoveTileCard.transform);
                        break;
                    }
                }
            }
            if (TilesList != null && !HandCardsMatchSnapshot(TilesList)) {
                ReconcileHandCardsPreservingOrder(TilesList);
                yield break;
            }
            if (ChangeType != "RemoveBuhuaGetCard") {
                LayoutHandCardsFromCurrentOrder();
                RefreshHandTileSelectability();
            }
        }

        // 加杠 删除手牌区手牌（只删一张：判空 + 命中即停，避免理牌期间非 TileCard 子物体触发空引用中断、或边遍历边 SetParent 改集合漏删）
        else if (ChangeType == "RemoveJiagangCard"){
            RemoveOneHandCardByTileId(tileId);
        }

        // 删除组合牌 在手牌中删除全部组合牌
        else if (ChangeType == "RemoveCombinationCard"){
            if (TilesList == null){
                Debug.LogWarning("ChangeHandCards RemoveCombinationCard: TilesList 为空，跳过处理。");
                yield break;
            }
            foreach (int tileToRemove in TilesList){
                for (int i = 0; i < handCardsContainer.childCount; i++){
                    TileCard needToRemoveTileCard = handCardsContainer.GetChild(i).GetComponent<TileCard>();
                    if (needToRemoveTileCard != null && needToRemoveTileCard.tileId == tileToRemove){
                        Destroyer.Instance.AddToDestroyer(needToRemoveTileCard.transform);
                        break;
                    }
                }
            }
        }

        else if (ChangeType == "ReSetHandCards"){
            // 标志回合结束 只在自己其他人回合开始时调用 用以在未排序的情况下排序手牌
            if (isArranged){yield break;} // 如果手牌已经排序过 则不进行排序
        }

        // isArrangeed 用于监测玩家这次行为是否已经排序 例如补花和摸牌以后还可以执行操作,但是摸切和手切以后就不能执行操作了

        // 初始化庄家手牌、摸牌、补花以后 均执行GetCard 重置排序状态
        if (ChangeType == "GetCard" ){
            isArranged = false;
        }

        // 如果切牌是摸切或者补花（含手补/摸补）则不触发整手自动排序
        else if (ChangeType == "RemoveBuhuaGetCard" || ChangeType == "RemoveBuhuaCard"){
            if (ChangeType == "RemoveBuhuaGetCard") isArranged = true;
            yield break;
        }

        // 初始化卡牌、摸切、手切、吃碰杠以后 进行卡牌排序
        else if (ChangeType == "RemoveHandCard" || ChangeType == "RemoveHandCardRecord" || ChangeType == "RemoveCombinationCard" ||
         ChangeType == "RemoveJiagangCard" || ChangeType == "InitHandCards" || ChangeType == "ReSetHandCards" || ChangeType == "RemoveGetCard" || ChangeType == "RemoveGetCards"){
            isArranged = true;
            // ReSetHandCards：换人收拢只取消独立摸牌区外观，保留 currentGetTile（开局补花后仍可能打出该摸张）
            // 其余路径：摸牌区已消费或即将由后续 GetCard 接管，清除摸切语义标记
            bool clearMoqieMark = ChangeType != "ReSetHandCards";
            yield return StartCoroutine(RearrangeHandCardsWithAnimation(clearMoqieMark));
        }
    }

    internal bool TryGetHandScreenBounds(int expectedCount, out Rect bounds) {
        var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        bounds = default;
        if (handCardsContainer == null || !handCardsContainer.gameObject.activeInHierarchy) return false;
        var layouts = handCardsContainer.GetComponentsInParent<CanvasReferenceLayout>();
        for (int i = layouts.Length - 1; i >= 0; i--) layouts[i].Apply();
        Canvas.ForceUpdateCanvases();
        var corners = new Vector3[4];
        var canvas = handCardsContainer.GetComponentInParent<Canvas>()?.rootCanvas;
        if (canvas == null) return false;
        Camera uiCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        int count = 0;
        foreach (Transform child in handCardsContainer) {
            var tile = child.GetComponent<TileCard>();
            if (tile == null || tile.isDrawSlotPinned || !tile.isActiveAndEnabled) continue;
            ((RectTransform)child).GetWorldCorners(corners);
            foreach (Vector3 corner in corners) {
                var point = RectTransformUtility.WorldToScreenPoint(uiCamera, corner);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            count++;
        }
        if (count != expectedCount || min.x >= max.x) return false;
        bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        return true;
    }

    internal IEnumerable BuildRecordSelfHand(int[] tiles) {
        Debug.Log("手牌处理: InitHandCardsFromRecord");
        handCardDragController?.AbortForHandChange("手牌变更:InitHandCardsFromRecord");
        StopDrawReflowAnimation(finish: true);
        if (tiles == null){
            Debug.LogWarning("ChangeHandCards InitHandCardsFromRecord: tiles 为空，跳过初始化。");
            yield break;
        }
        // 对齐 LayRecordShowHandTiles：d/gd/bd 后末张为摸入张（含普通摸/杠摸/补摸），不可整手排序后误钉
        GameRecordManager.RecordPlayer selfPlayer = null;
        bool pinDraw = GameRecordManager.Instance != null
            && GameRecordManager.Instance.recordPlayer_to_info.TryGetValue("self", out selfPlayer)
            && selfPlayer.showHandDrawSlotActive
            && tiles.Length > 0;
        int drawTileId = pinDraw ? tiles[tiles.Length - 1] : 0;
        int mainCount = pinDraw ? tiles.Length - 1 : tiles.Length;
        int[] mainTiles = new int[mainCount];
        Array.Copy(tiles, 0, mainTiles, 0, mainCount);
        TileIdOrder.SortHand(mainTiles);

        for (int i = handCardsContainer.childCount - 1; i >= 0; i--){
            Transform child = handCardsContainer.GetChild(i);
            Destroyer.Instance.AddToDestroyer(child);
        }
        for (int i = 0; i < mainTiles.Length; i++){
            GameObject cardObj = Instantiate(tileCardPrefab, handCardsContainer);
            TileCard tileCard = cardObj.GetComponent<TileCard>();
            tileCard.SetTile(mainTiles[i], false);
            tileCard.handSortIndex = i;
            yield return null;
        }
        if (pinDraw){
            GameObject drawObj = Instantiate(tileCardPrefab, handCardsContainer);
            TileCard drawCard = drawObj.GetComponent<TileCard>();
            drawCard.SetTile(drawTileId, true);
            drawCard.isDrawSlotPinned = selfPlayer.HasSeparateDrawSlot;
            drawCard.handSortIndex = mainTiles.Length;
        }
        // Seeking restores a snapshot immediately, including a draw tile already merged into the hand.
        // Keep its currentGetTile marker for discard semantics without replaying the merge animation.
        var main = GetMainHandCardsOrdered();
        var draw = GetPinnedDrawTile();
        if (selfPlayer?.DrawSlotIsMerged == true && !WashizuTile.IsRealtimeHandOrder)
            TileIdOrder.SortHand(main, card => card.tileId);
        ApplyHandLayoutPositions(BuildHandLayoutPositions(main, draw), main, draw);
        // 重建后补涂铳张遮罩：RefreshRecordChongHint 在入队前同步执行，此时新牌尚未创建
        GameRecordManager.Instance?.ReapplySelf2DHandChongOverlay();
        if (WashizuTile.IsRealtimeHandOrder) {
            TryApplyWashizuSelfLayout(GameRecordManager.Instance.GetWashizuRecordLayout("self", true));
            yield break;
        }
        isArranged = true;
    }

    /// <summary>
    /// 清除手牌上的摸切语义/摸牌区固定标记。GetCard 前调用以保证同一时刻最多一张摸切牌。
    /// </summary>
    private void ClearHandDrawMarks(TileCard except = null) {
        for (int i = 0; i < handCardsContainer.childCount; i++) {
            TileCard tileCard = handCardsContainer.GetChild(i).GetComponent<TileCard>();
            if (tileCard == null || tileCard == except) {
                continue;
            }
            tileCard.currentGetTile = false;
            tileCard.isDrawSlotPinned = false;
        }
    }

    // 带动画的手牌重新排列
    private IEnumerator RearrangeHandCardsWithAnimation(bool clearMoqieMark = true){
        CancelCompetingHandReflowAnimations("出牌重排");
        yield return RunHandReflowAnim(RearrangeHandCardsWithAnimationCore(clearMoqieMark));
    }

    private IEnumerator RearrangeHandCardsWithAnimationCore(bool clearMoqieMark = true){

        Debug.Log($"[HandLayout] 手牌重新排列 clearMoqieMark={clearMoqieMark}");

        // isDrawSlotPinned：收拢时总是取消独立摸牌区
        // currentGetTile：仅在摸牌已消费等路径清除；ReSetHandCards 必须保留（与拖拽理牌语义一致）
        for (int i = 0; i < handCardsContainer.childCount; i++){
            Transform child = handCardsContainer.GetChild(i);
            TileCard tileCard = child.GetComponent<TileCard>();
            if (tileCard != null){
                if (clearMoqieMark) {
                    tileCard.currentGetTile = false;
                }
                tileCard.isDrawSlotPinned = false;
            }
        }
        // 清除摸牌标记后立即同步可点遮罩，避免重排移动动画期间（如立直加杠/暗杠/收拢）遮罩丢失
        RefreshHandTileSelectability();

        // 创建字典：手牌物体 -> 当前位置
        Dictionary<RectTransform, Vector2> currentPositions = new Dictionary<RectTransform, Vector2>();
        // 创建字典：手牌物体 -> 目标位置
        Dictionary<RectTransform, Vector2> targetPositions = new Dictionary<RectTransform, Vector2>();

        // 收集所有手牌物体和当前位置
        List<TileCard> tileCards = new List<TileCard>();
        for (int i = 0; i < handCardsContainer.childCount; i++){
            Transform child = handCardsContainer.GetChild(i);
            TileCard tileCard = child.GetComponent<TileCard>();
            if (tileCard != null) {
                RectTransform cardRect = tileCard.GetComponent<RectTransform>();
                tileCards.Add(tileCard);
                currentPositions[cardRect] = cardRect.anchoredPosition;
            }
        }

        // 如果玩家选择了自动排序手牌，按tileId排序
        // 牌谱回放/观战回放依赖 cut_tile_index，不能在客户端额外重排顺序
        bool isRecordPlayback = GameRecordManager.Instance.gameObject.activeSelf;
        // 牌谱模式始终按牌值排序；对局模式在勾选自动排序时排序
        if (isRecordPlayback ? !WashizuTile.IsRealtimeHandOrder : AutoAction.Instance.IsAutoArrangeHandCards){
            TileIdOrder.SortHand(tileCards, card => card.tileId);
        }
        // 对局且不勾选自动排序时保持原有顺序

        Dictionary<RectTransform, Vector2> layoutPositions = BuildHandLayoutPositions(tileCards, null, null);
        for (int i = 0; i < tileCards.Count; i++) {
            RectTransform cardRect = tileCards[i].GetComponent<RectTransform>();
            tileCards[i].handSortIndex = i;
            tileCards[i].transform.SetSiblingIndex(i);
            targetPositions[cardRect] = layoutPositions[cardRect];
        }

        if (!isRecordPlayback && AutoAction.Instance.IsAutoArrangeHandCards) PublishWashizuHandOrder();

        // 检查是否需要动画：比较每个手牌的当前位置和目标位置
        bool needsAnimation = false;
        foreach (var kvp in currentPositions){
            RectTransform cardRect = kvp.Key;
            Vector2 currentPos = kvp.Value;
            Vector2 targetPos = targetPositions[cardRect];

            if (Vector2.Distance(currentPos, targetPos) > 0.01f){
                needsAnimation = true;
                break;
            }
        }

        if (!needsAnimation){
            Debug.Log($"手牌位置无需调整，跳过动画");
            yield break;
        } else {
            // 执行动画
            List<RectTransform> cards = new List<RectTransform>(currentPositions.Keys);
            List<Vector2> targetPosList = new List<Vector2>();
            foreach (RectTransform card in cards){
                targetPosList.Add(targetPositions[card]);
            }
            yield return StartCoroutine(AnimateCardsToPositions(cards, targetPosList));
        }
    }

    // 卡牌移动动画协程
    // 国标首问会等待本家 2D 手牌收拢，调整默认时长时同步服务端 OpeningFlowerTiming。
    public System.Collections.IEnumerator AnimateCardsToPositions(List<RectTransform> cards, List<Vector2> targetPositions, float animationDuration = 0.3f){
        int epoch = _handLayoutAnimEpoch;
        float elapsedTime = 0f;

        // 记录起始位置
        List<Vector2> startPositions = new List<Vector2>();
        for (int i = 0; i < cards.Count; i++){
            if (cards[i] == null) yield break; // 手牌已被清空（重连/下一局）
            startPositions.Add(cards[i].anchoredPosition);
        }

        // 动画循环
        while (elapsedTime < animationDuration){
            if (changeHandCardQueue.Count > 0) {
                break; // 有后续手牌变更（如玩家迅速出牌）在排队时立即落位，避免出牌延迟
            }
            // StartCoroutine 会在发牌/重建手牌的这一帧立即执行。该帧的 deltaTime
            // 属于动画启动前的工作，不能让开局一次耗时直接吃完整段理牌动画。
            yield return null;
            if (epoch != _handLayoutAnimEpoch) {
                yield break;
            }
            // 网络入站、开局资源加载或后台恢复的长帧也不能把牌一帧闪到终点。
            // 与游戏 timeScale 无关；至少提供完整的可见过渡帧。
            elapsedTime += Mathf.Min(Time.unscaledDeltaTime, 1f / 30f);
            float progress = Mathf.Clamp01(elapsedTime / animationDuration);

            // 使用平滑插值函数（easeOutCubic）
            float smoothProgress = 1f - Mathf.Pow(1f - progress, 3f);

            // 更新每张卡牌的位置
            for (int i = 0; i < cards.Count; i++){
                if (cards[i] != null){
                    Vector2 currentPos = Vector2.Lerp(startPositions[i], targetPositions[i], smoothProgress);
                    cards[i].anchoredPosition = currentPos;
                }
            }
        }

        if (epoch != _handLayoutAnimEpoch) {
            yield break;
        }
        // 确保最终位置准确
        for (int i = 0; i < cards.Count; i++){
            if (cards[i] != null){
                cards[i].anchoredPosition = targetPositions[i];
            }
        }
    }

    /// <summary>
    /// 摸牌动画：从上方2个宽度向下滑动到原始位置，同时透明度从100到0
    /// 若 cardRect 在动画过程中被销毁（如重连/下一局清空手牌），会安全退出，避免 MissingReferenceException。
    /// </summary>
    private IEnumerator AnimateGetCard(RectTransform cardRect, Vector2 targetPosition)
    {
        if (cardRect == null) yield break;

        // 计算初始位置（上方2个宽度）
        Vector2 startPosition = targetPosition + new Vector2(0, 1.0f * tileCardWidth);

        // 设置初始位置和透明度
        cardRect.anchoredPosition = startPosition;
        if (cardRect == null) yield break;

        // 获取CanvasGroup组件控制透明度（如果没有则添加）
        CanvasGroup canvasGroup = cardRect.GetComponent<CanvasGroup>();
        if (canvasGroup == null)
        {
            canvasGroup = cardRect.gameObject.AddComponent<CanvasGroup>();
        }
        canvasGroup.alpha = 0.0f; // 初始透明度100%

        // 动画参数
        float animationDuration = 0.2f;
        float elapsedTime = 0f;

        // 动画循环
        while (elapsedTime < animationDuration)
        {
            if (cardRect == null) yield break; // 手牌容器被清空（重连/下一局）时安全退出
            if (changeHandCardQueue.Count > 0) break; // 有后续手牌变更（如立刻出牌/补花）时直接落位，避免出牌延迟
            elapsedTime += Time.deltaTime;
            float progress = Mathf.Clamp01(elapsedTime / animationDuration);

            // 位置插值：从上方滑动到目标位置
            cardRect.anchoredPosition = Vector2.Lerp(startPosition, targetPosition, progress);

            // 透明度插值：从100%到0%
            canvasGroup.alpha = Mathf.Lerp(0.0f, 1.0f, progress);

            yield return null; // 等待下一帧
        }

        // 确保最终位置和透明度准确
        if (cardRect == null) yield break;
        cardRect.anchoredPosition = targetPosition;
        canvasGroup.alpha = 1.0f;
    }

    /// <summary>
    /// 切牌删牌：本地 pending 实例 → 固定位置（须 tileId 一致）→ 同切型 tileId → 跨切型 → 任意 tileId。
    /// </summary>
    private bool TryRemoveCutHandCard(int tileId, bool isMoqie, int? cutTileIndex) {
        // 0. 本地已发出切牌的实例（收拢改 sibling 后仍认点的那张）
        for (int i = 0; i < handCardsContainer.childCount; i++) {
            TileCard tc = handCardsContainer.GetChild(i).GetComponent<TileCard>();
            if (tc != null && tc.pendingLocalCut && tc.tileId == tileId) {
                tc.pendingLocalCut = false;
                Destroyer.Instance.AddToDestroyer(tc.transform);
                return true;
            }
        }

        // 1. 固定位置（须 tileId 一致才删）
        if (isMoqie) {
            // 优先检查摸牌区标记牌，再检查最后一张牌（摸牌区的牌）
            TileCard drawTile = GetDrawTile();
            if (TryRemoveCutHandCardIfMatch(drawTile, tileId)) {
                return true;
            }
            if (handCardsContainer.childCount > 0) {
                Transform lastCard = handCardsContainer.GetChild(handCardsContainer.childCount - 1);
                if (TryRemoveCutHandCardIfMatch(lastCard.GetComponent<TileCard>(), tileId)) {
                    return true;
                }
            }
        }
        else if (cutTileIndex.HasValue
                 && cutTileIndex.Value >= 0
                 && cutTileIndex.Value < handCardsContainer.childCount) {
            Transform indexedChild = handCardsContainer.GetChild(cutTileIndex.Value);
            if (TryRemoveCutHandCardIfMatch(indexedChild.GetComponent<TileCard>(), tileId)) {
                return true;
            }
        }

        // 2. 同切型按 tileId 查找（多张同牌值时优先靠近 cut_tile_index）
        if (TryRemoveCutHandCardByTileId(tileId, isMoqie, cutTileIndex)) {
            return true;
        }

        // 3. 跨切型兜底（手切可从摸切区找，摸切也可从手切区找）
        if (TryRemoveCutHandCardByTileId(tileId, !isMoqie, cutTileIndex)) {
            Debug.LogWarning($"切牌跨类型兜底: tileId={tileId}, 请求={(isMoqie ? "摸切" : "手切")}");
            return true;
        }

        // 4. 如果摸牌区/手牌区都没找到，从全部手牌按 tileId 寻找(如果吃碰杠以后超时等)
        if (TryRemoveCutHandCardByTileId(tileId, null, cutTileIndex)) {
            Debug.LogWarning($"切牌最终兜底: tileId={tileId}");
            return true;
        }

        Debug.LogWarning($"切牌删牌失败: tileId={tileId}, moqie={isMoqie}, index={cutTileIndex}");
        return false;
    }

    /// <summary>
    /// 从手牌中按 tileId 删除一张（命中即停）。用于加杠等「必然只删一张」的场景：
    /// 判空跳过非 TileCard 子物体（理牌拖拽期间可能短暂存在），命中后立即返回，
    /// 避免原 foreach 边遍历边 SetParent 改集合、或空引用抛异常中断协程导致加杠牌残留手牌。
    /// </summary>
    private bool RemoveOneHandCardByTileId(int tileId) {
        for (int i = 0; i < handCardsContainer.childCount; i++) {
            Transform child = handCardsContainer.GetChild(i);
            TileCard tc = child.GetComponent<TileCard>();
            if (tc != null && tc.tileId == tileId) {
                Destroyer.Instance.AddToDestroyer(child);
                return true;
            }
        }
        Debug.LogWarning($"RemoveOneHandCardByTileId 未找到要删除的牌 tileId={tileId}");
        return false;
    }

    private bool TryRemoveCutHandCardIfMatch(TileCard card, int tileId) {
        if (card != null && card.tileId == tileId) {
            Destroyer.Instance.AddToDestroyer(card.transform);
            return true;
        }
        return false;
    }

    /// <param name="requireMoqie">true=摸切区(currentGetTile), false=手切区, null=不限</param>
    private bool TryRemoveCutHandCardByTileId(int tileId, bool? requireMoqie, int? preferIndex) {
        Transform bestChild = null;
        int bestDist = int.MaxValue;

        for (int i = 0; i < handCardsContainer.childCount; i++) {
            Transform child = handCardsContainer.GetChild(i);
            TileCard tc = child.GetComponent<TileCard>();
            if (tc == null || tc.tileId != tileId) {
                continue;
            }
            if (requireMoqie.HasValue && tc.currentGetTile != requireMoqie.Value) {
                continue;
            }

            if (!preferIndex.HasValue) {
                Destroyer.Instance.AddToDestroyer(child);
                return true;
            }

            int dist = Mathf.Abs(i - preferIndex.Value);
            if (dist < bestDist) {
                bestDist = dist;
                bestChild = child;
            }
        }

        if (bestChild != null) {
            Destroyer.Instance.AddToDestroyer(bestChild);
            return true;
        }
        return false;
    }
}
