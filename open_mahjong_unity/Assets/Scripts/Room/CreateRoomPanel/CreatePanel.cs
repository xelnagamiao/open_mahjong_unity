using UnityEngine;
using UnityEngine.UI;
using System;
using System.Collections.Generic;
using TMPro;

/// <summary>
/// 统一创建房间面板。规则目录与建房默认值来自 RuleRegistry（各族 Manifest.LobbySubRules / CreateRoomDefaults）。
/// 存在即可见、同时提供切换规则时应用的默认值；不存在即隐藏。
///
/// 国标的错和/起和番仍受子规则二次收窄：小林规隐藏错和；蓝十隐藏起和番自定义；标准/K神/小林均可配置起和番（K神默认8、小林默认1）。
/// </summary>
public partial class CreatePanel : MonoBehaviour {
    private static readonly int[] ChangshaBirdCountOptions = { 0, 1, 2, 4 };

    /// <summary>当前规则建房默认值，来自 RuleManifest.CreateRoomDefaults。</summary>
    private Dictionary<string, object> DefaultsOf(string rule) {
        Dictionary<string, object> defaults = RuleRegistry.Resolve(rule)?.CreateRoomDefaults;
        return defaults ?? _emptyDefaults;
    }

    private static readonly Dictionary<string, object> _emptyDefaults = new Dictionary<string, object>();

    private bool TryGetDefaults(string rule, out Dictionary<string, object> config) {
        config = RuleRegistry.Resolve(rule)?.CreateRoomDefaults;
        return config != null;
    }

    /// <summary>规则状态：与 RuleManifest.RuleId 一致。</summary>
    private string _ruleState = "guobiao";
    private string _venueEventId;
    private readonly RoomOptionFormRenderer _optionFormRenderer = new RoomOptionFormRenderer();
    public RoomOptionFormRenderer OptionFormRenderer => _optionFormRenderer;

    [Header("Dropdown")]
    [SerializeField] private TMP_Dropdown chooseRule;
    [SerializeField] private TMP_Dropdown roundTimer;
    [SerializeField] private TMP_Dropdown stepTimer;
    [SerializeField] private TMP_Dropdown SubRuleDropdown;

    [Header("描述文本")]
    [SerializeField] private TMP_Text SubRuleText;
    [SerializeField] private TMP_Text SubRuleDescriptionText;

    [Header("开关")]
    [SerializeField] private Toggle gameTime1Button;
    [SerializeField] private Toggle gameTime2Button;
    [SerializeField] private Toggle gameTime3Button;
    [SerializeField] private Toggle gameTime4Button;
    [SerializeField] private Toggle unlimitedRoundsToggle;
    [SerializeField] private Toggle tipsToggle;
    [SerializeField] private Toggle countTipsToggle;
    [SerializeField] private Toggle pointerTipsToggle;
    [SerializeField] private Toggle doraTipsToggle;
    [SerializeField] private Toggle showMoqieHintToggle;
    [SerializeField] private Toggle CuoHeheToggle;
    [SerializeField] private Toggle passwordToggle;
    [SerializeField] private Toggle SetRandomSeedToggle;
    [SerializeField] private Toggle TouristLimitToggle;
    [SerializeField] private Toggle InputHepaiLimitToggle;
    [SerializeField] private Toggle AllowSpectatorToggle;
    [SerializeField] private Toggle RedDoraToggle;
    [SerializeField] private Toggle KuikaeToggle;
    [SerializeField] private Toggle XiruToggle;
    [SerializeField] private Toggle TobiToggle;
    [SerializeField] private Toggle TacticalCallToggle;
    [SerializeField] private Toggle ClaimProtectionToggle;
    [SerializeField] private Toggle BloodBattleToggle;
    [SerializeField] private Toggle newChineseExchangeThreeToggle;
    [SerializeField] private Toggle newChineseShowdownToggle;
    [SerializeField] private Toggle ChangshaInitialSiXiToggle;
    [SerializeField] private Toggle ChangshaInitialBanBanHuToggle;
    [SerializeField] private Toggle ChangshaInitialQueYiSeToggle;
    [SerializeField] private Toggle ChangshaInitialLiuLiuShunToggle;
    [SerializeField] private Toggle ChangshaInitialSanTongToggle;
    [SerializeField] private Toggle ChangshaDealerBirdToggle;
    [SerializeField] private Toggle ChangshaBaseScoreNoDealerToggle;
    [SerializeField] private Toggle WallWanToggle;
    [SerializeField] private Toggle WallTongToggle;
    [SerializeField] private Toggle WallSuoToggle;
    [SerializeField] private Toggle WallWindsToggle;
    [SerializeField] private Toggle WallDragonsToggle;
    [SerializeField] private Toggle WallFlowersToggle;
    private Toggle NanchangUpperLowerJingToggle;
    private Toggle NanchangBuriedMineToggle;
    private Toggle NanchangSameSongToggle;

    [Header("面板")]
    [SerializeField] private GameObject SetRandomSeedPanel;
    [SerializeField] private GameObject PasswordPanel;
    [SerializeField] private GameObject InputHepaiLimitPlane;
    [SerializeField] private GameObject HepaiWayPanel;
    [SerializeField] private TMP_Dropdown HepaiWayDropdown;
    [SerializeField] private GameObject CuoheTypePanel;
    [SerializeField] private TMP_Dropdown CuoheTypeDropdown;
    [SerializeField] private GameObject ChangshaOpenKongPanel;
    [SerializeField] private TMP_Dropdown ChangshaOpenKongDropdown;
    [SerializeField] private GameObject ChangshaBirdCountPanel;
    [SerializeField] private TMP_Dropdown ChangshaBirdCountDropdown;
    [SerializeField] private GameObject ChangshaScoreRow;
    [SerializeField] private GameObject ChangshaSmallHuScorePanel;
    [SerializeField] private GameObject ChangshaBigHuScorePanel;
    [SerializeField] private TMP_InputField ChangshaSmallHuScoreInput;
    [SerializeField] private TMP_InputField ChangshaBigHuScoreInput;

    [Header("输入字段")]
    [SerializeField] private TMP_InputField roomNameInput;
    [SerializeField] private TMP_InputField passwordInput;
    [SerializeField] private TMP_InputField randomSeedInput;
    [SerializeField] private TMP_InputField HepaiLimitInput;
    [SerializeField] private GameObject RiichiStartingScorePanel;
    [SerializeField] private TMP_InputField RiichiStartingScoreInput;
    [SerializeField] private Toggle DuplicateWallToggle;
    [SerializeField] private GameObject DuplicateWallPanel;
    [SerializeField] private TMP_InputField DuplicateKeyInput;
    [SerializeField] private Toggle GuobiaoFlowersToggle;
    [SerializeField] private UnityEngine.UI.Toggle TianDiRenHeToggle;
    [SerializeField] private UnityEngine.UI.Toggle JokerMultiWaitToggle;
    // Kept only to migrate the old scene toggle when baking the dropdown.
    [SerializeField, HideInInspector] private UnityEngine.UI.Toggle HuahunDoubleToggle;
    [SerializeField] private UnityEngine.UI.Toggle BlackFlowerProgressiveToggle;
    [SerializeField] private GameObject HuahunBonusPanel;
    [SerializeField] private TMP_Dropdown HuahunBonusDropdown;
    [SerializeField] private TMP_Text GuobiaoFlowersLabel;

    private bool SupportsDuplicateWall => _ruleState == "guobiao" && GetSelectedSubRule() != GuobiaoGameState.SanmaSubRule
        && !GuobiaoGameState.IsTransparentSubRule(GetSelectedSubRule())
        && !GuobiaoGameState.UsesAsyncLocalTips(GetSelectedSubRule());
    private string SelectedDuplicateKey => !IsSichuanTraining && (IsSichuanDuplicate || (SupportsDuplicateWall && DuplicateWallToggle != null && DuplicateWallToggle.isOn))
        ? DuplicateKeyInput?.text.Trim() ?? "" : "";

    [Header("按钮")]
    [SerializeField] private Button closeButton;
    [SerializeField] private Button createButton;
    [SerializeField] private Button addRuleButton;
    [SerializeField] private Button DetailedConfigButton;

