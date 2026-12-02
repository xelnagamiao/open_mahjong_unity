using System.Collections;
using System.Collections.Generic;
using Riichi;
using UnityEngine;

/// <summary>
/// 牌谱/观战展开明牌：独立摸牌区、手切/摸切/手补/摸补/手杠/摸杠区分；出牌后归并摸牌并排序。
/// </summary>
public partial class Game3DManager {
    /// <summary>主列末张与摸牌区间隔（对齐 2D 摸牌区 half-gap）。</summary>
    private const float RecordDrawSlotGapFactor = 0.5f;

    /// <summary>翻癞子这一静默步骤没有摸打动画；就地重排展开的主列，保持摸牌/和牌张独立。</summary>
    public void RefreshRecordJokerHandOrder() {
        if (GameRecordManager.Instance == null || !GameRecordManager.Instance.gameObject.activeSelf) return;
        foreach (string position in new[] { "left", "top", "right" }) {
            Transform row = GetPosPanel(position)?.ShowCardsPosition;
            if (row == null || !TryGetRecordShowHandLayout(position, out Vector3 direction, out Quaternion rotation)) continue;
            var main = new List<Transform>();
            foreach (Transform card in row) {
                Tile3D tile = card.GetComponent<Tile3D>();
                if (tile != null && !tile.isRecordDrawSlotPinned) main.Add(card);
            }
            TileIdOrder.SortHand(main, card => card.GetComponent<Tile3D>().GetTileId());
            Vector3 origin = HandRowOrigin(row, direction);
            for (int i = 0; i < main.Count; i++) {
                main[i].SetSiblingIndex(i);
                main[i].position = PlaceTileOnTable(origin + direction.normalized * handStep * i, rotation);
            }
        }
    }

    private bool TryGetRecordShowHandLayout(string playerPosition, out Vector3 direction, out Quaternion rotation) {
        direction = Vector3.zero;
        rotation = Quaternion.identity;
        if (playerPosition == "left") {
            direction = BackDirection;
            rotation = RiverTileWorldRotation("left");
            return true;
        }
        if (playerPosition == "top") {
            direction = LeftDirection;
            rotation = RiverTileWorldRotation("top");
            return true;
        }
        if (playerPosition == "right") {
            direction = FrontDirection;
            rotation = RiverTileWorldRotation("right");
            return true;
        }
        return false;
    }

    private static Tile3D GetRecordShowDrawTile3D(Transform showCards) {
        if (showCards == null) return null;
        for (int i = 0; i < showCards.childCount; i++) {
            Tile3D tile3D = showCards.GetChild(i).GetComponent<Tile3D>();
            if (tile3D != null && tile3D.isRecordDrawSlotPinned) {
                return tile3D;
            }
        }
        return null;
    }

    private void ComputeRecordShowTargetPositions(
        Transform showCardsPosition,
        Vector3 direction,
        int mainCount,
        bool hasDraw,
        Quaternion rotation,
        out List<Vector3> mainPositions,
        out Vector3? drawPosition) {
        mainPositions = new List<Vector3>(mainCount);
        Vector3 dir = direction.normalized;
        Vector3 startPos = HandRowOrigin(showCardsPosition, dir);
        float step = handStep;
        for (int i = 0; i < mainCount; i++) {
            mainPositions.Add(PlaceTileOnTable(startPos + dir * step * i, rotation));
        }
        if (hasDraw) {
            float drawOffset = HandDrawSlotOffset(mainCount, 1f + RecordDrawSlotGapFactor);
            drawPosition = PlaceTileOnTable(startPos + dir * drawOffset, rotation);
        } else {
            drawPosition = null;
        }
    }

    private static bool RecordShowTileIdMatches(Tile3D tile3D, int tileId) {
        if (tile3D == null) return false;
        if (tileId < 10) return true;
        return tile3D.GetTileId() == tileId;
    }

    private void ClearRecordPlayerDrawSlotState(string playerPosition) {
        if (GameRecordManager.Instance == null) return;
        if (!GameRecordManager.Instance.recordPlayer_to_info.TryGetValue(playerPosition, out GameRecordManager.RecordPlayer player)) {
            return;
        }
        player.showHandDrawSlotActive = false;
    }

