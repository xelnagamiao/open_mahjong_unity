using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

// Select one face for a complete caption, including its ink outline and shadow.
public static class TableCaptionFont
{
    static TMP_FontAsset chinese, latin, kai;
    static Font kaiSource, latinSource;
    static readonly Dictionary<(Font, uint), bool> coverage = new Dictionary<(Font, uint), bool>();
    static readonly Dictionary<Font, TMP_FontAsset> supplementaryFaces = new Dictionary<Font, TMP_FontAsset>();
    static readonly HashSet<string> reported = new HashSet<string>();

    static TMP_FontAsset Dynamic(Font source, int size, params TMP_FontAsset[] fallbacks)
    {
        if (!source) return null;
        TMP_FontAsset font = null;
        try
        {
            font = TMP_FontAsset.CreateFontAsset(source, size, 12, GlyphRenderMode.SDFAA, 1024, 1024,
                AtlasPopulationMode.Dynamic, true);
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning($"[TableCaptionFont] CreateFontAsset failed for '{source.name}': {ex.Message}");
            return null;
        }
        if (!font || !font.material)
        {
            if (font) Object.Destroy(font);
            return null;
        }
        font.name = source.name;
        font.hideFlags = HideFlags.DontSave;
        font.fallbackFontAssetTable = new List<TMP_FontAsset>();
        foreach (var fallback in fallbacks)
            if (fallback && !font.fallbackFontAssetTable.Contains(fallback)) font.fallbackFontAssetTable.Add(fallback);
        return font;
    }

    // Use the source face, without querying fallback fonts.
    // Build validation uses the same decision when there is no live canvas.
    public static Font SourceFor(AppLanguage language, string caption)
    {
        if (language == AppLanguage.Japanese) return null;
        if (language != AppLanguage.SimplifiedChinese && language != AppLanguage.TraditionalChinese)
        {
            if (!latinSource) latinSource = Resources.Load<Font>("ActionButtons/LibertinusSerif-SemiBoldItalic");
            return latinSource;
        }
        var brush = PlatformTypography.TableBrushSource;
        if (brush)
        {
            bool complete = true;
            foreach (uint c in CodePoints(caption))
                if (!SourceContains(brush, c)) { complete = false; break; }
            if (complete) return brush;
        }
        if (!kaiSource) kaiSource = Resources.Load<Font>("ActionButtons/TableCaptionKai-Regular");
        return kaiSource;
    }
    public static bool SourceContains(Font source, uint code)
    {
        if (!source || code > 0x10FFFF) return false;
        var key = (source, code);
        if (!coverage.TryGetValue(key, out bool found))
        {
            if (code <= char.MaxValue) found = source.HasCharacter((char)code);
            else
            {
                if (!supplementaryFaces.TryGetValue(source, out var face))
                    supplementaryFaces[source] = face = Dynamic(source, 106);
                var glyph = face ? TMP_FontAssetUtilities.GetCharacterFromFontAsset(code, face, false,
                    FontStyles.Normal, FontWeight.Regular, out _) : null;
                found = glyph != null && glyph.glyphIndex != 0;
            }
            coverage[key] = found;
        }
        return found;
    }

    public static TMP_FontAsset For(AppLanguage language, string caption)
    {
        if (language == AppLanguage.Japanese) return PlatformTypography.JapaneseRegular;
        var source = SourceFor(language, caption);
        if (language == AppLanguage.SimplifiedChinese || language == AppLanguage.TraditionalChinese)
        {
            var regular = PlatformTypography.ChineseRegular;
            if (!source) return regular;
            if (source == PlatformTypography.TableBrushSource)
            {
                if (!chinese || !chinese.atlasTexture || !chinese.material) chinese = Dynamic(source, 106, regular);
                return chinese ? chinese : regular;
            }
            if (!kai || !kai.atlasTexture || !kai.material) kai = Dynamic(source, 106, regular);
            return kai ? kai : regular;
        }
        if (!latin || !latin.atlasTexture || !latin.material) latin = Dynamic(source, 84, PlatformTypography.ChineseRegular);
        return latin ? latin : PlatformTypography.ChineseRegular;
    }

    public static IEnumerable<uint> CodePoints(string caption)
    {
        if (caption == null) yield break;
        for (int i = 0; i < caption.Length; i++)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(caption, i);
            uint code = char.IsSurrogatePair(caption, i) ? (uint)char.ConvertToUtf32(caption, i++) : caption[i];
            if (category == UnicodeCategory.Control || category == UnicodeCategory.Format ||
                category == UnicodeCategory.SpaceSeparator || category == UnicodeCategory.LineSeparator ||
                category == UnicodeCategory.ParagraphSeparator || (code >= 0xFE00 && code <= 0xFE0F) ||
                (code >= 0xE0100 && code <= 0xE01EF)) continue;
            yield return code;
        }
    }

    // Check what a running TMP component will draw, excluding its replacement square.
    public static IEnumerable<uint> Missing(TMP_FontAsset font, string caption, bool includeFallbacks = true)
    {
        foreach (uint code in CodePoints(caption))
        {
            var glyph = font ? TMP_FontAssetUtilities.GetCharacterFromFontAsset(code, font, includeFallbacks,
                FontStyles.Normal, FontWeight.Regular, out _) : null;
            if (glyph == null || glyph.glyphIndex == 0) yield return code;
        }
    }

    public static void ReportMissing(TMP_FontAsset font, string caption, AppLanguage language)
    {
        var expected = SourceFor(language, caption);
        bool chinese = language == AppLanguage.SimplifiedChinese || language == AppLanguage.TraditionalChinese;
        if (expected && (!font || font.sourceFontFile != expected))
        {
            string message = $"字体降级 / {language} / {caption} / {expected.name} → {(font ? font.name : "无字体")}";
            if (reported.Add(message)) Debug.LogWarning("[TableCaptionFont] " + message);
        }
        // A Chinese caption is authored in one face. A glyph from a generic fallback
        // is visually a missing glyph even if it avoids drawing a replacement square.
        foreach (uint code in Missing(font, caption, !chinese))
        {
            string message = $"{language} / {caption} / U+{code:X4}";
            if (reported.Add(message)) Debug.LogWarning("[TableCaptionFont] " + message);
        }
    }
}
