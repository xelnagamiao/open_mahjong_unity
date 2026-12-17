#if UNITY_EDITOR
using System.Linq;
using Salasasa.Home;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Author the shared bottom control root. Dora hints are controlled by the room.</summary>
public static class TileSurfaceBaker {
    [MenuItem("Tools/Mahjong/Bake tile surface controls")]
    public static void Bake() {
        var settings = Resources.FindObjectsOfTypeAll<SettingsStyleCollection>()
            .Single(s => s.gameObject.scene.path == "Assets/Scenes/MainScene.unity");
        if (EditorApplication.isPlaying || settings.gameObject.scene.isDirty)
            throw new System.InvalidOperationException("Save MainScene and stop Play Mode before baking.");
        var canvas = Resources.FindObjectsOfTypeAll<GameCanvas>().Single(c => c.gameObject.scene == settings.gameObject.scene);
        var controls = (RectTransform)canvas.transform.Find("GamePanel/GameSceneUI/SelfControl");
        var hand = (RectTransform)controls.Find("HandCardsContainer");
        float desiredY = 16f - hand.anchoredPosition.y;
        float delta = desiredY - controls.anchoredPosition.y;
        controls.anchoredPosition = new Vector2(controls.anchoredPosition.x, desiredY);
        // Hongque's persistent supplement button is a sibling of SelfControl.
        var extra = canvas.transform.Find("GamePanel/GameSceneUI/ExtraActionButton") as RectTransform;
        if (extra) extra.anchoredPosition += Vector2.up * delta;
        EditorSceneManager.MarkSceneDirty(settings.gameObject.scene);
        EditorSceneManager.SaveScene(settings.gameObject.scene);
        AssetDatabase.SaveAssets();
    }
}
#endif