    private bool _gameRoundLabelsCached;
    private bool _duplicateWasEnabled;
    private bool _spectatorBeforeDuplicate;
    private string[] _defaultGameRoundLabels;
    private int _roomNameBoundUserId = int.MinValue;
    private string _lastDefaultRoomName;
    private static readonly List<CreatePanel> LivePanels = new List<CreatePanel>();
    public static bool IsAnyCreationPanelOpen => LivePanels.Exists(panel => panel && panel.isActiveAndEnabled);

    private void EnsureRuleDropdownOptions() {
        if (chooseRule == null) return;
        IReadOnlyList<CreateRoomRuleTextConfig> configs = CreateRoomRuleTextConfigCatalog.Rules;
        bool needsRefresh = chooseRule.options.Count != configs.Count;
        if (!needsRefresh) {
            for (int i = 0; i < configs.Count; i++) {
                if (chooseRule.options[i].text == configs[i].DisplayName) continue;
                needsRefresh = true;
                break;
            }
        }
        if (!needsRefresh) return;

        chooseRule.ClearOptions();
        var options = new List<string>();
        foreach (CreateRoomRuleTextConfig config in configs) options.Add(config.DisplayName);
        chooseRule.AddOptions(options);
        chooseRule.RefreshShownValue();
    }

    private void EnsureDoraTipsToggle() {
        if (doraTipsToggle != null) return;
        Toggle template = pointerTipsToggle != null ? pointerTipsToggle : tipsToggle;
        if (template == null) return;
        Transform existing = template.transform.parent != null ? template.transform.parent.Find("DoraTips") : null;
        doraTipsToggle = existing != null ? existing.GetComponent<Toggle>() : Instantiate(template, template.transform.parent);
        if (doraTipsToggle == null) return;
        doraTipsToggle.name = "DoraTips";
        doraTipsToggle.group = null;
        doraTipsToggle.onValueChanged = new Toggle.ToggleEvent();
        doraTipsToggle.SetIsOnWithoutNotify(true);
        TMP_Text label = doraTipsToggle.GetComponentInChildren<TMP_Text>(true);
        if (label != null) {
            label.text = "宝牌提示";
            label.GetComponent<LocalizedPlatformLabel>()?.SetSource("宝牌提示");
        }
        if (pointerTipsToggle != null && doraTipsToggle.transform.parent == pointerTipsToggle.transform.parent)
            doraTipsToggle.transform.SetSiblingIndex(pointerTipsToggle.transform.GetSiblingIndex() + 1);
        var help = doraTipsToggle.GetComponent<CreateRoomHelpTrigger>() ?? doraTipsToggle.gameObject.AddComponent<CreateRoomHelpTrigger>();
        help.Configure(this, "宝牌提示：以流动光泽标出公开宝牌和赤宝牌。");
    }

    private void EnsureShowMoqieHintToggle() {
        if (showMoqieHintToggle != null) return;
        Toggle template = pointerTipsToggle != null ? pointerTipsToggle : tipsToggle;
        if (template == null) return;
        Transform existing = template.transform.parent != null ? template.transform.parent.Find("ShowMoqieHint") : null;
        showMoqieHintToggle = existing != null ? existing.GetComponent<Toggle>() : Instantiate(template, template.transform.parent);
        if (showMoqieHintToggle == null) return;
        showMoqieHintToggle.name = "ShowMoqieHint";
        showMoqieHintToggle.group = null;
        showMoqieHintToggle.onValueChanged = new Toggle.ToggleEvent();
        showMoqieHintToggle.SetIsOnWithoutNotify(false);
        TMP_Text label = showMoqieHintToggle.GetComponentInChildren<TMP_Text>(true);
        if (label != null) {
            label.text = "手摸切提示";
            label.GetComponent<LocalizedPlatformLabel>()?.SetSource("手摸切提示");
        }
        Toggle anchor = doraTipsToggle != null ? doraTipsToggle : pointerTipsToggle;
        if (anchor != null && showMoqieHintToggle.transform.parent == anchor.transform.parent)
            showMoqieHintToggle.transform.SetSiblingIndex(anchor.transform.GetSiblingIndex() + 1);
        var help = showMoqieHintToggle.GetComponent<CreateRoomHelpTrigger>() ?? showMoqieHintToggle.gameObject.AddComponent<CreateRoomHelpTrigger>();
        help.Configure(this, "手摸切提示：开启后，河牌中的摸切牌将以灰暗样式显示。");
    }

    private static Toggle EnsureClonedToggle(Toggle template, Toggle existing, string goName, string labelText, bool defaultOn) {
        if (existing != null) return existing;
        if (template == null) return null;
        var clone = Instantiate(template, template.transform.parent);
        clone.name = goName;
        clone.isOn = defaultOn;
        var label = clone.GetComponentInChildren<TMP_Text>(true);
        if (label != null) label.text = labelText;
        return clone;
    }

    private void EnsureNanchangOptionToggles() {
        NanchangUpperLowerJingToggle = EnsureClonedToggle(tipsToggle, NanchangUpperLowerJingToggle,
            "NanchangUpperLowerJing", "上下翻精", false);
        NanchangBuriedMineToggle = EnsureClonedToggle(tipsToggle, NanchangBuriedMineToggle,
            "NanchangBuriedMine", "埋地雷", false);
        NanchangSameSongToggle = EnsureClonedToggle(tipsToggle, NanchangSameSongToggle,
            "NanchangSameSong", "同一首歌", false);
        foreach (var toggle in new[] { NanchangUpperLowerJingToggle, NanchangBuriedMineToggle, NanchangSameSongToggle }) {
            if (!toggle) continue;
            toggle.group = null;
            toggle.onValueChanged = new Toggle.ToggleEvent();
            var label = GetToggleLabel(toggle);
            if (label != null) label.fontStyle &= ~FontStyles.Bold;
            var help = toggle.GetComponent<CreateRoomHelpTrigger>();
            if (help) Destroy(help);
        }
        TableText.Set(GetToggleLabel(NanchangUpperLowerJingToggle), "上下翻精", NanchangGameState.RuleId);
        TableText.Set(GetToggleLabel(NanchangBuriedMineToggle), "埋地雷", NanchangGameState.RuleId);
        TableText.Set(GetToggleLabel(NanchangSameSongToggle), "同一首歌", NanchangGameState.RuleId);
        NanchangUpperLowerJingToggle.onValueChanged.AddListener(enabled => {
            if (!enabled && NanchangBuriedMineToggle.isOn)
                NanchangBuriedMineToggle.SetIsOnWithoutNotify(false);
            RefreshVisibility();
        });
        NanchangBuriedMineToggle.onValueChanged.AddListener(enabled => {
            if (enabled && !NanchangUpperLowerJingToggle.isOn)
                NanchangUpperLowerJingToggle.SetIsOnWithoutNotify(true);
            RefreshVisibility();
        });
    }

    private void Awake() {
        if (!LivePanels.Contains(this)) LivePanels.Add(this);
    }

    private void OnDestroy() {
        LivePanels.Remove(this);
    }

    private bool initialized;

    private void Start() => EnsureInitialized();

    private void EnsureInitialized() {
        if (initialized) return;
        initialized = true;
        BindFixedCreateControls();

        EnsureDoraTipsToggle();
        EnsureNanchangOptionToggles();
        InitializeGuangdongSwitches();
        EnsureShowMoqieHintToggle();
        EnsureChangshaKamoAndCapControls();
        foreach (var rule in DetailedRules) GetDetailedConfigState(rule);
        GetDetailedConfigState("hongkong");
        EnsureRuleDropdownOptions();
        chooseRule.onValueChanged.AddListener(OnRuleDropdownChanged);
        closeButton.onClick.AddListener(ClosePanel);
        createButton.onClick.AddListener(CreateRoom);
        addRuleButton.onClick.AddListener(OnAddRuleClick);
        BindRuleSupportTable();
        if (DetailedConfigButton != null) {
            DetailedConfigButton.onClick.AddListener(
                () => ShowDetailedConfigPanel(_ruleState));
        }

        SetRandomSeedPanel.SetActive(false);
        PasswordPanel.SetActive(false);
        InputHepaiLimitPlane.SetActive(false);
        if (CuoheTypePanel != null) CuoheTypePanel.SetActive(false);

        if (chooseRule != null && chooseRule.options.Count > 0) {
            _ruleState = CreateRoomRuleTextConfigCatalog.GetRule(chooseRule.value).Rule;
        }
        RebuildHepaiWayOptions();

        passwordToggle.onValueChanged.AddListener(TogglePassword);
        SetRandomSeedToggle.onValueChanged.AddListener(ToggleSetRandomSeed);
        CuoHeheToggle.onValueChanged.AddListener(ToggleCuoHehe);
        tipsToggle.onValueChanged.AddListener(ToggleTips);
        InputHepaiLimitToggle.onValueChanged.AddListener(ToggleInputHepaiLimit);
        SubRuleDropdown.onValueChanged.AddListener(OnSubRuleChanged);

        ApplyDefaultRoomNameForCurrentUser();

        InitSubRuleDropdown();
        ApplyRuleDefaults(_ruleState);
        RefreshVisibility();
        RefreshSubRuleDescription();
        InitializeRoomPresentation();
        ApplyDefaultRoomPreset();
        CacheBasicDraftControls();
        PrewarmSelectedDetails();
    }

