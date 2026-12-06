using UnityEngine;
using Group = ActionButtonVisualRegistry.Group;

public static class TableCallMotion
{
    public const float Duration = 1.35f;
    public static bool Slides(Group group) => group != Group.Win && group != Group.Tsumo && group != Group.Cancel;

    public static void Sample(float time, int seat, bool slide, out Vector2 offset, out float opacity, out float light)
    {
        float arrived = Mathf.SmoothStep(0, 1, Mathf.Clamp01(time / .12f));
        float leaving = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(1.02f, Duration, time));
        float side = seat == 0 || seat == 3 ? -15f : 15f;
        offset = slide ? new Vector2(side * (1 - arrived), 0) : Vector2.zero;
        opacity = arrived * (1 - leaving);
        light = 1 - .21f * leaving;
    }
}
