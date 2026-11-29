using System;
using System.Linq;
using System.Reflection;
using TMPro;
using Newtonsoft.Json;
using UnityEngine;

// 在隔离场景传入真实建房计时行，检查克隆控件、切换、恢复默认和请求配置。
public static class ChangshaFirstExchangeWaitValidation {
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    public static int Verify(CreatePanel panel) {
        int checks = 0;
        void Check(bool condition, string message) {
            if (!condition) throw new Exception("ChangshaFirstWait: " + message);
            checks++;
        }
        var refresh = typeof(CreatePanel).GetMethod("RefreshExchangeSixSelectionTime", Private);
        var subRule = (TMP_Dropdown)typeof(CreatePanel).GetField("SubRuleDropdown", Private).GetValue(panel);
        typeof(CreatePanel).GetField("_ruleState", Private).SetValue(panel, "changsha");
        subRule.SetValueWithoutNotify(1);
        refresh.Invoke(panel, null);
        var timer = (TMP_Dropdown)typeof(CreatePanel).GetField("firstExchangeWaitTime", Private).GetValue(panel);
        var row = (GameObject)typeof(CreatePanel).GetField("firstExchangeWaitTimePanel", Private).GetValue(panel);
        Check(row.activeSelf, "exchange-six exposes the first-window setting");
        Check(timer.options.Select(option => option.text).SequenceEqual(new[] {"0秒(直接换牌)", "1秒", "2秒"}), "only zero through two are selectable");
        Check(timer.value == 2, "default is two seconds");
        Check(row.GetComponentsInChildren<TMP_Text>().Any(label => label.text == "首轮不换等待"), "the setting has a visible label");
        for (int seconds = 0; seconds <= 2; seconds++) {
            timer.SetValueWithoutNotify(seconds);
            refresh.Invoke(panel, null);
            Check(timer.value == seconds, "refresh preserves the selected duration");
            var input = new RoomCreationInput {Rule = "changsha", RoomName = "计时验收", GameRound = 1,
                SubRule = ChangshaGameState.ExchangeSixSubRule, FirstExchangeWaitSeconds = timer.value};
            var request = ChangshaRoomBuilder.Build(input);
            Check(request.IsValid && ((Changsha_Create_RoomConfig)request.Configuration).FirstExchangeWaitSeconds == seconds,
                "builder preserves zero without replacing it with the default");
            var json = JsonConvert.SerializeObject(new CreateChangshaRoomRequest {
                first_exchange_wait_seconds = ((Changsha_Create_RoomConfig)request.Configuration).FirstExchangeWaitSeconds});
            Check(json.Contains("\"first_exchange_wait_seconds\":" + seconds), "wire serialization preserves the chosen integer");
        }
        timer.SetValueWithoutNotify(0);
        subRule.SetValueWithoutNotify(0);
        refresh.Invoke(panel, null);
        Check(!row.activeSelf, "classic Changsha hides the exchange-only control");
        subRule.SetValueWithoutNotify(1);
        refresh.Invoke(panel, null);
        Check(row.activeSelf && timer.value == 0, "returning to exchange-six preserves zero");
        typeof(CreatePanel).GetMethod("ResetExchangeSixTimes", Private).Invoke(panel, null);
        Check(timer.value == 2, "restore defaults resets the first window to two");
        foreach (int seconds in new[] {-1, 3}) {
            var config = new Changsha_Create_RoomConfig {RoomName = "计时验收", GameRound = 1,
                SubRule = ChangshaGameState.ExchangeSixSubRule, FirstExchangeWaitSeconds = seconds};
            Check(!config.Validate(out _, false, false), "out-of-range requests are rejected before sending");
        }
        return checks;
    }
}
