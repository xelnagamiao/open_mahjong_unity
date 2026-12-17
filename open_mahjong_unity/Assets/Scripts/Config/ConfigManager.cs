using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System.Runtime.InteropServices;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public partial class ConfigManager : MonoBehaviour {
    public static ConfigManager Instance { get; private set; }

    public static bool Debug = false;
    public static bool UseLocalServices { get; private set; }

    /// <summary>Steam 构建开关：为 true 时，场景中挂载 SteamBuildHider 的物体列表会被隐藏。</summary>
    public static bool BuildForSteam = false;

    public static string webUrl;
    public static string webApiUrl;
    public static string gameUrl;
    public static string chatUrl;
    public static string clientVersion;
    public static int releaseVersion;
    public static int base_version;
    // 发行版声明：官方使用 offcial，修改版请填写自己的标识（如 modified/my-fork）。
    public static string versionDeclaration = "offcial";
    public static string githubUrl;
    public static string documentUrl;
    public static string mobileDownloadUrl;
    public static string iosDownloadUrl => webUrl.TrimEnd('/') + "/ios-download";

    // 部署地址由下方 Debug/正式环境分支统一配置；请求参数和鉴权仍由各业务模块处理。
    public static string dataStationUrl => (string.IsNullOrWhiteSpace(webUrl) ? "https://salasasa.cn" : webUrl.TrimEnd('/')) + "/player-data/platform";
    public const string PlatformHomeStatsPath = "/api/platform/home-stats";
    public const string PlatformFanStatsPath = "/api/platform/stats";
    public const string PlatformRecentRecordsPath = "/api/platform/recent-records";
    public const string PlatformRecordPath = "/api/platform/record/";
    public const string PlatformContentPath = "/api/platform/content";
    public const string PlatformActivitiesPath = "/api/platform/activities";
    public const string PlayerLeaderboardPath = "/api/player/leaderboard";
    public const string PlayerLoginPath = "/api/player/auth/login";
    public const string PlayerEventApplicationsPath = "/api/player/event-applications";
    public const string EventAdminPath = "/api/event-admin";
    public const string EventAdminLoginPath = EventAdminPath + "/auth/login";
    public const string AndroidUpdatePath = "/api/client-updates/android";

    static ConfigManager() {
        // Keep the explicit local-services switch available in release players too.
        // The default remains the production endpoints because Debug is false unless
        // the command line explicitly opts into the local development services.
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "--local-services") >= 0) Debug = true;
        SetLocalServices(Debug);
        releaseVersion = 41; // 发行版号(验证客户端-服务器版本是否一致)
        base_version = 4; // 安卓框架基准版本(决定是否需要安装新 APK)
        // 官方服务器链接网址 用于访问转到 （不影响游戏进程）
        clientVersion = "0.5.95.2"; // 仅存储 [大版本号.发行版号.开发版本.开发小版本号]
        mobileDownloadUrl = "https://salasasa.cn/mobile-download"; // Android APK 版本更新下载页
#if UNITY_IOS && !UNITY_EDITOR
        mobileDownloadUrl = iosDownloadUrl;
