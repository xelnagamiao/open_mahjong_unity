using System.Collections;
using UnityEngine;

public partial class Game3DManager : MonoBehaviour {
    private Transform discardLayoutCenter;

    // 固定完整手牌的参考中心，不随当前张数改变首槽，避免逐张发牌和鸣牌后归位时整排跳动。
    private Vector3 HandRowOrigin(Transform handPosition, Vector3 rowDirection) {
        float referenceHalfSpan = Mathf.Max(0, GetRevealedHandCardsPerRow() - 2) * 0.5f;
        return handPosition.position - rowDirection.normalized
            * (referenceHalfSpan * (HandColumnGap - HandAnchorColumnGap));
    }

    // 保留摸牌相对末张的分离距离；空主列沿用原来的首个摸牌槽距离。
    private float HandDrawSlotOffset(int mainCount, float separationInOriginalSteps = 2f) {
        return mainCount > 0
            ? (mainCount - 1) * handStep + separationInOriginalSteps * cardWidth
            : (separationInOriginalSteps - 1f) * cardWidth;
    }

    // 以标准六张牌的行中点对齐中心盘。只计算世界坐标，不移动锚点，避免重建牌河时累计偏移。
    // 立直横牌继续按半槽宽展开，不在每次插入时重新居中已经放好的牌。
    private Vector3 DiscardRowOrigin(Transform anchor, Vector3 rowDirection) {
        if (discardLayoutCenter == null && BoardCanvas.Instance != null) {
            discardLayoutCenter = BoardCanvas.Instance.transform.Find("ControlPanel -1");
        }
        Vector3 center;
        if (discardLayoutCenter != null) {
            center = discardLayoutCenter.position;
        }
        else if (selfPosPanel != null && leftPosPanel != null && topPosPanel != null && rightPosPanel != null
            && selfPosPanel.discardsPosition != null && leftPosPanel.discardsPosition != null
            && topPosPanel.discardsPosition != null && rightPosPanel.discardsPosition != null) {
            center = (selfPosPanel.discardsPosition.position + leftPosPanel.discardsPosition.position
                + topPosPanel.discardsPosition.position + rightPosPanel.discardsPosition.position) * 0.25f;
        }
        else {
            return anchor.position;
        }
        Vector3 direction = rowDirection.normalized;
        return anchor.position + direction * (Vector3.Dot(center - anchor.position, direction) - 2.5f * widthSpacing);
    }

    /// <summary>
    /// 单张牌沿 widthdirection 占用的槽宽。
    /// useHandSpacing：手牌/和牌倒牌用 handStep；河/补花用 widthSpacing。
    /// </summary>
    private float LayoutSlotWidth(bool isHorizontal, bool useHandSpacing) {
        if (useHandSpacing) {
            return isHorizontal ? handRowStep : handStep;
        }
        return isHorizontal ? heightSpacing : widthSpacing;
    }

    /// <summary>
    /// 计算当前位置在指定行的中心偏移。col=0 时 cumOffset 始终为 0。
    /// </summary>
    private float ComputeRowCenterOffset(
        Transform SetPosition,
        int rowStartIndex,
        int col,
        bool selfHorizontal,
        bool useHandSpacing = false) {
        if (col == 0) return 0f;
        float cumOffset = 0f;
        float prevSlotWidth = -1f;
        for (int j = 0; j < col; j++) {
            int childIndex = rowStartIndex + j;
            if (childIndex >= SetPosition.childCount) break;
            Tile3D prevTile = SetPosition.GetChild(childIndex).GetComponent<Tile3D>();
            bool prevHorizontal = prevTile != null && prevTile.isRiichiHorizontal;
            float prevWidth = LayoutSlotWidth(prevHorizontal, useHandSpacing);
            if (prevSlotWidth < 0f) { prevSlotWidth = prevWidth; continue; }
            cumOffset += 0.5f * (prevSlotWidth + prevWidth);
            prevSlotWidth = prevWidth;
        }
        cumOffset += 0.5f * (prevSlotWidth + LayoutSlotWidth(selfHorizontal, useHandSpacing));
        return cumOffset;
    }

    private Vector3 FlowerRowOrigin(Transform target) {
        // 关西最多拔四张北，整行避开本家操作栏和牌谱工具条。
        if (selfPosPanel != null && target == selfPosPanel.buhuaPosition &&
            RuleRegistry.CurrentSubRule == "riichi/kansai")
            return target.position - BackDirection.normalized * (1.45f * heightSpacing);
        return target.position;
    }

