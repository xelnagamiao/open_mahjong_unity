using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public partial class Game3DManager : MonoBehaviour {
    /// <summary>
    /// 卡牌从删除位置移动到目标位置的动画
    /// </summary>
    private IEnumerator MoveCardFromRemovePosition(GameObject cardObj, Vector3 targetPosition, Vector3 startPosition, System.Action onCompleted = null) {
        if (startPosition == Vector3.zero) {
            onCompleted?.Invoke();
            yield break;
        }

        cardObj.transform.position = startPosition;
        yield return null;

        float duration = 0.3f; // 调整补花飞牌时长时，同步服务端 OpeningFlowerTiming.FLY_SECONDS。
        float elapsed = 0f;
        while (elapsed < duration) {
            elapsed += Time.deltaTime;
            float t = elapsed / duration;
            float smoothT = 1f - Mathf.Pow(1f - t, 3f);
            cardObj.transform.position = Vector3.Lerp(startPosition, targetPosition, smoothT);
            yield return null;
        }
        cardObj.transform.position = targetPosition;
        onCompleted?.Invoke();
    }

    /// <summary>
    /// 卡牌移动动画：将物体移动鸣牌预备位左侧，然后线性移回原位
    /// </summary>
    private IEnumerator MoveCardAnimationCore(GameObject targetObj, Vector3 direction, float cardWidth, string playerPosition, bool trackRemovePosition = true) {
        if (targetObj == null) yield break;

        Vector3 originalPosition = targetObj.transform.position;
        Vector3 targetPosition = originalPosition + direction * (cardWidth * 3f);
        // 备用 101/102 是展示副本，其入场动画不能覆盖实体牌的删牌起点。
        if (trackRemovePosition) SetLastRemovePos(playerPosition, originalPosition);

        targetObj.transform.position = targetPosition;
        yield return null;
        yield return new WaitForSeconds(0.1f);

        float duration = 0.15f;
        float elapsed = 0f;
        while (elapsed < duration) {
            elapsed += Time.deltaTime;
            float t = elapsed / duration;
            targetObj.transform.position = Vector3.Lerp(targetPosition, originalPosition, t);
            yield return null;
        }
        targetObj.transform.position = originalPosition;
    }

    /// <summary>
    /// 3D卡牌移动动画协程。
    /// expectedParent 不为空时，每帧跳过已被其他协程「抢走」的牌（归还对象池→失活，或已被移入副露区→换父），
    /// 避免补花/出牌的收拢动画在与吃碰动画重叠时，把对象池里同一张牌从副露/删除处拖回手牌造成残留多牌。
    /// </summary>
    private IEnumerator Animate3DCardsToPositions(List<Transform> cards, List<Vector3> targetPositions, Transform expectedParent = null) {
        int generation = _handAnimationGeneration;
        float animationDuration = 0.3f; // 调整手牌收拢时长时，同步服务端 OpeningFlowerTiming.ARRANGE_SECONDS。
        float elapsedTime = 0f;

        List<Vector3> startPositions = new List<Vector3>();
        for (int i = 0; i < cards.Count; i++) {
            startPositions.Add(cards[i] != null ? cards[i].position : Vector3.zero);
        }

        while (elapsedTime < animationDuration) {
            // 重建手牌可能立刻复用同一批池对象，不能只凭存活和父节点判断旧动画仍有效。
            if (generation != _handAnimationGeneration) yield break;
            elapsedTime += Time.deltaTime;
            float progress = elapsedTime / animationDuration;
            float smoothProgress = 1f - Mathf.Pow(1f - progress, 3f);

            for (int i = 0; i < cards.Count; i++) {
                if (IsCardDrivable(cards[i], expectedParent)) {
                    Vector3 currentPos = Vector3.Lerp(startPositions[i], targetPositions[i], smoothProgress);
                    cards[i].position = currentPos;
                }
            }
            yield return null;
        }

        if (generation != _handAnimationGeneration) yield break;
        for (int i = 0; i < cards.Count; i++) {
            if (IsCardDrivable(cards[i], expectedParent)) {
                cards[i].position = targetPositions[i];
            }
        }
    }

    /// <summary>当前协程是否仍可驱动该牌：对象存活、激活，且（指定时）父节点仍是预期容器。</summary>
    private static bool IsCardDrivable(Transform card, Transform expectedParent) {
        if (card == null || !card.gameObject.activeInHierarchy) {
            return false;
        }
        if (expectedParent != null && card.parent != expectedParent) {
            return false;
        }
        return true;
    }
}
