using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 极轻量 Windows 0 号启动场景控制器：
/// 零业务资源引用，窗口弹出后立即渲染加载画面，再依次初始化字体与异步加载 MainScene。
/// </summary>
public sealed class WindowsBootstrapController : MonoBehaviour
{
    private const string MainSceneName = "MainScene";

    private Image progressFill;
    private Text statusText;
    private Text percentText;
    private Font uiFont;
    private float displayedProgress;

    private IEnumerator Start()
    {
        BuildUi();
        SetProgress(0.05f, Localize("正在启动游戏…", "正在啟動遊戲…", "Starting game…", "ゲームを起動中…"));

        // 确保窗口与首帧加载画面先渲染出来，再开始重资源加载。
        yield return null;
        yield return null;

        SetProgress(0.12f, Localize("正在准备运行环境…", "正在準備運行環境…", "Preparing the runtime…", "実行環境を準備中…"));
        yield return null;

#if UNITY_STANDALONE_WIN && ENABLE_MONO && !UNITY_EDITOR
        WindowsMatchCodeWarmup.PrepareMatchCode();
#endif

        SetProgress(0.20f, Localize("正在加载字体与界面资源…", "正在載入字體與介面資源…", "Loading fonts and UI resources…", "フォントとUIを読み込み中…"));
        yield return null;
        PlatformTypography.Refresh();

        SetProgress(0.25f, Localize("正在加载主场景…", "正在載入主場景…", "Loading main scene…", "メインシーンを読み込み中…"));
        yield return null;

        AsyncOperation loadOp = SceneManager.LoadSceneAsync(MainSceneName, LoadSceneMode.Single);
        if (loadOp == null)
        {
            SetProgress(0f, Localize("无法加载主场景，请重新打开游戏。", "無法載入主場景，請重新開啟遊戲。", "Failed to load main scene. Please reopen the game.", "メインシーンを読み込めませんでした。再起動してください。"));
            yield break;
        }

        while (!loadOp.isDone)
        {
            float normalized = Mathf.Clamp01(loadOp.progress / 0.9f);
            float target = Mathf.Lerp(0.25f, 0.96f, normalized);
            displayedProgress = Mathf.Max(displayedProgress, Mathf.MoveTowards(displayedProgress, target, Time.unscaledDeltaTime * 1.8f));
            UpdateProgressVisuals(displayedProgress);
            yield return null;
        }
    }

    private void OnDestroy()
    {
        if (uiFont != null)
        {
            Destroy(uiFont);
            uiFont = null;
        }
    }

    private void BuildUi()
    {
        var canvasObj = new GameObject("BootstrapCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        canvasObj.transform.SetParent(transform, false);

        var canvas = canvasObj.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32760;

        var scaler = canvasObj.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280f, 720f);
        scaler.matchWidthOrHeight = 0.5f;

        // 全屏深青灰背景（与 Android 启动页保持一致）
        var bgObj = new GameObject("Background", typeof(RectTransform), typeof(Image));
        bgObj.transform.SetParent(canvasObj.transform, false);
        var bgRect = (RectTransform)bgObj.transform;
        bgRect.anchorMin = Vector2.zero;
        bgRect.anchorMax = Vector2.one;
        bgRect.offsetMin = Vector2.zero;
        bgRect.offsetMax = Vector2.zero;
        bgObj.GetComponent<Image>().color = new Color(0.04f, 0.08f, 0.10f, 1f);

        uiFont = Font.CreateDynamicFontFromOSFont(
            new[] { "Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Segoe UI", "Arial" },
            28);

        // 标题
        var titleObj = new GameObject("Title", typeof(RectTransform), typeof(Text));
        titleObj.transform.SetParent(bgObj.transform, false);
        var titleRect = (RectTransform)titleObj.transform;
        titleRect.anchorMin = new Vector2(0.5f, 0.5f);
        titleRect.anchorMax = new Vector2(0.5f, 0.5f);
        titleRect.sizeDelta = new Vector2(800f, 72f);
        titleRect.anchoredPosition = new Vector2(0f, 64f);
        var title = titleObj.GetComponent<Text>();
        title.font = uiFont;
        title.fontStyle = FontStyle.Normal;
        title.fontSize = 38;
        title.alignment = TextAnchor.MiddleCenter;
        title.color = new Color(0.92f, 0.96f, 0.98f, 1f);
        title.text = "Open Mahjong";

        // 进度条背景槽
        var barBgObj = new GameObject("ProgressTrack", typeof(RectTransform), typeof(Image));
        barBgObj.transform.SetParent(bgObj.transform, false);
        var barBgRect = (RectTransform)barBgObj.transform;
        barBgRect.anchorMin = new Vector2(0.5f, 0.5f);
        barBgRect.anchorMax = new Vector2(0.5f, 0.5f);
        barBgRect.sizeDelta = new Vector2(520f, 12f);
        barBgRect.anchoredPosition = new Vector2(0f, -16f);
        barBgObj.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.14f);