    // 落牌和自由模式落点提示共用同一套槽位计算，包含换行和河牌横置占宽。
    private Vector3 TableTileSlotPosition(Transform target, Vector3 rowDirection, Vector3 nextRowDirection,
        int cardsPerRow, bool isDiscard, bool horizontal) {
        int index = target.childCount;
        int row = index / cardsPerRow;
        int col = index % cardsPerRow;
        if (isDiscard) {
            GameRecordManager.ResolveActionRuleContext(null, null, out string roomRule, out string subRule);
            RuleManifest manifest = RuleRegistry.Resolve(roomRule, subRule) ?? RuleRegistry.Current;
            string layoutSubRule = string.IsNullOrEmpty(subRule) ? roomRule ?? RuleRegistry.CurrentSubRule : subRule;
            int firstTenTileRow = manifest?.FirstTenTileDiscardRow?.Invoke(layoutSubRule) ?? 0;
            if (firstTenTileRow > 0 && row >= firstTenTileRow - 1) {
                int firstRowIndex = firstTenTileRow - 1;
                int offset = index - firstRowIndex * cardsPerRow;
                row = firstRowIndex + offset / 10;
                col = offset % 10;
            }
        }
        Vector3 origin = isDiscard ? DiscardRowOrigin(target, rowDirection) : FlowerRowOrigin(target);
        return origin + rowDirection.normalized * ComputeRowCenterOffset(target, index - col, col, horizontal)
            + nextRowDirection.normalized * heightSpacing * row;
    }