    private void OnEnable() {
        ConfigManager.OnLanguageChanged += ApplyDefaultRoomNameForCurrentUser;
        ApplyDefaultRoomNameForCurrentUser();
        ShowRoomHelp("");
        WindowsManager.Instance?.ApplyStreamerModePanels();
        if (initialized) PrewarmSelectedDetails();
    }

    private void OnDisable() {
        ConfigManager.OnLanguageChanged -= ApplyDefaultRoomNameForCurrentUser;
        if (ruleSupportPanel) ruleSupportPanel.SetActive(false);
        CancelDetailedConfigChanges();
        ReleaseDeferredPanels();
        WindowsManager.Instance?.ApplyStreamerModePanels();
    }

    /// <summary>登出/换账号后清掉默认房间名草稿，下次打开按当前用户重填。</summary>
    public static void ResetAllSessionCaches() {
        for (int i = LivePanels.Count - 1; i >= 0; i--) {
            CreatePanel panel = LivePanels[i];
            if (panel == null) {
                LivePanels.RemoveAt(i);
                continue;
            }
            panel.ResetSessionCaches();
        }
    }

    public void ResetSessionCaches() {
        contextDrafts.Clear();
        ResetSichuanWallSource();
        _roomNameBoundUserId = int.MinValue;
        _lastDefaultRoomName = null;
        if (roomNameInput != null) roomNameInput.text = "";
        if (DuplicateWallToggle != null) DuplicateWallToggle.isOn = false;
        if (DuplicateKeyInput != null) DuplicateKeyInput.text = "";
    }

    /// <summary>自动房间名跟随账号和语言；保留用户自己输入的草稿。</summary>
    private void ApplyDefaultRoomNameForCurrentUser() {
        if (roomNameInput == null) return;
        int userId = UserDataManager.Instance != null ? UserDataManager.Instance.UserId : 0;
        bool userChanged = userId != _roomNameBoundUserId;
        _roomNameBoundUserId = userId;
        if (userChanged || string.IsNullOrWhiteSpace(roomNameInput.text) || roomNameInput.text == _lastDefaultRoomName) {
            _lastDefaultRoomName = GetDefaultRoomName();
            roomNameInput.SetTextWithoutNotify(_lastDefaultRoomName);
        }
    }

    private void OnRuleDropdownChanged(int selectedIndex) {
        _ruleState = CreateRoomRuleTextConfigCatalog.GetRule(selectedIndex).Rule;
        RebuildHepaiWayOptions();
        bool hasSubRule = DefaultsOf(_ruleState).ContainsKey(CreateRoomKeys.SubRule);
        PopulateSubRuleDropdown(_ruleState);
        ApplyRuleDefaults(_ruleState);
        RefreshVisibility();
        if (hasSubRule) {
            OnSubRuleChanged(SubRuleDropdown.value);
        }
        RefreshSubRuleDescription();
        ApplyDefaultRoomPreset();
        ShowRoomHelp("");
        deferredOpenVersion++;
        PrewarmSelectedDetails();
    }

    /// <summary>虹雀只开放“多家和 / 头跳”两项，日麻额外提供三家和了流局。</summary>
    private void RebuildHepaiWayOptions() {
        if (HepaiWayDropdown == null) return;
        HepaiWayDropdown.ClearOptions();
        string[] options = RuleRegistry.Resolve(_ruleState)?.HepaiWayOptions;
        if (options != null && options.Length > 0) {
            HepaiWayDropdown.AddOptions(new List<string>(options));
        } else {
            HepaiWayDropdown.AddOptions(new List<string> { "允许多家和牌", "三家和了流局", "头跳" });
        }
    }

    /// <summary>遍历当前规则的配置默认值并下发到对应控件。</summary>
    private void ApplyRuleDefaults(string rule) {
        Dictionary<string, object> defaults = DefaultsOf(rule);
        foreach (KeyValuePair<string, object> kv in defaults) {
            SetConfigValue(kv.Key, kv.Value);
        }
    }