        // 进度条填充
        var barFillObj = new GameObject("ProgressFill", typeof(RectTransform), typeof(Image));
        barFillObj.transform.SetParent(barBgObj.transform, false);
        var barFillRect = (RectTransform)barFillObj.transform;
        barFillRect.anchorMin = Vector2.zero;
        barFillRect.anchorMax = new Vector2(0f, 1f);
        barFillRect.offsetMin = Vector2.zero;
        barFillRect.offsetMax = Vector2.zero;
        progressFill = barFillObj.GetComponent<Image>();
        progressFill.color = new Color(0.26f, 0.72f, 0.76f, 1f);

        // 状态文字（中文始终使用正常字重 FontStyle.Normal）
        var statusObj = new GameObject("StatusText", typeof(RectTransform), typeof(Text));
        statusObj.transform.SetParent(bgObj.transform, false);
        var statusRect = (RectTransform)statusObj.transform;
        statusRect.anchorMin = new Vector2(0.5f, 0.5f);
        statusRect.anchorMax = new Vector2(0.5f, 0.5f);
        statusRect.sizeDelta = new Vector2(520f, 36f);
        statusRect.anchoredPosition = new Vector2(0f, -54f);
        statusText = statusObj.GetComponent<Text>();
        statusText.font = uiFont;
        statusText.fontStyle = FontStyle.Normal;
        statusText.fontSize = 18;
        statusText.alignment = TextAnchor.MiddleLeft;
        statusText.color = new Color(0.76f, 0.85f, 0.88f, 1f);

        // 百分比文字
        var percentObj = new GameObject("PercentText", typeof(RectTransform), typeof(Text));
        percentObj.transform.SetParent(bgObj.transform, false);
        var percentRect = (RectTransform)percentObj.transform;
        percentRect.anchorMin = new Vector2(0.5f, 0.5f);
        percentRect.anchorMax = new Vector2(0.5f, 0.5f);
        percentRect.sizeDelta = new Vector2(520f, 36f);
        percentRect.anchoredPosition = new Vector2(0f, -54f);
        percentText = percentObj.GetComponent<Text>();
        percentText.font = uiFont;
        percentText.fontStyle = FontStyle.Normal;
        percentText.fontSize = 18;
        percentText.alignment = TextAnchor.MiddleRight;
        percentText.color = new Color(0.76f, 0.85f, 0.88f, 1f);
    }

    private void SetProgress(float value, string message)
    {
        displayedProgress = Mathf.Max(displayedProgress, Mathf.Clamp01(value));
        if (statusText != null) statusText.text = message;
        UpdateProgressVisuals(displayedProgress);
    }

    private void UpdateProgressVisuals(float value)
    {
        float clamped = Mathf.Clamp01(value);
        if (progressFill != null)
        {
            var rect = (RectTransform)progressFill.transform;
            rect.anchorMax = new Vector2(clamped, 1f);
        }
        if (percentText != null)
        {
            percentText.text = Mathf.RoundToInt(clamped * 100f) + "%";
        }
    }

    private static string Localize(string zhHans, string zhHant, string en, string ja)
    {
        int fallback = Application.systemLanguage switch
        {
            SystemLanguage.Chinese or SystemLanguage.ChineseSimplified => 0,
            SystemLanguage.ChineseTraditional => 1,
            SystemLanguage.Japanese => 6,
            _ => 2
        };
        int lang = PlayerPrefs.GetInt("AppLanguage", fallback);
        return lang switch
        {
            0 => zhHans,
            1 => zhHant,
            6 => ja,
            _ => en
        };
    }
}