    // 放置3D卡牌 id-位置-类型-玩家位置（协程版本）
    private IEnumerator Set3DTileCoroutine(int tileId, Transform SetPosition, string SetType, string PlayerPosition, bool isMoqie = false, bool isRiichi = false, bool fastForward = false, bool privateFace = false) {
        Debug.Log($"Set3DTileCoroutine:{tileId} {SetType}, {PlayerPosition}, riichi={isRiichi}");

        Vector3 currentPosition = SetPosition.position;
        Quaternion rotation = Quaternion.identity;

        // 获取不同玩家的相对右侧和相对下侧
        Vector3 widthdirection = Vector3.zero;
        Vector3 heightdirection = Vector3.zero;
        if (PlayerPosition == "self") {
            widthdirection = RightDirection;
            heightdirection = BackDirection;
            rotation = SelfTileWorldRotation(SetPosition);
        }
        else if (PlayerPosition == "left") {
            widthdirection = BackDirection;
            heightdirection = LeftDirection;
            rotation = Quaternion.Euler(90, 0, 90);
        }
        else if (PlayerPosition == "top") {
            widthdirection = LeftDirection;
            heightdirection = FrontDirection;
            rotation = Quaternion.Euler(90, 0, 0);
        }
        else if (PlayerPosition == "right") {
            widthdirection = FrontDirection;
            heightdirection = RightDirection;
            rotation = Quaternion.Euler(90, 0, 270);
        }

        // 立直横置：基础姿势再绕世界 Y 轴逆时针 90°，使长边沿 widthdirection 排布
        if (isRiichi && SetType == "Discard") {
            rotation = Quaternion.Euler(0, -90, 0) * rotation;
        }
        // 添加随机的 z 轴旋转（正负3度），模拟手牌排列的自然效果
        Vector3 euler = rotation.eulerAngles;
        euler.z += Random.Range(-3f, 3f);
        rotation = Quaternion.Euler(euler);

        int cardsPerRow;
        if (SetType == "Discard") {
            cardsPerRow = 6;
        }
        else if (SetType == "Buhua") {
            cardsPerRow = 4;
        }
        else {
            Debug.LogError($"SetType {SetType} 错误");
            cardsPerRow = 10;
        }

        bool useHorizontalLayout = isRiichi && SetType == "Discard";
        currentPosition = TableTileSlotPosition(SetPosition, widthdirection, heightdirection,
            cardsPerRow, SetType == "Discard", useHorizontalLayout);

        currentPosition = PlaceTileOnTable(currentPosition, rotation);
        Debug.Log($"创建卡片 {SetPosition.childCount}, 牌ID: {tileId}");
        GameObject cardObj = (tileId == 0 ? MahjongObjectPool.Instance.SpawnBlankTile(currentPosition, rotation) : MahjongObjectPool.Instance.Spawn(tileId, currentPosition, rotation));
        if (cardObj == null) {
            Debug.LogError($"无法从对象池获取牌: {tileId}");
            yield break;
        }
        if (SetType == "Discard") {
            // 登记为该家最新弃牌对象：鸣牌认走时直接用此确切对象，避免河里同类牌歧义。
            RegisterLastDiscard(PlayerPosition, cardObj, tileId);
        }
        // 翻面基准是局部旋转，须在最终父节点下缓存，避免后续翻面把平放牌转进桌面。
        TableWorldObjectMount.AttachPreservingWorld(cardObj.transform, SetPosition);
        // 立直横置标记写入 Tile3D，归还对象池时会被清掉
        Tile3D tile3D = cardObj.GetComponent<Tile3D>();
        if (tile3D != null) {
            tile3D.isRiichiHorizontal = useHorizontalLayout;
            tile3D.SetConcealedFaceDown(privateFace || tileId == 0);
        }
        cardObj.name = $"Card_{SetPosition.childCount}";

        Card3DHoverManager.Instance.RegisterCard(cardObj, privateFace ? 0 : tileId);

        if (isMoqie) {
            Card3DHoverManager.Instance.SetCardGrayOverlay(cardObj, Card3DHoverManager.Instance.MoqieOverlayColor, Card3DHoverManager.Instance.MoqieOverlayIntensity);
        }

        if (fastForward) {
            StopDiscardMoveCoroutine(PlayerPosition);
            cardObj.transform.position = currentPosition;
            yield break;
        }

        Vector3 startPosition = GetLastRemovePos(PlayerPosition);
        if (PlayerPosition == "self") {
            startPosition = selfPosPanel.outputPos != null ? selfPosPanel.outputPos.position : selfPosPanel.cardsPosition.position;
        }

        if (SetType == "Discard") {
            // 正常出牌已按玩家串行；仍保留定向取消，供鸣牌取走河牌及重建使用。
            StopDiscardMoveCoroutine(PlayerPosition);
            bool moveCompleted = false;
            Coroutine moveCo = StartCoroutine(MoveCardFromRemovePosition(cardObj, currentPosition, startPosition, () => {
                moveCompleted = true;
            }));
            _discardMoveCoroutinesByPlayer[PlayerPosition] = moveCo;
            // Unity 中 yield return 一个被 StopCoroutine 停掉的协程可能不再恢复。
            // 同时等待自然完成或登记被取消，确保吃碰取走飞牌后同家队列仍可继续。
            while (!moveCompleted
                && _discardMoveCoroutinesByPlayer.TryGetValue(PlayerPosition, out Coroutine activeMove)
                && activeMove == moveCo) {
                yield return null;
            }
            if (_discardMoveCoroutinesByPlayer.TryGetValue(PlayerPosition, out Coroutine cur) && cur == moveCo) {
                _discardMoveCoroutinesByPlayer[PlayerPosition] = null;
            }
        }
        else {
            yield return StartCoroutine(MoveCardFromRemovePosition(cardObj, currentPosition, startPosition));
        }
    }

