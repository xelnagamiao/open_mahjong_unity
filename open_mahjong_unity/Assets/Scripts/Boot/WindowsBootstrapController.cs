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

    private void Awake()
    {
        var camera = Camera.main;
        if (camera != null) camera.backgroundColor = Color.black;
    }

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
        // 把 sRGB 顶点色保留到着色器转换，避免在线性项目里先量化成 8 位线性色。
        canvas.vertexColorAlwaysGammaSpace = true;

        var scaler = canvasObj.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280f, 720f);
        scaler.matchWidthOrHeight = 0.5f;

        var bgObj = new GameObject("Background", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup));
        bgObj.transform.SetParent(canvasObj.transform, false);
        var bgRect = (RectTransform)bgObj.transform;
        bgRect.anchorMin = Vector2.zero;
        bgRect.anchorMax = Vector2.one;
        bgRect.offsetMin = Vector2.zero;
        bgRect.offsetMax = Vector2.zero;
        bgObj.GetComponent<Image>().color = Color.black;

        // 常规宽度为 520，窄窗口保留左右边距，让标题、进度条和状态行一起收窄。
        var layout = bgObj.GetComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(24, 24, 0, 0);
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childForceExpandWidth = false;
        layout.childControlHeight = false;
        layout.childForceExpandHeight = false;

        var panel = new GameObject("LoadingContent", typeof(RectTransform), typeof(LayoutElement));
        panel.transform.SetParent(bgRect, false);
        panel.GetComponent<LayoutElement>().preferredWidth = 520f;

        uiFont = Font.CreateDynamicFontFromOSFont(
            new[] { "Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Segoe UI", "Arial" },
            40);

        var title = CreateLabel("Title", panel.transform, 40, TextAnchor.MiddleLeft, 38f, 72f);
        // 抵消微软雅黑首字母 o 的左侧字面留白，与进度条首像素对齐。
        title.rectTransform.anchoredPosition += Vector2.left * 2f;
        title.alignByGeometry = true;
        title.resizeTextForBestFit = true;
        title.resizeTextMinSize = 16;
        title.resizeTextMaxSize = 40;
        title.text = "open_mahjong_unity";

        var track = new GameObject("ProgressTrack", typeof(RectTransform), typeof(Image));
        track.transform.SetParent(panel.transform, false);
        var trackRect = (RectTransform)track.transform;
        SetRowBounds(trackRect, -16f, 12f);
        // 使用不透明的 sRGB 色值，避免线性色彩空间中的透明叠色改变轨道的灰度。
        track.GetComponent<Image>().color = new Color32(0x26, 0x26, 0x26, 255);

        var fill = new GameObject("ProgressFill", typeof(RectTransform), typeof(Image));
        fill.transform.SetParent(trackRect, false);
        var fillRect = (RectTransform)fill.transform;
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = Vector2.up;
        fillRect.offsetMin = Vector2.zero;
        fillRect.offsetMax = Vector2.zero;
        progressFill = fill.GetComponent<Image>();
        progressFill.color = new Color32(0xF0, 0xB4, 0x54, 255);

        statusText = CreateLabel("StatusText", panel.transform, 18, TextAnchor.MiddleLeft, -54f, 40f);
        var statusRect = statusText.rectTransform;
        statusRect.offsetMax = new Vector2(-60f, statusRect.offsetMax.y);
        percentText = CreateLabel("PercentText", panel.transform, 18, TextAnchor.MiddleRight, -54f, 40f);
    }

    private static void SetRowBounds(RectTransform rect, float centerY, float height)
    {
        rect.anchorMin = new Vector2(0f, 0.5f);
        rect.anchorMax = new Vector2(1f, 0.5f);
        rect.sizeDelta = new Vector2(0f, height);
        rect.anchoredPosition = new Vector2(0f, centerY);
    }

    private Text CreateLabel(string name, Transform parent, int fontSize, TextAnchor alignment, float centerY, float height)
    {
        var label = new GameObject(name, typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        label.transform.SetParent(parent, false);
        SetRowBounds(label.rectTransform, centerY, height);
        label.font = uiFont;
        label.fontStyle = FontStyle.Normal;
        label.fontSize = fontSize;
        label.alignment = alignment;
        label.color = Color.white;
        return label;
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
