using System;
using System.Collections.Generic;
using UnityEngine;

internal static class LocalizedActionButtonFaces
{
    [Serializable] sealed class Page { public string locale; public string[] captions; }
    [Serializable] sealed class Catalog { public Page[] pages; }
    const string Folder = "ActionButtons/B01b/Lettering/";
    static readonly string[] Styles = { "wave", "cross", "seigai" };
    static readonly Dictionary<string, Sprite> faces = new Dictionary<string, Sprite>(StringComparer.Ordinal);
    static Catalog catalog;
    static int currentStyle = -1, currentLanguage = -1;
    static Texture2D texture;

    internal static bool TryGet(AppLanguage language, int style, string caption, out Sprite sprite)
    {
        if ((int)language != currentLanguage || style != currentStyle) Load((int)language, style);
        return faces.TryGetValue(caption, out sprite);
    }
    static void Load(int language, int style)
    {
        foreach (var sprite in faces.Values) UnityEngine.Object.Destroy(sprite);
        faces.Clear();
        if (texture) UnityEngine.Object.Destroy(texture);
        texture = null;
        currentLanguage = language; currentStyle = style;
        if (catalog == null)
        {
            var index = Resources.Load<TextAsset>(Folder + "index");
            if (!index) return;
            catalog = JsonUtility.FromJson<Catalog>(index.text);
            Resources.UnloadAsset(index);
        }
        if ((uint)language >= catalog.pages.Length || (uint)style >= Styles.Length) return;
        var page = catalog.pages[language];
        int cols = Mathf.Min(8, page.captions.Length);
        if (cols == 0) return;
        var file = Resources.Load<TextAsset>(Folder + page.locale + "-" + Styles[style]);
        if (!file) return;
        texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        bool decoded = texture.LoadImage(file.bytes, true);
        Resources.UnloadAsset(file);
        if (!decoded) { UnityEngine.Object.Destroy(texture); texture = null; return; }
        for (int i = 0; i < page.captions.Length; i++)
        {
            var rect = new Rect(i % cols * 240, texture.height - (i / cols + 1) * 132, 240, 132);
            faces.Add(page.captions[i], Sprite.Create(texture, rect, Vector2.one * .5f, 100, 0, SpriteMeshType.FullRect));
        }
    }
}
