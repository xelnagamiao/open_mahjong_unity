using UnityEngine;

internal static class NanchangRoomBuilder {
    public static RoomCreationRequest Build(RoomCreationInput input) {
        var limitError = input.ValidateHepaiLimit();
        if (limitError != null) return limitError;
        bool standard = input.SubRule == NanchangGameState.StandardSubRule;
        bool newRule = input.SubRule == NanchangGameState.NewSubRule;
        bool fixedFourRounds = standard;
        var detailedConfig = new System.Collections.Generic.Dictionary<string, object> {
            ["rule_version"] = newRule ? NanchangGameState.NewVersion
                : standard ? NanchangGameState.StandardVersion : NanchangGameState.RuleVersion
        };
        if (!newRule) {
            foreach (string key in new[] { "upper_lower_jing", "buried_mine", "same_song" })
                if (input.DetailedConfig.TryGetValue(key, out object enabled) && enabled is bool value && value)
                    detailedConfig[key] = true;
        }
        var config = new Qingque_Create_RoomConfig {
            Rule = NanchangGameState.RuleId, SubRule = standard || newRule ? input.SubRule : NanchangGameState.SubRule,
            RoomName = input.RoomName, GameRound = fixedFourRounds ? 4 : input.GameRound,
            Password = input.PasswordEnabled ? input.Password : "",
            RandomSeed = input.RandomSeedEnabled ? input.RandomSeed : "",
            RoundTimer = input.RoundTimer, StepTimer = input.StepTimer,
            Tips = input.Tips, CountTips = input.CountTips, PointerTips = input.PointerTips,
            TouristLimit = input.TouristLimit, AllowSpectator = input.AllowSpectator,
            ClaimProtection = false, TacticalCall = input.TacticalCall, EventId = input.EventId,
            NanchangDetailedConfig = detailedConfig,
        };
        if (!config.Validate(out string error, input.PasswordEnabled, input.RandomSeedEnabled)) {
            return RoomCreationRequest.Invalid(error);
        }
        return RoomCreationRequest.Valid(config, network => network.Create_Nanchang_Room(config));
    }
}