    private void SetConfigValue(string key, object value) {
        switch (key) {
            case GuangdongMilRules.MinimumScoreKey: if (GuangdongMinimumScoreToggle) GuangdongMinimumScoreToggle.isOn = (bool)value; break;
            case TuidaoRuleBootstrap.PingjiZimoNoChowKey: if (TuidaoPingjiZimoNoChowToggle) TuidaoPingjiZimoNoChowToggle.isOn = (bool)value; break;
            case TuidaoRuleBootstrap.DisableDiscardWinKey: if (guangdongDisableDiscardWin) guangdongDisableDiscardWin.isOn = (bool)value; break;
            case TuidaoRuleBootstrap.DisableReadyKey: if (tuidaoDisableReady) tuidaoDisableReady.isOn = (bool)value; break;
            case YixingRuleBootstrap.SevenPairsKey: if (YixingSevenPairsToggle) YixingSevenPairsToggle.isOn = (bool)value; break;
            case ShanghaiHandCalculator.Qing3Hun2Peng2Key: if (ShanghaiQing3Hun2Peng2Toggle) ShanghaiQing3Hun2Peng2Toggle.isOn = (bool)value; break;
            case ShanghaiHandCalculator.EnableTianQiaoKey: if (ShanghaiTianQiaoToggle) ShanghaiTianQiaoToggle.isOn = (bool)value; break;
            case ShanghaiHandCalculator.ForbidLajiheDadiaoKey: if (ShanghaiLajiheDadiaoToggle) ShanghaiLajiheDadiaoToggle.isOn = (bool)value; break;
            case LajiheHandCalculator.SelfDrawExtraBaseKey: if (ShanghaiSelfDrawExtraBaseToggle) ShanghaiSelfDrawExtraBaseToggle.isOn = (bool)value; break;
            case CreateRoomKeys.GameRound:      SelectGameTime((int)value); break;
            case CreateRoomKeys.RoundTimer:     roundTimer.value = (int)value; break;
            case CreateRoomKeys.StepTimer:      stepTimer.value = (int)value; break;
            case CreateRoomKeys.PointerTips: pointerTipsToggle.isOn = (bool)value; break;
            case CreateRoomKeys.DoraTips:    if (doraTipsToggle != null) doraTipsToggle.isOn = (bool)value; break;
            case CreateRoomKeys.ShowMoqieHint: if (showMoqieHintToggle != null) showMoqieHintToggle.isOn = (bool)value; break;
            case CreateRoomKeys.HideMoqie:
                if (SichuanHideMoqieToggle != null) SichuanHideMoqieToggle.SetIsOnWithoutNotify((bool)value);
                break;
            case CreateRoomKeys.CountTips:      countTipsToggle.isOn = (bool)value; break;
            case CreateRoomKeys.Tips:           tipsToggle.isOn = (bool)value; break;
            case CreateRoomKeys.Password:       passwordToggle.isOn = (bool)value; break;
            case CreateRoomKeys.RandomSeed:     SetRandomSeedToggle.isOn = (bool)value; break;
            case CreateRoomKeys.TouristLimit:   TouristLimitToggle.isOn = (bool)value; break;
            case CreateRoomKeys.AllowSpectator: AllowSpectatorToggle.isOn = (bool)value; break;
            case CreateRoomKeys.SubRule:        SubRuleDropdown.value = (int)value; break;
            case CreateRoomKeys.Cuohe:          CuoHeheToggle.isOn = (bool)value; break;
            case CreateRoomKeys.CuoheType:
                if (CuoheTypeDropdown != null) CuoheTypeDropdown.value = (int)value;
                break;
            case CreateRoomKeys.HepaiLimit:
                // 切换规则时同步收起"自定义起和番"面板，避免前一条规则的开启状态带入当前规则
                InputHepaiLimitToggle.isOn = false;
                HepaiLimitInput.text = ((int)value).ToString();
                break;
            case CreateRoomKeys.StartingScore:
                if (RiichiStartingScoreInput != null) RiichiStartingScoreInput.text = ((int)value).ToString();
                break;
            case CreateRoomKeys.RedDora:        RedDoraToggle.isOn = (bool)value; break;
            case CreateRoomKeys.AllowKuikae:    if (KuikaeToggle != null) KuikaeToggle.isOn = !(bool)value; break;
            case CreateRoomKeys.OpenXiru:       if (XiruToggle != null) XiruToggle.isOn = (bool)value; break;
            case CreateRoomKeys.OpenTobi:       if (TobiToggle != null) TobiToggle.isOn = (bool)value; break;
            case CreateRoomKeys.HepaiWay:
                HepaiWayDropdown.value = (int)value;
                HepaiWayDropdown.RefreshShownValue();
                break;
            case CreateRoomKeys.ClaimProtection: ClaimProtectionToggle.isOn = (bool)value; break;
            case CreateRoomKeys.TacticalCall:   TacticalCallToggle.isOn = (bool)value; break;
            case CreateRoomKeys.RealTime:
                if (SichuanRealTimeToggle) SichuanRealTimeToggle.SetIsOnWithoutNotify((bool)value);
                break;
            case CreateRoomKeys.TacticalGraceSeconds:
                if (SichuanSecondWaitDropdown) SichuanSecondWaitDropdown.SetValueWithoutNotify(Math.Max(0, Array.IndexOf(SichuanLobby.SecondWaitSeconds, (int)value)));
                break;
            case CreateRoomKeys.UseFlowers:
                if (GuobiaoFlowersToggle != null) GuobiaoFlowersToggle.SetIsOnWithoutNotify((bool)value);
                break;
            case CreateRoomKeys.JinluoMode:
                if (JinluoModeToggle) JinluoModeToggle.SetIsOnWithoutNotify((bool)value);
                break;
            case CreateRoomKeys.JinluoWeather:
                if (JinluoWeatherDropdown) JinluoWeatherDropdown.SetValueWithoutNotify(Math.Max(0, Array.IndexOf(JinluoRules.WeatherKeys, (string)value)));
                break;
            case CreateRoomKeys.NoJokerBonus:
                if (HuahunBonusDropdown) HuahunBonusDropdown.SetValueWithoutNotify(HuahunRules.BonusIndex((string)value));
                break;
            case CreateRoomKeys.BlackFlowerProgressive:
                if (BlackFlowerProgressiveToggle) BlackFlowerProgressiveToggle.SetIsOnWithoutNotify((bool)value);
                break;
            case CreateRoomKeys.JokerMultiWait:
                if (JokerMultiWaitToggle != null) JokerMultiWaitToggle.SetIsOnWithoutNotify((bool)value);
                break;
            case CreateRoomKeys.TianDiRenHe:
                if (TianDiRenHeToggle != null) TianDiRenHeToggle.SetIsOnWithoutNotify((bool)value);
                break;
            case CreateRoomKeys.BloodBattle:    if (BloodBattleToggle != null) BloodBattleToggle.isOn = (bool)value; break;
            case CreateRoomKeys.ExchangeThree:  newChineseExchangeThreeToggle.isOn = (bool)value; break;
            case CreateRoomKeys.Showdown:        newChineseShowdownToggle.isOn = (bool)value; break;
            case CreateRoomKeys.CsOpenKongCount: SetChangshaOpenKongCount((int)value); break;
            case CreateRoomKeys.CsInitialSiXi:   if (ChangshaInitialSiXiToggle != null) ChangshaInitialSiXiToggle.isOn = (bool)value; break;
            case CreateRoomKeys.CsInitialBanBanHu: if (ChangshaInitialBanBanHuToggle != null) ChangshaInitialBanBanHuToggle.isOn = (bool)value; break;
            case CreateRoomKeys.CsInitialQueYiSe: if (ChangshaInitialQueYiSeToggle != null) ChangshaInitialQueYiSeToggle.isOn = (bool)value; break;
            case CreateRoomKeys.CsInitialLiuLiuShun: if (ChangshaInitialLiuLiuShunToggle != null) ChangshaInitialLiuLiuShunToggle.isOn = (bool)value; break;
            case CreateRoomKeys.CsInitialSanTong: if (ChangshaInitialSanTongToggle != null) ChangshaInitialSanTongToggle.isOn = (bool)value; break;
            case CreateRoomKeys.CsBirdCount:    SetChangshaBirdCount((int)value); break;
            case CreateRoomKeys.CsDealerBird:   if (ChangshaDealerBirdToggle != null) ChangshaDealerBirdToggle.isOn = (bool)value; break;
            case CreateRoomKeys.CsBaseScoreNoDealer:
                if (ChangshaBaseScoreNoDealerToggle != null) ChangshaBaseScoreNoDealerToggle.isOn = (bool)value;
                break;
            case CreateRoomKeys.CsSmallHuScore:
                if (ChangshaSmallHuScoreInput != null) ChangshaSmallHuScoreInput.text = ((int)value).ToString();
                break;
            case CreateRoomKeys.CsBigHuScore:
                if (ChangshaBigHuScoreInput != null) ChangshaBigHuScoreInput.text = ((int)value).ToString();
                break;
            case CreateRoomKeys.CsSmallHuSelfDrawOnly:
                if (ChangshaKamoToggle != null) ChangshaKamoToggle.SetIsOnWithoutNotify((bool)value);
                break;
            case CreateRoomKeys.CsScoreCapType: SetChangshaScoreCapType((string)value); break;
            case CreateRoomKeys.CsScoreCapValue:
                if (ChangshaCapValueInput != null) ChangshaCapValueInput.SetTextWithoutNotify(((int)value).ToString());
                break;
            case CreateRoomKeys.WallWan: if (WallWanToggle != null) WallWanToggle.isOn = (bool)value; break;
            case CreateRoomKeys.WallTong: if (WallTongToggle != null) WallTongToggle.isOn = (bool)value; break;
            case CreateRoomKeys.WallSuo: if (WallSuoToggle != null) WallSuoToggle.isOn = (bool)value; break;
            case CreateRoomKeys.WallWinds: if (WallWindsToggle != null) WallWindsToggle.isOn = (bool)value; break;
            case CreateRoomKeys.WallDragons: if (WallDragonsToggle != null) WallDragonsToggle.isOn = (bool)value; break;
            case CreateRoomKeys.WallFlowers: if (WallFlowersToggle != null) WallFlowersToggle.isOn = (bool)value; break;
        }
    }

    private void SelectGameTime(int value) {
        if (unlimitedRoundsToggle) unlimitedRoundsToggle.SetIsOnWithoutNotify(false);
        gameTime1Button.isOn = value == 1;
        gameTime2Button.isOn = value == 2;
        gameTime3Button.isOn = value == 3;
        gameTime4Button.isOn = value == 4;
    }

