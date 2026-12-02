using UnityEngine;

internal static class NanchangRoomBuilder {
    public static RoomCreationRequest Build(RoomCreationInput input) {
        var limitError = input.ValidateHepaiLimit();
        if (limitError != null) return limitError;
        bool standard = input.SubRule == NanchangGameState.StandardSubRule;
        var config = new Qingque_Create_RoomConfig {
            Rule = NanchangGameState.RuleId, SubRule = standard ? NanchangGameState.StandardSubRule : NanchangGameState.SubRule,
            RoomName = input.RoomName, GameRound = standard ? 4 : input.GameRound,
            Password = input.PasswordEnabled ? input.Password : "",
            RandomSeed = input.RandomSeedEnabled ? input.RandomSeed : "",
            RoundTimer = input.RoundTimer, StepTimer = input.StepTimer,
            Tips = input.Tips, CountTips = input.CountTips, PointerTips = input.PointerTips,
            TouristLimit = input.TouristLimit, AllowSpectator = input.AllowSpectator,
            ClaimProtection = false, TacticalCall = input.TacticalCall, EventId = input.EventId,
        };
        if (!config.Validate(out string error, input.PasswordEnabled, input.RandomSeedEnabled)) {
            return RoomCreationRequest.Invalid(error);
        }
        return RoomCreationRequest.Valid(config, network => network.Create_Nanchang_Room(config));
    }
}
