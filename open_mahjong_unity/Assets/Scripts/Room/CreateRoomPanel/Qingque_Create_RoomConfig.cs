using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 青雀13 房间配置（类似 GB_Create_RoomConfig，但不包含错和选项）。
/// </summary>
public class Qingque_Create_RoomConfig {
    public bool PointerTips { get; set; } = true;
    public bool ClaimProtection { get; set; } = true;
    public string RoomName { get; set; }
    public int GameRound { get; set; }
    public bool UnlimitedRounds { get; set; }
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
    public bool TacticalCall { get; set; }
    public string HepaiWay { get; set; } // head_bump / multi_ron（虹雀使用）
    public string EventId { get; set; }
    public Dictionary<string, object> NanchangDetailedConfig { get; set; }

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
        if (RoundTimer < 0) {
            error = "局时不能为负数";
            return false;
        }
        if (StepTimer < 0) {
            error = "步时不能为负数";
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
