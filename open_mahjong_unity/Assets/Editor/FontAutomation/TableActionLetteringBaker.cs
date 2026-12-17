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
        public string[] texts, buttons;
    }
    [Serializable] sealed class Inventory { public Captions[] pages; }

    static Inventory Collect()
    {
        var pages = new List<Captions>();
        foreach (AppLanguage language in Enum.GetValues(typeof(AppLanguage)))
        {
            var buttons = new SortedSet<string>(StringComparer.Ordinal);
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
                foreach (var context in contexts.Concat(new[] { form.Rule }))
                {
                    if (!string.IsNullOrEmpty(form.Button))
                    {
                        string caption = DecisionButtonLettering.Caption(form.Button, context, language);
                        if (string.IsNullOrWhiteSpace(caption)) throw new BuildFailedException($"按钮缺字 {action.Id} / {context} / {language}");
                        buttons.Add(caption);
                    }
                    if (string.IsNullOrEmpty(form.Announcement)) continue;
                    string text = TableActionLettering.Caption(action, form.Announcement, context, language);
                    if (!string.IsNullOrWhiteSpace(text) && !TableActionLettering.IsOriginal(text)) texts.Add(text);
                }
            }
            pages.Add(new Captions { language = (int)language, locale = PlatformText.LocaleCode(language), texts = texts.ToArray(), buttons = buttons.ToArray() });
        }
        return new Inventory { pages = pages.ToArray() };
    }

    [MenuItem("Tools/Fonts/Bake table buttons and actions")]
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
            if (worker.ExitCode != 0) throw new BuildFailedException("按钮及动作生成失败，请检查 Python、Pillow、fontTools、numpy、resvg-py 及控制台日志。");
        }
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        Validate();
    }

    [MenuItem("Tools/Fonts/Validate table buttons and actions")]
    public static void Validate()
    {
        var inventory = Collect();
        ValidateButtons(inventory);
        foreach (var captions in inventory.pages)
        {
            var prefix = Target + "/" + captions.locale;
            var index = AssetDatabase.LoadAssetAtPath<TextAsset>(prefix + ".json");
            var atlas = AssetDatabase.LoadAssetAtPath<TextAsset>(prefix + "-atlas.bytes");
            var page = index ? JsonUtility.FromJson<TableActionLettering.Page>(index.text) : null;
            if (page?.entries == null || !atlas || page.language != captions.language)
                throw new BuildFailedException("缺少动作题字图集 " + captions.locale + "。请运行 Tools/Fonts/Bake table buttons and actions。");
            var entries = new HashSet<string>(page.entries.Select(e => e.text), StringComparer.Ordinal);
            var missing = captions.texts.Where(t => !entries.Contains(t)).ToArray();
            if (missing.Length != 0) throw new BuildFailedException("动作题字图集缺少 " + captions.locale + ": " + string.Join(" | ", missing)
                + "。请运行 Tools/Fonts/Bake table buttons and actions。");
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

    static void ValidateButtons(Inventory inventory)
    {
        const string root = "Assets/Resources/ActionButtons/B01b/";
        var frames = (JArray)JObject.Parse(File.ReadAllText(root + "index.json"))["frames"];
        var common = new HashSet<string>(frames.Select(f => (string)f["key"]), StringComparer.Ordinal);
        if (!common.Contains("@blank") || common.Count != frames.Count) throw new BuildFailedException("按钮底图缺失或索引重复");
        foreach (var style in new[] { "wave-20", "cross", "seigai" })
            CheckSheet(root + style + "-raw.bytes", frames.Max(f => (int)f["x"] + 240), frames.Max(f => (int)f["y"] + 132));
        var pages = (JArray)JObject.Parse(File.ReadAllText(root + "Lettering/index.json"))["pages"];
        foreach (var item in inventory.pages)
        {
            string locale = item.locale switch { "zh-CN" => "zh", "zh-TW" => "tw", _ => item.locale };
            if (item.language >= pages.Count || (string)pages[item.language]["locale"] != locale)
                throw new BuildFailedException("按钮语言页缺失或顺序错误 " + item.locale);
            var labels = pages[item.language]["captions"].Values<string>().ToArray();
            var missing = item.buttons.Except(common).Except(labels).ToArray();
            if (missing.Length > 0 || labels.Distinct().Count() != labels.Length)
                throw new BuildFailedException($"按钮缺失或重复 {item.locale} {string.Join(" | ", missing)}，请运行 Tools/Fonts/Bake table buttons and actions");
            if (labels.Length == 0) continue;
            foreach (var style in new[] { "wave", "cross", "seigai" })
                CheckSheet(root + "Lettering/" + locale + "-" + style + ".bytes", Math.Min(8, labels.Length) * 240, ((labels.Length + 7) / 8) * 132);
        }
    }

    static void CheckSheet(string path, int width, int height)
    {
        var file = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        try
        {
            if (!file || !texture.LoadImage(file.bytes, true) || texture.width != width || texture.height != height)
                throw new BuildFailedException("按钮图集缺失或尺寸错误 " + path);
        }
        finally { UnityEngine.Object.DestroyImmediate(texture); }
    }
}
