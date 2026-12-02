using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

[DisallowMultipleComponent, DefaultExecutionOrder(22000)]
public sealed class ActionButtonB01bVisual : MonoBehaviour {
    [Serializable] sealed class Frame { public string key; public int x,y,w,h; }
    [Serializable] sealed class Catalog { public Frame[] frames; }
    const string ResourceFolder = "ActionButtons/B01b/";
    const string StylePreference = "ActionButton.VisualStyle";
    static readonly string[] AtlasNames = { "wave-20-raw", "cross-raw", "seigai-raw" };
    static Catalog catalog;
    static Texture2D atlas;
    static Shader shader;
    static Dictionary<string,Sprite> sprites;
    static int atlasStyle = -1;
    static int selectedStyle = -1;
    public static int StyleIndex {
        get {
            if (selectedStyle < 0)
                selectedStyle = Mathf.Clamp(PlayerPrefs.GetInt(StylePreference, 0), 0, AtlasNames.Length - 1);
            return selectedStyle;
        }
    }

    static readonly Dictionary<(ActionButtonVisualRegistry.Group, bool),Material> materials=new();

    public static void SetStyle(int index) {
        if (index < 0 || index >= AtlasNames.Length || index == StyleIndex) return;
        if (!LoadAtlas(index)) return;
        selectedStyle = index;
        PlayerPrefs.SetInt(StylePreference, index);
        PlayerPrefs.Save();
    }

    static bool LoadAtlas(int index) {
        if (atlas && atlasStyle == index) return true;
        if (catalog == null) {
            var source = Resources.Load<TextAsset>(ResourceFolder + "index");
            if (!source) return false;
            catalog = JsonUtility.FromJson<Catalog>(source.text);
        }
        if (!shader) shader = Resources.Load<Shader>(ResourceFolder + "WaveActionInk");
        if (!shader || catalog?.frames == null) return false;
        var file = Resources.Load<TextAsset>(ResourceFolder + AtlasNames[index]);
        if (!file) return false;
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        bool loaded = ImageConversion.LoadImage(texture, file.bytes, true);
        Resources.UnloadAsset(file);
        if (!loaded) { Destroy(texture); return false; }
        var frames = new Dictionary<string,Sprite>(catalog.frames.Length, StringComparer.Ordinal);
        foreach (var f in catalog.frames) {
            var rect = new Rect(f.x, texture.height - f.y - f.h, f.w, f.h);
            frames.Add(f.key, Sprite.Create(texture, rect, Vector2.one * .5f, 100, 0, SpriteMeshType.FullRect));
        }
        if (sprites != null) foreach (var old in sprites.Values) Destroy(old);
        if (atlas) Destroy(atlas);
        sprites = frames;
        atlas = texture;
        atlasStyle = index;
        return true;
    }
    // The atlas includes the outlined lettering. Tinting it with the group color a
    // second time would also tint the light face of each stroke.
    static readonly ColorBlock ArtworkTint = new ColorBlock {
        normalColor = Color.white, highlightedColor = new Color(.94f,.96f,1f),
        pressedColor = new Color(.75f,.79f,.84f), selectedColor = Color.white,
        disabledColor = new Color(.65f,.65f,.65f,.6f), colorMultiplier = 1f, fadeDuration = .08f
    };
    Image face;
    TMP_Text captionLabel;
    public string ActionId { get; private set; }
    DecisionButtonLettering lettering;
    AppLanguage displayedLanguage;
    string lastCaption;
    int displayedStyle = -1;

    // Rule presenters can reuse a button and localization can change its displayed
    // text after binding. Use the final visible spelling to choose the artwork.
    void LateUpdate() {
        if (captionLabel && (displayedStyle != atlasStyle || captionLabel.text != lastCaption || displayedLanguage != ConfigManager.CurrentLanguage)) RefreshCaption();
    }