#endif
        documentUrl = "https://www.yuque.com/xelnaga-yjcgq/zkwfgr/lusmvid200iez36q?singleDoc#"; // 访问转到
        githubUrl = "https://github.com/xelnagamiao/open_mahjong_unity"; // 访问转到
    }

    public static void SetLocalServices(bool local) {
        UseLocalServices = local;
        gameUrl = local ? "ws://localhost:8081/game" : "wss://ws.salasasa.cn/game";
        chatUrl = local ? "ws://localhost:8083/chat" : "wss://ws.salasasa.cn/chat";
        webApiUrl = local ? "http://localhost:3000" : "https://salasasa.cn";
        webUrl = local ? "http://localhost:5173" : "https://salasasa.cn";
    }

    public const string DefaultTitleName = "暂无头衔";

    // 默认项始终可用，不依赖服务器下发的授权目录。
    private static Dictionary<int, string> titleDictionary = new Dictionary<int, string>{
        { 1, DefaultTitleName }
    };

    private const string KEY_MASTER_VOLUME = "MasterVolume";
    private const string KEY_MUSIC_VOLUME = "MusicVolume";
    private const string KEY_SOUND_EFFECT_VOLUME = "SoundEffectVolume";
    private const string KEY_VOICE_VOLUME = "VoiceVolume";
    private const int DEFAULT_VOLUME = 100;
    private const string KEY_WHITE_DRAGON_FACE = "WhiteDragonFaceMode";
    private const string KEY_MOQIE_SHORTCUT = "MoqieShortcutMode";
    private const string KEY_ASK_OTHER_PASS_SHORTCUT = "AskOtherPassShortcutMode";
    private const string KEY_ASK_OTHER_PASS_SHORTCUT_ORDER_V2 = "AskOtherPassShortcutOrderV2";
    private const string KEY_TARGET_FRAME_RATE = "TargetFrameRate";
    private const string KEY_VSYNC_ENABLED = "VsyncEnabled";
    private const string KEY_MSAA_SAMPLE_COUNT = "MsaaSampleCount";
    private const string KEY_STREAMER_MODE = "StreamerMode";
    private const string KEY_REALTIME_SPECTATE_MODE = "RealtimeSpectateMode";
    private const string KEY_HAND_CUT_CONFIRM = "HandCutConfirmMode";
    private const string KEY_WINDOW_FOCUS_CLICK_PROTECTION = "WindowFocusClickProtection";
    private const string KEY_HAND_SORT_SUIT_ORDER = "HandSortSuitOrderMode";
    private const string KEY_HAND_SORT_HONOR_ORDER = "HandSortHonorOrderMode";
    private const string KEY_HAND_SORT_DRAGON_ORDER = "HandSortDragonOrderMode";
    private const string KEY_HAND_SORT_RIICHI_DRAGON_ORDER = "HandSortRiichiDragonOrderMode";
    private const string KEY_LANGUAGE = "AppLanguage";
    private const string KEY_GONG_HU_SOUND_ENABLED = "GongHuSoundEnabled";
    private const string KEY_MATCH_SUCCESS_SOUND_ENABLED = "MatchSuccessSoundEnabled";
    private const string KEY_OPENING_AUTO_BUHUA_ENABLED = "OpeningAutoBuhuaEnabled";
    private const string KEY_FORCE_PASS_ENABLED = "ForcePassEnabled";
    private const string KEY_DISABLE_GUOBIAO_HINTS = "DisableGuobiaoHints";
    private const string KEY_MELD_SPACING_ENABLED = "MeldSpacingEnabled";
    // Legacy choices are retired; every installation now uses the standard outline.
    private const string KEY_LEGACY_TILE_OUTLINE_PRESET = "TileOutlinePreset";
    private const string KEY_CARD_BACK_COLOR = "CardBackColor";
    private const string KEY_CARD_BACK_IMAGE_PATH = "CardBackImagePath";
    private const string KEY_CARD_BACK_IMAGE_IS_CUSTOM = "CardBackImageIsCustom";
    private const string KEY_SIDE_COLOR = "SideColor";
    private const string KEY_SIDE_LIGHTING_VERSION = "SideColorLightingVersion";
    private const string KEY_BACK_EDGE_COLOR = "BackEdgeColor";
    private const string KEY_BACK_EDGE_SYNC = "BackEdgeSync";
    private const string KEY_BACK_EDGE_MODE = "BackEdgeMode";
    private const string KEY_CUSTOM_STANDARD_TILE_PACK = "CustomStandardTilePack";
    private const string KEY_STANDARD_TILE_PACK_ID = "StandardTilePackId";
    private const string KEY_CUSTOM_TILE_PACK_FILE_NAME = "CustomTilePackFileName";
    private const string KEY_HAND_BG_PATH = "HandBgImagePath";
    private const string KEY_HAND_BG_IS_CUSTOM = "HandBgImageIsCustom";
    private const string KEY_HAND_BACK_PATH = "HandBackImagePath";
    private const string KEY_HAND_BACK_IS_CUSTOM = "HandBackImageIsCustom";
    private const string KEY_HAND_BACK_AUTO_FOLLOW = "HandBackAutoFollow";
    private const string KEY_HAND_SURFACE_DEFAULT_VERSION = "HandSurfaceDefaultVersion";
    private const string KEY_USE_HAND_FACE_BACKGROUND = "UseHandFaceBackground";
    private const string KEY_TABLE_BG_PATH = "TableBgImagePath";
    private const string KEY_TABLE_BG_IS_CUSTOM = "TableBgImageIsCustom";
    private const string KEY_USE_TABLE_FACE_BACKGROUND = "UseTableFaceBackground";
    private const string KEY_FRONT_TEX_EXTEND_EDGE = "FrontTexExtendEdge";
    private const string KEY_FRONT_EDGE_COLOR = "FrontEdgeColor";
    private const string KEY_FRONT_EDGE_SYNC = "FrontEdgeSync";
    private const string KEY_FRONT_EDGE_MODE = "FrontEdgeMode";
    private const string KEY_FRONT_TEX_FOLLOW_TABLE_BG = "FrontTexFollowTableBg";
    private const string KEY_TABLE_FACE_COLOR = "TableFaceColor";
    private const string KEY_TABLE_FACE_USE_SOLID = "TableFaceUseSolidColor";
    private const string KEY_FRONT_TEX_FOLLOW_TABLE_BG_TO_EDGE = "FrontTexFollowTableBgToEdge";

    /// <summary>3D card back default color (same as 3DTile.mat _BackColor).</summary>
    public static readonly Color DefaultCardBackColor = new Color(0.218f, 0.372f, 0.66f, 1f);
    /// <summary>默认牌体采用柔和白色；体积明暗由牌体光照产生，保留已存的自定义侧色。</summary>
    public static readonly Color DefaultSideColor = new Color(230f / 255f, 230f / 255f, 228f / 255f, 1f);
    /// <summary>背面侧边默认颜色：默认与牌背颜色同步（跟随 DefaultCardBackColor）。</summary>
    public static readonly Color DefaultBackEdgeColor = DefaultCardBackColor;
    /// <summary>3D 牌面纯色默认：与牌面兜底色相同（245, 246, 247）。</summary>
    public static readonly Color DefaultTableFaceFallbackColor = new Color(0.961f, 0.965f, 0.969f, 1f);
    /// <summary>3D 牌面纯色默认，与 <see cref="DefaultTableFaceFallbackColor"/> 一致。</summary>
    public static readonly Color DefaultTableFaceColor = DefaultTableFaceFallbackColor;

    private static AppLanguage _languageMode = AppLanguage.SimplifiedChinese;
    public static event Action OnLanguageChanged;
    public static event Action GameplaySettingsChanged;
    public static bool IsEnglish => _languageMode == AppLanguage.English;
    public static AppLanguage CurrentLanguage => _languageMode;

    /// <summary>图集中空白/纯白牌面资源编号（与 official/hand、official/table 一致）。</summary>
    public const int BlankFaceImageId = 2;
    /// <summary>2D 手牌暗面（里宝未翻开等），对应图集 id 0。</summary>
    public const int HandBackImageId = 0;

    /// <summary>白板牌面：0 纯白（使用 BlankFaceImageId 图）1 回形（图集原图）</summary>
    public int WhiteDragonFaceMode { get; private set; }
    /// <summary>摸切快捷：0 双击 1 右键 2 无</summary>
    public int MoqieShortcutMode { get; private set; }
    /// <summary>鸣牌询问时过牌快捷：0 右键 1 双击 2 无</summary>
    public int AskOtherPassShortcutMode { get; private set; }
    /// <summary>目标帧率</summary>
    public int TargetFrameRate { get; private set; }
    public bool VsyncEnabled { get; private set; }
    /// <summary>多重采样等级。仅允许 1x、2x、4x，默认按平台选择。</summary>
    public int MsaaSampleCount { get; private set; }
    /// <summary>主播模式：0 关 1 开</summary>
    public bool StreamerModeEnabled { get; private set; }
    /// <summary>实时观战设置：0 显示申请，1 自动同意，2 自动拒绝。</summary>
    public int RealtimeSpectateMode { get; private set; }
    /// <summary>两次点击确认出牌：0 关 1 开</summary>
    public int HandCutConfirmMode { get; private set; }
    public bool IsHandCutConfirmEnabled => HandCutConfirmMode == 1;
    public bool WindowFocusClickProtectionEnabled { get; private set; }
    /// <summary>自动理牌花色顺序：索引对应 TileIdOrder.SuitOrderOptions（0-5，0 万饼条为默认）</summary>
    public int HandSortSuitOrderMode { get; private set; }
    /// <summary>自动理牌字牌位置：0 最后(默认) 1 第三 2 第二 3 最前（索引对应 TileIdOrder.HonorOrderOptions）</summary>
    public int HandSortHonorOrderMode { get; private set; }
    /// <summary>三元牌排序：0 中发白(45→47→46，默认)，索引对应 TileIdOrder.DragonOrderOptions（非日麻对局使用）</summary>
    public int HandSortDragonOrderMode { get; private set; }
    /// <summary>日麻三元牌排序：2 白发中(46→47→45，默认)，索引对应 TileIdOrder.RiichiDragonOrderOptions（日麻对局使用）</summary>
    public int HandSortRiichiDragonOrderMode { get; private set; }
    /// <summary>操作按钮分色：关时全部使用 GameCanvas 的 fallback 配色</summary>
    /// <summary>高番敲锣音效：默认开启</summary>
    public bool GongHuSoundEnabled { get; private set; }
    /// <summary>匹配成功音效：默认开启</summary>
    public bool MatchSuccessSoundEnabled { get; private set; }
    public bool OpeningAutoBuhuaEnabled { get; private set; }
    /// <summary>战术鸣牌规则显示「放弃」：默认关，打开后认领 force_pass。</summary>
    public bool ForcePassEnabled { get; private set; }
    public bool GuobiaoHintsDisabled { get; private set; }
    public bool MeldSpacingEnabled { get; private set; }
    /// <summary>3D card back color (default deep blue).</summary>
    public Color CardBackColor { get; private set; } = DefaultCardBackColor;
    /// <summary>3D 牌正面侧边颜色（浅灰）。</summary>
    public Color SideColor { get; private set; } = DefaultSideColor;
    /// <summary>3D 牌背面侧边颜色：BackEdgeSyncEnabled 开启时跟随牌背颜色。</summary>
    public Color BackEdgeColor { get; private set; } = DefaultBackEdgeColor;
    /// <summary>背面侧边颜色是否与牌背颜色同步（默认开启）。</summary>
    public bool BackEdgeSyncEnabled { get; private set; } = true;
    /// <summary>背面边缘颜色模式：独立 / 跟随牌背 / 跟随正面边缘。</summary>
    public CardEdgePanel.BackEdgeMode BackEdgeMode { get; private set; } = CardEdgePanel.BackEdgeMode.FollowBack;
    /// <summary>标准麻将牌面套装：official / fluffy / hkmahjong / custom。虹雀始终用官方图。</summary>
    public string StandardTilePackId { get; private set; } = TilePackIds.PackOfficial;
    /// <summary>最近一次上传的自定义牌面 zip 文件名（不含路径）。新上传覆盖。</summary>
    public string CustomTilePackFileName { get; private set; } = "";
    /// <summary>是否使用非官方标准牌面（分层预装或自定义 zip）。</summary>
    public bool CustomStandardTilePackEnabled => TilePackIds.IsLayeredPack(StandardTilePackId);
    /// <summary>2D 手牌是否在花纹下叠手牌牌面背景。官方整图默认关；透明花纹套装默认开。</summary>
    public bool UseHandFaceBackground { get; private set; } = true;
    /// <summary>3D 牌正面是否在花纹下叠 3D 牌面背景。独立开关，默认关（保持现有贴图行为）。</summary>
    public bool UseTableFaceBackground { get; private set; }
    /// <summary>3D 牌正面侧边颜色（默认跟随 _FrontColor=白）。</summary>
    public Color FrontEdgeColor { get; private set; } = Color.white;
    /// <summary>3D 牌正面侧边颜色是否与牌面背景同步（默认关）。</summary>
    public bool FrontEdgeSyncEnabled { get; private set; }
    /// <summary>3D 牌正面侧边模式：独立颜色 / 拉伸牌面到侧面 / 跟随背面独立边缘色。</summary>
    public CardEdgePanel.FrontEdgeMode FrontEdgeMode { get; private set; } = CardEdgePanel.FrontEdgeMode.Independent;
    /// <summary>3D 牌面纯色：与「3D 牌面背景」互斥。开启时牌面渲染该纯色，关闭时按 _FrontTex/_FrontBgTex 行为渲染。</summary>
    public Color TableFaceColor { get; private set; } = DefaultTableFaceColor;
    // RGB 为基础色；明暗单独保存，0 保持原色，-1 为黑色，1 为白色。
    public float CardBackBrightness { get; private set; }
    public float TableFaceBrightness { get; private set; }
    public float FrontEdgeBrightness { get; private set; }
    public float BackEdgeBrightness { get; private set; }
    public Color EffectiveCardBackColor => ApplyColorBrightness(CardBackColor, CardBackBrightness);
    public Color EffectiveTableFaceColor => ApplyColorBrightness(TableFaceColor, TableFaceBrightness);
    public Color EffectiveFrontEdgeColor => ApplyColorBrightness(FrontEdgeColor, FrontEdgeBrightness);
    public Color EffectiveBackEdgeColor => ApplyColorBrightness(BackEdgeColor, BackEdgeBrightness);
    /// <summary>是否使用 3D 牌面纯色（开启后「使用 3D 牌面背景」自动关闭）。</summary>
    public bool TableFaceUseSolidColor { get; private set; }

    /// <summary>与 RiichiTileUtil / 牌面资源一致：白板 id 为 46（47 为发）。</summary>
    public const int WhiteDragonTileId = 46;

    public int MasterVolume { get; private set; }
    public int MusicVolume { get; private set; }
    public int SoundEffectVolume { get; private set; }
    public int VoiceVolume { get; private set; }
    public AppLanguage LanguageMode => _languageMode;

    public static readonly string[] LanguageOptionLabels = { "简体中文", "繁體中文", "English", "Français", "Deutsch", "Русский", "日本語", "Español" };
    public static readonly int[] TargetFrameRateOptions = { 60, 90, 120, 180, 220, 300 };
    public static readonly int[] MsaaSampleCountOptions = { 1, 2, 4 };
    private const int DefaultTargetFrameRate = 60;

