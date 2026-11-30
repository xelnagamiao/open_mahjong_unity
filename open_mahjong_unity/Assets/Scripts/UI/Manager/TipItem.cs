using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;

/// <summary>
/// 单条提示的显示、动画与生命周期：从左侧缩放弹入 → 空闲倒计时 → 超时向上滑出渐隐 / 点击渐隐消失。
/// 悬停时暂停倒计时并微放大，离开恢复。销毁时通知 TipStackController 补位。
/// </summary>
[RequireComponent(typeof(CanvasGroup))]
public class TipItem : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler {
    [Header("UI 组件")]
    [SerializeField] private TextMeshProUGUI messageText;

    [Header("弹入")]
    [SerializeField] private float popInDuration = 0.15f;
    [SerializeField] private float popInStartScale = 0.3f;

    [Header("超时滑出")]
    [SerializeField] private float slideOutDuration = 0.3f;
    [SerializeField] private float slideOutOffsetY = 40f; // 向上滑出距离

    [Header("点击消失")]
    [SerializeField] private float clickDismissDuration = 0.2f;

    [Header("悬停反馈")]
    [SerializeField] private float hoverScale = 1.03f;
    [SerializeField] private float hoverScaleDuration = 0.1f;

    private RectTransform _rt;
    private CanvasGroup _cg;
    private float _lifetime;
    private float _elapsed;
    private bool _hovered;
    private bool _dismissing;
    private Coroutine _hoverTween;
    private Coroutine _moveTween;
    private string _sizedMessage;
    private RectTransform _stackRect;
    private float _sizedWidth, _sizedFontSize, _sizedMinSize;
    private TMP_FontAsset _sizedFont;
    private FontStyles _sizedStyle;
    private bool _sizedAuto;

    public event Action<TipItem> OnDismissed; // TipStackController 订阅
    public event Action OnHeightChanged;

    /// <summary>设置提示内容并显示。</summary>
    public void ShowMessage(string type, bool success, string message) {
        ShowMessage(type, success, message, null);
    }

    public void ShowMessage(string type, bool success, string message, string ruleContext) {
        var localized = messageText.GetComponent<LocalizedPlatformLabel>();
        if (ruleContext != null) {
            if (localized == null) localized = messageText.gameObject.AddComponent<LocalizedPlatformLabel>();
            localized.context = ruleContext;
        }
        if (localized != null) { localized.fitTranslation = false; localized.SetSource(message); }
        else messageText.text = message;
        messageText.fontSize = 22;
        messageText.enableAutoSizing = false;
        messageText.textWrappingMode = TextWrappingModes.Normal;
        messageText.alignment = TextAlignmentOptions.Center;
        messageText.color = Color.white;
        _stackRect = transform.parent as RectTransform;
        ResizeToMessage();
    }

    private float MaximumWidth => Mathf.Clamp(_stackRect ? _stackRect.rect.width : 560f, 80f, 560f);
    private float LayoutFontSize => messageText.enableAutoSizing ? messageText.fontSizeMax : messageText.fontSize;

    private void LateUpdate() {
        if (messageText && (messageText.text != _sizedMessage || messageText.font != _sizedFont
            || messageText.fontStyle != _sizedStyle || messageText.enableAutoSizing != _sizedAuto
            || LayoutFontSize != _sizedFontSize || messageText.fontSizeMin != _sizedMinSize
            || !Mathf.Approximately(MaximumWidth, _sizedWidth))) ResizeToMessage();
    }

    private void ResizeToMessage() {
        messageText.GetComponent<PlatformFontBinding>()?.ApplyIfNeeded();
        string message = messageText.text;
        _sizedMessage = message;
        _sizedFont = messageText.font;
        _sizedStyle = messageText.fontStyle;
        _sizedFontSize = LayoutFontSize;
        _sizedAuto = messageText.enableAutoSizing;
        _sizedMinSize = messageText.fontSizeMin;
        _sizedWidth = MaximumWidth;
        var rect = (RectTransform)transform;
        float width = Mathf.Min(_sizedWidth, Mathf.Max(180, Mathf.Ceil(messageText.GetPreferredValues(message, 2000, 2000).x) + 30));
        float height = Mathf.Max(44, Mathf.Ceil(messageText.GetPreferredValues(message, width - 28, 2000).y) + 16);
        bool heightChanged = !Mathf.Approximately(rect.rect.height, height);
        rect.sizeDelta = new Vector2(width, height);
        if (heightChanged) OnHeightChanged?.Invoke();
    }