    void RefreshCaption() {
        displayedLanguage = ConfigManager.CurrentLanguage;
        lastCaption = captionLabel.text;
        displayedStyle = atlasStyle;
        // Presenters may replace the prefab caption before its localization binding ticks.
        string localized = PlatformTypography.HasCjk(lastCaption ?? "")
            ? PlatformText.GetContextual(lastCaption, RuleRegistry.Current?.RuleId, displayedLanguage)
            : lastCaption;
        localized = ActionEffectRegistry.LocalizeShort(lastCaption, localized, displayedLanguage);
        if (captionLabel.TryGetComponent<LocalizedPlatformLabel>(out var binding) && !string.IsNullOrEmpty(binding.Source) &&
            (binding.Source == lastCaption || PlatformText.GetContextual(binding.Source, RuleRegistry.Current?.RuleId, displayedLanguage) == lastCaption))
            localized = ActionEffectRegistry.LocalizeShort(binding.Source, localized, displayedLanguage);
        localized = DecisionButtonLettering.ShortButtonCaption(localized, displayedLanguage);
        string key = (localized ?? "").Replace("\r","").Replace("\n","");
        bool baked = sprites.TryGetValue(key, out var sprite) || LocalizedActionButtonFaces.TryGet(displayedLanguage, displayedStyle, key, out sprite);
        // Selectable clears its transient sprite override when a page is hidden.
        // The selected artwork is the permanent normal-state sprite.
        face.sprite = baked ? sprite : sprites["@blank"];
        bool custom = !baked;
        if (custom && !lettering) lettering = DecisionButtonLettering.Create(face);
        bool drawn = lettering && lettering.Show(custom ? localized : null, displayedLanguage, captionLabel.font);
        captionLabel.enabled = !baked && !drawn;
    }
    static Material MaterialFor(ActionButtonVisualRegistry.Group group, bool settingsPreview) {
        var key=(group,settingsPreview);
        if(materials.TryGetValue(key,out var old)) return old;
        var mat=new Material(shader){name="B01b / "+group};
        if (settingsPreview) mat.EnableKeyword("WAVE_PREVIEW_FILTER");
        materials[key]=mat;
        Paint(mat,group);
        return mat;
    }
    static void Paint(Material mat, ActionButtonVisualRegistry.Group group) {
        Color c=ActionButtonVisualRegistry.Color(group);
        mat.SetColor("_WaveBase",c);
        mat.SetColor("_WaveInk",Color.Lerp(new Color(.055f,.065f,.10f),c,.3f));
        mat.SetColor("_WaveLight",Color.Lerp(c,Color.white,.54f));
        mat.SetColor("_WavePaper",Color.Lerp(c,Color.white,.94f));
        mat.SetColor("_WaveShadow",new Color(.045f,.041f,.055f,1));
        mat.SetVector("_WaveShadowShape",new Vector4(2.5f,7,1.1f,.90f));
    }
    public static void RefreshColor(ActionButtonVisualRegistry.Group group) {
        if (materials.TryGetValue((group, false), out var table)) Paint(table, group);
        if (materials.TryGetValue((group, true), out var preview)) Paint(preview, group);
    }
    public static void Apply(Button button,TMP_Text label,string action,string caption, bool settingsPreview = false) {
        if(!button||!label) return;
        var image=button.targetGraphic as Image;
        if(!image) return;
        if (!LoadAtlas(StyleIndex)) return;
        var manifest=RuleRegistry.Current;
        string source=string.IsNullOrEmpty(action)?null:StandardActionCaptions.Resolve(manifest,action);
        if(string.IsNullOrEmpty(source))source=caption;
        var registered=TableActionCatalog.Resolve(action,manifest?.RuleId,source);
        if (registered?.Button == null) TableActionCatalog.ReportMissing("按钮", manifest?.RuleId, action);
        var group=ActionButtonVisualRegistry.ForButton(registered).group;
        if (!button.TryGetComponent<ActionButtonB01bVisual>(out var view))
            view = button.gameObject.AddComponent<ActionButtonB01bVisual>();
        view.ActionId=registered?.Id;
        view.face = image;
        view.captionLabel = label;
        image.overrideSprite = null;
        view.RefreshCaption();
        image.type=Image.Type.Simple;image.preserveAspect=true;
        image.color=Color.white;image.material=MaterialFor(group, settingsPreview);image.SetMaterialDirty();
        button.colors = ArtworkTint;
    }
    public static void Apply(Button button,string caption) {
        Apply(button,button ? button.GetComponentInChildren<TMP_Text>(true) : null,null,caption);
    }
}







