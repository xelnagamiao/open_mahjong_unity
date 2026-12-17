using System;
using UnityEngine;
using UnityEngine.UI;

public partial class CreatePanel {
    // Keep the chosen sidebar preset selected when its options are customized.
    private int selectedRiichiPresetIndex;

    private static int DefaultSanmaPresetIndex =>
        Array.FindIndex(RiichiRoomRules.Presets, preset => preset.Id == "sanma_majsoul");

    public void ApplyRiichiPreset(int index) {
        if (_ruleState != "riichi" || index < 0 || index >= RiichiRoomRules.Presets.Length) return;
        var state = GetDetailedConfigState("riichi");
        if (state == null) return;
        ApplyDetailedConfigPreset(state, index);
        ApplyRiichiCommonPreset(index);
        state.PendingRoomPreset = -1;
    }

    private void ApplyRiichiCommonPreset(int index) {
        selectedRiichiPresetIndex = index;
        var scrollPosition = RoomContent.anchoredPosition;
        var values = RiichiRoomRules.Presets[index].Room;
        SubRuleDropdown.SetValueWithoutNotify(Array.FindIndex(RiichiLobby.SubRules, sub => sub.Key == RiichiRoomRules.Presets[index].SubRule));
        SelectGameTime((int)values["game_round"]);
        RiichiStartingScoreInput.text = values["starting_score"].ToString();
        RedDoraToggle.SetIsOnWithoutNotify((bool)values["red_dora"]);
        KuikaeToggle.SetIsOnWithoutNotify(!(bool)values["allow_kuikae"]);
        XiruToggle.SetIsOnWithoutNotify((bool)values["open_xiru"]);
        TobiToggle.SetIsOnWithoutNotify((bool)values["open_tobi"]);
        CuoHeheToggle.SetIsOnWithoutNotify((bool)values["open_cuohe"]);
        InputHepaiLimitToggle.SetIsOnWithoutNotify(false);
        HepaiLimitInput.text = values["hepai_limit"].ToString();
        HepaiWayDropdown.SetValueWithoutNotify(Array.IndexOf(new[] { "multi_ron", "three_ron_abort", "head_bump" }, (string)values["hepai_way"]));
        RefreshVisibility(); RefreshRoomPresentation(true); RefreshSubRuleDescription();
        Canvas.ForceUpdateCanvases();
        RoomContent.GetComponentInParent<ScrollRect>(true).StopMovement();
        RoomContent.anchoredPosition = scrollPosition;
    }

    private void RefreshRiichiStartingScoreRange() {
        bool aotenjou = GetSelectedRiichiSubRule() == "riichi/aotenjou";
        RiichiStartingScoreInput.characterLimit = aotenjou ? 9 : 7;
        string range = aotenjou ? "1000–500000000" : "1000–1000000";
        string help = $"起始点数：输入 {range} 的整数，并且必须是 100 的倍数";
        RiichiStartingScoreInput.GetComponent<CreateRoomHelpTrigger>()?.Configure(this, help);
        RiichiStartingScoreInput.transform.parent.GetComponent<CreateRoomHelpTrigger>()?.Configure(this, help);
        foreach (var label in RiichiStartingScorePanel.GetComponentsInChildren<TMPro.TMP_Text>(true)) {
            var localized = label.GetComponent<LocalizedPlatformLabel>();
            if ((localized ? localized.Source : label.text)?.StartsWith("1000–", StringComparison.Ordinal) != true) continue;
            string hint = $"{range} 点，100 的倍数\n四家使用相同起始点数";
            if (localized) localized.SetSource(hint);
            else label.text = hint;
        }
    }

    private bool RiichiPresetMatches(int index) {
        var state = GetDetailedConfigState("riichi");
        if (state == null || GetSelectedRiichiSubRule() != RiichiRoomRules.Presets[index].SubRule) return false;
        if (!DetailedConfigPresetMatches(state, state.Definition.Presets[index])) return false;
        var values = RiichiRoomRules.Presets[index].Room;
        return GetSelectedGameTime() == (int)values["game_round"]
            && RiichiStartingScoreInput.text == values["starting_score"].ToString()
            && RedDoraToggle.isOn == (bool)values["red_dora"] && KuikaeToggle.isOn != (bool)values["allow_kuikae"]
            && XiruToggle.isOn == (bool)values["open_xiru"] && TobiToggle.isOn == (bool)values["open_tobi"]
            && CuoHeheToggle.isOn == (bool)values["open_cuohe"] && !InputHepaiLimitToggle.isOn
            && HepaiWayDropdown.value == Array.IndexOf(new[] { "multi_ron", "three_ron_abort", "head_bump" }, (string)values["hepai_way"]);
    }

}
