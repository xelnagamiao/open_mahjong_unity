using UnityEngine;

/// <summary>
/// 只在补放历史消息时抑制旧的声音和飞牌。逐家队列在入队时复制此标志。
/// </summary>
public static class TableCatchupMode {
    public static bool IsFastForwarding { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() {
        IsFastForwarding = false;
    }

    public static void SetFastForwarding(bool active) {
        IsFastForwarding = active;
    }
}
