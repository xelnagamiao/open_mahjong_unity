using System.Collections.Generic;

internal static class FreeLobby {
    public static readonly RuleLobbySubRule[] SubRules =
        new RuleLobbySubRule[] {
            new RuleLobbySubRule(
                "free/standard",
                "自由模式",
                "自由模式提供一张供 1 至 4 人使用的空牌桌，不设固定规则、回合顺序与计分校验。在座玩家可自行约定玩法，自由摸切、摆牌、创建或收回副露及调整分数，适用于自定义玩法试玩、摆谱演示或教学。"),
        };

    public static Dictionary<string, object> Defaults() {
        return new Dictionary<string, object> {
            { CreateRoomKeys.PointerTips, true },
            { CreateRoomKeys.Password, false },
            { CreateRoomKeys.RandomSeed, false },
            { CreateRoomKeys.WallWan, true },
            { CreateRoomKeys.WallTong, true },
            { CreateRoomKeys.WallSuo, true },
            { CreateRoomKeys.WallWinds, true },
            { CreateRoomKeys.WallDragons, true },
            { CreateRoomKeys.WallFlowers, true },
        };
    }
}
