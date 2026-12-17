using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 立直/报听选牌模式控制：进入后隐藏其他操作按钮容器，仅显示「返回」按钮，
/// 自家手牌按 selfRiichiCandidateCuts 限制可点（不可立直的切牌变暗）；
/// 合法手牌共用普通切牌的点击确认设置，确认后发送 riichi_cut；点击返回回到普通切牌状态；
/// TurnClock 在自家行动结束/超时/清空操作时统一退出选牌模式。
/// </summary>
public class RiichiCutSelectionController : MonoBehaviour {
    public static RiichiCutSelectionController Instance { get; private set; }

    [SerializeField] private GameObject riichiCutPanelRoot;
    [SerializeField] private Button backButton;

    public bool IsActive { get; private set; }
    private string handAction;
    private System.Action<int> submitTarget;
    private Dictionary<int, int> handTargets;
    public bool IsChoosingHandTarget => handAction != null;
    public bool AllowsTarget(int tile) => handTargets?.ContainsKey(tile) == true;

    public void EnterHandTargetMode(string action, IEnumerable<int> targets) {
        if (targets == null) return;
        var choices = new Dictionary<int, int>();
        foreach (int tile in targets) choices[tile] = tile;
        EnterHandTargetMode(action, choices);
    }

    public void EnterHandTargetMode(string action, Dictionary<int, int> targets, System.Action<int> submit = null) {
        if (IsActive || targets.Count == 0 || !TurnClock.Current.AllowActionList.Contains(action)) return;
        handTargets = targets;
        submitTarget = submit;
        handAction = action;
        EnterRiichiCutMode();
    }

    public void SubmitHandTarget(int tile) {
        if (!AllowsTarget(tile) || !TurnClock.Current.AllowActionList.Contains(handAction)) return;
        int target = handTargets[tile];
        string action = handAction;
        var submit = submitTarget;
        ExitRiichiCutMode();
        if (submit != null) submit(target);
        else GameCanvas.Instance.ChooseAction(action, target);
    }

