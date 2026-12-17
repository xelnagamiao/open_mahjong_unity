using UnityEngine;
using UnityEngine.UI;

[DefaultExecutionOrder(30100)]
public sealed class DecisionHudLayout : MonoBehaviour {
    const float NormalScale = 1.12f;
    const float RowTop = 150.5f;
    const float EntranceDuration = .20f;
    const float TimerShiftInButtonWidths = .05f;
    CanvasGroup entranceGroup;
    float entranceStart;

    public void SlideIn() {
        if (!entranceGroup && !TryGetComponent(out entranceGroup))
            entranceGroup = gameObject.AddComponent<CanvasGroup>();
        entranceStart = Time.unscaledTime;
        entranceGroup.alpha = 0;
    }
    RectTransform row;
    HorizontalLayoutGroup strip;
    GridLayoutGroup gridLayout;
    public static void Track(RectTransform target) {
        if (!target || target.GetComponent<DecisionHudLayout>()) return;
        var fit = target.gameObject.AddComponent<DecisionHudLayout>();
        fit.row = target;
        fit.strip = target.GetComponent<HorizontalLayoutGroup>();
        fit.gridLayout = target.GetComponent<GridLayoutGroup>();
    }
    void LateUpdate() {
        if (!row || (!strip && !gridLayout) || !(row.parent is RectTransform parent)) return;
        float width = 0;
        int count = 0;
        for (int i = 0; i < row.childCount; i++) {
            var child = row.GetChild(i) as RectTransform;
            if (!child) continue;
            if (!child.gameObject.activeSelf) continue;
            count++;
            width += child.rect.width;
        }
        if (gridLayout) {
            count = Mathf.Min(count, gridLayout.constraintCount);
            width = count * gridLayout.cellSize.x + Mathf.Max(0, count-1) * gridLayout.spacing.x;
        } else width += Mathf.Max(0, count-1) * strip.spacing;
        float scale = Mathf.Min(NormalScale, parent.rect.width * (.744f - .235f) / Mathf.Max(1, width));
        float top = RowTop + (scale - NormalScale) * 105f;
        if (gridLayout) top += (gridLayout.cellSize.y + gridLayout.spacing.y) * scale;
        float slide = 0f;
        if (entranceGroup) {
            float t = Mathf.Clamp01((Time.unscaledTime - entranceStart) / EntranceDuration);
            float remaining = 1f - t;
            slide = 40f * remaining * remaining * remaining;
            entranceGroup.alpha = Mathf.SmoothStep(0f, 1f, t);
        }
        var position = new Vector2(slide, top);
        var size = new Vector3(scale, scale, 1);
        if (row.localScale != size) row.localScale = size;
        if (row.anchoredPosition != position) row.anchoredPosition = position;
    }
    public static void Apply(RectTransform timer, Transform actions, Transform dedicated, RectTransform actionButton) {
        if (timer) {
            timer.anchorMin = timer.anchorMax = new Vector2(.8466f, .5f);
            float shift = actionButton ? actionButton.rect.width * NormalScale * TimerShiftInButtonWidths : 0f;
            timer.anchoredPosition = new Vector2(-shift, 95.5f);
        }
        PlaceRow(actions as RectTransform, RowTop);
        var grid = dedicated ? dedicated.GetComponent<GridLayoutGroup>() : null;
        if (grid) {
            grid.childAlignment = TextAnchor.LowerRight;
            PlaceRow((RectTransform)dedicated, RowTop + (grid.cellSize.y + grid.spacing.y) * NormalScale);
        }
    }
    static void PlaceRow(RectTransform row, float top) {
        if (!row) return;
        row.anchorMin = row.anchorMax = new Vector2(.744f, .5f);
        row.pivot = Vector2.one;
        row.anchoredPosition = new Vector2(0, top);
        row.localScale = new Vector3(NormalScale, NormalScale, 1);
        Track(row);
    }
}
