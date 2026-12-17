using System.Collections.Generic;

internal static class SichuanLobby {
    public const string SbrExchange = "sichuan/xuezhan_exchange";
    public const string DoublesSubRule = "sichuan/doubles";
    public const string XueliuDoublesSubRule = "sichuan/xueliu_doubles";
    public const string DoublesDuplicateSubRule = "sichuan/doubles_duplicate";
    public const string XueliuDuplicateSubRule = "sichuan/xueliu_doubles_duplicate";
    public static readonly int[] SecondWaitSeconds = { 3, 5, 8, 10, 15, 20 };
    public const string DuplicateCreationMessage = "八人房间，左闭室、右开室；选择座位后可添加机器人，满八席后由房主开始。训练牌山直接使用随机种子；其他牌山使用密钥，副数跟随已有密钥。";
    public static bool IsDuplicate(string subRule) => subRule == DoublesDuplicateSubRule || subRule == XueliuDuplicateSubRule;
    public static bool IsXueliuDoubles(string subRule) => subRule == XueliuDoublesSubRule || subRule == XueliuDuplicateSubRule;
    public static bool IsTeamMode(string subRule) => IsDoubles(subRule) || IsXueliuDoubles(subRule);
    public static bool IsExchange(string subRule) => subRule == "sichuan/xueliu_exchange" || IsXueliuDoubles(subRule);
    public static bool IsDoubles(string subRule) => subRule == DoublesSubRule || subRule == DoublesDuplicateSubRule;
    public static bool IsXueliu(string subRule) => subRule == "sichuan/xueliu" || IsExchange(subRule);
    public static readonly RuleLobbySubRule[] SubRules =
        new RuleLobbySubRule[] {
            new RuleLobbySubRule("sichuan/standard", "四川麻将(血战到底)", "四川麻将（血战到底）是流行于四川地区的四人麻将玩法，使用万、条、筒共 108 张序数牌，不吃牌，开局须定缺一门。一家和牌后退出本副，其余玩家继续对局直至三家和牌或牌墙摸完，流局时对未听牌者查叫、对未清缺者查花猪。"),
            new RuleLobbySubRule(SbrExchange, "血战到底·换三张", "使用万、饼、条共108张牌。四家先换三张同花色牌，再定缺。和牌者退出本副，三家和牌或牌墙摸完时结算。平和1分，自摸加一番，五番封顶32分。"),
            new RuleLobbySubRule(
                "sichuan/xueliu",
                "血流成河·弃三张",
                "四川麻将（血流成河），开局弃三张，使用十张手牌进行对局。"),
            new RuleLobbySubRule(
                "sichuan/xueliu_exchange",
                "血流成河·换三张",
                "四川麻将（血流成河·换三张），开局选择三张同花色牌，四家按随机方向交换。保留十三张手牌，换牌后定缺并优先打出定缺花色；可多次和牌，支持七对、金钩钓与根，杠分即时结算。"),
            new RuleLobbySubRule(DoublesSubRule, "血战双打·2V2", "四川麻将（血战到底·双打）四位玩家分为两人一队，队友之间分别作为对家入座。不定缺、无顺和，和牌时缺一门；同队两人均和牌则结束本副，这种情况下不查叫和花猪。对局结束后按两队总分比对副分，计算IMP（盘分），同分则各计0.5盘分"),
            new RuleLobbySubRule(XueliuDoublesSubRule, "血流双打·2V2", "四川麻将（血流成河·双打）四位玩家分为两人一队，队友之间分别作为对家入座。按先后顺序和队友换三张，后换的玩家能知道先换的玩家给出的花色；定缺后可控猪，胡牌仍须清缺。和牌的时候只收对面的分数，暗杠共收4分；胡后对手点炮必胡、队友可过。牌墙摸完查叫，花猪每名对手至少32分；队分相同加副。"),
            new RuleLobbySubRule(DoublesDuplicateSubRule, "血战双打复式", "血战到底双打复式是四川麻将 2V2 双打的复式赛制。八名玩家分坐开、闭两室，使用同一副牌山同步对局，通过两室同牌对比降低牌运影响。"),
            new RuleLobbySubRule(XueliuDuplicateSubRule, "血流双打复式", "血流成河双打复式是四川麻将血流 2V2 双打的复式赛制。八名玩家分坐开、闭两室，使用同一副牌山同步对局，通过两室同牌对比降低牌运影响。"),
        };

    public static Dictionary<string, object> Defaults() {
        return new Dictionary<string, object> {
            { CreateRoomKeys.ClaimProtection, true },
            { CreateRoomKeys.GameRound, 4 },
            { CreateRoomKeys.RoundTimer, 3 },
            { CreateRoomKeys.StepTimer, 1 },
            { CreateRoomKeys.Tips, true },
            { CreateRoomKeys.CountTips, false },
            { CreateRoomKeys.SubRule, 0 },
            { CreateRoomKeys.PointerTips, true },
            { CreateRoomKeys.ShowMoqieHint, false },
            { CreateRoomKeys.HideMoqie, false },
            { CreateRoomKeys.Password, false },
            { CreateRoomKeys.RandomSeed, false },
            { CreateRoomKeys.TouristLimit, false },
            { CreateRoomKeys.AllowSpectator, true },
            { CreateRoomKeys.TacticalCall, true },
            { CreateRoomKeys.RealTime, false },
            { CreateRoomKeys.TacticalGraceSeconds, 5 },
            { CreateRoomKeys.BloodBattle, true },
            { CreateRoomKeys.HepaiLimit, 0 },
        };
    }
}
