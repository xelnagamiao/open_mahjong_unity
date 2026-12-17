using System.Collections.Generic;
using UnityEngine;

public partial class SoundManager : MonoBehaviour {
    public static SoundManager Instance { get; private set; }

    [Header("音效配置")]
    [SerializeField] private AudioSource audioSource; // 环境音效播放器

    // 音色ID到文件路径的映射字典
    private Dictionary<int, string> voiceIdToPath = new Dictionary<int, string> {
        { 1, "ttsmaker_204_xiaoxiao" },
        { 2, "ttsmaker_1513_qiuqiu" }
    };

    private void Awake() {
        if (Instance != null && Instance != this) {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        // 如果没有AudioSource，自动添加一个
        if (audioSource == null) {
            audioSource = gameObject.AddComponent<AudioSource>();
        }
        EnsureSeatVoiceSources();
    }

    public void PlayActionButtonAppearSound() {
        long request = BeginAudioDiagnostic("action-button");
        AudioClip soundToPlay = LoadDiagnosticClip("Sound/Effects/mixkit-modern-technology-select-3124", request);
        if (soundToPlay == null) {
            Debug.LogWarning("未找到操作按钮显示音效: Sound/Effects/mixkit-modern-technology-select-3124");
            return;
        }
        float volume = ConfigManager.Instance.GetSoundEffectVolumeRatio();
        DiagnosticPlay(request, audioSource, soundToPlay, true, volume);
    }

    /// <summary>对局倒计时剩余 3/2/1 秒时的提示音效。</summary>
    public void PlayCountdownTickSound() {
        long request = BeginAudioDiagnostic("countdown");
        AudioClip soundToPlay = LoadDiagnosticClip("Sound/Effects/Timer02-0.1s", request);
        if (soundToPlay == null) {
            Debug.LogWarning("未找到倒计时音效: Sound/Effects/Timer02-0.1s");
            return;
        }
        float volume = ConfigManager.Instance.GetSoundEffectVolumeRatio();
        DiagnosticPlay(request, audioSource, soundToPlay, true, volume);
    }

    // 播放操作音效的方法
    public void PlayActionSound(string playerPosition, string actionType, int? voiceIdOverride = null) {
        long request = BeginAudioDiagnostic(actionType, playerPosition);
        // Draw/discard and other unvoiced actions have no voice mapping; they are not missing clips.
        // Resolve the rule hook first so custom rules can still provide a voice for any action.
        string voiceKey = ResolveActionVoiceKey(actionType);
        if (voiceKey == null) { TraceAudio(request, "skip", "unvoiced-action"); return; }

        // 根据玩家位置获取对应玩家的音色ID
        int voiceId = ResolvePlayerVoiceId(playerPosition, voiceIdOverride);

        string voicePath = voiceIdToPath.ContainsKey(voiceId) ? voiceIdToPath[voiceId] : voiceIdToPath[1];
        string audioTarget;

        audioTarget = $"Sound/{voicePath}/{voiceKey}";
        AudioClip soundToPlay = LoadVoiceClipWithFallback(voicePath, voiceKey, out string loadedTarget);

        if (soundToPlay != null) {
            float volume = ConfigManager.Instance.GetVoiceVolumeRatio();
            PlaySeatVoice(playerPosition, soundToPlay, volume, voiceKey, request);
            Debug.Log($"播放音效: {actionType}, 音色: {voicePath}, 资源: {loadedTarget}, 音量: {volume}");
        } else {
            Debug.LogWarning($"未找到音效文件: {audioTarget}");
        }
    }

    private static string ResolveActionVoiceKey(string actionType) {
        return VoiceKeyForRule(actionType, GameRecordManager.ResolveActionRuleManifest());
    }

    internal static string VoiceKeyForRule(string actionType, RuleManifest manifest) {
        string ruleVoice = manifest?.ActionVoice?.Invoke(actionType);
        if (ruleVoice != null) {
            return ruleVoice;
        }
        if (actionType == "hu_self" || actionType == "hu_flower") {
            return "zimo";
        }
        if (actionType == "hu" || actionType == "hu_first" || actionType == "hu_second" || actionType == "hu_third") {
            return "hu";
        }
        if (actionType == "buhua") {
            return "buhua";
        }
        if (actionType == "chi_left" || actionType == "chi_mid" || actionType == "chi_right") {
            return "chi";
        }
        if (actionType == "angang" || actionType == "gang" || actionType == "jiagang") {
            return "gang";
        }
        if (actionType == "peng") {
            return "peng";
        }
        if (actionType == "ghost_discard") {
            return "dagui";
        }
        return null;
    }

    private AudioClip LoadVoiceClipWithFallback(string voicePath, string voiceKey, out string loadedTarget) {
        foreach (string key in GetVoiceFallbackKeys(voiceKey)) {
            string target = $"Sound/{voicePath}/{key}";
            AudioClip clip = LoadDiagnosticClip(target, audioRequestSequence);
            if (clip != null) {
                loadedTarget = target;
                return clip;
            }
        }
        foreach (string key in GetVoiceFallbackKeys(voiceKey)) {
            string target = $"Sound/{voiceIdToPath[1]}/{key}";
            AudioClip clip = LoadDiagnosticClip(target, audioRequestSequence);
            if (clip != null) {
                loadedTarget = target;
                return clip;
            }
        }
        loadedTarget = null;
        return null;
    }

    private static string[] GetVoiceFallbackKeys(string voiceKey) {
        if (voiceKey == "rong") return new[] { "rong", "dianhe", "hu" };
        if (voiceKey == "zimo") return new[] { "zimo", "hu" };
        if (voiceKey == "angang") return new[] { "angang", "gang" };
        if (voiceKey == "jiagang") return new[] { "jiagang", "gang" };
        return new[] { voiceKey };
    }

    /// <summary>
    /// 播放立直宣告语音；按指定方位玩家的音色挑选 riichi 资源，加载失败时回退默认音色。
    /// </summary>
    public void PlayRiichiVoice(string playerPosition, int? voiceIdOverride = null) {
        long request = BeginAudioDiagnostic("riichi", playerPosition);
        int voiceId = ResolvePlayerVoiceId(playerPosition, voiceIdOverride);
        string voicePath = voiceIdToPath.ContainsKey(voiceId) ? voiceIdToPath[voiceId] : voiceIdToPath[1];
        AudioClip clip = LoadDiagnosticClip($"Sound/{voicePath}/riichi", request);
        if (clip == null) clip = LoadDiagnosticClip($"Sound/{voiceIdToPath[1]}/riichi", request);
        if (clip == null) {
            Debug.LogWarning("未找到立直音效资源 Sound/<voice>/riichi");
            return;
        }
        float volume = ConfigManager.Instance.GetVoiceVolumeRatio();
        PlaySeatVoice(playerPosition, clip, volume, "riichi", request);
    }

    public void PlayGameStartSound() {
        long request = BeginAudioDiagnostic("game-start");
        if (ConfigManager.Instance != null && !ConfigManager.Instance.MatchSuccessSoundEnabled) {
            TraceAudio(request, "skip", "match-success-disabled");
            return;
        }
        AudioClip soundToPlay = LoadDiagnosticClip("Sound/Physics/gamestart", request);
        if (soundToPlay == null) {
            Debug.LogWarning("未找到匹配成功音效: Sound/Physics/gamestart");
            return;
        }
        float volume = ConfigManager.Instance.GetSoundEffectVolumeRatio();
        DiagnosticPlay(request, audioSource, soundToPlay, true, volume * 0.4f);
    }

    public void PlayPhysicsSound(string actionType){
        long request = BeginAudioDiagnostic("physics/" + actionType);
        string fileName;
        if (actionType == "cut") {
            // 旧调用保留桌心兜底；正常出牌在原播放时机传入即将落牌的槽位。
            TraceAudio(request, "delegate", "discard-impact");
            PlayDiscardImpact(null);
            return;
        } else if (actionType == "Gong_hu") {
            if (ConfigManager.Instance != null && !ConfigManager.Instance.GongHuSoundEnabled) {
                TraceAudio(request, "skip", "gong-disabled");
                return;
            }
            fileName = "Gong_hu";
        } else {
            TraceAudio(request, "skip", "unmapped-physics");
            return;
        }
        AudioClip soundToPlay = LoadDiagnosticClip("Sound/Physics/" + fileName, request);
        if (soundToPlay == null) {
            Debug.LogWarning($"未找到物理音效文件: {actionType}");
            return;
        }
        float volume = ConfigManager.Instance.GetSoundEffectVolumeRatio();
        DiagnosticPlay(request, audioSource, soundToPlay, true, volume);
        Debug.Log($"播放物理音效: {actionType}, 音量: {volume}");
    }
}
