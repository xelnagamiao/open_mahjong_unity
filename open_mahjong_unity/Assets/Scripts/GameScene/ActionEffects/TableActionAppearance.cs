using System;
using System.Collections.Generic;
using UnityEngine;
using Group = ActionButtonVisualRegistry.Group;

public static class TableActionAppearance
{
    public static readonly string[] Seats = { "self", "right", "top", "left" };
    static readonly Vector2[] seatOffsets = {
        new Vector2(.01458332f, -.001234561f), new Vector2(-.06041664f, .06543207f),
        new Vector2(-.04444444f, .01604939f), new Vector2(.07638891f, .12469137f)
    };
    static readonly Color32 defaultGround = new Color32(32, 35, 44, 255);
    const string GroundKey = "TableActions.Ground";
    const string OldKey = "TableActions.Appearance.v1";
    [Serializable] sealed class OldPalette { public int source; public string[] grounds, colors; }
    static readonly Dictionary<Group, Color32> inks = new Dictionary<Group, Color32>();
    static Color32? ground;
    static Sprite[] artwork;
    public static event Action ColorsChanged;

    public static Color32 Ground { get { EnsureColors(); return ground.Value; } }
    static string InkKey(Group group) => "TableActions.Ink." + group;

    static void EnsureColors()
    {
        if (ground.HasValue) return;
        string stored = PlayerPrefs.GetString(GroundKey, "");
        if (PlayerPrefs.HasKey(OldKey))
        {
            // A formerly shared color has an unambiguous equivalent in the new palette.
            try
            {
                var legacy = JsonUtility.FromJson<OldPalette>(PlayerPrefs.GetString(OldKey));
                string[] values = legacy?.grounds;
                if (stored.Length == 0 && values != null && values.Length > 0 &&
                    Array.TrueForAll(values, s => string.Equals(s, values[0], StringComparison.OrdinalIgnoreCase)) &&
                    ColorUtility.TryParseHtmlString(values[0], out _))
                {
                    stored = values[0];
                    PlayerPrefs.SetString(GroundKey, stored);
                }
                if (legacy?.source == 2 && legacy.colors != null)
                {
                    // The studio stored the ink palette in this order before the
                    // player switched to named group preferences.
                    var order = new[] { Group.Chi, Group.Peng, Group.Gang, Group.Ready, Group.Win,
                        Group.Tsumo, Group.Flower, Group.Other, Group.Cancel };
                    for (int i = 0; i < Math.Min(order.Length, legacy.colors.Length); i++)
                        if (!PlayerPrefs.HasKey(InkKey(order[i])) && ColorUtility.TryParseHtmlString(legacy.colors[i], out var ink))
                            PlayerPrefs.SetString(InkKey(order[i]), "#" + ColorUtility.ToHtmlStringRGB(ink));
                }
            }
            catch (ArgumentException) { /* A discarded preset may be incomplete. */ }
            PlayerPrefs.DeleteKey(OldKey);
            PlayerPrefs.Save();
        }
        ground = ColorUtility.TryParseHtmlString(stored, out var color) ? (Color32)color : defaultGround;
        foreach (Group group in Enum.GetValues(typeof(Group)))
            if (ColorUtility.TryParseHtmlString(PlayerPrefs.GetString(InkKey(group), ""), out var ink))
                inks[group] = ink;
    }

    public static void SetGround(Color color)
    {
        Color32 opaque = color;
        opaque.a = 255;
        if (opaque.Equals(Ground)) return;
        ground = opaque;
        PlayerPrefs.SetString(GroundKey, "#" + ColorUtility.ToHtmlStringRGB(opaque));
        PlayerPrefs.Save();
        ColorsChanged?.Invoke();
    }

    public static void SetInk(Group group, Color color)
    {
        Color32 opaque = color;
        opaque.a = 255;
        if (opaque.Equals(Ink(group))) return;
        inks[group] = opaque;
        PlayerPrefs.SetString(InkKey(group), "#" + ColorUtility.ToHtmlStringRGB(opaque));
        PlayerPrefs.Save();
        ColorsChanged?.Invoke();
    }

    public static void Reset()
    {
        PlayerPrefs.DeleteKey(OldKey);
        PlayerPrefs.DeleteKey(GroundKey);
        foreach (Group group in Enum.GetValues(typeof(Group))) PlayerPrefs.DeleteKey(InkKey(group));
        PlayerPrefs.Save();
        inks.Clear();
        ground = defaultGround;
        ColorsChanged?.Invoke();
    }

    public static Vector2 SeatOffset(int seat) => seatOffsets[seat];

    public static Group GroupFor(TableActionCatalog.Action action)
    {
        // The four approved announcement groups that differ from their decision buttons.
        switch (action.Id)
        {
            case "buzhang": return Group.Gang;
            case "hun_gang":
            case "qiangjin": return Group.Win;
            case "nc_jingdiao": return Group.Ready;
            default: return action.DefaultGroup;
        }
    }

    public static Color32 Ink(Group group)
    {
        EnsureColors();
        if (inks.TryGetValue(group, out var ink)) return ink;
        switch (group)
        {
            case Group.Chi: return new Color32(164,233,181,255);
            case Group.Peng: return new Color32(153,232,238,255);
            case Group.Gang: return new Color32(188,182,249,255);
            case Group.Flower: return new Color32(174,218,186,255);
            case Group.Ready: return new Color32(255,200,107,255);
            case Group.Win:
            case Group.Tsumo: return new Color32(245,163,156,255);
            default: return new Color32(211,201,228,255);
        }
    }

    public static void Draw(TableActionEffectView view, TableActionCatalog.Action action, string caption, string rule)
    {
        if (artwork == null || artwork.Length < 7 || !artwork[0])
        {
            var sheet = Resources.Load<Texture2D>("TableActionEffects/Announcements");
            if (!sheet) throw new InvalidOperationException("Missing Resources/TableActionEffects/Announcements");
            int w = sheet.width / 4, h = sheet.height / 2;
            artwork = new Sprite[7];
            for (int i = 0; i < artwork.Length; i++)
                artwork[i] = Sprite.Create(sheet, new Rect(i % 4 * w, sheet.height - (i / 4 + 1) * h, w, h),
                    Vector2.one * .5f, 100, 0, SpriteMeshType.FullRect);
        }
        var language = ConfigManager.CurrentLanguage;
        string text = TableActionLettering.Caption(action, caption, rule, language);
        int glyph = text == "吃" ? 0 : text == "碰" ? 1 : text == "杠" ? 2 : -1;
        var ink = Ink(GroupFor(action));
        if (glyph >= 0)
            view.Bind(artwork[0], artwork[1 + glyph], artwork[4 + glyph], text, language, ink, Ground);
        else if (TableActionLettering.TryGet(language, text, out var edge, out var face, out var size, out var center))
            view.Bind(artwork[0], edge, face, text, language, ink, Ground, size, center);
        else
        {
            Debug.LogWarning($"[TableActionLettering] Missing baked lettering: {action.Id} / {rule} / {language} / {text}");
            view.Bind(artwork[0], null, null, text, language, ink, Ground);
        }
    }
}
