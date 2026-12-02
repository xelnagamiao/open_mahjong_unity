using UnityEngine;

// The anchor still belongs to the table. Measure in screen space so the studio's
// camera-independent, normalized offsets also work at other aspect ratios.
public sealed class TableSeatActionEffect : MonoBehaviour
{
    public string ActionId { get; private set; }
    public string SourceCaption { get; private set; }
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

    internal static void Play(RectTransform anchor, Vector3 origin, int seat, TableActionCatalog.Action action, string caption, string rule)
    {
        var group = TableActionAppearance.GroupFor(action);
        foreach (var previous in anchor.GetComponentsInChildren<TableSeatActionEffect>(false))
        {
            previous.gameObject.SetActive(false);
            Destroy(previous.gameObject);
        }
        var view = TableActionEffectView.Create(anchor, "Action-" + action.Id, 1);
        TableActionAppearance.Draw(view, action, caption, rule);
        var effect = view.gameObject.AddComponent<TableSeatActionEffect>();
        effect.view = view;
        effect.ActionId = action.Id;
        effect.SourceCaption = caption;
        effect.anchor = anchor;
        effect.rect = (RectTransform)view.transform;
        effect.canvas = anchor.GetComponentInParent<Canvas>().rootCanvas;
        effect.opacity = view.gameObject.AddComponent<CanvasGroup>();
        effect.opacity.blocksRaycasts = false;
        effect.slide = TableCallMotion.Slides(group);
        effect.ink = TableActionAppearance.Ink(group);
        effect.ground = TableActionAppearance.Ground;
        effect.origin = origin;
        effect.offset = TableActionAppearance.SeatOffset(seat);
        effect.seat = seat;
        effect.start = Time.unscaledTime;
        effect.LateUpdate();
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
