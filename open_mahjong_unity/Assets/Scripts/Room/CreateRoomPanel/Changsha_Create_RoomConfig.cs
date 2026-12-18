using UnityEngine;

public class Changsha_Create_RoomConfig {
    public bool PointerTips { get; set; } = true;
    public bool ClaimProtection { get; set; } = true;
    public string RoomName { get; set; }
    public int GameRound { get; set; }
    public string Password { get; set; }
    public string Rule { get; set; }
    public string SubRule { get; set; }
    public int RoundTimer { get; set; }
    public int StepTimer { get; set; }
    public int ExchangeSelectionSeconds { get; set; } = 30;
    public int FirstExchangeWaitSeconds { get; set; } = 2;
    public int? ExchangeRoundCount { get; set; }
    public bool EarlyBirdsEnabled { get; set; }
    public bool BigHuPointsEnabled { get; set; }
    public bool Tips { get; set; }
    public bool CountTips { get; set; }
    public string RandomSeed { get; set; }
    public bool TouristLimit { get; set; }
    public bool AllowSpectator { get; set; }
    public bool TacticalCall { get; set; }
    public int OpenKongReplacementCount { get; set; } = 2;
    public bool InitialHuSiXi { get; set; } = true;
    public bool InitialHuBanBanHu { get; set; } = true;
    public bool InitialHuQueYiSe { get; set; } = true;
    public bool InitialHuLiuLiuShun { get; set; } = true;
    public bool InitialHuSanTong { get; set; } = true;
    public int BirdCount { get; set; } = 2;
    public bool DealerBird { get; set; } = true;
    public bool BaseScoreNoDealer { get; set; }
    public int SmallHuScore { get; set; } = 2;
    public int BigHuScore { get; set; } = 8;
    public bool SmallHuSelfDrawOnly { get; set; }
    public string ScoreCapType { get; set; } = "none";
    public int ScoreCapValue { get; set; }
    public string EventId { get; set; }

    public bool Validate(out string error, bool passwordToggle, bool setRandomSeedToggle) {
        if (SubRule == "changsha/exchange_six") {
            if (FirstExchangeWaitSeconds < 0 || FirstExchangeWaitSeconds > 2) {
                error = "首轮不换等待时间必须在0到2秒之间";
                return false;
            }
            if (ExchangeSelectionSeconds < 10 || ExchangeSelectionSeconds > 60) {
                error = "选六张时间必须在10到60秒之间";
                return false;
            }
            if (ExchangeRoundCount.HasValue) {
                if (ExchangeRoundCount.Value < 1 || ExchangeRoundCount.Value > 99) {
                    error = "换六张局数必须在1到99之间";
                    return false;
                }
                GameRound = ExchangeRoundCount.Value == 4 ? 1 : ExchangeRoundCount.Value == 8 ? 2 : 4;
            }
            // 固定子规则忽略隐藏的普通设置，控件原值保留供切回经典双鸟时恢复。
            TacticalCall = true;
            OpenKongReplacementCount = 4;
            BirdCount = 2;
            DealerBird = false;
            BaseScoreNoDealer = true;
            SmallHuScore = 2;
            BigHuScore = 8;
            SmallHuSelfDrawOnly = false;
            ScoreCapType = "none";
            ScoreCapValue = 0;
            InitialHuSiXi = true;
            InitialHuBanBanHu = InitialHuQueYiSe = InitialHuLiuLiuShun = InitialHuSanTong = false;
        }
        else {
            ExchangeRoundCount = null;
        }
        if (string.IsNullOrEmpty(RoomName)) {
            error = "房间名不能为空";
            return false;
        }
        if (setRandomSeedToggle) {
            if (string.IsNullOrEmpty(RandomSeed)) {
                error = "随机种子不能为空";
                return false;
            }
            if (!MasterSeedInputValidator.TryNormalizeHex(RandomSeed, out _, out string seedError)) {
                error = seedError;
                return false;
            }
        }
        if (GameRound != 1 && GameRound != 2 && GameRound != 4) {
            error = "长沙麻将对局数量必须是4/8/16";
            return false;
        }
        if (OpenKongReplacementCount != 2 && OpenKongReplacementCount != 4) {
            error = "开杠张数必须是2或4";
            return false;
        }
        if (BirdCount != 0 && BirdCount != 1 && BirdCount != 2 && BirdCount != 4) {
            error = "扎鸟张数必须是0/1/2/4";
            return false;
        }
        if (SmallHuScore < 1 || SmallHuScore > 999) {
            error = "小胡分数必须在1到999之间";
            return false;
        }
        if (BigHuScore < 1 || BigHuScore > 999) {
            error = "大胡分数必须在1到999之间";
            return false;
        }
        if (ScoreCapType != "none" && ScoreCapType != "big_hu" && ScoreCapType != "score") {
            error = "封顶类型无效";
            return false;
        }
        if (ScoreCapType != "none" && (ScoreCapValue < 1 || ScoreCapValue > 1000000)) {
            error = "封顶数值必须在1到1000000之间";
            return false;
        }
        if (RoundTimer < 0) {
            error = "局时不能为负数";
            return false;
        }
        if (StepTimer < 0) {
            error = "步时不能为负数";
            return false;
        }
        if (passwordToggle && string.IsNullOrEmpty(Password)) {
            error = "密码不能为空";
            return false;
        }
        error = null;
        return true;
    }

    /// <summary>常用分值按1/2/4个大胡的最高含鸟付款生成；经典庄闲最大单大胡底分为7。</summary>
    public static int[] ScoreCapPresets(string type, bool noDealer, int bigHuScore, int birdCount) {
        if (type == "big_hu") return new[] { 2, 3, 4 };
        int maximumSingleHu = (noDealer ? System.Math.Max(bigHuScore, 1) : 7) * (1 << birdCount);
        return new[] { maximumSingleHu, maximumSingleHu * 2, maximumSingleHu * 4 };
    }
}
