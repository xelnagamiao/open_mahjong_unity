using UnityEngine;

// The anchor still belongs to the table. Measure in screen space so the studio's
// camera-independent, normalized offsets also work at other aspect ratios.
public sealed class TableSeatActionEffect : MonoBehaviour
{
    public string ActionId { get; private set; }
    public string SourceCaption { get; private set; }
    public bool IsFlowerGroup { get; private set; }
    RectTransform anchor, rect;
    Canvas canvas;
    CanvasGroup opacity;
    TableActionEffectView view;
    bool slide;
    Color ink, ground;
    Vector3 origin;
    Vector2 offset;
    int seat;
    float start;

    internal static bool TryExtendFlower(RectTransform anchor, TableActionCatalog.Action action, string caption)
    {
        if (!anchor || action == null || TableActionAppearance.GroupFor(action) != ActionButtonVisualRegistry.Group.Flower)
            return false;
        foreach (var existing in anchor.GetComponentsInChildren<TableSeatActionEffect>(false))
        {
            if (existing && existing.IsFlowerGroup && existing.ActionId == action.Id && existing.SourceCaption == caption)
            {
                float now = Time.unscaledTime;
                existing.start = now - Mathf.Min(now - existing.start, .12f);
                existing.LateUpdate();
                return true;
            }
        }
        return false;
    }

    internal static bool TryPlay(RectTransform anchor, Vector3 origin, int seat, TableActionCatalog.Action action, string caption, string rule)
    {
        if (!anchor || action == null) return false;
        var group = TableActionAppearance.GroupFor(action);
        var rootCanvas = anchor.GetComponentInParent<Canvas>()?.rootCanvas;
        if (!rootCanvas) return false;

        var view = TableActionEffectView.Create(anchor, "Action-" + action.Id, 1);
        view.gameObject.SetActive(false);
        try
        {
            TableActionAppearance.Draw(view, action, caption, rule);
            var effect = view.gameObject.AddComponent<TableSeatActionEffect>();
            effect.view = view;
            effect.ActionId = action.Id;
            effect.SourceCaption = caption;
            effect.IsFlowerGroup = group == ActionButtonVisualRegistry.Group.Flower;
            effect.anchor = anchor;
            effect.rect = (RectTransform)view.transform;
            effect.canvas = rootCanvas;
            effect.opacity = view.gameObject.AddComponent<CanvasGroup>();
            effect.opacity.blocksRaycasts = false;
            effect.slide = TableCallMotion.Slides(group);
            effect.ink = TableActionAppearance.Ink(group);
            effect.ground = TableActionAppearance.Ground;
            effect.origin = origin;
            effect.offset = TableActionAppearance.SeatOffset(seat);
            effect.seat = seat;
            effect.start = Time.unscaledTime;
            foreach (var previous in anchor.GetComponentsInChildren<TableSeatActionEffect>(false))
            {
                if (previous == effect) continue;
                previous.gameObject.SetActive(false);
                Destroy(previous.gameObject);
            }
            view.gameObject.SetActive(true);
            effect.LateUpdate();
            return true;
        }
        catch (System.Exception ex)
        {
            Debug.LogError($"[TableSeatActionEffect] Failed to render action '{action.Id}' ({caption}): {ex}");
            if (view)
            {
                view.gameObject.SetActive(false);
                Destroy(view.gameObject);
            }
            return false;
        }
    }
    void LateUpdate()
    {
        float time = Time.unscaledTime - start;
        if (time >= TableCallMotion.Duration) { gameObject.SetActive(false); Destroy(gameObject); return; }
        TableCallMotion.Sample(time, seat, slide, out var move, out float alpha, out float light);
        var cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var viewport = canvas.pixelRect;
        float factor = Mathf.Sqrt(viewport.width * viewport.height / (1920f * 1080f));
        Vector2 screen = RectTransformUtility.WorldToScreenPoint(cam, anchor.TransformPoint(origin))
            + Vector2.Scale(offset, viewport.size) + move * factor;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(anchor, screen, cam, out var local);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(anchor, screen + Vector2.one * factor * 100, cam, out var span);
        rect.localPosition = local;
        rect.localScale = new Vector3(Mathf.Abs(span.x - local.x), Mathf.Abs(span.y - local.y), 100) * .01f;
        opacity.alpha = alpha;
        view.Tint(ink, ground, light);
    }
}
