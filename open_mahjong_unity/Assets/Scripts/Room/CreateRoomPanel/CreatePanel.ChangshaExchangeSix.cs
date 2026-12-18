using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class CreatePanel {
    private TMP_Dropdown exchangeSixSelectionTime;
    private GameObject exchangeSixSelectionTimePanel;
    private TMP_Dropdown firstExchangeWaitTime;
    private GameObject firstExchangeWaitTimePanel;
    private Toggle earlyBirdsChoice, bigHuPointsChoice;
    private TMP_InputField exchangeSixRoundCountInput;
    private GameObject exchangeSixRoundCountPanel;
    private bool exchangeSixRoundCountBound;
    private bool syncingExchangeSixRoundCount;
    private bool exchangeSixPanelWasVisible;

    private ToggleGroup ExchangeSixRoundToggleGroup =>
        gameTime1Button ? gameTime1Button.group : (gameTime4Button ? gameTime4Button.group : null);

    private void ResetExchangeSixTimes() {
        if (exchangeSixSelectionTime) exchangeSixSelectionTime.SetValueWithoutNotify(20);
        if (firstExchangeWaitTime) firstExchangeWaitTime.SetValueWithoutNotify(2);
        if (earlyBirdsChoice) earlyBirdsChoice.SetIsOnWithoutNotify(false);
        if (bigHuPointsChoice) bigHuPointsChoice.SetIsOnWithoutNotify(false);
        var group = ExchangeSixRoundToggleGroup;
        if (group) group.allowSwitchOff = false;
        if (exchangeSixRoundCountInput) {
            syncingExchangeSixRoundCount = true;
            exchangeSixRoundCountInput.SetTextWithoutNotify("16");
            syncingExchangeSixRoundCount = false;
        }
    }

    private void SetExchangeSixRoundCount(int hands) {
        EnsureExchangeSixRoundCountControl();
        if (!exchangeSixRoundCountInput) return;
        string text = hands.ToString();
        syncingExchangeSixRoundCount = true;
        exchangeSixRoundCountInput.SetTextWithoutNotify(text);
        syncingExchangeSixRoundCount = false;
        OnExchangeSixRoundCountChanged(text);
    }

    private void BindExchangeSixRoundCountControls() {
        if (exchangeSixRoundCountBound) return;
        exchangeSixRoundCountBound = true;
        if (gameTime1Button) gameTime1Button.onValueChanged.AddListener(isOn => { if (isOn) OnExchangeSixPresetToggleSelected(4); });
        if (gameTime2Button) gameTime2Button.onValueChanged.AddListener(isOn => { if (isOn) OnExchangeSixPresetToggleSelected(8); });
        if (gameTime4Button) gameTime4Button.onValueChanged.AddListener(isOn => { if (isOn) OnExchangeSixPresetToggleSelected(16); });
    }

    private int GetSelectedChangshaPresetHands() {
        if (gameTime1Button && gameTime1Button.isOn) return 4;
        if (gameTime2Button && gameTime2Button.isOn) return 8;
        return 16;
    }

    private int ReadExchangeSixRoundCount() {
        if (!exchangeSixRoundCountInput) return GetSelectedChangshaPresetHands();
        return int.TryParse(exchangeSixRoundCountInput.text?.Trim(), out int hands) ? hands : 0;
    }

    private void OnExchangeSixPresetToggleSelected(int hands) {
        if (!IsChangshaExchangeSix || syncingExchangeSixRoundCount || !exchangeSixRoundCountInput) return;
        var group = ExchangeSixRoundToggleGroup;
        if (group) group.allowSwitchOff = false;
        syncingExchangeSixRoundCount = true;
        exchangeSixRoundCountInput.SetTextWithoutNotify(hands.ToString());
        syncingExchangeSixRoundCount = false;
    }

    private void OnExchangeSixRoundCountChanged(string text) {
        if (!IsChangshaExchangeSix || syncingExchangeSixRoundCount) return;
        syncingExchangeSixRoundCount = true;
        bool parsed = int.TryParse(text?.Trim(), out int hands);
        bool matchesPreset = parsed && (hands == 4 || hands == 8 || hands == 16);
        var group = ExchangeSixRoundToggleGroup;
        // ToggleGroup 默认 allowSwitchOff=false；填写非 4/8/16 局时需允许全部快捷按钮取消高亮，确保之后还能再点回原档位。
        if (group) group.allowSwitchOff = true;
        if (gameTime1Button) gameTime1Button.SetIsOnWithoutNotify(parsed && hands == 4);
        if (gameTime2Button) gameTime2Button.SetIsOnWithoutNotify(parsed && hands == 8);
        if (gameTime3Button) gameTime3Button.SetIsOnWithoutNotify(false);
        if (gameTime4Button) gameTime4Button.SetIsOnWithoutNotify(parsed && hands == 16);
        if (group) group.allowSwitchOff = !matchesPreset;
        syncingExchangeSixRoundCount = false;
    }

    private void EnsureExchangeSixRoundCountControl() {
        if (exchangeSixRoundCountPanel || !roundTimer) return;
        TMP_InputField inputTemplate = ChangshaBigHuScoreInput
            ? ChangshaBigHuScoreInput
            : (HepaiLimitInput ? HepaiLimitInput : roomNameInput);
        if (!inputTemplate) return;

        // 换六张自定义局数与上方 4/8/16 快捷按钮联动，默认 16 局，可手输 1-99 任意整数。
        exchangeSixRoundCountPanel = Instantiate(roundTimer.transform.parent.gameObject, roundTimer.transform.parent.parent);
        exchangeSixRoundCountPanel.name = "ChangshaExchangeRoundCount";
        exchangeSixRoundCountPanel.transform.SetSiblingIndex(roundTimer.transform.parent.GetSiblingIndex());

        var placeholderDropdown = exchangeSixRoundCountPanel.GetComponentInChildren<TMP_Dropdown>(true);

        exchangeSixRoundCountInput = Instantiate(inputTemplate, exchangeSixRoundCountPanel.transform);
        exchangeSixRoundCountInput.name = "ChangshaExchangeRoundCountInput";
        exchangeSixRoundCountInput.interactable = true;
        exchangeSixRoundCountInput.onValueChanged = new TMP_InputField.OnChangeEvent();
        exchangeSixRoundCountInput.onEndEdit = new TMP_InputField.SubmitEvent();
        exchangeSixRoundCountInput.contentType = TMP_InputField.ContentType.Custom;
        exchangeSixRoundCountInput.characterValidation = TMP_InputField.CharacterValidation.Digit;
        exchangeSixRoundCountInput.characterLimit = 2;
        if (exchangeSixRoundCountInput.placeholder is TMP_Text placeholder) placeholder.text = "1-99";
        // 连同模板输入框上可能附带的帮助触发器一并清理，避免弹出其他选项的说明。
        foreach (var help in exchangeSixRoundCountPanel.GetComponentsInChildren<CreateRoomHelpTrigger>(true)) Destroy(help);

        var fieldRect = (RectTransform)exchangeSixRoundCountInput.transform;
        if (placeholderDropdown) {
            var templateRect = (RectTransform)placeholderDropdown.transform;
            fieldRect.anchorMin = new Vector2(.5f, templateRect.anchorMin.y);
            fieldRect.anchorMax = templateRect.anchorMax;
            fieldRect.pivot = templateRect.pivot;
            fieldRect.offsetMin = new Vector2(0, templateRect.offsetMin.y);
            fieldRect.offsetMax = templateRect.offsetMax;
            Destroy(placeholderDropdown.gameObject);
        }
        exchangeSixRoundCountInput.gameObject.SetActive(true);
        exchangeSixRoundCountInput.SetTextWithoutNotify(GetSelectedChangshaPresetHands().ToString());
        exchangeSixRoundCountInput.onValueChanged.AddListener(OnExchangeSixRoundCountChanged);

        foreach (var label in exchangeSixRoundCountPanel.GetComponentsInChildren<TMP_Text>(true)) {
            if (label.GetComponentInParent<TMP_InputField>(true)) continue;
            TableText.Set(label, "自定义局数", "changsha");
            label.rectTransform.anchorMin = new Vector2(0, label.rectTransform.anchorMin.y);
            label.rectTransform.anchorMax = new Vector2(.5f, label.rectTransform.anchorMax.y);
            label.rectTransform.offsetMin = new Vector2(0, label.rectTransform.offsetMin.y);
            label.rectTransform.offsetMax = new Vector2(-8, label.rectTransform.offsetMax.y);
            RoomSingleLine(label, 28, 18);
        }
    }

    private void RefreshExchangeSixSelectionTime() {
        BindExchangeSixRoundCountControls();
        bool active = IsChangshaExchangeSix;
        if (active) EnsureExchangeSixRoundCountControl();
        if (exchangeSixRoundCountPanel) exchangeSixRoundCountPanel.SetActive(active);

        if (active && !exchangeSixPanelWasVisible && exchangeSixRoundCountInput) {
            // 切入换六张时仅保留合法自定义局数，否则同步当前选中的快捷局数。
            string current = exchangeSixRoundCountInput.text?.Trim();
            if (!int.TryParse(current, out int hands) || hands < 1 || hands > 99) {
                current = GetSelectedChangshaPresetHands().ToString();
                syncingExchangeSixRoundCount = true;
                exchangeSixRoundCountInput.SetTextWithoutNotify(current);
                syncingExchangeSixRoundCount = false;
            }
            OnExchangeSixRoundCountChanged(current);
        }
        else if (!active && exchangeSixPanelWasVisible) {
            // 切离换六张时若快捷按钮因自定义局数全未高亮，恢复默认 16 局档位并还原互斥组约束。
            bool anySelected = (gameTime1Button && gameTime1Button.isOn)
                || (gameTime2Button && gameTime2Button.isOn)
                || (gameTime3Button && gameTime3Button.isOn)
                || (gameTime4Button && gameTime4Button.isOn);
            if (!anySelected) SelectGameTime(4);
            var group = ExchangeSixRoundToggleGroup;
            if (group) group.allowSwitchOff = false;
        }
        exchangeSixPanelWasVisible = active;

        if (!exchangeSixSelectionTimePanel && active) {
            // 选六张时间沿用计时控件的样式，但单独计时，不占普通出牌的局时或步时。
            exchangeSixSelectionTimePanel = Instantiate(roundTimer.transform.parent.gameObject, roundTimer.transform.parent.parent);
            exchangeSixSelectionTimePanel.name = "ChangshaExchangeSelectionTime";
            exchangeSixSelectionTimePanel.transform.SetSiblingIndex(roundTimer.transform.parent.GetSiblingIndex() + 1);
            exchangeSixSelectionTime = exchangeSixSelectionTimePanel.GetComponentInChildren<TMP_Dropdown>(true);
            exchangeSixSelectionTime.onValueChanged = new TMP_Dropdown.DropdownEvent();
            exchangeSixSelectionTime.ClearOptions();
            exchangeSixSelectionTime.AddOptions(Enumerable.Range(10, 51).Select(seconds => seconds + "秒").ToList());
            exchangeSixSelectionTime.SetValueWithoutNotify(20);
            exchangeSixSelectionTime.RefreshShownValue();
            exchangeSixSelectionTime.gameObject.SetActive(true);
            foreach (var help in exchangeSixSelectionTimePanel.GetComponentsInChildren<CreateRoomHelpTrigger>(true)) Destroy(help);
            var field = (RectTransform)exchangeSixSelectionTime.transform;
            field.anchorMin = new Vector2(.5f, field.anchorMin.y);
            field.offsetMin = new Vector2(0, field.offsetMin.y);
            foreach (var label in exchangeSixSelectionTimePanel.GetComponentsInChildren<TMP_Text>(true)) {
                if (label.GetComponentInParent<TMP_Dropdown>(true)) continue;
                label.text = "选六张时间";
                label.rectTransform.anchorMin = new Vector2(0, label.rectTransform.anchorMin.y);
                label.rectTransform.anchorMax = new Vector2(.5f, label.rectTransform.anchorMax.y);
                label.rectTransform.offsetMin = new Vector2(0, label.rectTransform.offsetMin.y);
                label.rectTransform.offsetMax = new Vector2(-8, label.rectTransform.offsetMax.y);
                RoomSingleLine(label, 28, 18);
            }
        }
        if (exchangeSixSelectionTimePanel) exchangeSixSelectionTimePanel.SetActive(active);
        if (!firstExchangeWaitTimePanel && active) {
            firstExchangeWaitTimePanel = Instantiate(exchangeSixSelectionTimePanel, exchangeSixSelectionTimePanel.transform.parent);
            firstExchangeWaitTimePanel.name = "ChangshaFirstExchangeWait";
            firstExchangeWaitTimePanel.transform.SetSiblingIndex(exchangeSixSelectionTimePanel.transform.GetSiblingIndex() + 1);
            firstExchangeWaitTime = firstExchangeWaitTimePanel.GetComponentInChildren<TMP_Dropdown>(true);
            firstExchangeWaitTime.onValueChanged = new TMP_Dropdown.DropdownEvent();
            firstExchangeWaitTime.ClearOptions();
            firstExchangeWaitTime.AddOptions(new System.Collections.Generic.List<string> {"直接换牌", "1秒", "2秒"});
            firstExchangeWaitTime.SetValueWithoutNotify(2);
            firstExchangeWaitTime.RefreshShownValue();
            RoomSingleLine(firstExchangeWaitTime.captionText, 26, 16);
            RoomSingleLine(firstExchangeWaitTime.itemText, 26, 16);
            foreach (var help in firstExchangeWaitTimePanel.GetComponentsInChildren<CreateRoomHelpTrigger>(true)) Destroy(help);
            foreach (var label in firstExchangeWaitTimePanel.GetComponentsInChildren<TMP_Text>(true)) {
                if (label.GetComponentInParent<TMP_Dropdown>(true)) continue;
                TableText.Set(label, "首轮不换等待");
                RoomSingleLine(label, 28, 18);
            }
        }
        if (firstExchangeWaitTimePanel) firstExchangeWaitTimePanel.SetActive(active);
        if (active && !earlyBirdsChoice) {
            RoomSingleLine(GetToggleLabel(TouristLimitToggle), 38, 20);
            earlyBirdsChoice = CreateExchangeSwitch("EarlyBirds", "提前看鸟",
                "确认开杠后可申请提前看鸟，四家同意后亮三鸟。未开按约定牌型赔付。");
            bigHuPointsChoice = CreateExchangeSwitch("BigHuPoints", "大胡积分模式",
                "按每家实际大胡数给胡牌者额外积分，不扣分、不计鸟。四喜和提前看鸟未开不计积分。");
        }
        SetToggleVisible(earlyBirdsChoice, active);
        SetToggleVisible(bigHuPointsChoice, active);

        // 十个开关和五个参数在宽屏对齐，窄屏仍按各自的最小格宽换行。
        var switches = tipsToggle.GetComponentInParent<CreateRoomAdaptiveGrid>(true);
        var timers = roundTimer.GetComponentInParent<CreateRoomAdaptiveGrid>(true);
        if (switches) switches.MaxColumns = active ? 5 : 4;
        if (timers) timers.MaxColumns = active ? 5 : 4;
    }

    private Toggle CreateExchangeSwitch(string name, string title, string help) {
        var toggle = EnsureClonedToggle(tipsToggle, null, name, title, false);
        toggle.group = null;
        toggle.onValueChanged = new Toggle.ToggleEvent();
        var label = GetToggleLabel(toggle);
        TableText.Set(label, title);
        RoomSingleLine(label, 38, 20);
        toggle.GetComponent<CreateRoomHelpTrigger>()?.Configure(this, help);
        return toggle;
    }

    // 模式由大厅子规则统一选择，建房、显隐与说明始终读取同一个选项。
    private bool IsChangshaExchangeSix => _ruleState == "changsha"
        && GetSelectedSubRule() == ChangshaGameState.ExchangeSixSubRule;
}