    /// <summary>
    /// 根据 CreateRoomDefaults 驱动配置项控件的显隐。
    /// 国标子规则对错和 / 起和番自定义做进一步收窄；浪涌子规则固定可食替，不暴露食替开关。
    /// </summary>
    private void RefreshVisibility() {
        Dictionary<string, object> visible = DefaultsOf(_ruleState);
        bool kansai = _ruleState == "riichi" && GetSelectedRiichiSubRule() == "riichi/kansai";
        if (RiichiStartingScorePanel != null) {
            bool showScore = !kansai && visible.ContainsKey(CreateRoomKeys.StartingScore);
            RiichiStartingScorePanel.SetActive(showScore);
            if (showScore && RiichiStartingScoreInput != null) RefreshRiichiStartingScoreRange();
        }

        bool isBloodBattle = _ruleState == "guobiao" && GetSelectedSubRule() == GuobiaoGameState.BloodBattleSubRule;
        bool isSichuanXueLiu = _ruleState == "sichuan" && SichuanLobby.IsXueliu(GetSelectedSubRule());
        bool isSichuanDoubles = _ruleState == "sichuan" && SichuanLobby.IsTeamMode(GetSelectedSubRule());
        bool isXiaolin = _ruleState == "guobiao" && SubRuleDropdown.value == 1;
        bool isLanshi  = _ruleState == "guobiao" && SubRuleDropdown.value == 3;
        bool isLangyong = _ruleState == "riichi" && SubRuleDropdown.value == 1;

        // 蓝十改固定启用“错和扣 40 分”，不暴露可变开关。
        bool showCuohe = !kansai && visible.ContainsKey(CreateRoomKeys.Cuohe) && !isXiaolin && !isLanshi && !isBloodBattle;
        CuoHeheToggle.gameObject.SetActive(showCuohe);

        // 蓝十仍隐藏起和番自定义；标准/小林/K神均可改
        bool showHepaiLimit = GetSelectedSubRule() != SanhuaGameState.SubRule && GetSelectedSubRule() != RegionalTurnGameState.FourSeas && !kansai && visible.ContainsKey(CreateRoomKeys.HepaiLimit) && !IsJinluoEnabled && !isLanshi && !isBloodBattle
            && (_ruleState != "shanghai" || IsShanghaiQiaoma);
        RefreshHepaiLimitCaption();
        InputHepaiLimitToggle.gameObject.SetActive(showHepaiLimit);
        InputHepaiLimitPlane.SetActive(showHepaiLimit && InputHepaiLimitToggle.isOn && !IsShanghaiQiaoma);

        bool isCaptain = _ruleState == "riichi" && WashizuDoubles.IsEnabled(GetSelectedRiichiSubRule());
        if (isCaptain) TobiToggle?.SetIsOnWithoutNotify(true);
        bool isWashizu = _ruleState == "riichi" && WashizuTile.IsWashizu(GetSelectedRiichiSubRule());
        if (isWashizu) {
            RedDoraToggle.SetIsOnWithoutNotify(false);
            XiruToggle?.SetIsOnWithoutNotify(false);
            HepaiWayDropdown.SetValueWithoutNotify(2);
        }
        RedDoraToggle.gameObject.SetActive(!kansai && visible.ContainsKey(CreateRoomKeys.RedDora) && !isWashizu);
        if (KuikaeToggle != null) KuikaeToggle.gameObject.SetActive(!kansai && visible.ContainsKey(CreateRoomKeys.AllowKuikae) && !isLangyong);
        if (XiruToggle != null) XiruToggle.gameObject.SetActive(!kansai && visible.ContainsKey(CreateRoomKeys.OpenXiru) && !isWashizu);
        if (TobiToggle != null) TobiToggle.gameObject.SetActive(!kansai && visible.ContainsKey(CreateRoomKeys.OpenTobi) && !isCaptain);
        HepaiWayPanel.SetActive(!kansai && visible.ContainsKey(CreateRoomKeys.HepaiWay) && !isWashizu);
        ClaimProtectionToggle.gameObject.SetActive(visible.ContainsKey(CreateRoomKeys.ClaimProtection));
        TacticalCallToggle.gameObject.SetActive(visible.ContainsKey(CreateRoomKeys.TacticalCall) && !isBloodBattle && !IsChangshaExchangeSix);
        if (BloodBattleToggle != null) {
            BloodBattleToggle.gameObject.SetActive(
                visible.ContainsKey(CreateRoomKeys.BloodBattle) && !isSichuanXueLiu && !isSichuanDoubles && GetSelectedSubRule() != SichuanLobby.SbrExchange);
        }
        SetChangshaOptionsVisible(DefaultsOf(_ruleState).ContainsKey(CreateRoomKeys.CsBirdCount) && !IsChangshaExchangeSix);
        bool fourSeas = GetSelectedSubRule() == RegionalTurnGameState.FourSeas;
        newChineseExchangeThreeToggle.gameObject.SetActive(GetSelectedSubRule() == NewChineseGameState.SubRule && visible.ContainsKey(CreateRoomKeys.ExchangeThree));
        newChineseShowdownToggle.gameObject.SetActive(fourSeas || GetSelectedSubRule() == NewChineseGameState.SubRule && visible.ContainsKey(CreateRoomKeys.Showdown));
        SetToggleLabel(newChineseShowdownToggle, fourSeas ? "高起和" : "摊牌");
        newChineseShowdownToggle.GetComponent<CreateRoomHelpTrigger>()?.Configure(this, fourSeas
            ? "自摸20分、点和40分起和，取消14张王牌。海底捞月、河底摸鱼、金鸡夺食、岭上开花不受起和限制。"
            : "开启后，荒庄时展示四家手牌");
        SetWallOptionsVisible(visible.ContainsKey(CreateRoomKeys.WallWan));
        if (YixingSevenPairsToggle) YixingSevenPairsToggle.gameObject.SetActive(visible.ContainsKey(YixingRuleBootstrap.SevenPairsKey));
        RefreshGuangdongControls();
        RefreshShanghaiControls();
        RefreshFuzhouControls();
        SetCommonCreateControlsVisible(visible);
        RefreshJinluoControls();
        ApplyGameRoundDisplayForRule();
        RefreshCuoheTypePanelVisibility();
        RefreshDetailedConfigEntry();
        RebuildCreateRoomLayoutHierarchy();
        RefreshRoomPresentation();
    }

    private void RebuildCreateRoomLayoutHierarchy() {
        if (RoomContent) LayoutRebuilder.MarkLayoutForRebuild(RoomContent);
    }

    private string GetSelectedRiichiSubRule() {
        return CreateRoomRuleTextConfigCatalog.GetRule("riichi")
            .GetSubRule(SubRuleDropdown.value).Key;
    }

    private void RefreshSubRuleDescription() {
        CreateRoomSubRuleTextConfig subRule = CreateRoomRuleTextConfigCatalog
            .GetRule(_ruleState)
            .GetSubRule(SubRuleDropdown.value);
        createButton.interactable = true;
        SubRuleDescriptionText.text = subRule != null ? subRule.Description : "";
        if (_ruleState == "hongkong") SubRuleDescriptionText.text = HongKong_Create_RoomConfig.SourceDescription(GetSelectedSubRule(),BuildDetailedConfigValues("hongkong"));
        SubRuleDescriptionText.ForceMeshUpdate();
        ReflowRoomPresentation();
    }

    private void InitSubRuleDropdown() {
        PopulateSubRuleDropdown(_ruleState);
        OnSubRuleChanged(0);
    }

    /// <summary>按当前规则填充子规则下拉选项。仅含子规则的规则（国标 / 日麻）会用到。</summary>
    private void PopulateSubRuleDropdown(string rule) {
        SubRuleDropdown.ClearOptions();
        var options = new List<string>();
        foreach (CreateRoomSubRuleTextConfig subRule in CreateRoomRuleTextConfigCatalog.GetRule(rule).SubRules) {
            options.Add(subRule.DisplayName);
        }
        SubRuleDropdown.AddOptions(options);
        SubRuleDropdown.value = 0;
    }

    private void OnSubRuleChanged(int index) {
        if (_ruleState == NanchangGameState.RuleId) {
            if (GetSelectedSubRule() == NanchangGameState.StandardSubRule) SelectGameTime(4);
            RefreshVisibility();
        }
        if (_ruleState == "guangdong" && GuangdongMilRules.IsMil(GetSelectedSubRule()))
            SelectGameTime(2);
        RefreshHongKongMainControls();
        RefreshGuangdongControls();
        RefreshSubRuleDescription();
        ApplySichuanSubRuleDefaults();
        if (_ruleState == "riichi" && RiichiStartingScoreInput != null) {
            string selectedSubRule = GetSelectedRiichiSubRule();
            if (selectedSubRule == "riichi/sanma") ApplyRiichiPreset(DefaultSanmaPresetIndex);
            else if (selectedSubRule == "riichi/aotenjou") {
                int konamiIdx = Array.FindIndex(RiichiRoomRules.Presets, p => p.Id == "aotenjou_konami");
                if (konamiIdx >= 0) ApplyRiichiPreset(konamiIdx);
                SubRuleDropdown.SetValueWithoutNotify(index);
            }
            else if (RiichiRoomRules.Presets[selectedRiichiPresetIndex].SubRule == "riichi/sanma"
                || RiichiRoomRules.Presets[selectedRiichiPresetIndex].SubRule == "riichi/aotenjou") {
                ApplyRiichiPreset(Array.FindIndex(RiichiRoomRules.Presets, p => p.Id == "majsoul"));
                SubRuleDropdown.SetValueWithoutNotify(index);
            }
            if (selectedSubRule == "riichi/kansai" || WashizuDoubles.IsEnabled(selectedSubRule)) SelectGameTime(2);
            RiichiStartingScoreInput.text = (selectedSubRule == "riichi/sanma" || selectedSubRule == "riichi/kansai") ? "35000"
                : selectedSubRule == "riichi/langyong" ? "50000"
                : selectedSubRule == "riichi/aotenjou" ? "120000" : "25000";
        }
        // 日麻子规则（标准 / 浪涌）不涉及起和番/错和的二次收窄，仅国标需处理。
        if (_ruleState == "guobiao") {
            bool isXiaolin = (index == 1);
            bool isKshen = (index == 2);
            bool isLanshi = (index == 3);
            InputHepaiLimitToggle.isOn = false;
            if (isXiaolin) {
                HepaiLimitInput.text = "1";
                CuoHeheToggle.onValueChanged.RemoveListener(ToggleCuoHehe);
                CuoHeheToggle.isOn = false;
                CuoHeheToggle.onValueChanged.AddListener(ToggleCuoHehe);
            } else if (isKshen) {
                HepaiLimitInput.text = "8";
            } else if (isLanshi) {
                HepaiLimitInput.text = "5";
                CuoHeheToggle.onValueChanged.RemoveListener(ToggleCuoHehe);
                CuoHeheToggle.isOn = true;
                CuoHeheToggle.onValueChanged.AddListener(ToggleCuoHehe);
            } else {
                HepaiLimitInput.text = "8";
                if (GetSelectedSubRule() == GuobiaoGameState.BloodBattleSubRule)
                    CuoHeheToggle.SetIsOnWithoutNotify(false);
            }
        }
        RefreshVisibility();
    }

