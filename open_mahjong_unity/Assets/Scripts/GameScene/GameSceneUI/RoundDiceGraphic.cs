using UnityEngine;
using UnityEngine.UI;

/// <summary>公开开牌骰点，朱红底白点与白底黑点的平面直角骰子。</summary>
[RequireComponent(typeof(CanvasRenderer))]
internal sealed class RoundDiceGraphic : MaskableGraphic {
    private static readonly Color32 Red = new Color32(185, 43, 42, 255);
    private static readonly int[][] PipSlots = {
        System.Array.Empty<int>(), new[] { 4 }, new[] { 0, 8 }, new[] { 0, 4, 8 },
        new[] { 0, 2, 6, 8 }, new[] { 0, 2, 4, 6, 8 }, new[] { 0, 2, 3, 5, 6, 8 }
    };
    private int firstFace, secondFace;

    internal void SetFaces(int first, int second) {
        if (firstFace == first && secondFace == second) return;
        firstFace = first;
        secondFace = second;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh) {
        mesh.Clear();
        if (firstFace < 1 || firstFace > 6 || secondFace < 1 || secondFace > 6) return;
        Rect rect = rectTransform.rect;
        // 26 + 4 + 26 为双骰宽度比例，两个正方形在同一条横向中线上。
        float size = Mathf.Min(rect.width * (26f / 56f), rect.height);
        if (size <= 0f) return;
        DrawDie(mesh, new Vector2(rect.xMin + size * .5f, rect.center.y), size, firstFace, Red, Color.white);
        DrawDie(mesh, new Vector2(rect.xMax - size * .5f, rect.center.y), size, secondFace, Color.white, Color.black);
    }

    private static void DrawDie(VertexHelper mesh, Vector2 center, float size, int face, Color32 body, Color32 ink) {
        float half = size * .5f;
        int start = mesh.currentVertCount;
        mesh.AddVert(center + new Vector2(-half, -half), body, Vector2.zero);
        mesh.AddVert(center + new Vector2(-half, half), body, Vector2.zero);
        mesh.AddVert(center + new Vector2(half, half), body, Vector2.zero);
        mesh.AddVert(center + new Vector2(half, -half), body, Vector2.zero);
        mesh.AddTriangle(start, start + 1, start + 2);
        mesh.AddTriangle(start, start + 2, start + 3);

        foreach (int slot in PipSlots[face]) {
            var pip = center + new Vector2(slot % 3 - 1, 1 - slot / 3) * (size * .22f);
            DrawPip(mesh, pip, size * (face == 1 ? .115f : .075f), ink);
        }
    }

    private static void DrawPip(VertexHelper mesh, Vector2 center, float radius, Color32 color) {
        const int segments = 20;
        int start = mesh.currentVertCount;
        mesh.AddVert(center, color, Vector2.zero);
        for (int i = 0; i < segments; i++) {
            float angle = i * (2f * Mathf.PI / segments);
            var offset = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            mesh.AddVert(center + offset, color, Vector2.zero);
        }
        for (int i = 0; i < segments; i++)
            mesh.AddTriangle(start, start + 1 + i, start + 1 + (i + 1) % segments);
    }
}