    private System.Collections.IEnumerable LayRecordShowHandTiles(string playerPosition, Transform showCardsPosition, IList<int> handTiles, bool pinLastAsDraw, bool ronPresentationCopy) {
        if (!TryGetRecordShowHandLayout(playerPosition, out Vector3 direction, out Quaternion rotation)) yield break;

        // 摸牌巡(showHandDrawSlotActive)时，真正的摸入张是 tileList 的最后一个元素（d/gd/bd 行动 Add 入尾），
        // 不能随主列一起排序——否则排序后的末张会被误当作摸入张，导致自摸和牌张错位（如摸 2m 却把 9s 钉到摸牌区）。
        bool hasDraw = pinLastAsDraw && handTiles.Count > 0;
        int drawTileId = hasDraw ? handTiles[handTiles.Count - 1] : 0;

        List<int> mainTiles = new List<int>(hasDraw ? handTiles.Count - 1 : handTiles.Count);
        int mainSourceCount = hasDraw ? handTiles.Count - 1 : handTiles.Count;
        for (int i = 0; i < mainSourceCount; i++) {
            mainTiles.Add(handTiles[i]);
        }
        var realtime = GameRecordManager.Instance?.GetWashizuRecordLayout(playerPosition, true);
        if (realtime != null) {
            // The draw may have been merged into the middle of a manually arranged hand.
            hasDraw = realtime.draw_pinned && realtime.drawn_key != 0;
            mainTiles = new List<int>(realtime.tiles);
            if (hasDraw) { drawTileId = mainTiles[mainTiles.Count - 1]; mainTiles.RemoveAt(mainTiles.Count - 1); }
        } else TileIdOrder.SortHand(mainTiles);

        int mainCount = mainTiles.Count;
        ComputeRecordShowTargetPositions(showCardsPosition, direction, mainCount, hasDraw, rotation,
            out List<Vector3> mainPositions, out Vector3? drawPosition);

        for (int i = 0; i < mainCount; i++) {
            GameObject cardObj = MahjongObjectPool.Instance.Spawn(mainTiles[i], mainPositions[i], rotation);
            if (cardObj == null) continue;
            TableWorldObjectMount.AttachPreservingWorld(cardObj.transform, showCardsPosition);
            cardObj.name = $"RecordShow_{i}";

            Card3DHoverManager.Instance.RegisterCard(cardObj, mainTiles[i]);
            yield return null;

        }

        if (hasDraw && drawPosition.HasValue) {
            // 荣和张仍在牌河或抢杠来源处，手牌中的展示不能再借用一张实体牌。
            GameObject drawObj = ronPresentationCopy
                ? MahjongObjectPool.Instance.SpawnPresentationTile(drawTileId, drawPosition.Value, rotation)
                : MahjongObjectPool.Instance.Spawn(drawTileId, drawPosition.Value, rotation);
            if (drawObj != null) {
                TableWorldObjectMount.AttachPreservingWorld(drawObj.transform, showCardsPosition);
                drawObj.name = "RecordGet_Draw";
                Tile3D drawTile3D = drawObj.GetComponent<Tile3D>();
                if (drawTile3D != null) {
                    drawTile3D.isRecordDrawSlotPinned = true;
                }

                Card3DHoverManager.Instance.RegisterCard(drawObj, drawTileId);

            }
        }
    }