    private void ApplySichuanSubRuleDefaults() {
        if (_ruleState != "sichuan") return;
        string subRule = GetSelectedSubRule();
        bool duplicate = SichuanLobby.IsDuplicate(subRule);
        bool doubles = subRule == SichuanLobby.DoublesSubRule || subRule == SichuanLobby.XueliuDoublesSubRule;
        if (roundTimer != null) roundTimer.SetValueWithoutNotify(duplicate ? 7 : doubles ? 6 : 3);
        if (stepTimer != null) stepTimer.SetValueWithoutNotify(doubles || duplicate ? 3 : 1);
        if (pointerTipsToggle != null) pointerTipsToggle.SetIsOnWithoutNotify(!duplicate);
    }

    private string GetSelectedSubRule() {
        CreateRoomRuleTextConfig rule = CreateRoomRuleTextConfigCatalog.GetRule(_ruleState);
        int index = SubRuleDropdown != null ? SubRuleDropdown.value : 0;
        CreateRoomSubRuleTextConfig subRule = rule.GetSubRule(index);
        return subRule?.Key ?? RuleRegistry.Resolve(_ruleState)?.DefaultSubRule ?? (_ruleState + "/standard");
    }

    /// <summary>运行时从赤宝牌开关克隆日麻专属选项，避免场景内重复手工挂接。</summary>
    private void SetWallOptionsVisible(bool visible) {
        SetToggleVisible(WallWanToggle, visible);
        SetToggleVisible(WallTongToggle, visible);
        SetToggleVisible(WallSuoToggle, visible);
        SetToggleVisible(WallWindsToggle, visible);
        SetToggleVisible(WallDragonsToggle, visible);
        SetToggleVisible(WallFlowersToggle, visible);
    }

    private void SetCommonCreateControlsVisible(Dictionary<string, object> visible) {
        bool huahun = _ruleState == "guobiao" && GetSelectedSubRule() == GuobiaoGameState.HuahunSubRule;
        if (HuahunBonusPanel) HuahunBonusPanel.SetActive(huahun);
        if (BlackFlowerProgressiveToggle) BlackFlowerProgressiveToggle.gameObject.SetActive(huahun);
        if (huahun) { InputHepaiLimitToggle.gameObject.SetActive(false); InputHepaiLimitToggle.SetIsOnWithoutNotify(false); }
        if (JokerMultiWaitToggle != null) {
            bool fourJokers = _ruleState == "guobiao" && GuobiaoGameState.IsJokerSubRule(GetSelectedSubRule());
            JokerMultiWaitToggle.gameObject.SetActive(fourJokers);
            if (!fourJokers) JokerMultiWaitToggle.SetIsOnWithoutNotify(false);
        }
        if (TianDiRenHeToggle != null) {
            string subRule = GetSelectedSubRule();
            bool supported = _ruleState == "guobiao" && (subRule == "guobiao/standard" || subRule == GuobiaoGameState.SanmaSubRule || subRule == GuobiaoGameState.BloodBattleSubRule || GuobiaoGameState.IsTransparentSubRule(subRule) || GuobiaoGameState.UsesAsyncLocalTips(subRule));
            TianDiRenHeToggle.gameObject.SetActive(supported);
            if (!supported) TianDiRenHeToggle.SetIsOnWithoutNotify(false);
        }
        if (DuplicateWallToggle != null) {
            bool supported = SupportsDuplicateWall;
            DuplicateWallToggle.gameObject.SetActive(supported);
            if (!supported && !IsSichuanDuplicate) {
                DuplicateWallToggle.isOn = false;
                if (DuplicateKeyInput != null) DuplicateKeyInput.text = "";
                if (DuplicateWallPanel != null) DuplicateWallPanel.SetActive(false);
            }
        }
        bool showRound = GetSelectedSubRule() != "riichi/kansai" && visible.ContainsKey(CreateRoomKeys.GameRound) && GetSelectedSubRule() != NanchangGameState.StandardSubRule;
        if (gameTime1Button != null) gameTime1Button.gameObject.SetActive(showRound);
        if (gameTime2Button != null) gameTime2Button.gameObject.SetActive(showRound);
        if (gameTime3Button != null) gameTime3Button.gameObject.SetActive(showRound && _ruleState != "changsha");
        if (gameTime4Button != null) gameTime4Button.gameObject.SetActive(showRound);
        if (unlimitedRoundsToggle) {
            bool supported = _ruleState == "qingque" && string.IsNullOrEmpty(_venueEventId);
            unlimitedRoundsToggle.gameObject.SetActive(supported);
            if (!supported && unlimitedRoundsToggle.isOn) SelectGameTime(4);
        }
        if (roundTimer != null) roundTimer.gameObject.SetActive(visible.ContainsKey(CreateRoomKeys.RoundTimer));
        if (stepTimer != null) stepTimer.gameObject.SetActive(visible.ContainsKey(CreateRoomKeys.StepTimer));
        if (tipsToggle != null) tipsToggle.gameObject.SetActive(visible.ContainsKey(CreateRoomKeys.Tips));
        if (pointerTipsToggle != null) pointerTipsToggle.gameObject.SetActive(visible.ContainsKey(CreateRoomKeys.PointerTips));
        if (doraTipsToggle != null) {
            bool showDoraTips = visible.ContainsKey(CreateRoomKeys.DoraTips)
                && (_ruleState != DuocaiGameState.RuleId || GetSelectedSubRule() == "duocai/riichi");
            doraTipsToggle.gameObject.SetActive(showDoraTips);
        }
        if (showMoqieHintToggle != null) {
            bool showMoqie = visible.ContainsKey(CreateRoomKeys.ShowMoqieHint)
                && _ruleState == "sichuan" && SichuanLobby.IsDoubles(GetSelectedSubRule());
            showMoqieHintToggle.gameObject.SetActive(showMoqie);
            if (!showMoqie) showMoqieHintToggle.SetIsOnWithoutNotify(false);
        }
        if (countTipsToggle != null) countTipsToggle.gameObject.SetActive(visible.ContainsKey(CreateRoomKeys.CountTips));
        if (AllowSpectatorToggle != null) AllowSpectatorToggle.gameObject.SetActive(visible.ContainsKey(CreateRoomKeys.AllowSpectator));
        if (TouristLimitToggle != null) TouristLimitToggle.gameObject.SetActive(visible.ContainsKey(CreateRoomKeys.TouristLimit));
        bool nanchangJingRule = _ruleState == NanchangGameState.RuleId
            && GetSelectedSubRule() != NanchangGameState.NewSubRule;
        foreach (var toggle in new[]{NanchangUpperLowerJingToggle,NanchangBuriedMineToggle,NanchangSameSongToggle}) {
            if (toggle) toggle.gameObject.SetActive(nanchangJingRule);
        }
        if (!nanchangJingRule) {
            NanchangUpperLowerJingToggle?.SetIsOnWithoutNotify(false);
            NanchangBuriedMineToggle?.SetIsOnWithoutNotify(false);
            NanchangSameSongToggle?.SetIsOnWithoutNotify(false);
        }
        RefreshDuplicateWallOptions();
    }