    // 放置3D卡牌 id-位置-类型-玩家位置
    internal void Set3DTile(int tileId, Transform SetPosition, string SetType, string PlayerPosition, bool isMoqie = false, bool isRiichi = false, bool usePresentationCopy = false, bool privateFace = false) {
        Debug.Log($"Set3DTile:{tileId} {SetType}, {PlayerPosition}, riichi={isRiichi}");

        Vector3 currentPosition = SetPosition.position;
        Quaternion rotation = Quaternion.identity;
        bool isRecordSet = SetType == "Record";

        Vector3 widthdirection = Vector3.zero;
        Vector3 heightdirection = Vector3.zero;
        if (PlayerPosition == "self") {
            widthdirection = RightDirection;
            heightdirection = BackDirection;
            rotation = isRecordSet ? RecordHandTileRotation(PlayerPosition) : SelfTileWorldRotation(SetPosition);
        }
        else if (PlayerPosition == "left") {
            widthdirection = BackDirection;
            heightdirection = LeftDirection;
            rotation = isRecordSet ? RecordHandTileRotation(PlayerPosition) : Quaternion.Euler(90, 0, 90);
        }
        else if (PlayerPosition == "top") {
            widthdirection = LeftDirection;
            heightdirection = FrontDirection;
            rotation = isRecordSet ? RecordHandTileRotation(PlayerPosition) : Quaternion.Euler(90, 0, 0);
        }
        else if (PlayerPosition == "right") {
            widthdirection = FrontDirection;
            heightdirection = RightDirection;
            rotation = isRecordSet ? RecordHandTileRotation(PlayerPosition) : Quaternion.Euler(90, 0, 270);
        }
        bool isDiscardLike = SetType == "Discard" || SetType == "DiscardWithoutAnimation";
        if (isRiichi && isDiscardLike) {
            rotation = Quaternion.Euler(0, -90, 0) * rotation;
        }
        if (!isRecordSet) {
            Vector3 euler = rotation.eulerAngles;
            euler.z += Random.Range(-2f, 2f);
            rotation = Quaternion.Euler(euler);
        }

        int cardsPerRow;
        if (isDiscardLike) {
            cardsPerRow = 6;
        }
        else if (SetType == "Buhua" || SetType == "BuhuaWithoutAnimation") {
            cardsPerRow = 4;
        }
        else if (SetType == "Record") {
            cardsPerRow = GetRevealedHandCardsPerRow();
        }
        else {
            Debug.LogError($"SetType {SetType} 错误");
            cardsPerRow = 10;
        }

        bool useHorizontalLayout = isRiichi && isDiscardLike;
        if (isRecordSet) {
            int row = SetPosition.childCount / cardsPerRow;
            int col = SetPosition.childCount % cardsPerRow;
            currentPosition = HandRowOrigin(SetPosition, widthdirection)
                + widthdirection.normalized * ComputeRowCenterOffset(SetPosition, row * cardsPerRow, col, useHorizontalLayout, true)
                + heightdirection.normalized * handRowStep * row;
        } else {
            currentPosition = TableTileSlotPosition(SetPosition, widthdirection, heightdirection,
                cardsPerRow, isDiscardLike, useHorizontalLayout);
        }

        currentPosition = PlaceTileOnTable(currentPosition, rotation);
        Debug.Log($"创建卡片 {SetPosition.childCount}, 牌ID: {tileId}");
        // 血流花区存放历次和牌标记，多响时同一张牌会出现多份展示副本。
        GameRecordManager.ResolveActionRuleContext(null, null, out _, out string presentationSubRule);
        bool xueliuMarker = (SetType == "Buhua" || SetType == "BuhuaWithoutAnimation")
            && SichuanLobby.IsXueliu(presentationSubRule);
        GameObject cardObj = (usePresentationCopy || xueliuMarker)
            ? MahjongObjectPool.Instance.SpawnPresentationTile(tileId, currentPosition, rotation)
            : (tileId == 0 ? MahjongObjectPool.Instance.SpawnBlankTile(currentPosition, rotation) : MahjongObjectPool.Instance.Spawn(tileId, currentPosition, rotation));
        if (cardObj == null) {
            Debug.LogError($"无法从对象池获取牌: {tileId}");
            return;
        }
        if (isDiscardLike) {
            // 牌谱重建/重连无动画弃牌也须登记，否则荣和/鸣牌认不到河牌。
            RegisterLastDiscard(PlayerPosition, cardObj, tileId);
        }
        // 与动画放牌保持相同顺序；重连和牌谱中的反复翻面也使用这个基准。
        TableWorldObjectMount.AttachPreservingWorld(cardObj.transform, SetPosition);
        Tile3D tile3D = cardObj.GetComponent<Tile3D>();
        if (tile3D != null) {
            tile3D.isRiichiHorizontal = useHorizontalLayout;
            tile3D.SetConcealedFaceDown(privateFace || tileId == 0);
        }
        // 和牌倒牌立牌姿态：牌背统一转 180°（回收时由 Tile3D 复位）。
        if (isRecordSet && tile3D != null) {
            tile3D.SetBackOrientationUpright();
        }
        cardObj.name = $"Card_{SetPosition.childCount}";

        Card3DHoverManager.Instance.RegisterCard(cardObj, privateFace ? 0 : tileId);

        if (isMoqie) {
            Card3DHoverManager.Instance.SetCardGrayOverlay(cardObj, Card3DHoverManager.Instance.MoqieOverlayColor, Card3DHoverManager.Instance.MoqieOverlayIntensity);
        }

        if (isRecordSet) {
            cardObj.transform.position = currentPosition;
        }
    }
}