    /// <summary>
    /// 牌谱展开模式：在独立摸牌区放置摸到的牌（不排序主列，对齐对局 GetCard）。
    /// </summary>
    private IEnumerator RecordShowCardGetCoroutine(string playerPosition, int tileId) {
        PosPanel3D panel = GetPosPanel(playerPosition);
        Transform showCards = panel.ShowCardsPosition;
        if (!TryGetRecordShowHandLayout(playerPosition, out Vector3 direction, out Quaternion rotation)) yield break;

        HandDrawReflow reflow = PrepareHandDrawReflow(playerPosition, showCards, direction);
        Vector3? drawPosition = ComputeRecordShowDrawSlotPosition(showCards, direction, rotation);
        Vector3 spawnPosition = drawPosition ?? PlaceTileOnTable(HandRowOrigin(showCards, direction), rotation);

        GameObject cardObj = MahjongObjectPool.Instance.Spawn(tileId, spawnPosition, rotation);
        if (cardObj == null) yield break;

        TableWorldObjectMount.AttachPreservingWorld(cardObj.transform, showCards);
        cardObj.name = "RecordGet_Draw";
        Tile3D tile3D = cardObj.GetComponent<Tile3D>();
        if (tile3D != null) {
            tile3D.isRecordDrawSlotPinned = true;
        }

        Card3DHoverManager.Instance.RegisterCard(cardObj, tileId);

        StartHandDrawReflow(playerPosition, reflow);
        yield return null;
    }

    private Vector3? ComputeRecordShowDrawSlotPosition(Transform showCards, Vector3 direction, Quaternion rotation) {
        if (showCards == null) return null;
        int mainCount = 0;
        for (int i = 0; i < showCards.childCount; i++) {
            Tile3D tile3D = showCards.GetChild(i).GetComponent<Tile3D>();
            if (tile3D != null && !tile3D.isRecordDrawSlotPinned) {
                mainCount++;
            }
        }
        Vector3 startPos = HandRowOrigin(showCards, direction);
        float drawOffset = HandDrawSlotOffset(mainCount, 1f + RecordDrawSlotGapFactor);
        return PlaceTileOnTable(startPos + direction.normalized * drawOffset, rotation);
    }

    /// <summary>
    /// 出牌/手补/鸣牌后：摸牌张归并进主列，全体按 tileId 排序并动画归位（对齐对局 RearrangeHandCardsWithAnimation）。
    /// </summary>
    private IEnumerator RearrangeRecordShowMergeAllWithAnimation(Transform showCardsPosition, string playerPosition, bool preserveDrawSource = false) {
        if (showCardsPosition == null || showCardsPosition.childCount == 0) yield break;
        if (!TryGetRecordShowHandLayout(playerPosition, out Vector3 direction, out Quaternion rotation)) yield break;

        if (!preserveDrawSource) ClearRecordPlayerDrawSlotState(playerPosition);

        List<Transform> allCards = new List<Transform>();
        for (int i = 0; i < showCardsPosition.childCount; i++) {
            allCards.Add(showCardsPosition.GetChild(i));
        }
        foreach (Transform card in allCards) {
            Tile3D tile3D = card.GetComponent<Tile3D>();
            if (tile3D != null) {
                tile3D.isRecordDrawSlotPinned = false;
            }
        }

        if (!WashizuTile.IsRealtimeHandOrder)
            TileIdOrder.SortHand(allCards, card => card.GetComponent<Tile3D>()?.GetTileId() ?? 0);

        Vector3 startPos = HandRowOrigin(showCardsPosition, direction);
        float step = handStep;
        List<Vector3> targetPositions = new List<Vector3>(allCards.Count);
        Vector3 dir = direction.normalized;
        for (int i = 0; i < allCards.Count; i++) {
            targetPositions.Add(PlaceTileOnTable(startPos + dir * step * i, rotation));
        }

        yield return StartCoroutine(Animate3DCardsToPositions(allCards, targetPositions, showCardsPosition));
    }

