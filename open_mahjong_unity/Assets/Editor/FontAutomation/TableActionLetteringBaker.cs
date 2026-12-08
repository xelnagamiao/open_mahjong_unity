using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

public static class TableActionLetteringBaker
{
    const string Target = "Assets/Resources/TableActionEffects/Lettering";
    [Serializable] sealed class Captions
    {
        public int language;
        public string locale;
        public string[] texts;
    }
    [Serializable] sealed class Inventory { public Captions[] pages; }

    static Inventory Collect()
    {
        var pages = new List<Captions>();
        foreach (AppLanguage language in Enum.GetValues(typeof(AppLanguage)))
        {
            var texts = new SortedSet<string>(StringComparer.Ordinal);
            // Some rules supply contextual translations even for a generic registered form.
            var contexts = new HashSet<string>(StringComparer.Ordinal) { null, "riichi" };
            if (PlatformText.HasLocaleCatalog(language))
            {
                var path = "Assets/Resources/Localization/PlatformUI." + PlatformText.LocaleCode(language) + ".json";
                var db = JObject.Parse(File.ReadAllText(path));
                foreach (var context in db["contexts"] ?? new JArray()) contexts.Add((string)context["name"]);
            }
            foreach (var action in TableActionCatalog.All)
            foreach (var form in action.Forms)
            {
                if (string.IsNullOrEmpty(form.Announcement)) continue;
                foreach (var context in contexts.Concat(new[] { form.Rule }))
                {
                    string text = TableActionLettering.Caption(action, form.Announcement, context, language);
                    if (!string.IsNullOrWhiteSpace(text) && !TableActionLettering.IsOriginal(text)) texts.Add(text);
                }
            }
            pages.Add(new Captions { language = (int)language, locale = PlatformText.LocaleCode(language), texts = texts.ToArray() });
        }
        return new Inventory { pages = pages.ToArray() };
    }

    [MenuItem("Tools/Fonts/Bake table action lettering")]
    public static void Bake()
    {
        Directory.CreateDirectory(PlatformFontAutomation.Cache);
        string inventory = Path.Combine(PlatformFontAutomation.Cache, "table-action-lettering.json");
        File.WriteAllText(inventory, JsonUtility.ToJson(Collect(), true));
        string python = Environment.GetEnvironmentVariable("SALASASA_FONT_PYTHON");
        if (string.IsNullOrWhiteSpace(python)) python = Application.platform == RuntimePlatform.WindowsEditor ? "python" : "python3";
        var start = new ProcessStartInfo(python,
            $"\"{Path.GetFullPath(PlatformFontAutomation.Root + "/table_action_lettering.py")}\" \"{inventory}\"")
        { WorkingDirectory = Path.GetFullPath("."), UseShellExecute = false, CreateNoWindow = true };
        using (var worker = Process.Start(start))
        {
            worker.WaitForExit();
            if (worker.ExitCode != 0) throw new BuildFailedException("动作题字生成失败，需要 Python、Pillow 和 fontTools。");
        }
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
    }

    public static void Validate()
    {
        foreach (var captions in Collect().pages)
        {
            var prefix = Target + "/" + captions.locale;
            var index = AssetDatabase.LoadAssetAtPath<TextAsset>(prefix + ".json");
            var atlas = AssetDatabase.LoadAssetAtPath<TextAsset>(prefix + "-atlas.bytes");
            var page = index ? JsonUtility.FromJson<TableActionLettering.Page>(index.text) : null;
            if (page?.entries == null || !atlas || page.language != captions.language)
                throw new BuildFailedException("缺少动作题字图集 " + captions.locale + "。请运行 Tools/Fonts/Bake table action lettering。");
            var entries = new HashSet<string>(page.entries.Select(e => e.text), StringComparer.Ordinal);
            var missing = captions.texts.Where(t => !entries.Contains(t)).ToArray();
            if (missing.Length != 0) throw new BuildFailedException("动作题字图集缺少 " + captions.locale + ": " + string.Join(" | ", missing)
                + "。请运行 Tools/Fonts/Bake table action lettering。");
            // The player creates two sprites with a 4-pixel gutter. Fail building if
            // the texture or individual frame cannot be decoded or has invalid bounds.
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!texture.LoadImage(atlas.bytes, true) || texture.width != page.width || texture.height != page.height ||
                    page.entries.Any(e => e.w <= 0 || e.h <= 0 || e.x < 0 || e.y < 0 || e.x + 2 * e.w + 4 > page.width || e.y + e.h > page.height))
                    throw new BuildFailedException("动作题字图集损坏 " + captions.locale);
            }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }
    }
}