#if !UNITY_EDITOR && (UNITY_ANDROID || UNITY_IOS)
    public const int DefaultMsaaSampleCount = 1;
#elif !UNITY_EDITOR && UNITY_WEBGL
    public const int DefaultMsaaSampleCount = 2;
#elif UNITY_EDITOR || UNITY_STANDALONE
    public const int DefaultMsaaSampleCount = 4;
#else
    public const int DefaultMsaaSampleCount = 2;
#endif

#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
    public const int DefaultHandCutConfirmMode = 1;
#else
    public const int DefaultHandCutConfirmMode = 0;
#endif

    private void Awake() {
        if (Instance != null && Instance != this) {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        // 供 WebGL 的 JS 插件 SendMessage 定位用
        gameObject.name = "GlobalConfig";

        // 加载用户配置
        InitializeHandSurfaceDefaults();
        MasterVolume = PlayerPrefs.GetInt(KEY_MASTER_VOLUME, DEFAULT_VOLUME);
        MusicVolume = PlayerPrefs.GetInt(KEY_MUSIC_VOLUME, DEFAULT_VOLUME);
        SoundEffectVolume = PlayerPrefs.GetInt(KEY_SOUND_EFFECT_VOLUME, DEFAULT_VOLUME);
        VoiceVolume = PlayerPrefs.GetInt(KEY_VOICE_VOLUME, DEFAULT_VOLUME);

        WhiteDragonFaceMode = PlayerPrefs.GetInt(KEY_WHITE_DRAGON_FACE, 1);
        MoqieShortcutMode = PlayerPrefs.GetInt(KEY_MOQIE_SHORTCUT, 0);
        AskOtherPassShortcutMode = LoadAskOtherPassShortcutMode();
        StreamerModeEnabled = PlayerPrefs.GetInt(KEY_STREAMER_MODE, 0) == 1;
        RealtimeSpectateMode = NormalizeRealtimeSpectateMode(PlayerPrefs.GetInt(KEY_REALTIME_SPECTATE_MODE, 0));
        HandCutConfirmMode = PlayerPrefs.GetInt(KEY_HAND_CUT_CONFIRM, DefaultHandCutConfirmMode);
        WindowFocusClickProtectionEnabled = PlayerPrefs.GetInt(KEY_WINDOW_FOCUS_CLICK_PROTECTION, 0) == 1;
        WindowFocusClickProtection.SetEnabled(WindowFocusClickProtectionEnabled);
        HandSortSuitOrderMode = Mathf.Clamp(PlayerPrefs.GetInt(KEY_HAND_SORT_SUIT_ORDER, 0), 0, TileIdOrder.SuitOrderOptions.Length - 1);
        HandSortHonorOrderMode = Mathf.Clamp(PlayerPrefs.GetInt(KEY_HAND_SORT_HONOR_ORDER, 0), 0, TileIdOrder.HonorOrderOptions.Length - 1);
        HandSortDragonOrderMode = Mathf.Clamp(PlayerPrefs.GetInt(KEY_HAND_SORT_DRAGON_ORDER, 0), 0, TileIdOrder.DragonOrderOptions.Length - 1);
        HandSortRiichiDragonOrderMode = Mathf.Clamp(PlayerPrefs.GetInt(KEY_HAND_SORT_RIICHI_DRAGON_ORDER, 2), 0, TileIdOrder.RiichiDragonOrderOptions.Length - 1);
        _languageMode = (AppLanguage)Mathf.Clamp(PlayerPrefs.HasKey(KEY_LANGUAGE)
            ? PlayerPrefs.GetInt(KEY_LANGUAGE) : (int)SystemAppLanguage.Detect(), 0, LanguageOptionLabels.Length - 1);
        PlatformTypography.Refresh();
        TileCornerLabelsEnabled = PlayerPrefs.GetInt(TileCornerLabelsKey, 0) == 1;
        if (PlayerPrefs.HasKey("RiichiDoraHintsEnabled")) {
            PlayerPrefs.DeleteKey("RiichiDoraHintsEnabled");
            PlayerPrefs.Save();
        }
        GongHuSoundEnabled = PlayerPrefs.GetInt(KEY_GONG_HU_SOUND_ENABLED, 1) == 1;
        MatchSuccessSoundEnabled = PlayerPrefs.GetInt(KEY_MATCH_SUCCESS_SOUND_ENABLED, 1) == 1;
        OpeningAutoBuhuaEnabled = PlayerPrefs.GetInt(KEY_OPENING_AUTO_BUHUA_ENABLED, 1) == 1;
        ForcePassEnabled = PlayerPrefs.GetInt(KEY_FORCE_PASS_ENABLED, 0) == 1;
        GuobiaoHintsDisabled = PlayerPrefs.GetInt(KEY_DISABLE_GUOBIAO_HINTS, 0) == 1;
        MeldSpacingEnabled = PlayerPrefs.GetInt(KEY_MELD_SPACING_ENABLED, 0) == 1;
        if (PlayerPrefs.HasKey(KEY_LEGACY_TILE_OUTLINE_PRESET)) {
            PlayerPrefs.DeleteKey(KEY_LEGACY_TILE_OUTLINE_PRESET);
            PlayerPrefs.Save();
        }
        CardBackColor = LoadCardBackColor();
        SideColor = LoadSideColor();
        BackEdgeColor = LoadBackEdgeColor();
        BackEdgeSyncEnabled = PlayerPrefs.GetInt(KEY_BACK_EDGE_SYNC, 1) == 1;
        BackEdgeMode = (CardEdgePanel.BackEdgeMode)Mathf.Clamp(
            PlayerPrefs.GetInt(KEY_BACK_EDGE_MODE, BackEdgeSyncEnabled ? 1 : 0), 0, 2);
        FrontEdgeColor = LoadFrontEdgeColor();
        FrontEdgeSyncEnabled = PlayerPrefs.GetInt(KEY_FRONT_EDGE_SYNC, 0) == 1;
        FrontEdgeMode = (CardEdgePanel.FrontEdgeMode)Mathf.Clamp(
            PlayerPrefs.GetInt(KEY_FRONT_EDGE_MODE, FrontEdgeSyncEnabled ? 1 : 0), 0, 2);
        MigrateLegacyFrontTexFollowFlags();
        TableFaceColor = LoadTableFaceColor();
        LoadCardColorBrightness();
        TableFaceUseSolidColor = PlayerPrefs.GetInt(KEY_TABLE_FACE_USE_SOLID, 0) == 1;
        UseTableFaceBackground = LoadUseTableFaceBackground();
        StandardTilePackId = LoadStandardTilePackId();
        CustomTilePackFileName = PlayerPrefs.GetString(KEY_CUSTOM_TILE_PACK_FILE_NAME, "");
        UseHandFaceBackground = LoadUseHandFaceBackground(StandardTilePackId);
        TileIdOrder.SetSortRule(HandSortSuitOrderMode, HandSortHonorOrderMode, HandSortDragonOrderMode, HandSortRiichiDragonOrderMode);
        VsyncEnabled = PlayerPrefs.GetInt(KEY_VSYNC_ENABLED, 1) == 1;
        TargetFrameRate = NormalizeTargetFrameRate(PlayerPrefs.GetInt(KEY_TARGET_FRAME_RATE, DefaultTargetFrameRate));
        MsaaSampleCount = NormalizeMsaaSampleCount(PlayerPrefs.GetInt(KEY_MSAA_SAMPLE_COUNT, DefaultMsaaSampleCount));

        ApplyVsync();
        ApplyTargetFrameRate();
        Application.runInBackground = true;
        ApplyAntialiasingByPlatform();
        Card3DPresetLibrary.Ensure(this);
    }

    private void Start() {
        ApplyCameraAntialiasingByPlatform();
        if (UniversalRenderPipeline.asset is UniversalRenderPipelineAsset urpAsset) {
            SceneRenderScaleProfile.RefreshRuntimeShadowDistance(urpAsset);
        }
        ApplyTileOutlineStyle();
#if !UNITY_WEBGL || UNITY_EDITOR
        UnityAssetIdb.EnsureReady(() => {
            HandSurfaceLibrary.EnsureReady();
            TileFaceResolver.EnsureLoaded();
            if (Desktop.Instance != null) {
                Desktop.Instance.RefreshAppearance();
            }
            CardBackManager.ApplySavedConfig();
            if (CardBackConfigPanel.Instance != null) {
                CardBackConfigPanel.Instance.ReloadSaved();
            }
        });
#else
        if (CardBackManager.AppearanceVisible) CardBackManager.EnterWebAppearance();
#endif
    }

    public void SetCustomStandardTilePackEnabled(bool enabled) {
        SetStandardTilePackId(enabled ? TilePackIds.PackCustom : TilePackIds.PackOfficial);
    }

    public void SetStandardTilePackId(string packId) {
        TileFaceResolver.SelectPack(packId);
    }

    internal void StoreStandardTilePackId(string packId) {
        StandardTilePackId = TilePackIds.NormalizePackId(packId);
        PlayerPrefs.SetString(KEY_STANDARD_TILE_PACK_ID, StandardTilePackId);
        PlayerPrefs.SetInt(KEY_CUSTOM_STANDARD_TILE_PACK, CustomStandardTilePackEnabled ? 1 : 0);
        SetUseHandFaceBackground(TilePackIds.DefaultUseHandFaceBackground(StandardTilePackId));
    }

    public void SetCustomTilePackFileName(string fileName) {
        CustomTilePackFileName = string.IsNullOrEmpty(fileName)
            ? ""
            : System.IO.Path.GetFileName(fileName);
        PlayerPrefs.SetString(KEY_CUSTOM_TILE_PACK_FILE_NAME, CustomTilePackFileName);
        PlayerPrefs.Save();
    }

    public void SetUseHandFaceBackground(bool enabled) {
        // 兼容旧调用；透明标准牌始终有牌体，旧关闭值不再控制叠底。
        UseHandFaceBackground = true;
        PlayerPrefs.DeleteKey(KEY_USE_HAND_FACE_BACKGROUND);
        PlayerPrefs.Save();
    }

    public void SetUseTableFaceBackground(bool enabled) {
        UseTableFaceBackground = enabled;
        PlayerPrefs.SetInt(KEY_USE_TABLE_FACE_BACKGROUND, enabled ? 1 : 0);
        // 与「使用 3D 牌面纯色」互斥
        if (enabled) {
            TableFaceUseSolidColor = false;
            PlayerPrefs.SetInt(KEY_TABLE_FACE_USE_SOLID, 0);
        }
        PlayerPrefs.Save();
        NotifyCard3DAppearanceChanged();
    }

    private static bool LoadUseTableFaceBackground() {
        if (!PlayerPrefs.HasKey(KEY_USE_TABLE_FACE_BACKGROUND)) return false;
        return PlayerPrefs.GetInt(KEY_USE_TABLE_FACE_BACKGROUND, 0) == 1;
    }

    /// <summary>
    /// 旧版「跟随 3D 牌面背景 / 拉伸到边缘」独立开关已并入 FrontEdgeMode.FollowTableBg。
    /// </summary>
    private void MigrateLegacyFrontTexFollowFlags()
    {
        bool legacyStretch = PlayerPrefs.GetInt(KEY_FRONT_TEX_FOLLOW_TABLE_BG, 0) == 1
            || PlayerPrefs.GetInt(KEY_FRONT_TEX_FOLLOW_TABLE_BG_TO_EDGE, 0) == 1
            || PlayerPrefs.GetInt(KEY_FRONT_TEX_EXTEND_EDGE, 0) == 1;
        if (!legacyStretch || FrontEdgeMode != CardEdgePanel.FrontEdgeMode.Independent) return;
        FrontEdgeMode = CardEdgePanel.FrontEdgeMode.FollowTableBg;
        FrontEdgeSyncEnabled = true;
        PlayerPrefs.SetInt(KEY_FRONT_EDGE_MODE, (int)FrontEdgeMode);
        PlayerPrefs.SetInt(KEY_FRONT_EDGE_SYNC, 1);
        PlayerPrefs.Save();
    }

    /// <summary>设置 3D 牌面纯色（与「使用 3D 牌面背景」互斥）。开启后背景自动关闭。</summary>
    public void SetTableFaceColor(Color color) {
        TableFaceColor = color;
        PlayerPrefs.SetString(KEY_TABLE_FACE_COLOR, ColorUtility.ToHtmlStringRGBA(color));
        PlayerPrefs.Save();
        NotifyCard3DAppearanceChanged();
    }

    public void SetTableFaceUseSolidColor(bool enabled) {
        TableFaceUseSolidColor = enabled;
        PlayerPrefs.SetInt(KEY_TABLE_FACE_USE_SOLID, enabled ? 1 : 0);
        // 与「使用 3D 牌面背景」互斥
        if (enabled) {
            UseTableFaceBackground = false;
            PlayerPrefs.SetInt(KEY_USE_TABLE_FACE_BACKGROUND, 0);
        }
        PlayerPrefs.Save();
        NotifyCard3DAppearanceChanged();
    }

    public void SetFrontEdgeColor(Color color) {
        FrontEdgeColor = color;
        PlayerPrefs.SetString(KEY_FRONT_EDGE_COLOR, ColorUtility.ToHtmlStringRGBA(color));
        PlayerPrefs.Save();
        NotifyCard3DAppearanceChanged();
    }

    public void SetFrontEdgeMode(CardEdgePanel.FrontEdgeMode mode) {
        FrontEdgeMode = mode;
        FrontEdgeSyncEnabled = mode == CardEdgePanel.FrontEdgeMode.FollowTableBg;
        PlayerPrefs.SetInt(KEY_FRONT_EDGE_MODE, (int)mode);
        PlayerPrefs.SetInt(KEY_FRONT_EDGE_SYNC, FrontEdgeSyncEnabled ? 1 : 0);
        PlayerPrefs.Save();
        NotifyCard3DAppearanceChanged();
    }

    public void SetSelectedTableBackground(string path, bool isCustom) {
        PlayerPrefs.SetString(KEY_TABLE_BG_PATH, path ?? "");
        PlayerPrefs.SetInt(KEY_TABLE_BG_IS_CUSTOM, isCustom ? 1 : 0);
        PlayerPrefs.Save();
        NotifyCard3DAppearanceChanged();
    }

    public (string path, bool isCustom) GetSelectedTableBackground() {
        if (runtimeCardAppearance != null) return (runtimeCardAppearance.backgroundImage, runtimeCardAppearance.backgroundImageCustom);
        string path = PlayerPrefs.GetString(KEY_TABLE_BG_PATH, "");
        bool isCustom = PlayerPrefs.GetInt(KEY_TABLE_BG_IS_CUSTOM, 0) == 1;
        return (path, isCustom);
    }

    private static bool LoadUseHandFaceBackground(string packId) {
        // 迁移旧 false/true：只清理手牌旧开关，独立 3D 背景与纯色设置不变。
        if (PlayerPrefs.HasKey(KEY_USE_HAND_FACE_BACKGROUND)) {
            PlayerPrefs.DeleteKey(KEY_USE_HAND_FACE_BACKGROUND);
            PlayerPrefs.Save();
        }
        return true;
    }

    private static string LoadStandardTilePackId() {
        string packId = PlayerPrefs.GetString(KEY_STANDARD_TILE_PACK_ID, "");
        if (string.IsNullOrEmpty(packId)) {
            packId = PlayerPrefs.GetInt(KEY_CUSTOM_STANDARD_TILE_PACK, 0) == 1
                ? TilePackIds.PackCustom
                : TilePackIds.PackOfficial;
        }
        return TilePackIds.NormalizePackId(packId);
    }

    public void SetMasterVolume(int volume) {
        MasterVolume = Mathf.Clamp(volume, 0, 100);
        PlayerPrefs.SetInt(KEY_MASTER_VOLUME, MasterVolume);
        PlayerPrefs.Save();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetMusicVolume(int volume) {
        MusicVolume = Mathf.Clamp(volume, 0, 100);
        PlayerPrefs.SetInt(KEY_MUSIC_VOLUME, MusicVolume);
        PlayerPrefs.Save();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetSoundEffectVolume(int volume) {
        SoundEffectVolume = Mathf.Clamp(volume, 0, 100);
        PlayerPrefs.SetInt(KEY_SOUND_EFFECT_VOLUME, SoundEffectVolume);
        PlayerPrefs.Save();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetVoiceVolume(int volume) {
        VoiceVolume = Mathf.Clamp(volume, 0, 100);
        PlayerPrefs.SetInt(KEY_VOICE_VOLUME, VoiceVolume);
        PlayerPrefs.Save();
        GameplaySettingsChanged?.Invoke();
    }

    public float GetSoundEffectVolumeRatio() {
        return MasterVolume * SoundEffectVolume / 10000f;
    }

    public float GetVoiceVolumeRatio() {
        return MasterVolume * VoiceVolume / 10000f;
    }

    // 保存桌布选择
    public void SetSelectedTableCloth(string path, bool isCustom) {
        // Preserve an inferred legacy seam before replacing the old combined key.
        int seam = GetSelectedTableSeam();
        PlayerPrefs.SetString("SelectedTableClothPath", NormalizeTableCloth(path, isCustom));
        PlayerPrefs.SetInt("SelectedTableClothIsCustom", isCustom ? 1 : 0);
        PlayerPrefs.SetInt("SelectedTableSeam", seam);
        PlayerPrefs.Save();
    }

    // 保存桌边选择
    public void SetSelectedTableEdge(string path, bool isCustom) {
        PlayerPrefs.SetString("SelectedTableEdgePath", path);
        PlayerPrefs.SetInt("SelectedTableEdgeIsCustom", isCustom ? 1 : 0);
        PlayerPrefs.Save();
    }

    // 获取桌布选择
    public (string path, bool isCustom) GetSelectedTableCloth() {
        string path = PlayerPrefs.GetString("SelectedTableClothPath", "");
        bool isCustom = PlayerPrefs.GetInt("SelectedTableClothIsCustom", 0) == 1;
        return (NormalizeTableCloth(path, isCustom), isCustom);
    }

    private static string NormalizeTableCloth(string path, bool isCustom) {
        if (!isCustom && TableSurfaceNames.TryGetMetalSeam(path, out _, out int background)) {
            return background == 0 ? "Tablecloth_blue" : background == 1 ? "Tablecloth_green" : "Tablecloth_green2";
        }
        return path ?? "";
    }

    // -1 = no seams; retired profiles and new configurations use the default.
    public int GetSelectedTableSeam() {
        if (PlayerPrefs.HasKey("SelectedTableSeam"))
            return TableSurfaceNames.NormalizeSeamStyle(PlayerPrefs.GetInt("SelectedTableSeam", TableSurfaceNames.DefaultSeam));
        if (PlayerPrefs.GetInt("SelectedTableClothIsCustom", 0) == 0 &&
            TableSurfaceNames.TryGetMetalSeam(PlayerPrefs.GetString("SelectedTableClothPath", ""), out int style, out _))
            return TableSurfaceNames.NormalizeSeamStyle(style);
        return TableSurfaceNames.DefaultSeam;
    }

    public void SetSelectedTableSeam(int style) {
        var selected = GetSelectedTableCloth();
        PlayerPrefs.SetString("SelectedTableClothPath", selected.path);
        PlayerPrefs.SetInt("SelectedTableClothIsCustom", selected.isCustom ? 1 : 0);
        PlayerPrefs.SetInt("SelectedTableSeam", TableSurfaceNames.NormalizeSeamStyle(style));
        PlayerPrefs.Save();
    }

    // 获取桌边选择
    public (string path, bool isCustom) GetSelectedTableEdge() {
        string path = PlayerPrefs.GetString("SelectedTableEdgePath", "");
        bool isCustom = PlayerPrefs.GetInt("SelectedTableEdgeIsCustom", 0) == 1;
        string normalized = TableFrameRenderer.NormalizeSelection(path, isCustom);
        if (normalized != path) {
            PlayerPrefs.SetString("SelectedTableEdgePath", normalized);
            PlayerPrefs.Save();
        }
        return (normalized, isCustom);
    }

    /// <summary>Set and persist the 3D card back color.</summary>
    public void SetCardBackColor(Color color) {
        CardBackColor = color;
        PlayerPrefs.SetString(KEY_CARD_BACK_COLOR, ColorUtility.ToHtmlStringRGBA(color));
        PlayerPrefs.Save();
        NotifyCard3DAppearanceChanged();
    }

    public int GetSelectedTableShadow() => TableLightingPresets.ClampShadow(PlayerPrefs.GetInt("SelectedTableShadow", TableLightingPresets.DefaultShadow));

    public void SetSelectedTableShadow(int style) {
        PlayerPrefs.SetInt("SelectedTableShadow", TableLightingPresets.ClampShadow(style));
        PlayerPrefs.Save();
    }

    public int GetSelectedTableLight() => TableLightingPresets.ClampLight(PlayerPrefs.GetInt("SelectedTableLight", TableLightingPresets.DefaultLight));

    public void SetSelectedTableLight(int style) {
        PlayerPrefs.SetInt("SelectedTableLight", TableLightingPresets.ClampLight(style));
        PlayerPrefs.Save();
    }

    private const string TableContactOutlineKey = "TableContactOutlineEnabled";

    public bool GetTableContactOutlineEnabled() => PlayerPrefs.GetInt(TableContactOutlineKey, 1) != 0;

    public void SetTableContactOutlineEnabled(bool enabled) {
        PlayerPrefs.SetInt(TableContactOutlineKey, enabled ? 1 : 0);
        PlayerPrefs.Save();
    }

    public static Color ApplyColorBrightness(Color baseColor, float brightness) {
        brightness = Mathf.Clamp(brightness, -1f, 1f);
        Color result = brightness < 0f
            ? Color.Lerp(baseColor, Color.black, -brightness)
            : Color.Lerp(baseColor, Color.white, brightness);
        result.a = baseColor.a;
        return result;
    }

    private void LoadCardColorBrightness() {
        CardBackBrightness = Mathf.Clamp(PlayerPrefs.GetFloat("CardBackBrightness", 0f), -1f, 1f);
        TableFaceBrightness = Mathf.Clamp(PlayerPrefs.GetFloat("TableFaceBrightness", 0f), -1f, 1f);
        FrontEdgeBrightness = Mathf.Clamp(PlayerPrefs.GetFloat("FrontEdgeBrightness", 0f), -1f, 1f);
        BackEdgeBrightness = Mathf.Clamp(PlayerPrefs.GetFloat("BackEdgeBrightness", 0f), -1f, 1f);
    }

    private static float SaveCardColorBrightness(string key, float value) {
        value = Mathf.Clamp(value, -1f, 1f);
        PlayerPrefs.SetFloat(key, value);
        PlayerPrefs.Save();
        return value;
    }

    public void SetCardBackBrightness(float value) {
        CardBackBrightness = SaveCardColorBrightness("CardBackBrightness", value); NotifyCard3DAppearanceChanged();
    }
    public void SetTableFaceBrightness(float value) {
        TableFaceBrightness = SaveCardColorBrightness("TableFaceBrightness", value); NotifyCard3DAppearanceChanged();
    }
    public void SetFrontEdgeBrightness(float value) {
        FrontEdgeBrightness = SaveCardColorBrightness("FrontEdgeBrightness", value); NotifyCard3DAppearanceChanged();
    }
    public void SetBackEdgeBrightness(float value) {
        BackEdgeBrightness = SaveCardColorBrightness("BackEdgeBrightness", value); NotifyCard3DAppearanceChanged();
    }

    /// <summary>Save card back image selection (path, or IndexedDB key on WebGL).</summary>
    public void SetSelectedCardBackImage(string path, bool isCustom) {
        PlayerPrefs.SetString(KEY_CARD_BACK_IMAGE_PATH, path ?? "");
        PlayerPrefs.SetInt(KEY_CARD_BACK_IMAGE_IS_CUSTOM, isCustom ? 1 : 0);
        PlayerPrefs.Save();
        NotifyCard3DAppearanceChanged();
    }

    /// <summary>Set and persist the 3D front-side edge color.</summary>
    public void SetSideColor(Color color) {
        SideColor = color;
        PlayerPrefs.SetString(KEY_SIDE_COLOR, ColorUtility.ToHtmlStringRGBA(color));
        PlayerPrefs.SetInt(KEY_SIDE_LIGHTING_VERSION, 1);
        PlayerPrefs.Save();
        NotifyCard3DAppearanceChanged();
    }

    /// <summary>Set and persist the 3D back-side edge color.</summary>
    public void SetBackEdgeColor(Color color) {
        BackEdgeColor = color;
        PlayerPrefs.SetString(KEY_BACK_EDGE_COLOR, ColorUtility.ToHtmlStringRGBA(color));
        PlayerPrefs.Save();
        NotifyCard3DAppearanceChanged();
    }

    /// <summary>Set and persist whether the back-side edge color syncs with the card back color.</summary>
    public void SetBackEdgeSyncEnabled(bool enabled) {
        BackEdgeSyncEnabled = enabled;
        BackEdgeMode = enabled ? CardEdgePanel.BackEdgeMode.FollowBack : CardEdgePanel.BackEdgeMode.Independent;
        PlayerPrefs.SetInt(KEY_BACK_EDGE_SYNC, enabled ? 1 : 0);
        PlayerPrefs.SetInt(KEY_BACK_EDGE_MODE, (int)BackEdgeMode);
        PlayerPrefs.Save();
        NotifyCard3DAppearanceChanged();
    }

    /// <summary>Set and persist the back edge color mode (independent / follow back / follow front).</summary>
    public void SetBackEdgeMode(CardEdgePanel.BackEdgeMode mode) {
        BackEdgeMode = mode;
        BackEdgeSyncEnabled = mode == CardEdgePanel.BackEdgeMode.FollowBack;
        PlayerPrefs.SetInt(KEY_BACK_EDGE_MODE, (int)mode);
        PlayerPrefs.SetInt(KEY_BACK_EDGE_SYNC, BackEdgeSyncEnabled ? 1 : 0);
        PlayerPrefs.Save();
        NotifyCard3DAppearanceChanged();
    }

    /// <summary>Get card back image selection.</summary>
    public (string path, bool isCustom) GetSelectedCardBackImage() {
        if (runtimeCardAppearance != null) return (runtimeCardAppearance.backImage, runtimeCardAppearance.backImageCustom);
        string path = PlayerPrefs.GetString(KEY_CARD_BACK_IMAGE_PATH, "");
        bool isCustom = PlayerPrefs.GetInt(KEY_CARD_BACK_IMAGE_IS_CUSTOM, 0) == 1;
        return (path, isCustom);
    }

    private static void InitializeHandSurfaceDefaults() {
        int version = PlayerPrefs.GetInt(KEY_HAND_SURFACE_DEFAULT_VERSION, 0);
        if (version >= 2) return;
        // 此入口先于其他配置加载；快捷设置的旧迁移标记在历次启动时都会保存。
        // 旧用户未显式选择过底图时仍用经典，新安装才采用靛蓝；已有选择不覆盖。
        bool existingUser = PlayerPrefs.HasKey(KEY_ASK_OTHER_PASS_SHORTCUT_ORDER_V2)
            || PlayerPrefs.HasKey("Login_Username") || PlayerPrefs.HasKey(KEY_MASTER_VOLUME)
            || PlayerPrefs.HasKey("SelectedTableClothPath") || PlayerPrefs.HasKey(KEY_STANDARD_TILE_PACK_ID)
            || PlayerPrefs.HasKey(KEY_HAND_BG_PATH) || PlayerPrefs.HasKey(KEY_HAND_BACK_PATH)
            || PlayerPrefs.HasKey(KEY_HAND_BG_IS_CUSTOM) || PlayerPrefs.HasKey(KEY_HAND_BACK_IS_CUSTOM)
            || PlayerPrefs.HasKey(KEY_HAND_BACK_AUTO_FOLLOW);
        InitializeSelection(KEY_HAND_BG_PATH, KEY_HAND_BG_IS_CUSTOM, false);
        InitializeSelection(KEY_HAND_BACK_PATH, KEY_HAND_BACK_IS_CUSTOM, true);
        PlayerPrefs.SetInt(KEY_HAND_SURFACE_DEFAULT_VERSION, 2);
        PlayerPrefs.Save();

        void InitializeSelection(string pathKey, string customKey, bool back) {
            if (PlayerPrefs.HasKey(pathKey)) return;
            bool classic = (version == 0 && existingUser) || PlayerPrefs.GetInt(customKey, 0) == 1;
            PlayerPrefs.SetString(pathKey, classic ? "" : HandSurfaceStyles.ResourcePath(HandSurfaceStyles.DefaultIndex, back));
            if (!PlayerPrefs.HasKey(customKey)) PlayerPrefs.SetInt(customKey, 0);
        }
    }

    public void SetSelectedHandBackground(string path, bool isCustom) {
        PlayerPrefs.SetString(KEY_HAND_BG_PATH, path ?? "");
        PlayerPrefs.SetInt(KEY_HAND_BG_IS_CUSTOM, isCustom ? 1 : 0);
        PlayerPrefs.Save();
    }

    // New/reset settings follow by default; an explicit manual opt-out is still remembered.
    public bool HandBackAutoFollow => PlayerPrefs.GetInt(KEY_HAND_BACK_AUTO_FOLLOW, 1) == 1;

    public void SetHandBackAutoFollow(bool enabled) {
        PlayerPrefs.SetInt(KEY_HAND_BACK_AUTO_FOLLOW, enabled ? 1 : 0);
        PlayerPrefs.Save();
    }

    public (string path, bool isCustom) GetSelectedHandBackground() {
        string path = PlayerPrefs.GetString(KEY_HAND_BG_PATH, HandSurfaceStyles.ResourcePath(HandSurfaceStyles.DefaultIndex, false));
        bool isCustom = PlayerPrefs.GetInt(KEY_HAND_BG_IS_CUSTOM, 0) == 1;
        if (!isCustom && HandSurfaceStyles.FindIndex(path, false) < 0) {
            path = HandSurfaceStyles.ResourcePath(HandSurfaceStyles.DefaultIndex, false);
            SetSelectedHandBackground(path, false);
        }
        return (path, isCustom);
    }

    public void SetSelectedHandBack(string path, bool isCustom) {
        PlayerPrefs.SetString(KEY_HAND_BACK_PATH, path ?? "");
        PlayerPrefs.SetInt(KEY_HAND_BACK_IS_CUSTOM, isCustom ? 1 : 0);
        PlayerPrefs.Save();
    }

    public (string path, bool isCustom) GetSelectedHandBack() {
        string path = PlayerPrefs.GetString(KEY_HAND_BACK_PATH, HandSurfaceStyles.ResourcePath(HandSurfaceStyles.DefaultIndex, true));
        bool isCustom = PlayerPrefs.GetInt(KEY_HAND_BACK_IS_CUSTOM, 0) == 1;
        if (!isCustom && HandSurfaceStyles.FindIndex(path, true) < 0) {
            path = HandSurfaceStyles.ResourcePath(HandSurfaceStyles.DefaultIndex, true);
            SetSelectedHandBack(path, false);
        }
        return (path, isCustom);
    }

    private static Color LoadCardBackColor() {
        string hex = PlayerPrefs.GetString(KEY_CARD_BACK_COLOR, "");
        if (!string.IsNullOrEmpty(hex)) {
            string normalized = hex.StartsWith("#") ? hex : "#" + hex;
            if (ColorUtility.TryParseHtmlString(normalized, out Color color)) {
                return color;
            }
        }
        return DefaultCardBackColor;
    }

    private static Color LoadSideColor() {
        string hex = PlayerPrefs.GetString(KEY_SIDE_COLOR, "");
        if (!string.IsNullOrEmpty(hex)) {
            string normalized = hex.StartsWith("#") ? hex : "#" + hex;
            if (ColorUtility.TryParseHtmlString(normalized, out Color color)) {
                // Migrate only the former default grey, which simulated lighting.
                // Other saved custom colors remain intentional plastic colors.
                if (PlayerPrefs.GetInt(KEY_SIDE_LIGHTING_VERSION, 0) < 1
                    && ColorUtility.ToHtmlStringRGBA(color) == "B6B6B6FF") {
                    PlayerPrefs.SetString(KEY_SIDE_COLOR, ColorUtility.ToHtmlStringRGBA(DefaultSideColor));
                    PlayerPrefs.SetInt(KEY_SIDE_LIGHTING_VERSION, 1);
                    PlayerPrefs.Save();
                    return DefaultSideColor;
                }
                return color;
            }
        }
        return DefaultSideColor;
    }

    private static Color LoadFrontEdgeColor() {
        string hex = PlayerPrefs.GetString(KEY_FRONT_EDGE_COLOR, "");
        if (!string.IsNullOrEmpty(hex)) {
            string normalized = hex.StartsWith("#") ? hex : "#" + hex;
            if (ColorUtility.TryParseHtmlString(normalized, out Color color)) {
                return color;
            }
        }
        return Color.white;
    }

    private static Color LoadBackEdgeColor() {
        string hex = PlayerPrefs.GetString(KEY_BACK_EDGE_COLOR, "");
        if (!string.IsNullOrEmpty(hex)) {
            string normalized = hex.StartsWith("#") ? hex : "#" + hex;
            if (ColorUtility.TryParseHtmlString(normalized, out Color color)) {
                return color;
            }
        }
        return DefaultBackEdgeColor;
    }

    private static Color LoadTableFaceColor() {
        string hex = PlayerPrefs.GetString(KEY_TABLE_FACE_COLOR, "");
        if (!string.IsNullOrEmpty(hex)) {
            string normalized = hex.StartsWith("#") ? hex : "#" + hex;
            if (ColorUtility.TryParseHtmlString(normalized, out Color color)) {
                return color;
            }
        }
        return DefaultTableFaceColor;
    }

    public static string GetTitleText(int titleId) {
        return titleId > 1 && titleDictionary.TryGetValue(titleId, out string name) && !string.IsNullOrWhiteSpace(name)
            ? name : PlatformText.Get(DefaultTitleName);
    }

    public static void ApplyTitleCatalog(TitleDefinition[] catalog) {
        if (catalog == null) return;
        titleDictionary.Clear();
        titleDictionary[1] = DefaultTitleName;
        foreach (TitleDefinition title in catalog) {
            if (title != null && title.title_id > 1 && title.is_enabled)
                titleDictionary[title.title_id] = title.name ?? "";
        }
        GameSettings.NotifyTitleChanged(0, 1);
    }

    public bool UseBlankWhiteDragonFace(int tileId) {
        return WhiteDragonFaceMode == 0 && tileId == WhiteDragonTileId;
    }

    public void SetWhiteDragonFaceMode(int mode) {
        WhiteDragonFaceMode = Mathf.Clamp(mode, 0, 1);
        PlayerPrefs.SetInt(KEY_WHITE_DRAGON_FACE, WhiteDragonFaceMode);
        PlayerPrefs.Save();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetMoqieShortcutMode(int mode) {
        MoqieShortcutMode = Mathf.Clamp(mode, 0, 2);
        PlayerPrefs.SetInt(KEY_MOQIE_SHORTCUT, MoqieShortcutMode);
        PlayerPrefs.Save();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetAskOtherPassShortcutMode(int mode) {
        AskOtherPassShortcutMode = Mathf.Clamp(mode, 0, 2);
        PlayerPrefs.SetInt(KEY_ASK_OTHER_PASS_SHORTCUT, AskOtherPassShortcutMode);
        PlayerPrefs.SetInt(KEY_ASK_OTHER_PASS_SHORTCUT_ORDER_V2, 1);
        PlayerPrefs.Save();
        GameplaySettingsChanged?.Invoke();
    }

    private static int LoadAskOtherPassShortcutMode() {
        int mode = PlayerPrefs.GetInt(KEY_ASK_OTHER_PASS_SHORTCUT, 0);
        if (PlayerPrefs.GetInt(KEY_ASK_OTHER_PASS_SHORTCUT_ORDER_V2, 0) == 0) {
            // 旧顺序：0 右键 1 无 2 双击 → 新顺序：0 右键 1 双击 2 无
            if (mode == 1) mode = 2;
            else if (mode == 2) mode = 1;
            PlayerPrefs.SetInt(KEY_ASK_OTHER_PASS_SHORTCUT, mode);
            PlayerPrefs.SetInt(KEY_ASK_OTHER_PASS_SHORTCUT_ORDER_V2, 1);
            PlayerPrefs.Save();
        }
        return Mathf.Clamp(mode, 0, 2);
    }

    public void SetStreamerModeEnabled(bool enabled) {
        StreamerModeEnabled = enabled;
        PlayerPrefs.SetInt(KEY_STREAMER_MODE, enabled ? 1 : 0);
        PlayerPrefs.Save();
        StreamerModeHelper.NotifyChanged();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetRealtimeSpectateMode(int mode) {
        RealtimeSpectateMode = NormalizeRealtimeSpectateMode(mode);
        PlayerPrefs.SetInt(KEY_REALTIME_SPECTATE_MODE, RealtimeSpectateMode);
        PlayerPrefs.Save();
        GameplaySettingsChanged?.Invoke();
    }

    private static int NormalizeRealtimeSpectateMode(int mode) {
        return mode >= 0 && mode <= 2 ? mode : 0;
    }

    public void SetWindowFocusClickProtection(bool enabled) {
        if (WindowFocusClickProtectionEnabled == enabled) return;
        WindowFocusClickProtectionEnabled = enabled;
        PlayerPrefs.SetInt(KEY_WINDOW_FOCUS_CLICK_PROTECTION, enabled ? 1 : 0);
        PlayerPrefs.Save();
        WindowFocusClickProtection.SetEnabled(enabled);
        GameplaySettingsChanged?.Invoke();
    }

    public void SetHandCutConfirmMode(int mode) {
        HandCutConfirmMode = Mathf.Clamp(mode, 0, 1);
        PlayerPrefs.SetInt(KEY_HAND_CUT_CONFIRM, HandCutConfirmMode);
        PlayerPrefs.Save();
        if (HandCardSelectionController.Instance != null) {
            HandCardSelectionController.Instance.DisarmAll();
        }
        GameplaySettingsChanged?.Invoke();
    }

    public void SetHandSortSuitOrderMode(int mode) {
        HandSortSuitOrderMode = Mathf.Clamp(mode, 0, TileIdOrder.SuitOrderOptions.Length - 1);
        PlayerPrefs.SetInt(KEY_HAND_SORT_SUIT_ORDER, HandSortSuitOrderMode);
        PlayerPrefs.Save();
        ApplyHandSortRule();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetHandSortHonorOrderMode(int mode) {
        HandSortHonorOrderMode = Mathf.Clamp(mode, 0, TileIdOrder.HonorOrderOptions.Length - 1);
        PlayerPrefs.SetInt(KEY_HAND_SORT_HONOR_ORDER, HandSortHonorOrderMode);
        PlayerPrefs.Save();
        ApplyHandSortRule();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetHandSortDragonOrderMode(int mode) {
        HandSortDragonOrderMode = Mathf.Clamp(mode, 0, TileIdOrder.DragonOrderOptions.Length - 1);
        PlayerPrefs.SetInt(KEY_HAND_SORT_DRAGON_ORDER, HandSortDragonOrderMode);
        PlayerPrefs.Save();
        ApplyHandSortRule();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetHandSortRiichiDragonOrderMode(int mode) {
        HandSortRiichiDragonOrderMode = Mathf.Clamp(mode, 0, TileIdOrder.RiichiDragonOrderOptions.Length - 1);
        PlayerPrefs.SetInt(KEY_HAND_SORT_RIICHI_DRAGON_ORDER, HandSortRiichiDragonOrderMode);
        PlayerPrefs.Save();
        ApplyHandSortRule();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetLanguageMode(int mode) {
        var language = (AppLanguage)Mathf.Clamp(mode, 0, LanguageOptionLabels.Length - 1);
        PlayerPrefs.SetInt(KEY_LANGUAGE, (int)language);
        PlayerPrefs.Save();
        if (_languageMode == language) return;
        _languageMode = language;
        PlatformTypography.Refresh();
        OnLanguageChanged?.Invoke();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetGongHuSoundEnabled(bool enabled) {
        GongHuSoundEnabled = enabled;
        PlayerPrefs.SetInt(KEY_GONG_HU_SOUND_ENABLED, enabled ? 1 : 0);
        PlayerPrefs.Save();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetMatchSuccessSoundEnabled(bool enabled) {
        MatchSuccessSoundEnabled = enabled;
        PlayerPrefs.SetInt(KEY_MATCH_SUCCESS_SOUND_ENABLED, enabled ? 1 : 0);
        PlayerPrefs.Save();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetOpeningAutoBuhuaEnabled(bool enabled) {
        OpeningAutoBuhuaEnabled = enabled;
        PlayerPrefs.SetInt(KEY_OPENING_AUTO_BUHUA_ENABLED, enabled ? 1 : 0);
        PlayerPrefs.Save();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetForcePassEnabled(bool enabled) {
        ForcePassEnabled = enabled;
        PlayerPrefs.SetInt(KEY_FORCE_PASS_ENABLED, enabled ? 1 : 0);
        PlayerPrefs.Save();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetGuobiaoHintsDisabled(bool disabled) {
        if (GuobiaoHintsDisabled == disabled) return;
        GuobiaoHintsDisabled = disabled;
        PlayerPrefs.SetInt(KEY_DISABLE_GUOBIAO_HINTS, disabled ? 1 : 0);
        PlayerPrefs.Save();
        GuobiaoGameState.Active?.OnHintPreferenceChanged();
        GameplaySettingsChanged?.Invoke();
    }

    public void SetMeldSpacingEnabled(bool enabled) {
        if (MeldSpacingEnabled == enabled) return;
        MeldSpacingEnabled = enabled;
        PlayerPrefs.SetInt(KEY_MELD_SPACING_ENABLED, enabled ? 1 : 0);
        PlayerPrefs.Save();
        Game3DManager.Instance?.RefreshMeldSpacing();
        GameplaySettingsChanged?.Invoke();
    }

    /// <summary>统一应用标准描边；补线比例继续由 Renderer Feature 的 Inspector 控制。</summary>
    public void ApplyTileOutlineStyle() {
        if (!TileOutline.TryGetFeature(out _)) {
            return;
        }
        TileOutline.SetWidth(TileObjectIdOutlineFeature.DefaultOutlineWidth);
        TileOutline.SetColor(TileObjectIdOutlineFeature.DefaultOutlineColor);
        TileOutline.Enabled = true;
    }

    // 应用排序规则到 TileIdOrder，并在对局中开启自动理牌时立即按新规则重排当前手牌。
    private void ApplyHandSortRule() {
        TileIdOrder.SetSortRule(HandSortSuitOrderMode, HandSortHonorOrderMode, HandSortDragonOrderMode, HandSortRiichiDragonOrderMode);
        if (GameCanvas.Instance != null && AutoAction.Instance != null && AutoAction.Instance.IsAutoArrangeHandCards) {
            GameCanvas.Instance.SortMainHandByTileIdIfNeeded();
        }
    }

    public void SetTargetFrameRate(int frameRate) {
        TargetFrameRate = NormalizeTargetFrameRate(frameRate);
        PlayerPrefs.SetInt(KEY_TARGET_FRAME_RATE, TargetFrameRate);
        PlayerPrefs.Save();
        ApplyTargetFrameRate();
        GameplaySettingsChanged?.Invoke();
    }

    private void ApplyTargetFrameRate() {
        Application.targetFrameRate = TargetFrameRate;
    }

    /// <summary>垂直同步开关（默认开启）。</summary>
    public void SetVsyncEnabled(bool enabled) {
        VsyncEnabled = enabled;
        PlayerPrefs.SetInt(KEY_VSYNC_ENABLED, enabled ? 1 : 0);
        PlayerPrefs.Save();
        ApplyVsync();
        GameplaySettingsChanged?.Invoke();
    }

    /// <summary>设置 MSAA 等级并立即应用。可选值为 1、2、4。</summary>
    public void SetMsaaSampleCount(int sampleCount) {
        int normalized = NormalizeMsaaSampleCount(sampleCount);
        if (MsaaSampleCount == normalized) return;
        MsaaSampleCount = normalized;
        PlayerPrefs.SetInt(KEY_MSAA_SAMPLE_COUNT, MsaaSampleCount);
        PlayerPrefs.Save();
        ApplyAntialiasingByPlatform();
        GameplaySettingsChanged?.Invoke();
    }

    private void ApplyVsync() {
        QualitySettings.vSyncCount = VsyncEnabled ? 1 : 0;
    }

    private static int NormalizeTargetFrameRate(int frameRate) {
        foreach (int option in TargetFrameRateOptions) {
            if (frameRate == option) return frameRate;
        }
        return DefaultTargetFrameRate;
    }

    private static int NormalizeMsaaSampleCount(int sampleCount) {
        int maximum = GetPlatformMsaaMaximum();
        foreach (int option in MsaaSampleCountOptions) {
            if (sampleCount == option && option <= maximum) return sampleCount;
        }
        return maximum;
    }

    private static int GetPlatformMsaaMaximum() {
#if !UNITY_EDITOR && (UNITY_ANDROID || UNITY_IOS)
        return 1;
#elif !UNITY_EDITOR && UNITY_WEBGL
        return 2;
#else
        return 4;
#endif
    }

    // Windows PC 上限 4x，WebGL 上限 2x，Android 和 iOS 固定 1x。设置页仍显示
    // 1x、2x、4x，但写入值会按当前平台上限规范化。Android 相机上的 FXAA 兼容
    // 分支独立保留，不与 MSAA 选项混用。
    private static void ApplyAntialiasingByPlatform() {
        if (!(UniversalRenderPipeline.asset is UniversalRenderPipelineAsset urpAsset)) return;
        int target = Instance != null ? Instance.MsaaSampleCount : DefaultMsaaSampleCount;
        // 仅在值变化时写入，避免无意义脏标记触发管线重建
        if (urpAsset.msaaSampleCount != target) {
            urpAsset.msaaSampleCount = target;
        }
        SceneRenderScaleProfile.ApplyRuntime(urpAsset);
    }

    private static void ApplyCameraAntialiasingByPlatform() {
#if UNITY_ANDROID && !UNITY_EDITOR
        ApplyCameraFxaa(true);
#else
        ApplyCameraFxaa(false);
#endif
    }

    private static void ApplyCameraFxaa(bool enable) {
        var cameras = UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None);
        foreach (var camera in cameras) {
            if (camera == null || !camera.isActiveAndEnabled) continue;
            if (!camera.TryGetComponent<UniversalAdditionalCameraData>(out var cameraData)) continue;
            if (enable) {
                cameraData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
                cameraData.antialiasingQuality = AntialiasingQuality.High;
            } else {
                cameraData.antialiasing = AntialiasingMode.None;
            }
        }
    }

}
