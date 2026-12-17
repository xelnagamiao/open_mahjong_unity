using UnityEngine;

internal static class TuidaoRoomBuilder {
    public static RoomCreationRequest Build(RoomCreationInput input) {
        var config = new Qingque_Create_RoomConfig {
            TacticalCall = input.TacticalCall,
            ClaimProtection = input.Defaults.ContainsKey(CreateRoomKeys.ClaimProtection) && input.ClaimProtection,
            RoomName = input.RoomName,
            GameRound = input.GameRound,
            Password = input.PasswordEnabled ? input.Password : "",
            RandomSeed = input.RandomSeedEnabled ? input.RandomSeed : "",
            Rule = "guangdong",
            SubRule = input.SubRule,
            RoundTimer = input.RoundTimer,
            StepTimer = input.StepTimer,
            Tips = input.Tips,
            CountTips = input.CountTips,
            PointerTips = input.PointerTips,
            TouristLimit = input.TouristLimit,
            AllowSpectator = input.AllowSpectator,
            EventId = input.EventId,
        };

        if (!config.Validate(out string error, input.PasswordEnabled, input.RandomSeedEnabled)) {
            return RoomCreationRequest.Invalid($"创建房间失败: {error}");
        }
        var detail = input.SubRule == GuangdongStandardHints.SubRule
            ? GuangdongStandardHints.Detail(input.GuangdongHorseCount, input.GuangdongDiscardMultiplier,
                input.GuangdongChickenDiscard, input.GuangdongChow, input.GuangdongDisableDiscardWin)
            : input.SubRule == TuidaoRuleBootstrap.SubRule
                ? TuidaoRuleBootstrap.Detail(input.TuidaoPingjiZimoNoChow, input.GuangdongDisableDiscardWin, input.TuidaoDisableReady)
                : GuangdongMilRules.Detail(input.GuangdongMinimumScore, input.SubRule == GuangdongMilRules.Doubles);
        return RoomCreationRequest.Valid(config, network => network.Create_Guangdong_Room(config, detail));
    }
}
