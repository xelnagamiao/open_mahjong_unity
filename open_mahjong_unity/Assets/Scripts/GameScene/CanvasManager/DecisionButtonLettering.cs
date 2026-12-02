using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class DecisionButtonLettering : MonoBehaviour {
    static readonly Dictionary<TMP_FontAsset, Material> inks = new Dictionary<TMP_FontAsset, Material>();
    TextMeshProUGUI label, edge;

    public static DecisionButtonLettering Create(Image face) {
        var cell = new GameObject("Button lettering", typeof(RectTransform), typeof(AspectRatioFitter));
        cell.layer = face.gameObject.layer;
        var rect = (RectTransform)cell.transform;
        rect.SetParent(face.rectTransform, false);
        rect.pivot = face.rectTransform.pivot;
        var fit = cell.GetComponent<AspectRatioFitter>();
        fit.aspectRatio = 240f / 132f;
        fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        var result = cell.AddComponent<DecisionButtonLettering>();
        var go = new GameObject("Glyphs", typeof(RectTransform), typeof(TextMeshProUGUI));
        go.layer = cell.layer;
        var text = result.label = go.GetComponent<TextMeshProUGUI>();
        var box = text.rectTransform;
        box.SetParent(rect, false);
        // Pigment face covers x=8..232, y=9..97 in the bottom-up 240x132 atlas cell.
        box.anchorMin = new Vector2(16f/240, 16f/132);
        box.anchorMax = new Vector2(224f/240, 90f/132);
        box.offsetMin = box.offsetMax = Vector2.zero;
        text.alignment = TextAlignmentOptions.MidlineGeoAligned;
        text.raycastTarget = false;
        text.richText = false;
        text.fontWeight = FontWeight.Regular;
        text.enableAutoSizing = true;
        text.fontSizeMin = 6;
        text.fontSizeMax = 80;
        text.color = new Color32(255, 252, 243, 255);
        text.textWrappingMode = TextWrappingModes.Normal;
        result.edge = Instantiate(text, rect, false);
        result.edge.name = "Ink";
        result.edge.transform.SetAsFirstSibling();
        result.edge.color = new Color32(47, 32, 38, 255);
        return result;
    }

    public bool Show(string caption, AppLanguage language, TMP_FontAsset fallback) {
        if (string.IsNullOrWhiteSpace(caption)) { gameObject.SetActive(false); return false; }
        caption = ShortButtonCaption(caption, language);
        var font = TableCaptionFont.For(language, caption);
        if (!font) font = fallback;
        if (!font) { gameObject.SetActive(false); return false; }
        if (!inks.TryGetValue(font, out var ink) || !ink) {
            ink = new Material(font.material);
            ink.SetColor("_OutlineColor", new Color32(39, 27, 34, 255));
            ink.DisableKeyword("OUTLINE_ON");
            ink.SetFloat("_OutlineWidth", 0f);
            ink.SetFloat("_FaceDilate", .19f);
            ink.EnableKeyword("UNDERLAY_ON");
            ink.SetColor("_UnderlayColor", new Color32(34, 23, 30, 250));
            ink.SetFloat("_UnderlayOffsetY", -.58f);
            inks.Add(font, ink);
        }
        gameObject.SetActive(true);
        label.font = font;
        label.fontSharedMaterial = font.material;
        edge.font = font;
        edge.fontSharedMaterial = ink;
        bool english = language == AppLanguage.English;
        if (english) caption = WrapEnglish(caption);
        TableCaptionFont.ReportMissing(font, caption, language);
        SetCaptionLayout(label, english);
        SetCaptionLayout(edge, english);
        edge.rectTransform.anchoredPosition = new Vector2(0, -1.25f);
        label.text = edge.text = caption;
        return true;
    }

    static void SetCaptionLayout(TMP_Text text, bool english) {
        var box = text.rectTransform;
        box.anchorMin = new Vector2((english ? 37f : 16f) / 240, (english ? 14f : 16f) / 132);
        box.anchorMax = new Vector2((english ? 203f : 224f) / 240, (english ? 125f : 90f) / 132);
        text.lineSpacing = english ? -18f : 0f;
    }

    public static string WrapEnglish(string caption) {
        if (caption.Contains("\n")) return caption;
        int split = -1;
        for (int i = 1; i < caption.Length - 1; i++) {
            if (caption[i] == ' ' && (split < 0 || Mathf.Abs(2 * i - caption.Length) < Mathf.Abs(2 * split - caption.Length)))
                split = i;
        }
        return split < 0 ? caption : caption.Substring(0, split) + "\n" + caption.Substring(split + 1);
    }

    public static string ShortButtonCaption(string caption, AppLanguage language) {
        // The full rule name remains available in rule descriptions and the source label.
        if (caption != PlatformText.Get("九种九牌", language)) return caption;
        switch (language) {
            case AppLanguage.English: return "Abortive draw";
            case AppLanguage.French: return "Manche nulle";
            case AppLanguage.German: return "Runde abbrechen";
            case AppLanguage.Spanish: return "Anular ronda";
            case AppLanguage.Russian: return "Объявить ничью";
            default: return caption;
        }
    }
}