    private void Awake() {
        if (Instance != null && Instance != this) {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        if (riichiCutPanelRoot != null) riichiCutPanelRoot.SetActive(false);
        if (backButton != null) backButton.onClick.AddListener(ExitRiichiCutMode);
    }

    public void EnterRiichiCutMode() {
        if (IsActive) return;
        // 旧场景的取消面板可能没有按钮或引用；进入选牌前补齐并绑定本地返回操作。
        if (backButton == null && riichiCutPanelRoot != null) {
            backButton = riichiCutPanelRoot.GetComponentInChildren<Button>(true);
            if (backButton == null) {
                backButton = GameCanvas.Instance.CreateReadyCancelButton(riichiCutPanelRoot.transform);
            }
        }
        if (backButton != null) {
            backButton.onClick.RemoveListener(ExitRiichiCutMode);
            backButton.onClick.AddListener(ExitRiichiCutMode);
        }
        HandCardSelectionController.Instance.DisarmAll();
        TileCard.ClearPendingPointerState();
        IsActive = true;
        GameCanvas.Instance.SetActionButtonContainerVisible(false);
        if (riichiCutPanelRoot != null) riichiCutPanelRoot.SetActive(true);
        if (backButton != null) {
            TMP_Text label = backButton.GetComponentInChildren<TMP_Text>(true);
            if (label != null) {
                label.text = StandardActionCaptions.Caption("riichi_cut_cancel");
                ActionButtonB01bVisual.Apply(backButton, label, "riichi_cut_cancel", label.text);
            }
        }
        GameCanvas.Instance.RefreshHandTileSelectability();
        ShowSelectionPrompt();
    }

    private RectTransform prompt;
    private TextMeshProUGUI promptText;
    private Texture2D promptFade;
    private readonly Vector3[] cardCorners = new Vector3[4];

    private void ShowSelectionPrompt() {
        var hand = GameCanvas.Instance.HandCardsContainerRect;
        if (!hand) return;
        if (!prompt) {
            var obj = new GameObject("HandSelectionPrompt", typeof(RectTransform), typeof(RawImage), typeof(LayoutElement));
            obj.layer = hand.gameObject.layer;
            obj.GetComponent<LayoutElement>().ignoreLayout = true;
            prompt = (RectTransform)obj.transform;
            prompt.SetParent(hand.parent, false);
            prompt.SetSiblingIndex(hand.GetSiblingIndex());
            prompt.pivot = Vector2.zero;
            var background = obj.GetComponent<RawImage>();
            background.raycastTarget = false;
            promptFade = new Texture2D(128, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int i = 0; i < promptFade.width; i++)
                promptFade.SetPixel(i, 0, new Color(0, 0, 0, 1 - Mathf.InverseLerp(81, 127, i)));
            promptFade.Apply(false, true);
            background.texture = promptFade;
            var text = new GameObject("Caption", typeof(RectTransform), typeof(TextMeshProUGUI));
            text.layer = obj.layer;
            promptText = text.GetComponent<TextMeshProUGUI>();
            promptText.rectTransform.SetParent(prompt, false);
            promptText.rectTransform.anchorMin = promptText.rectTransform.anchorMax = promptText.rectTransform.pivot = Vector2.zero;
            promptText.rectTransform.sizeDelta = new Vector2(570, 60);
            promptText.raycastTarget = false;
            promptText.font = PlatformTypography.ChineseRegular ?? TMP_Settings.defaultFontAsset;
            promptText.fontStyle = FontStyles.Normal;
            promptText.fontWeight = FontWeight.Regular;
            promptText.fontSize = 32;
            promptText.color = Color.white;
            promptText.textWrappingMode = TextWrappingModes.NoWrap;
            promptText.alignment = TextAlignmentOptions.Left;
        }
        string action = StandardActionCaptions.Resolve(RuleRegistry.Current, handAction ?? "riichi_cut");
        prompt.gameObject.SetActive(true);
        promptText.text = string.IsNullOrEmpty(action) ? "请选择手牌" : $"请选择需要{action}的手牌";
        promptText.ForceMeshUpdate();
        // 按字形本身计算留白，排除字体图集的描边和距离场扩边。
        var info = promptText.textInfo;
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        for (int i = 0; i < info.characterCount; i++) {
            var c = info.characterInfo[i];
            if (!c.isVisible) continue;
            var glyph = c.textElement.glyph.metrics;
            var topLeft = new Vector2(c.origin + glyph.horizontalBearingX * c.scale,
                c.baseLine + glyph.horizontalBearingY * c.scale);
            min = Vector2.Min(min, topLeft - Vector2.up * (glyph.height * c.scale));
            max = Vector2.Max(max, topLeft + Vector2.right * (glyph.width * c.scale));
        }
        if (max.x <= min.x) { prompt.gameObject.SetActive(false); return; }
        const float inset = 13.5f;
        // 首字“请”的可见边缘略超出字体度量框。
        promptText.rectTransform.anchoredPosition = new Vector2(inset + 1.5f, inset) - min;
        prompt.sizeDelta = new Vector2(Mathf.Max(540, (max.x - min.x + 2 * inset) / .64f), max.y - min.y + 2 * inset);
        LateUpdate();
    }

    private void LateUpdate() {
        if (!IsActive || !prompt || !prompt.gameObject.activeSelf) return;
        var hand = GameCanvas.Instance.HandCardsContainerRect;
        float left = float.MaxValue, top = float.MinValue, width = 0;
        foreach (Transform child in hand) {
            if (!child.TryGetComponent<TileCard>(out var card) || !card.isActiveAndEnabled || !card.BadgeBody) continue;
            // 手牌槽位不随牌面上浮，提示条在手牌下层。
            ((RectTransform)child).GetWorldCorners(cardCorners);
            Vector3 corner = prompt.parent.InverseTransformPoint(cardCorners[1]);
            left = Mathf.Min(left, corner.x);
            top = Mathf.Max(top, corner.y);
            width = prompt.parent.InverseTransformPoint(cardCorners[2]).x - corner.x;
        }
        if (width <= 0) return;
        float scale = width / 83f;
        prompt.localScale = Vector3.one * scale;
        prompt.localPosition = new Vector3(left, top + 9 * scale, 0);
    }

    private void OnDestroy() {
        if (prompt) Destroy(prompt.gameObject);
        if (promptFade) Destroy(promptFade);
    }

    public void ExitRiichiCutMode() {
        if (!IsActive) return;
        // 取消、超时或行动结束都不能将候选牌的第一次点击带到普通切牌/下次询问。
        HandCardSelectionController.Instance.DisarmAll();
        TileCard.ClearPendingPointerState();
        IsActive = false;
        if (prompt) prompt.gameObject.SetActive(false);
        handAction = null;
        submitTarget = null;
        handTargets = null;
        if (riichiCutPanelRoot != null) riichiCutPanelRoot.SetActive(false);
        GameCanvas.Instance.SetActionButtonContainerVisible(true);
        GameCanvas.Instance.RefreshHandTileSelectability();
    }
}
