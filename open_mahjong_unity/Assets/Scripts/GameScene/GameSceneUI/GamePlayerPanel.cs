using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public partial class GamePlayerPanel : MonoBehaviour {
    public const string ActionMenuName = "PlayerActionMenu";

    [Header("玩家信息UI组件")]
    [SerializeField] private TMP_Text playerNameText;        // 玩家名称文本
    [SerializeField] private TMP_Text playerTitleText;       // 玩家头衔文本
    [SerializeField] private Image playerProfilePicture;     // 玩家头像
    [SerializeField] private Image playerProfileEdgePicture;   // 玩家头像边框
    [SerializeField] private Image playerIslossconnPicture; // 玩家是否掉线图片
    [SerializeField] private GameObject playerIsPeidaPicture; // 玩家是否陪打图片
    [SerializeField] private Button GoToRecordSelectButton; // 兼容旧场景引用，独立“转到”按钮始终隐藏

    [Header("四川·定缺标记")]
    [SerializeField] private Image playerDingqueImage;   // 定缺底图（按花色变色）
    [SerializeField] private TMP_Text playerDingqueText; // 定缺文字（缺万/缺饼/缺条）

    [Header("玩家共通操作菜单")]
    [SerializeField] private GameObject actionMenu;
    [SerializeField] private Button infoButton;
    [SerializeField] private Button muteButton;
    [SerializeField] private Button recordPerspectiveButton;
    [SerializeField] private Image muteButtonImage;
    [SerializeField] private TMP_Text muteButtonLabel;
    [SerializeField] private Sprite stickerVisibleSprite;
    [SerializeField] private Sprite stickerMutedSprite;

    [Header("表情包显示")]
    [SerializeField] private Transform showStickerPos;   // 弹出表情锚点

    private const float StickerPopInDuration = 0.25f;
    private const float StickerSettleDuration = 0.1f;
    private const float StickerHoldDuration = 2f;
    private const float StickerFadeDuration = 0.5f;

    private Coroutine _stickerCoroutine;
    private int duplicateOriginalPlayerIndex = -1;
    [SerializeField] private RecordPlayerWaits recordWaits;
    public RecordPlayerWaits RecordWaits => recordWaits;
    private PlayerInfo titlePlayerInfo;
    private string titleDisplayState;
    private string playerDisplayPosition;
    private bool titleTypographyCaptured, originalTitleAutoSize;
    private float originalTitleSize, originalTitleMinimum, originalTitleMaximum, originalTitleWidth;
    private Vector2 originalTitleSizeDelta;
    private Vector4 originalTitleMargin;
    private TextWrappingModes originalTitleWrapping;

    private void OnEnable() {
        GameSettings.TitleChanged += RefreshTitle;
        GameSettings.AppearanceChanged += RefreshAppearance;
        ConfigManager.OnLanguageChanged += RefreshLocalizedTitle;
        StreamerModeHelper.OnChanged += RefreshPlayerName;
        RefreshTitle(0, 1);
        RefreshPlayerName();
    }

    private void RefreshLocalizedTitle() => RefreshTitle(-1, 0);

    private void RefreshTitle(int userId, int titleId) {
        if (titlePlayerInfo == null || playerTitleText == null) return;
        if (userId == titlePlayerInfo.user_id && titleDisplayState == "gamestate") titlePlayerInfo.title_used = titleId;
        playerTitleText.richText = false;
        playerTitleText.text = GameSettings.Current.GetTitleText(titlePlayerInfo.title_used);
        ApplyTitleTypography();
    }

    private void CaptureTitleTypography() {
        if (titleTypographyCaptured || !playerTitleText) return;
        originalTitleSize = playerTitleText.fontSize;
        originalTitleMinimum = playerTitleText.fontSizeMin;
        originalTitleMaximum = playerTitleText.fontSizeMax;
        originalTitleAutoSize = playerTitleText.enableAutoSizing;
        originalTitleSizeDelta = playerTitleText.rectTransform.sizeDelta;
        originalTitleWidth = playerTitleText.rectTransform.rect.width;
        originalTitleMargin = playerTitleText.margin;
        originalTitleWrapping = playerTitleText.textWrappingMode;
        titleTypographyCaptured = true;
    }

    private void ApplyTitleTypography() {
        CaptureTitleTypography();
        if (!titleTypographyCaptured) return;
        bool additional = PlatformText.HasLocaleCatalog(ConfigManager.CurrentLanguage);
        if (additional) {
            // Keep the caption below the avatar, clear of the adjacent replay controls.
            playerTitleText.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                originalTitleWidth > 0 ? Mathf.Min(originalTitleWidth, 110) : 110);
            playerTitleText.margin = new Vector4(originalTitleMargin.x + 3, originalTitleMargin.y,
                originalTitleMargin.z + 3, originalTitleMargin.w);
            playerTitleText.fontSizeMax = Mathf.Min(originalTitleSize, 18);
            playerTitleText.fontSizeMin = Mathf.Min(playerTitleText.fontSizeMax, 12);
            playerTitleText.fontSize = playerTitleText.fontSizeMax;
            playerTitleText.enableAutoSizing = true;
            playerTitleText.textWrappingMode = TextWrappingModes.NoWrap;
        } else {
            playerTitleText.rectTransform.sizeDelta = originalTitleSizeDelta;
            playerTitleText.margin = originalTitleMargin;
            playerTitleText.fontSize = originalTitleSize;
            playerTitleText.fontSizeMin = originalTitleMinimum;
            playerTitleText.fontSizeMax = originalTitleMaximum;
            playerTitleText.enableAutoSizing = originalTitleAutoSize;
            playerTitleText.textWrappingMode = originalTitleWrapping;
        }
    }

    private void RefreshAppearance(InventoryAppearance appearance) {
        if (titlePlayerInfo == null || playerProfilePicture == null) return;
        if (appearance != null && appearance.user_id == titlePlayerInfo.user_id && titleDisplayState == "gamestate") {
            titlePlayerInfo.profile_used = appearance.profile_image_id;
            titlePlayerInfo.character_used = appearance.character_id;
            titlePlayerInfo.voice_used = appearance.voice_id;
            titlePlayerInfo.avatar_frame_used = appearance.avatar_frame_id;
            if (NormalGameStateManager.Instance != null) {
                foreach (var info in NormalGameStateManager.Instance.player_to_info.Values) {
                    if (info.userId != appearance.user_id) continue;
                    info.profile_used = appearance.profile_image_id;
                    info.character_used = appearance.character_id;
                    info.voice_used = appearance.voice_id;
                    info.avatar_frame_used = appearance.avatar_frame_id;
                }
            }
        }
        AvatarPortraitBackground.SetSprite(playerProfilePicture, GameSettings.Current.GetProfileSprite(titlePlayerInfo.profile_used), titlePlayerInfo.profile_used);
        ApplyAvatarFrame(titlePlayerInfo.avatar_frame_used);
    }

    private void ApplyAvatarFrame(int itemId) {
        AvatarFrameGraphic.Apply(playerProfilePicture, itemId);
        // The legacy square backing would show around a thinner, rounded frame.
        // Keep its click target, but let the equipped cosmetic define the silhouette.
        if (playerProfileEdgePicture != null)
            playerProfileEdgePicture.canvasRenderer.SetAlpha(GameSettings.Current.GetAvatarFrameColor(itemId).a > 0 ? 0 : 1);
    }

    // 三种花色定缺显示：1=万 2=筒 3=条
    private static readonly string[] DingqueTexts = { "", "万", "筒", "条" };
    private static readonly Color[] DingqueColors = {
        Color.clear,
        new Color(0.85f, 0.25f, 0.25f), // 万：红
        new Color(0.25f, 0.60f, 0.95f), // 饼：蓝
        new Color(0.30f, 0.75f, 0.35f), // 条：绿
    };

    private void Awake() {
        CaptureTitleTypography();
        playerIslossconnPicture.gameObject.SetActive(false);
        playerIsPeidaPicture.gameObject.SetActive(false);
        ResetPlayerVariables();
        SetDingque(0);
        SetSichuanTeam(-1);
        ClearSticker();
        EnsureActionMenu();
        HideActionMenu();
        if (playerProfileEdgePicture != null
            && playerProfileEdgePicture.GetComponent<PlayerPanelClickRelay>() == null) {
            playerProfileEdgePicture.gameObject.AddComponent<PlayerPanelClickRelay>();
        }
    }

    private void OnDisable() {
        recordWaits?.Hide();
        GameSettings.TitleChanged -= RefreshTitle;
        GameSettings.AppearanceChanged -= RefreshAppearance;
        ConfigManager.OnLanguageChanged -= RefreshLocalizedTitle;
        StreamerModeHelper.OnChanged -= RefreshPlayerName;
        ClearSticker();
        HideActionMenu();
    }

    /// <summary>
    /// 设置该玩家的定缺显示。1=万、2=筒、3=条、-1=旧谱未知、0=隐藏。
    /// 与 tag_list 类似，由 GameCanvas 在收到服务端定缺同步时统一调用。
    /// </summary>
    public void SetDingque(int suit) {
        bool show = suit == -1 || (suit >= 1 && suit <= 3);
        if (playerDingqueImage != null) playerDingqueImage.gameObject.SetActive(show);
        if (playerDingqueText != null) playerDingqueText.gameObject.SetActive(show);
        if (!show) return;
        if (playerDingqueText != null) playerDingqueText.text = suit == -1 ? "?" : DingqueTexts[suit];
        if (playerDingqueImage != null) playerDingqueImage.color = suit == -1 ? new Color(.4f, .4f, .4f, 1f) : DingqueColors[suit];
    }

    private static readonly Color TeamAColor = new Color(.15f, .48f, .82f, .85f);
    private static readonly Color TeamBColor = new Color(.82f, .18f, .22f, .85f);
    private Image sichuanTeamBackground;
    private Color originalNameBackgroundColor;
    public int SichuanTeamId { get; private set; } = -1;

    public void SetWashizuRole(int team, string role) {
        SetSichuanTeam(team);
        SetPlayerVariable(VariableWashizuRole, WashizuDoubles.RoleLabel(team, role));
        TMP_Text label = FindPlayerVariable(VariableWashizuRole);
        if (label != null && label.transform.parent.TryGetComponent(out Image background))
            background.color = team == 0 ? TeamAColor : TeamBColor;
    }

    public void SetSichuanTeam(int team, bool keepDingque = false) {
        SetPlayerVariable(VariableWashizuRole, null);
        // 队色直接染现有 ID 底板；不新增方块，也不占用定缺卡的位置。
        if (sichuanTeamBackground == null && playerNameText != null) {
            sichuanTeamBackground = playerNameText.transform.parent?.Find("BackGround")?.GetComponent<Image>();
            if (sichuanTeamBackground != null) originalNameBackgroundColor = sichuanTeamBackground.color;
        }
        SichuanTeamId = team == 0 || team == 1 ? team : -1;
        if (sichuanTeamBackground == null) return;
        sichuanTeamBackground.color = team == 0 ? TeamAColor
            : team == 1 ? TeamBColor : originalNameBackgroundColor;
    }

    public RectTransform DingqueAnchor => playerDingqueImage != null ? playerDingqueImage.rectTransform : null;

    /// <summary>复制现有定缺卡的外观用于开局演出；卡片不接收鼠标事件。</summary>
    public RectTransform CreateDingquePresentationCard(Transform parent, int suit) {
        if (playerDingqueImage == null || suit < 1 || suit > 3) return null;
        Image card = Instantiate(playerDingqueImage, parent, false);
        card.name = "DingqueCard";
        card.color = DingqueColors[suit];
        foreach (Graphic graphic in card.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        TMP_Text text = card.GetComponentInChildren<TMP_Text>(true);
        if (text != null) {
            text.gameObject.SetActive(true);
            text.text = DingqueTexts[suit];
        }
        card.gameObject.SetActive(true);
        return card.rectTransform;
    }

    /// <summary>按原始座位显示复式余牌，0 也显示；川麻对应该玩家面前的实体墙。</summary>
    public void RefreshDuplicateRemainingTiles() {
        int? remaining = null;
        if (GameSession.Current.IsDuplicate) {
            if (GameSession.Current.RoomRule == "guobiao")
                remaining = TableMirror.Current.GetDuplicateRemainingTiles(duplicateOriginalPlayerIndex);
            else if (GameSession.Current.RoomRule == SichuanGameState.RuleId)
                remaining = TableMirror.Current.GetSichuanWallRemainingTiles(duplicateOriginalPlayerIndex);
        }
        SetPlayerVariable(VariableRemainingTiles, remaining.HasValue ? $"余牌 {remaining.Value}" : null);
        TMP_Text label = FindPlayerVariable(VariableRemainingTiles);
        if (!remaining.HasValue || label == null) return;
        label.color = Color.white;
    }

    /// <summary>匿名设置只刷新昵称，保留队色、玩家变量与当前操作状态。</summary>
    public void RefreshPlayerName() {
        if (titlePlayerInfo == null || playerNameText == null) return;
        if (titleDisplayState == "gamestate") {
            playerNameText.text = StreamerModeHelper.FormatGamestatePlayerName(
                titlePlayerInfo.username, playerDisplayPosition, titlePlayerInfo.user_id);
        } else if (titleDisplayState == "record" && RecordSetting.Instance != null && RecordSetting.Instance.IsAnonymousPlayers) {
            // 牌谱匿名玩家：按 original_player_index（0=东 1=南 2=西 3=北）显示"X起玩家"
            playerNameText.text = RecordSetting.GetAnonymousPlayerName(titlePlayerInfo.original_player_index);
        } else {
            playerNameText.text = titlePlayerInfo.username;
        }
    }

    public void SetPlayerInfo(PlayerInfo playerInfo, string state, string position = null) {
        ResetPlayerVariables();
        SetSichuanTeam(-1);
        if (state != "record") recordWaits?.Hide();
        duplicateOriginalPlayerIndex = state == "gamestate" ? playerInfo.original_player_index : -1;
        RefreshDuplicateRemainingTiles();
        titlePlayerInfo = playerInfo;
        titleDisplayState = state;
        playerDisplayPosition = position;
        RefreshPlayerName();
        // 设置头衔
        RefreshTitle(0, 1);

        if (playerProfilePicture != null) {
            // 加载头像
            Sprite profileSprite = GameSettings.Current.GetProfileSprite(playerInfo.profile_used);
            if (profileSprite != null) {
                AvatarPortraitBackground.SetSprite(playerProfilePicture, profileSprite, playerInfo.profile_used);
            }
            ApplyAvatarFrame(playerInfo.avatar_frame_used);

            ProfileOnClick profileOnClick = playerProfilePicture.gameObject.GetComponent<ProfileOnClick>();
            if (profileOnClick != null) {
                profileOnClick.user_id = playerInfo.user_id;
                profileOnClick.ratingRule = CurrentProfileRule(state == "record");
            }
        }

        BindActionMenuContext(playerInfo.user_id, state, position, playerInfo.original_player_index);
        HideActionMenu();

        UpdateTagList(playerInfo.tag_list, GameSession.Current.RoomRule);
        SetYixingFlowerCount(state == "gamestate" && GameSession.Current.RoomRule == "yixing"
            ? playerInfo.huapai_list?.Length ?? 0 : (int?)null);
    }

    // 更新标签列表显示（立直/振听由对局内其他 UI 表现，此处处理掉线、陪打、浪涌鸣牌次数等）
    public void UpdateTagList(string[] tag_list, string roomRule = null, int? ghostDiscardCount = null) {
        playerIslossconnPicture.gameObject.SetActive(false);
        playerIsPeidaPicture.gameObject.SetActive(false);
        SetPlayerVariable(VariableLangyong, null);
        SetPlayerVariable(VariableDeclaredReady, null);
        SetPlayerVariable(VariableChengbao, null);
        SetPlayerVariable(VariableGhosts, roomRule == "guangdong" && ghostDiscardCount.HasValue
            ? $"打鬼 {Mathf.Max(0, ghostDiscardCount.Value)}" : null);

        if (tag_list != null) {
            if (roomRule == "shanghai" || roomRule == "shanxi" || roomRule == "guangdong") {
                var partners = new System.Collections.Generic.List<string>();
                foreach (string tag in tag_list) {
                    if (tag != null && tag.StartsWith("chengbao_")
                        && int.TryParse(tag.Substring(9), out int seat) && seat >= 0 && seat < 4)
                        partners.Add(new[] { "东", "南", "西", "北" }[seat]);
                }
                if (partners.Count > 0) SetPlayerVariable(VariableChengbao, "承包" + string.Join("", partners));
            }
            int langyongCount = -1;
            foreach(var item in tag_list) {
                if (item == "gd_chicken" || item == "gd_non_chicken")
                    SetPlayerVariable(VariableDeclaredReady, item == "gd_chicken" ? "鸡和" : "非鸡和");
                if (item == "declared_ready") SetPlayerVariable(VariableDeclaredReady,
                    roomRule == "shanghai" ? (System.Array.IndexOf(tag_list, "tian_qiao") >= 0 ? "已天敲" : "已敲牌") : "已报听");
                if (item == "offline") {
                    playerIslossconnPicture.gameObject.SetActive(true);
                }
                if (item == "peida") {
                    playerIsPeidaPicture.gameObject.SetActive(true);
                }
                // langyong_wave 由 GameCanvas 全局显示；此处仅显示该玩家个人鸣牌次数 langyong_N
                if (item != null && item.StartsWith("langyong_") && item != "langyong_wave") {
                    if (int.TryParse(item.Substring("langyong_".Length), out int count)) {
                        langyongCount = count;
                    }
                }
            }
            if (langyongCount >= 0) SetPlayerVariable(VariableLangyong, $"浪涌点数*{langyongCount}");
        }
    }

    /// <summary>在 showStickerPos 弹出表情（sticker 格式 pack/id，如 turtle/3）。</summary>
    public void ShowSticker(string stickerPath) {
        if (stickerDisplay == null || string.IsNullOrEmpty(stickerPath)) return;
        ClearSticker();

        Sprite sprite = LoadStickerSprite(stickerPath);
        if (sprite == null) {
            Debug.LogWarning($"ShowSticker: 未找到资源 image/sticker/{stickerPath}");
            return;
        }

        stickerDisplay.sprite = sprite;
        stickerDisplay.color = Color.white;
        stickerDisplay.rectTransform.localScale = Vector3.zero;
        stickerDisplay.gameObject.SetActive(true);
        _stickerCoroutine = StartCoroutine(PopAndFadeSticker(stickerDisplay.gameObject, stickerDisplay));
    }

    private static Sprite LoadStickerSprite(string stickerPath) {
        // 旧包名复用 turtle，Resources 中只保留一套乌龟表情图片。
        const string legacyPrefix = "guigui/";
        if (stickerPath.StartsWith(legacyPrefix, System.StringComparison.Ordinal)) {
            stickerPath = "turtle/" + stickerPath.Substring(legacyPrefix.Length);
        }
        return Resources.Load<Sprite>($"image/sticker/{stickerPath}");
    }

    /// <summary>停止协程并隐藏场景预置的表情显示对象。</summary>
    public void ClearSticker() {
        if (_stickerCoroutine != null) {
            StopCoroutine(_stickerCoroutine);
            _stickerCoroutine = null;
        }
        if (stickerDisplay != null) stickerDisplay.gameObject.SetActive(false);
    }

    private IEnumerator PopAndFadeSticker(GameObject stickerObj, Image image) {
        if (stickerObj == null || image == null) yield break;

        float elapsed = 0f;
        while (elapsed < StickerPopInDuration) {
            if (stickerObj == null) yield break;
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / StickerPopInDuration);
            float scale = Mathf.Lerp(0f, 1.15f, EaseOutBack(t));
            stickerObj.transform.localScale = Vector3.one * scale;
            yield return null;
        }

        elapsed = 0f;
        while (elapsed < StickerSettleDuration) {
            if (stickerObj == null) yield break;
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / StickerSettleDuration);
            float scale = Mathf.Lerp(1.15f, 1f, t);
            stickerObj.transform.localScale = Vector3.one * scale;
            yield return null;
        }

        yield return new WaitForSeconds(StickerHoldDuration);

        Color originalColor = image.color;
        elapsed = 0f;
        while (elapsed < StickerFadeDuration) {
            if (stickerObj == null || image == null) yield break;
            elapsed += Time.deltaTime;
            float alpha = Mathf.Lerp(1f, 0f, elapsed / StickerFadeDuration);
            image.color = new Color(originalColor.r, originalColor.g, originalColor.b, alpha);
            yield return null;
        }

        if (stickerObj != null) stickerObj.SetActive(false);
        _stickerCoroutine = null;
    }

    private static float EaseOutBack(float t) {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        return 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f);
    }

    public void Clear() {
        ResetPlayerVariables();
        titlePlayerInfo = null;
        ApplyAvatarFrame(-1);
        duplicateOriginalPlayerIndex = -1;
        RefreshDuplicateRemainingTiles();
        playerNameText.text = "";
        playerTitleText.text = "";
        if (playerProfilePicture != null) {
            Sprite profileSprite = Resources.Load<Sprite>("image/Profiles/1");
            if (profileSprite != null) AvatarPortraitBackground.SetSprite(playerProfilePicture, profileSprite, 1);
            ProfileOnClick profileOnClick = playerProfilePicture.GetComponent<ProfileOnClick>();
            if (profileOnClick != null) profileOnClick.user_id = 0;
        }
        UpdateTagList(null);
        SetDingque(0);
        SetSichuanTeam(-1);
        ClearSticker();
        HideActionMenu();
        BindActionMenuContext(0, null, null);
    }
}