    /// <summary>
    /// 牌谱展开模式：删除一张手牌。
    /// fromDrawSlot=true 表示摸切/摸补/摸杠，仅从摸牌区删除；false 表示手切/手补/手杠，从主列删除。
    /// </summary>
    private IEnumerator RemoveRecordShowHandCardCoroutine(Transform showCardsPosition, int tileId, bool fromDrawSlot, string playerPosition) {
        StopHandDrawReflow(playerPosition, finish: true);
        if (showCardsPosition.childCount == 0) {
            yield break;
        }

        Transform targetCard = FindRemovedWashizuTile(playerPosition, showCardsPosition, tileId);
        if (targetCard == null && fromDrawSlot) {
            Tile3D drawTile = GetRecordShowDrawTile3D(showCardsPosition);
            if (drawTile != null && RecordShowTileIdMatches(drawTile, tileId)) {
                targetCard = drawTile.transform;
            }
        } else if (targetCard == null) {
            for (int i = 0; i < showCardsPosition.childCount; i++) {
                Transform child = showCardsPosition.GetChild(i);
                Tile3D tile3D = child.GetComponent<Tile3D>();
                if (tile3D != null && !tile3D.isRecordDrawSlotPinned && RecordShowTileIdMatches(tile3D, tileId)) {
                    targetCard = child;
                    break;
                }
            }
        }

        // 长沙杠后可同时摸入多张牌：摸切牌未必是最后一张摸牌。
        // 先按牌面找回实际牌张，再为未知手牌使用位置兜底。
        if (targetCard == null) {
            for (int i = showCardsPosition.childCount - 1; i >= 0; i--) {
                Tile3D tile3D = showCardsPosition.GetChild(i).GetComponent<Tile3D>();
                if (tile3D != null && RecordShowTileIdMatches(tile3D, tileId)) {
                    targetCard = tile3D.transform;
                    break;
                }
            }
        }

        if (targetCard == null) {
            for (int i = showCardsPosition.childCount - 1; i >= 0; i--) {
                Transform child = showCardsPosition.GetChild(i);
                Tile3D tile3D = child.GetComponent<Tile3D>();
                if (tile3D == null) continue;
                if (fromDrawSlot == tile3D.isRecordDrawSlotPinned) {
                    targetCard = child;
                    break;
                }
            }
        }

        if (targetCard == null) {
            yield break;
        }

        Tile3D removedTile = targetCard.GetComponent<Tile3D>();
        if (removedTile != null) {
            removedTile.isRecordDrawSlotPinned = false;
        }
        SetLastRemovePos(playerPosition, targetCard.position);
        MahjongObjectPool.Instance.Return(-1, targetCard.gameObject);
        yield return null;
    }

    /// <summary>
    /// 牌谱展开模式：根据组合掩码从 ShowCardsPosition 中删除指定手牌（跳过 flag=1 河牌来源位）。
    /// </summary>
    private IEnumerator RemoveRecordShowHandCardsByMaskCoroutine(Transform showCardsPosition, int[] combinationMask, string playerPosition) {
        StopHandDrawReflow(playerPosition, finish: true);
        if (showCardsPosition == null || combinationMask == null) yield break;

        List<int> tilesToRemove = new List<int>();
        for (int i = 0; i + 1 < combinationMask.Length; i += 2) {
            int flag = combinationMask[i];
            int tid = combinationMask[i + 1];
            if (flag != 1 && !MeldStackLayout.IsStack(flag) && tid >= 10) {
                tilesToRemove.Add(tid);
            }
        }

        foreach (int tileId in tilesToRemove) {
            bool removed = false;
            for (int pass = 0; pass < 2 && !removed; pass++) {
                bool preferDraw = pass == 0 && GetRecordShowDrawTile3D(showCardsPosition) != null;
                for (int i = 0; i < showCardsPosition.childCount; i++) {
                    Transform child = showCardsPosition.GetChild(i);
                    Tile3D tile3D = child.GetComponent<Tile3D>();
                    if (tile3D == null) continue;
                    if (preferDraw != tile3D.isRecordDrawSlotPinned) continue;
                    if (!RecordShowTileIdMatches(tile3D, tileId)
                        && !WashizuTile.SameCopyKind(tile3D.GetTileId(), tileId)) {
                        continue;
                    }
                    if (tile3D.isRecordDrawSlotPinned) {
                        tile3D.isRecordDrawSlotPinned = false;
                    }
                    SetLastRemovePos(playerPosition, child.position);
                    MahjongObjectPool.Instance.Return(-1, child.gameObject);
                    removed = true;
                    break;
                }
            }
        }

        yield return null;
    }

