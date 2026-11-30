using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class RyuukyokuTenpaiChoiceButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler {
    [SerializeField] private Button button;
    public Button Button => button;

    static readonly Color Resting = new Color32(208, 203, 192, 255);
    static readonly Color Yamabuki = new Color32(234, 177, 71, 255);
    CardLayoutRoundedGraphic face;
    float press, blend, targetBlend;
    bool held;

    public void Configure(bool affirmative) {
        var root = (RectTransform)button.transform;
        foreach (var graphic in root.GetComponentsInChildren<Graphic>(true)) graphic.enabled = false;
        root.anchorMin = root.anchorMax = root.pivot = Vector2.one * .5f;
        // Two 112-unit faces with a 28-unit gap, matching one answer glyph.
        root.anchoredPosition = new Vector2(affirmative ? -70 : 70, 0);
        root.sizeDelta = new Vector2(128, 64);
        root.localScale = Vector3.one;
        var hit = root.GetComponent<Image>();
        if (!hit) hit = root.gameObject.AddComponent<Image>();
        hit.enabled = true;
        hit.color = Color.clear;
        hit.raycastTarget = true;
        button.targetGraphic = hit;
        button.transition = Selectable.Transition.None;

        face = new GameObject("Yamabuki", typeof(RectTransform), typeof(CardLayoutRoundedGraphic)).GetComponent<CardLayoutRoundedGraphic>();
        face.gameObject.layer = gameObject.layer;
        face.rectTransform.SetParent(root, false);
        face.rectTransform.sizeDelta = new Vector2(112, 56);
        face.SetAppearance(Resting, Color.clear, 6, 0);
        face.raycastTarget = false;
        GameCanvas.BuildTenpaiAnswer(face.rectTransform, affirmative);
    }

    public void SetSelected(bool selected) {
        targetBlend = selected ? 1 : 0;
        if (!isActiveAndEnabled) Snap();
    }

    public void OnPointerDown(PointerEventData e) {
        if (e.button != PointerEventData.InputButton.Left || !button.IsInteractable()) return;
        held = true;
        press = Mathf.Max(press, .55f);
        Draw();
    }
    public void OnPointerUp(PointerEventData e) { held = false; }
    public void OnPointerExit(PointerEventData e) { held = false; }
    void OnEnable() { Snap(); }
    void Snap() {
        held = false;
        press = 0;
        blend = targetBlend;
        Draw();
    }
    void Update() {
        float target = held ? 1 : 0;
        if (press == target && blend == targetBlend) return;
        press = Mathf.MoveTowards(press, target, Time.unscaledDeltaTime / (held ? .065f : .14f));
        blend = Mathf.MoveTowards(blend, targetBlend, Time.unscaledDeltaTime / .14f);
        Draw();
    }
    void Draw() {
        if (!face) return;
        float depth = Mathf.SmoothStep(0, 1, press);
        face.rectTransform.localScale = Vector3.one * (1 - .08f * depth);
        face.rectTransform.anchoredPosition = new Vector2(0, -2 * depth);
        face.color = Color.Lerp(Resting, Yamabuki, Mathf.SmoothStep(0, 1, blend));
    }
}