    public void Init(float lifetime) {
        _rt = GetComponent<RectTransform>();
        _cg = GetComponent<CanvasGroup>();
        _lifetime = lifetime;
        _elapsed = 0f;
        _dismissing = false;
        StartCoroutine(LifecycleRoutine());
    }

    private IEnumerator LifecycleRoutine() {
        yield return PopInRoutine();
        while (_elapsed < _lifetime) {
            if (!_hovered) _elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
        yield return SlideOutRoutine();
        NotifyAndDestroy();
    }

    private IEnumerator PopInRoutine() {
        _rt.localScale = Vector3.one * popInStartScale;
        _cg.alpha = 0f;

        for (float t = 0f; t < popInDuration; t += Time.unscaledDeltaTime) {
            float s = Smooth01(t / popInDuration);
            _rt.localScale = Vector3.one * Mathf.Lerp(popInStartScale, 1f, s);
            _cg.alpha = s;
            yield return null;
        }
        _rt.localScale = Vector3.one;
        _cg.alpha = 1f;
    }

    private IEnumerator SlideOutRoutine() {
        _dismissing = true;
        if (_moveTween != null) StopCoroutine(_moveTween);
        _cg.blocksRaycasts = false;
        Vector2 startPos = _rt.anchoredPosition;
        Vector2 endPos = startPos + new Vector2(0f, slideOutOffsetY);

        for (float t = 0f; t < slideOutDuration; t += Time.unscaledDeltaTime) {
            float s = Smooth01(t / slideOutDuration);
            _rt.anchoredPosition = Vector2.Lerp(startPos, endPos, s);
            _cg.alpha = 1f - s;
            yield return null;
        }
        _cg.alpha = 0f;
    }

    private IEnumerator ClickDismissRoutine() {
        _dismissing = true;
        _cg.blocksRaycasts = false;
        float startAlpha = _cg.alpha;

        for (float t = 0f; t < clickDismissDuration; t += Time.unscaledDeltaTime) {
            float s = Smooth01(t / clickDismissDuration);
            _cg.alpha = Mathf.Lerp(startAlpha, 0f, s);
            _rt.localScale = Vector3.one * Mathf.Lerp(1f, 0.85f, s);
            yield return null;
        }
        _cg.alpha = 0f;
        NotifyAndDestroy();
    }

    /// <summary>平滑移动到目标 anchoredPosition（由 TipStackController 调用补位）。</summary>
    public Coroutine AnimateToPosition(Vector2 target, float duration) {
        if (_dismissing) return null;
        if (_moveTween != null) StopCoroutine(_moveTween);
        return _moveTween = StartCoroutine(MoveRoutine(target, duration));
    }

    private IEnumerator MoveRoutine(Vector2 target, float duration) {
        Vector2 start = _rt.anchoredPosition;
        for (float t = 0f; t < duration; t += Time.unscaledDeltaTime) {
            _rt.anchoredPosition = Vector2.Lerp(start, target, Smooth01(t / duration));
            yield return null;
        }
        _rt.anchoredPosition = target;
        _moveTween = null;
    }

    // -- 指针事件 --

    public void OnPointerEnter(PointerEventData eventData) {
        if (_dismissing) return;
        _hovered = true;
        if (_hoverTween != null) StopCoroutine(_hoverTween);
        _hoverTween = StartCoroutine(ScaleTo(hoverScale, hoverScaleDuration));
    }

    public void OnPointerExit(PointerEventData eventData) {
        if (_dismissing) return;
        _hovered = false;
        if (_hoverTween != null) StopCoroutine(_hoverTween);
        _hoverTween = StartCoroutine(ScaleTo(1f, hoverScaleDuration));
    }

    public void OnPointerClick(PointerEventData eventData) {
        if (_dismissing) return;
        StopAllCoroutines();
        StartCoroutine(ClickDismissRoutine());
    }

    private IEnumerator ScaleTo(float target, float dur) {
        float start = _rt.localScale.x;
        for (float t = 0f; t < dur; t += Time.unscaledDeltaTime) {
            float v = Mathf.Lerp(start, target, Smooth01(t / dur));
            _rt.localScale = Vector3.one * v;
            yield return null;
        }
        _rt.localScale = Vector3.one * target;
        _hoverTween = null;
    }

    private void NotifyAndDestroy() {
        OnDismissed?.Invoke(this);
        Destroy(gameObject);
    }

    private static float Smooth01(float t) {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }
}