    /// <summary>牌谱展开明牌·国标：和牌张移入摸牌区（自摸取自手牌，荣和取自河牌）。</summary>
    private IEnumerator CoRecordShowCardsGuobiaoWinTileToDrawSlot(HepaiPresentationRequest request) {
        if (request == null) yield break;

        string pos = request.WinnerPosition;
        int winTileId = request.HepaiTile >= 10
            ? request.HepaiTile
            : (request.HepaiPlayerHand != null && request.HepaiPlayerHand.Length > 0
                ? request.HepaiPlayerHand[request.HepaiPlayerHand.Length - 1]
                : 0);
        if (winTileId < 10) yield break;

        PosPanel3D panel = GetPosPanel(pos);
        Transform showCards = panel?.ShowCardsPosition;
        if (showCards == null || !TryGetRecordShowHandLayout(pos, out Vector3 direction, out Quaternion rotation)) {
            yield break;
        }

        bool isSelfDraw = request.HuClass == "hu_self";
        GameObject winObj = null;

        if (isSelfDraw) {
            winObj = TryDetachRecordShowHandTileForWin(showCards, winTileId);
        } else {
            Tile3D existingDraw = GetRecordShowDrawTile3D(showCards);
            if (existingDraw != null) {
                MahjongObjectPool.Instance.Return(-1, existingDraw.gameObject);
            }
            if (!request.KeepRonDiscardForLaterWinner && !RecordRonSourceAlreadyPresented(request))
                winObj = TryTakeLastDiscardObjectForRon(winTileId, request.DiscardPlayerPosition);
        }

        Vector3? endPos = ComputeRecordShowDrawSlotPosition(showCards, direction, rotation);
        if (!endPos.HasValue) yield break;

        if (winObj == null) {
            Vector3 spawnPos = isSelfDraw ? PlaceTileOnTable(showCards.position, rotation) : endPos.Value;
            // 多家点和共用一张实体河牌；后续赢家只需要展示副本。
            winObj = isSelfDraw ? MahjongObjectPool.Instance.Spawn(winTileId, spawnPos, rotation)
                : MahjongObjectPool.Instance.SpawnPresentationTile(winTileId, spawnPos, rotation);
        }
        if (winObj == null) yield break;

        TableWorldObjectMount.AttachPreservingWorld(winObj.transform, showCards);
        winObj.name = "RecordGet_Draw";

        Tile3D tile3D = winObj.GetComponent<Tile3D>();
        if (tile3D != null) {
            tile3D.isRecordDrawSlotPinned = true;
        }

        Card3DHoverManager.Instance.RegisterCard(winObj, winTileId);

        Vector3 startPos = winObj.transform.position;
        Quaternion startRot = winObj.transform.rotation;
        if (Vector3.Distance(startPos, endPos.Value) > 0.01f
            || Quaternion.Angle(startRot, rotation) > 0.1f) {
            yield return CoLerpTransform(winObj.transform, startPos, startRot, endPos.Value, rotation, HepaiRevealTiming.TravelSeconds);
        } else {
            winObj.transform.SetPositionAndRotation(endPos.Value, rotation);
        }

        if (GameRecordManager.Instance != null
            && GameRecordManager.Instance.recordPlayer_to_info.TryGetValue(pos, out GameRecordManager.RecordPlayer rp)) {
            rp.showHandDrawSlotActive = true;
        }
    }

    private GameObject TryDetachRecordShowHandTileForWin(Transform showCards, int winTileId) {
        if (showCards == null) return null;

        Tile3D drawTile = GetRecordShowDrawTile3D(showCards);
        if (drawTile != null && RecordShowTileIdMatches(drawTile, winTileId)) {
            return drawTile.gameObject;
        }

        for (int i = showCards.childCount - 1; i >= 0; i--) {
            Tile3D tile3D = showCards.GetChild(i).GetComponent<Tile3D>();
            if (tile3D == null || tile3D.isRecordDrawSlotPinned) continue;
            if (!RecordShowTileIdMatches(tile3D, winTileId)) continue;
            return tile3D.gameObject;
        }

        return null;
    }
}