    private void RefreshDuplicateWallOptions() {
        bool enabled = IsSichuanDuplicate || (SupportsDuplicateWall && DuplicateWallToggle != null && DuplicateWallToggle.isOn);
        if (AllowSpectatorToggle != null) {
            if (enabled && !_duplicateWasEnabled) _spectatorBeforeDuplicate = AllowSpectatorToggle.isOn;
            if (!enabled && _duplicateWasEnabled && SupportsDuplicateWall) AllowSpectatorToggle.isOn = _spectatorBeforeDuplicate;
        }
        _duplicateWasEnabled = enabled;
        if (GuobiaoFlowersToggle != null) {
            bool isLanshi = _ruleState == "guobiao" && GetSelectedSubRule() == "guobiao/lanshi";
            GuobiaoFlowersToggle.gameObject.SetActive(_ruleState == "guobiao");
            bool huahun = GetSelectedSubRule() == GuobiaoGameState.HuahunSubRule;
            GuobiaoFlowersToggle.interactable = !enabled && !isLanshi && !huahun;
            if (huahun) GuobiaoFlowersToggle.SetIsOnWithoutNotify(true);
            if (isLanshi) GuobiaoFlowersToggle.SetIsOnWithoutNotify(false);
            if (GuobiaoFlowersLabel != null) {
                GuobiaoFlowersLabel.text = enabled ? "花牌\n<size=65%>跟随复式设置</size>"
                    : isLanshi ? "花牌\n<size=65%>蓝十改无花</size>" : "花牌";
            }
        }
        if (AllowSpectatorToggle != null) {
            AllowSpectatorToggle.interactable = !enabled || IsSichuanTraining;
            if (enabled && !IsSichuanTraining) AllowSpectatorToggle.isOn = false;
        }
        foreach (Toggle round in new[] { gameTime1Button, gameTime2Button, gameTime3Button, gameTime4Button }) {
            if (round != null) round.interactable = !enabled;
        }
    }

    private void OnChangshaBaseScoreModeChanged(bool _) {
        RefreshChangshaScoreInputVisibility();
    }

    private void RefreshChangshaScoreInputVisibility() {
        bool visible = _ruleState == "changsha"
            && !IsChangshaExchangeSix
            && ChangshaBaseScoreNoDealerToggle != null
            && ChangshaBaseScoreNoDealerToggle.isOn;
        if (ChangshaSmallHuScorePanel != null) ChangshaSmallHuScorePanel.SetActive(visible);
        if (ChangshaBigHuScorePanel != null) ChangshaBigHuScorePanel.SetActive(visible);
    }

    private void SetChangshaOptionsVisible(bool visible) {
        SetToggleVisible(ChangshaKamoToggle, visible);
        if (ChangshaCapRow != null) ChangshaCapRow.SetActive(visible);
        if (ChangshaCapTypePanel != null) ChangshaCapTypePanel.SetActive(visible);
        if (ChangshaOpenKongPanel != null) ChangshaOpenKongPanel.SetActive(visible);
        if (ChangshaBirdCountPanel != null) ChangshaBirdCountPanel.SetActive(visible);
        SetToggleVisible(ChangshaInitialSiXiToggle, visible);
        SetToggleVisible(ChangshaInitialBanBanHuToggle, visible);
        SetToggleVisible(ChangshaInitialQueYiSeToggle, visible);
        SetToggleVisible(ChangshaInitialLiuLiuShunToggle, visible);
        SetToggleVisible(ChangshaInitialSanTongToggle, visible);
        SetToggleVisible(ChangshaDealerBirdToggle, visible);
        SetToggleVisible(ChangshaBaseScoreNoDealerToggle, visible);
        if (ChangshaScoreRow != null) ChangshaScoreRow.SetActive(visible);
        RefreshChangshaScoreInputVisibility();
        RefreshChangshaCapPresets();
    }

    private static void SetToggleVisible(Toggle toggle, bool visible) {
        if (toggle != null) toggle.gameObject.SetActive(visible);
    }

    private void SetChangshaOpenKongCount(int count) {
        if (ChangshaOpenKongDropdown == null) return;
        ChangshaOpenKongDropdown.value = count == 4 ? 1 : 0;
        ChangshaOpenKongDropdown.RefreshShownValue();
    }

    private int GetChangshaOpenKongCount() {
        return ChangshaOpenKongDropdown != null
            ? (ChangshaOpenKongDropdown.value == 1 ? 4 : 2)
            : 2;
    }

    private void SetChangshaBirdCount(int count) {
        if (ChangshaBirdCountDropdown == null) return;
        int index = Array.IndexOf(ChangshaBirdCountOptions, count);
        ChangshaBirdCountDropdown.value = index >= 0 ? index : 2;
        ChangshaBirdCountDropdown.RefreshShownValue();
    }

    private int GetChangshaBirdCount() {
        if (ChangshaBirdCountDropdown == null) return 2;
        int index = Mathf.Clamp(ChangshaBirdCountDropdown.value, 0, ChangshaBirdCountOptions.Length - 1);
        return ChangshaBirdCountOptions[index];
    }

    private void CacheDefaultGameRoundLabels() {
        if (_gameRoundLabelsCached) return;
        _defaultGameRoundLabels = new[] {
            GetToggleLabelText(gameTime1Button),
            GetToggleLabelText(gameTime2Button),
            GetToggleLabelText(gameTime3Button),
            GetToggleLabelText(gameTime4Button),
        };
        _gameRoundLabelsCached = true;
    }

    private void ApplyGameRoundDisplayForRule() {
        CacheDefaultGameRoundLabels();
        bool showRound = DefaultsOf(_ruleState).ContainsKey(CreateRoomKeys.GameRound);
        bool isChangsha = _ruleState == "changsha";
        bool usesFixedHandCount = _ruleState == "shanghai" || _ruleState == "zhongyong" || _ruleState == "guangdong" || _ruleState == GuizhouGameState.RuleId || _ruleState == JiujiangGameState.RuleId || _ruleState == HongzhongGameState.RuleId || _ruleState == HangzhouGameState.RuleId || _ruleState == ShangraoGameState.RuleId;
        if (!showRound) return;
        bool guangdongDoubles = _ruleState == "guangdong" && GetSelectedSubRule() == GuangdongMilRules.Doubles;
        if (GetSelectedSubRule() == RegionalTurnGameState.FourSeas) {
            gameTime1Button.gameObject.SetActive(false);
            gameTime3Button.gameObject.SetActive(false);
            SetToggleLabel(gameTime2Button, "半庄");
            SetToggleLabel(gameTime4Button, "全庄");
            if (!gameTime2Button.isOn && !gameTime4Button.isOn) SelectGameTime(2);
            return;
        }
        if (GetSelectedSubRule() == SanhuaGameState.SubRule) {
            SetToggleLabel(gameTime1Button,"四副"); SetToggleLabel(gameTime2Button,"八副");
            SetToggleLabel(gameTime3Button,"十二副"); SetToggleLabel(gameTime4Button,"十六副");
            gameTime3Button.gameObject.SetActive(true);
            return;
        }
        if (_ruleState == NewChineseGameState.RuleId) {
            SetToggleLabel(gameTime1Button,"四圈"); SetToggleLabel(gameTime2Button,"八圈");
            SetToggleLabel(gameTime3Button,"十二圈"); SetToggleLabel(gameTime4Button,"十六圈");
            gameTime3Button.gameObject.SetActive(true);
            return;
        }
        if (_ruleState == FuzhouGameState.RuleId) {
            SetToggleLabel(gameTime1Button,"一圈 4局");SetToggleLabel(gameTime2Button,"半庄 8局");
            SetToggleLabel(gameTime4Button,"一雀 16局");
            if(gameTime3Button.isOn) SelectGameTime(4);
            gameTime3Button.gameObject.SetActive(false);return;
        }
        if (_ruleState == MalaysiaGameState.RuleId) {
            SetToggleLabel(gameTime1Button,"3局"); SetToggleLabel(gameTime2Button,"6局");
            SetToggleLabel(gameTime3Button,"9局"); SetToggleLabel(gameTime4Button,"12局");
            gameTime3Button.gameObject.SetActive(true); return;
        }

        if (isChangsha && gameTime3Button != null && gameTime3Button.isOn) {
            SelectGameTime(4);
        }

        string handUnit = guangdongDoubles || _ruleState == ShangraoGameState.RuleId ? "副" : "局";
        SetToggleLabel(gameTime1Button, (isChangsha || usesFixedHandCount) ? "4" + handUnit : _defaultGameRoundLabels[0]);
        SetToggleLabel(gameTime2Button, (isChangsha || usesFixedHandCount) ? "8" + handUnit : _defaultGameRoundLabels[1]);
        SetToggleLabel(gameTime3Button, usesFixedHandCount ? "12" + handUnit : _defaultGameRoundLabels[2]);
        SetToggleLabel(gameTime4Button, (isChangsha || usesFixedHandCount) ? "16" + handUnit : _defaultGameRoundLabels[3]);
        if (gameTime3Button != null) gameTime3Button.gameObject.SetActive(!isChangsha);
    }

