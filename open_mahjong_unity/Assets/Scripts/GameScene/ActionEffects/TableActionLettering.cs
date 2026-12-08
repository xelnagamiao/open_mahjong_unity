using System;
using System.Collections.Generic;
using UnityEngine;

// Localized action lettering is authored offline. Only the active language's
// texture is decoded; the two sprite layers share it and can be tinted separately.
public static class TableActionLettering
{
    public const string Folder = "TableActionEffects/Lettering/";
    [Serializable] public sealed class Entry
    {
        public string text, font;
        public int x, y, w, h;
        public float centerX, centerY;
    }
    [Serializable] public sealed class Page
    {
        public int language;
        public int width, height;
        public Entry[] entries;
    }
    public const float PixelsPerUnit = 2f;
    static readonly Dictionary<string, (Sprite edge, Sprite face, Entry entry)> sprites = new();
    static Texture2D texture;
    static int loadedLanguage = -1;

    public static bool IsOriginal(string text) => text == "吃" || text == "碰" || text == "杠";

    public static string Caption(TableActionCatalog.Action action, string source, string rule, AppLanguage language)
    {
        string text = ActionEffectRegistry.Localized(action, source, rule, language);
        return language == AppLanguage.English ? DecisionButtonLettering.WrapEnglish(text) : text;
    }

    public static string Key(AppLanguage language) => Folder + PlatformText.LocaleCode(language);

    public static bool TryGet(AppLanguage language, string text, out Sprite edge, out Sprite face, out Vector2 size, out Vector2 center)
    {
        if (loadedLanguage != (int)language || !texture) Load(language);
        if (loadedLanguage == (int)language && texture && sprites.TryGetValue(text, out var frame) && frame.face && frame.edge)
        {
            edge = frame.edge;
            face = frame.face;
            size = new Vector2(frame.entry.w, frame.entry.h) / PixelsPerUnit;
            center = new Vector2(frame.entry.centerX, frame.entry.centerY);
            return true;
        }
        edge = face = null;
        size = center = Vector2.zero;
        return false;
    }

    static void Load(AppLanguage language)
    {
        string key = Key(language);
        var index = Resources.Load<TextAsset>(key);
        var data = Resources.Load<TextAsset>(key + "-atlas");
        if (!index || !data)
        {
            if (index) Resources.UnloadAsset(index);
            if (data) Resources.UnloadAsset(data);
            return;
        }
        var page = JsonUtility.FromJson<Page>(index.text);
        Resources.UnloadAsset(index);
        var next = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        bool decoded = next.LoadImage(data.bytes, true);
        Resources.UnloadAsset(data);
        if (!decoded || page == null || page.entries == null || next.width != page.width || next.height != page.height)
        {
            UnityEngine.Object.Destroy(next);
            return;
        }
        foreach (var old in sprites.Values)
        {
            UnityEngine.Object.Destroy(old.edge);
            UnityEngine.Object.Destroy(old.face);
        }
        sprites.Clear();
        if (texture) UnityEngine.Object.Destroy(texture);
        texture = next;
        loadedLanguage = (int)language;
        foreach (var frame in page.entries)
        {
            var rect = new Rect(frame.x, next.height - frame.y - frame.h, frame.w, frame.h);
            var edgeRect = new Rect(frame.x + frame.w + 4, rect.y, frame.w, frame.h);
            var face = Sprite.Create(next, rect, Vector2.one * .5f, 100, 0, SpriteMeshType.FullRect);
            var edge = Sprite.Create(next, edgeRect, Vector2.one * .5f, 100, 0, SpriteMeshType.FullRect);
            sprites.Add(frame.text, (edge, face, frame));
        }
    }
}
