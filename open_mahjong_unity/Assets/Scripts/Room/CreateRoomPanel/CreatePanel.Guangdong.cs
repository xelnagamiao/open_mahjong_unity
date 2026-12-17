using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;

public partial class CreatePanel {
    [SerializeField] private UnityEngine.UI.Toggle GuangdongMinimumScoreToggle;
    [SerializeField] private UnityEngine.UI.Toggle TuidaoPingjiZimoNoChowToggle;
    private TMP_Dropdown guangdongHorseCount, guangdongDiscardMultiplier;
    private Toggle guangdongChickenDiscard, guangdongChow;
    private Toggle guangdongDisableDiscardWin, tuidaoDisableReady;

    private Toggle AddGuangdongSwitch(string id, string label, string help) {
        var toggle = EnsureClonedToggle(tipsToggle, null, id, label, false);
        toggle.group = null;
        toggle.onValueChanged = new Toggle.ToggleEvent();
        var text = toggle.GetComponentInChildren<TMP_Text>(true);
        text.fontWeight = FontWeight.Regular;
        text.enableAutoSizing = true;
        text.fontSizeMin = 25;
        text.fontSizeMax = 38;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        var trigger = toggle.GetComponent<CreateRoomHelpTrigger>() ?? toggle.gameObject.AddComponent<CreateRoomHelpTrigger>();
        trigger.Configure(this, help);
        return toggle;
    }

    private void InitializeGuangdongSwitches() {
        guangdongDisableDiscardWin = AddGuangdongSwitch("GuangdongDisableDiscardWin", "禁止点炮和牌",
            "开启后不能和他家的弃牌，包括海底炮。自摸和抢杠和仍按原规则处理。");
        tuidaoDisableReady = AddGuangdongSwitch("TuidaoDisableReady", "禁止报听",
            "开启后不能宣告报听或天听，仍可正常听牌及和牌。");
        guangdongDisableDiscardWin.onValueChanged.AddListener(_ => RefreshChickenDiscard());
    }

    private void RefreshChickenDiscard() {
        if (!guangdongChickenDiscard || !guangdongChickenDiscard.gameObject.activeSelf) return;
        guangdongChickenDiscard.interactable = !guangdongDisableDiscardWin.isOn;
        if (guangdongDisableDiscardWin.isOn) guangdongChickenDiscard.isOn = false;
    }

    private void RefreshGuangdongControls() {
        if (GuangdongMinimumScoreToggle) GuangdongMinimumScoreToggle.gameObject.SetActive(_ruleState=="guangdong" && GetSelectedSubRule()==GuangdongMilRules.SubRule);
        if (TuidaoPingjiZimoNoChowToggle) TuidaoPingjiZimoNoChowToggle.gameObject.SetActive(_ruleState=="guangdong" && GetSelectedSubRule()==TuidaoRuleBootstrap.SubRule);
        bool standard = _ruleState == "guangdong" && GetSelectedSubRule() == GuangdongStandardHints.SubRule;
        bool tuidao = _ruleState == "guangdong" && GetSelectedSubRule() == TuidaoRuleBootstrap.SubRule;
        if (guangdongDisableDiscardWin) guangdongDisableDiscardWin.gameObject.SetActive(standard || tuidao);
        if (tuidaoDisableReady) tuidaoDisableReady.gameObject.SetActive(tuidao);
        if (standard && !guangdongHorseCount) {
            guangdongHorseCount = AddGuangdongOption("GuangdongHorses", "买马张数", "0 张", "1 张", "2 张");
            guangdongDiscardMultiplier = AddGuangdongOption("GuangdongDiscardMultiplier", "点炮倍率", "×1", "×2");
            guangdongChickenDiscard = EnsureClonedToggle(tipsToggle, null, "GuangdongChickenDiscard", "鸡和可点炮", false);
            guangdongChow = EnsureClonedToggle(tipsToggle, null, "GuangdongChow", "允许吃牌", true);
            foreach (var toggle in new[] { guangdongChickenDiscard, guangdongChow }) {
                toggle.group = null;
                toggle.onValueChanged = new Toggle.ToggleEvent();
                toggle.GetComponentInChildren<TMP_Text>(true).fontWeight = FontWeight.Regular;
            }
        }
        if (guangdongHorseCount) guangdongHorseCount.transform.parent.gameObject.SetActive(standard);
        if (guangdongDiscardMultiplier) guangdongDiscardMultiplier.transform.parent.gameObject.SetActive(standard);
        if (guangdongChickenDiscard) {
            guangdongChickenDiscard.gameObject.SetActive(standard);
            RefreshChickenDiscard();
        }
        if (guangdongChow) guangdongChow.gameObject.SetActive(standard);
        if (TacticalCallToggle && _ruleState == "guangdong") TacticalCallToggle.gameObject.SetActive(!standard);
    }

    private TMP_Dropdown AddGuangdongOption(string objectName, string label, params string[] options) {
        var panel = Instantiate(HepaiWayPanel, HepaiWayPanel.transform.parent);
        panel.name = objectName;
        foreach (var text in panel.GetComponentsInChildren<TMP_Text>(true)) {
            text.fontWeight = FontWeight.Regular;
            if (!text.GetComponentInParent<TMP_Dropdown>(true)) text.text = label;
        }
        var dropdown = panel.GetComponentInChildren<TMP_Dropdown>(true);
        dropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
        dropdown.ClearOptions();
        dropdown.AddOptions(new List<string>(options));
        dropdown.SetValueWithoutNotify(0);
        return dropdown;
    }
#if UNITY_EDITOR
    public void BakeGuangdongRoomControls() {
        GuangdongMinimumScoreToggle=EnsureClonedToggle(tipsToggle,GuangdongMinimumScoreToggle,"GuangdongMinimumScore","至少4分起和",true);
        GuangdongMinimumScoreToggle.group=null; GuangdongMinimumScoreToggle.onValueChanged=new UnityEngine.UI.Toggle.ToggleEvent();
        GuangdongMinimumScoreToggle.transform.SetAsLastSibling(); GuangdongMinimumScoreToggle.gameObject.SetActive(false);
        TuidaoPingjiZimoNoChowToggle=EnsureClonedToggle(tipsToggle,TuidaoPingjiZimoNoChowToggle,"TuidaoPingjiZimoNoChow","平鸡自摸禁吃",false);
        TuidaoPingjiZimoNoChowToggle.group=null; TuidaoPingjiZimoNoChowToggle.onValueChanged=new UnityEngine.UI.Toggle.ToggleEvent();
        var pingjiLabel=TuidaoPingjiZimoNoChowToggle.GetComponentInChildren<TMPro.TMP_Text>(true);
        pingjiLabel.enableAutoSizing=true; pingjiLabel.fontSizeMin=28; pingjiLabel.fontSizeMax=38;
        pingjiLabel.textWrappingMode=TMPro.TextWrappingModes.NoWrap;
        TuidaoPingjiZimoNoChowToggle.transform.SetAsLastSibling(); TuidaoPingjiZimoNoChowToggle.gameObject.SetActive(false);
        UnityEditor.EditorUtility.SetDirty(this);
    }
#endif
}