    private static string GetToggleLabelText(Toggle toggle) {
        TMP_Text label = GetToggleLabel(toggle);
        return label != null ? label.text : "";
    }

    private static void SetToggleLabel(Toggle toggle, string text) {
        TMP_Text label = GetToggleLabel(toggle);
        if (label != null) label.text = text;
    }

    private static TMP_Text GetToggleLabel(Toggle toggle) {
        return toggle != null ? toggle.GetComponentInChildren<TMP_Text>(true) : null;
    }

    public bool IsVenueMode => !string.IsNullOrEmpty(_venueEventId);

    public void OpenForVenue(string eventId) {
        PrepareContext(CreationContext.Venue, eventId);
    }

    public void CloseVenueMode() {
        if (!IsVenueMode && context == CreationContext.Room) return;
        gameObject.SetActive(false);
        PrepareContext(CreationContext.Room, null);
        WindowFadeTransition.Normalize(gameObject);
    }

    private void ClosePanel() {
        if (IsEventPresetMode) {
            CloseEventPreset();
            return;
        }
        if (IsVenueMode) {
            if (EventDetailPanel.Instance != null) {
                EventDetailPanel.Instance.CloseVenueCreateFaded();
            } else {
                CloseVenueMode();
            }
            return;
        }
        WindowsManager.Instance.DismissCreateRoomPanel();
    }

    private void OnAddRuleClick() {
        WindowsManager.Instance.SwitchWindow("aboutUs");
    }

    private void CreateRoom() {
        RoomCreationRequest request = BuildRoomRequest();
        if (!request.IsValid) {
            if (request.FocusHepaiLimit) InputFieldFeedback.ActivateIfDesktop(HepaiLimitInput);
            NotificationManager.Instance.ShowTip("create_room", false, request.Error, -1f, _ruleState);
            return;
        }
        if (TrySubmitEventPreset(request)) return;
        request.Send(RoomNetworkManager.Instance);
    }

    internal RoomCreationRequest BuildRoomRequest() {
        RuleManifest manifest = RuleRegistry.Resolve(_ruleState);
        return manifest?.BuildRoom == null
            ? RoomCreationRequest.Invalid("该规则尚未注册建房模块")
            : manifest.BuildRoom(CaptureRoomCreationInput());
    }

    private static string GetDefaultRoomName() {
        string name = UserDataManager.Instance ? UserDataManager.Instance.Username : null;
        if (string.IsNullOrEmpty(name)) name = PlatformText.Get("未知用户");
        if (PlatformText.HasLocaleCatalog(ConfigManager.CurrentLanguage)) return PlatformText.Format("{0}的游戏", name);
        return ConfigManager.CurrentLanguage == AppLanguage.English ? name + "'s game"
            : name + (ConfigManager.CurrentLanguage == AppLanguage.TraditionalChinese ? "的遊戲" : "的游戏");
    }

    private int GetGuobiaoSubRuleDefaultHepaiLimit(string subRule) {
        return subRule switch {
            "guobiao/xiaolin" => 1,
            "guobiao/kshen" => 8,
            "guobiao/lanshi" => 5,
            _ => 8
        };
    }

    private bool IsShanghaiQiaoma => _ruleState == "shanghai" && GetSelectedSubRule() == "shanghai/qiaoma";

    private static int ReadChangshaScore(TMP_InputField input, int fallback) {
        if (input == null) return fallback;
        return int.TryParse(input.text, out int value) ? value : 0;
    }

    private int GetSelectedGameTime() {
        if (_ruleState == "qingque" && unlimitedRoundsToggle && unlimitedRoundsToggle.isOn) return 4;
        if (_ruleState == "changsha") {
            if (gameTime1Button.isOn) return 1;
            if (gameTime2Button.isOn) return 2;
            return 4;
        }
        if (gameTime1Button.isOn) return 1;
        if (gameTime2Button.isOn) return 2;
        if (gameTime3Button.isOn) return 3;
        if (gameTime4Button.isOn) return 4;
        return 1;
    }

    private int GetSelectedRoundTimer() {
        return roundTimer.value switch {
            0 => 0,
            1 => 5,
            2 => 10,
            3 => 20,
            4 => 30,
            5 => 40,
            6 => 60,
            7 => 120,
            _ => 20
        };
    }

    private int GetSelectedStepTimer() {
        return stepTimer.value switch {
            0 => 3,
            1 => 5,
            2 => 8,
            3 => 10,
            4 => 20,
            5 => 40,
            _ => 5
        };
    }

    private void TogglePassword(bool isOn) {
        PasswordPanel.SetActive(isOn);
    }

    private void ToggleSetRandomSeed(bool isOn) {
        if (isOn && DuplicateWallToggle != null) DuplicateWallToggle.isOn = false;
        SetRandomSeedPanel.SetActive(isOn);
    }

    private void ToggleInputHepaiLimit(bool isOn) {
        RefreshShanghaiControls();
        InputHepaiLimitPlane.SetActive(isOn && _ruleState != "shanghai");
        if (!isOn) {
            if (_ruleState == "guobiao")
                HepaiLimitInput.text = GetGuobiaoSubRuleDefaultHepaiLimit(GetSelectedSubRule()).ToString();
            else {
                object fallbackValue;
                int fallback = TryGetDefaults(_ruleState, out var config)
                    && config.TryGetValue(CreateRoomKeys.HepaiLimit, out fallbackValue)
                    ? Convert.ToInt32(fallbackValue)
                    : 8;
                HepaiLimitInput.text = fallback.ToString();
            }
        }
    }

    private int GetSelectedCuoheType() {
        if (CuoheTypeDropdown == null) return 0;
        return Mathf.Clamp(CuoheTypeDropdown.value, 0, 1);
    }

    private void RefreshCuoheTypePanelVisibility() {
        if (CuoheTypePanel == null) return;
        if (CuoheTypeDropdown != null && CuoheTypeDropdown.options.Count > 0) {
            CuoheTypeDropdown.options[0].text = _ruleState == "guobiao" && GetSelectedSubRule() == GuobiaoGameState.SanmaSubRule ? "-20/+10" : "-30/+10";
            CuoheTypeDropdown.RefreshShownValue();
        }
        bool isBloodBattle = _ruleState == "guobiao" && GetSelectedSubRule() == GuobiaoGameState.BloodBattleSubRule;
        bool isXiaolin = _ruleState == "guobiao" && SubRuleDropdown.value == 1;
        bool isLanshi = _ruleState == "guobiao" && SubRuleDropdown.value == 3;
        bool showPanel = TryGetDefaults(_ruleState, out var config)
            && config.ContainsKey(CreateRoomKeys.CuoheType)
            && !isXiaolin
            && !isLanshi
            && !isBloodBattle && CuoHeheToggle.isOn;
        CuoheTypePanel.SetActive(showPanel);
    }

    private void ToggleCuoHehe(bool isOn) {
        RefreshCuoheTypePanelVisibility();
        if (!isOn || IsJinluoEnabled) return;
        tipsToggle.onValueChanged.RemoveListener(ToggleTips);
        tipsToggle.isOn = false;
        tipsToggle.onValueChanged.AddListener(ToggleTips);
    }

    private void ToggleTips(bool isOn) {
        if (!isOn || IsJinluoEnabled) return;
        CuoHeheToggle.onValueChanged.RemoveListener(ToggleCuoHehe);
        CuoHeheToggle.isOn = false;
        CuoHeheToggle.onValueChanged.AddListener(ToggleCuoHehe);
        RefreshCuoheTypePanelVisibility();
    }
}
