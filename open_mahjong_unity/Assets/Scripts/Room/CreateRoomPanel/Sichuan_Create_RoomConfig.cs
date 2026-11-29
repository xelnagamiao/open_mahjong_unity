using UnityEngine;

/// <summary>
/// 四川麻将房间配置：默认 0 番起和，可自定义起和番、战术鸣牌与血战到底。
/// </summary>
public class Sichuan_Create_RoomConfig {
    public bool PointerTips { get; set; } = true;
    public bool ShowMoqieHint { get; set; }
    public bool HideMoqie { get; set; }
    public bool ClaimProtection { get; set; } = true;
    public string RoomName { get; set; }
    public int GameRound { get; set; }
    public string Password { get; set; }
    public string Rule { get; set; }
    public string SubRule { get; set; }
    public int RoundTimer { get; set; }
    public int StepTimer { get; set; }
    public bool Tips { get; set; }
    public bool CountTips { get; set; }
    public string RandomSeed { get; set; }
    public bool TouristLimit { get; set; }
    public bool AllowSpectator { get; set; }
    public bool TacticalCall { get; set; } = true;
    public bool BloodBattle { get; set; }
    public int HepaiLimit { get; set; }
    public string EventId { get; set; }
    public string DuplicateKey { get; set; }
    public string WallSource { get; set; }
    public int DuplicateRoundCount { get; set; }
    public bool ReuseTrainingRoom { get; set; }
    public bool DuplicateSyncMode { get; set; }
    public bool RealTime { get; set; }
    public int TacticalGraceSeconds { get; set; } = 5;

    public bool Validate(out string error, bool passwordToggle, bool setRandomSeedToggle) {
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
        if (GameRound < 1 || GameRound > 4) {
            error = "游戏圈数必须在1-4之间";
            return false;
        }
        if (SichuanLobby.IsDuplicate(SubRule) && System.Array.IndexOf(new[] { 1, 4, 8, 12, 16 }, DuplicateRoundCount) < 0) {
            error = "复式副数必须为1、4、8、12或16";
            return false;
        }
        if (RoundTimer < 0) {
            error = "局时不能为负数";
            return false;
        }
        if (SichuanLobby.IsDuplicate(SubRule) && System.Array.IndexOf(SichuanLobby.SecondWaitSeconds, TacticalGraceSeconds) < 0) {
            error = "第二等待时间必须为3、5、8、10、15或20秒";
            return false;
        }
        if (!SichuanLobby.IsDuplicate(SubRule) && RealTime) {
            error = "真实时间仅支持川麻复式";
            return false;
        }
        if (SubRule != SichuanLobby.DoublesDuplicateSubRule && HideMoqie) {
            error = "不区分手摸切仅支持川麻血战复式";
            return false;
        }
        if (StepTimer < 0) {
            error = "步时不能为负数";
            return false;
        }
        if (HepaiLimit < 0 || HepaiLimit > 64) {
            error = "起和番限制必须在0-64之间";
            return false;
        }
        if (passwordToggle) {
            if (string.IsNullOrEmpty(Password)) {
                error = "密码不能为空";
                return false;
            }
        }
        error = null;
        return true;
    }
}
