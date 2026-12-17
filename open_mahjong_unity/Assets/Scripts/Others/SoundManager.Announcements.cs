using System.Collections.Generic;
using UnityEngine;

public partial class SoundManager
{
    readonly List<(string seat, string key)> announcements = new List<(string, string)>();
    readonly Dictionary<(string seat, string key), int> nativeVoiceCounts = new Dictionary<(string, string), int>();

    // 同一和牌动作可能按子规则读作“和”“荣”或“自摸”。只合并同帧同座位的两条播报渠道。
    internal static string AnnouncementGroup(string key) =>
        key == "hu" || key == "zimo" || key == "rong" || key == "dianhe" ? "hu" : key;

    internal void QueueActionAnnouncement(string seat, string key)
    {
        if (isActiveAndEnabled && !string.IsNullOrEmpty(key)) announcements.Add((seat, key));
    }
    internal AudioClip AnnouncementClip(string seat, string key, int? voiceOverride = null)
    {
        int speaker = ResolvePlayerVoiceId(seat, voiceOverride);
        if (!voiceIdToPath.TryGetValue(speaker, out var folder)) folder = voiceIdToPath[1];
        return LoadVoiceClipWithFallback(folder, key, out _);
    }
    void FinishAnnouncements()
    {
        // Rules can play their recording on either side of ShowActionDisplay.
        // Match individual submissions, including multiple calls at the same seat.
        foreach (var call in announcements)
        {
            var submission = (call.seat, AnnouncementGroup(call.key));
            if (nativeVoiceCounts.TryGetValue(submission, out int count) && count > 0)
            {
                nativeVoiceCounts[submission] = count - 1;
                continue;
            }
            if (TableCatchupMode.IsFastForwarding) continue;
            var clip = AnnouncementClip(call.seat, call.key);
            if (clip) PlaySeatVoice(call.seat, clip, ConfigManager.Instance.GetVoiceVolumeRatio(), call.key, supplemental: true);
        }
        announcements.Clear();
        nativeVoiceCounts.Clear();
    }
}
