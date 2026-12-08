using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Original T02 countdown slots, shared by the table clock and its settings preview.</summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class CountdownDigits : MaskableGraphic {
    [Serializable] sealed class Frame {
        public int x,y,w,h;
        public float ox,oy,adv;
    }
    [Serializable] sealed class Profile {
        public string id;
        public int baseSize;
        public Frame[] frames, inkFrames;
    }
    [Serializable] sealed class Catalog {
        public int atlasResolution;
        public float[] layoutAdvances;
        public Profile[] profiles;
    }

    static Catalog metrics;
    static Catalog Metrics => metrics ?? (metrics = JsonUtility.FromJson<Catalog>(Resources.Load<TextAsset>("Countdown/metrics").text));
    static Material coverage;
    Profile profile;
    Texture2D atlas;
    int reserve, step, reserveMax, stepMax;
    bool showZero;
    float unit, left, top;
    public override Texture mainTexture => atlas ? atlas : base.mainTexture;

    public static CountdownDigits Create(RectTransform parent) {
        var go = new GameObject("CountdownDigits",typeof(RectTransform),typeof(CountdownDigits));
        go.layer = parent.gameObject.layer;
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent,false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return go.GetComponent<CountdownDigits>();
    }

    protected override void Awake() {
        base.Awake();
        raycastTarget = false;
        if (!coverage) coverage = new Material(Resources.Load<Shader>("Countdown/PixelCoverage"));
        material = coverage;
    }

    protected override void OnEnable() {
        base.OnEnable();
        CountdownAppearance.Changed += RefreshStyle;
        RefreshStyle();
    }

    protected override void OnDisable() {
        CountdownAppearance.Changed -= RefreshStyle;
        base.OnDisable();
    }

    void RefreshStyle() {
        var next = Metrics.profiles[CountdownAppearance.FontIndex];
        if (profile != next) {
            profile = next;
            atlas = Resources.Load<Texture2D>("Countdown/" + profile.id);
            SetMaterialDirty();
        }
        SetVerticesDirty();
    }

    public void Show(int stepSeconds, int bankSeconds, int stepLimit = 5, int bankLimit = 20) {
        SetTime(stepSeconds, bankSeconds, stepLimit, bankLimit, false);
    }

    public void ShowPreview(int stepSeconds, int bankSeconds, int stepLimit = 5, int bankLimit = 20) {
        SetTime(stepSeconds, bankSeconds, stepLimit, bankLimit, true);
    }

    void SetTime(int stepSeconds, int bankSeconds, int stepLimit, int bankLimit, bool drawZero) {
        if (stepSeconds == step && bankSeconds == reserve && stepMax == stepLimit && reserveMax == bankLimit && showZero == drawZero) return;
        showZero = drawZero;
        step = Mathf.Max(stepSeconds,0);
        reserve = Mathf.Max(bankSeconds,0);
        stepMax = stepLimit;
        reserveMax = bankLimit;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh) {
        vh.Clear();
        if (profile == null || !atlas || (!showZero && reserve == 0 && step == 0)) return;
        Rect rect = rectTransform.rect;
        unit = Mathf.Min(rect.width / 196f, rect.height / 84f);
        left = rect.center.x - unit * 98f;
        top = rect.center.y + unit * 35.8f; // Preserve the table baseline at 73 while removing the extra magnification.
        DrawClock(vh);
    }

    static int Glyph(char c) => c == '+' ? 10 : c - '0';

    void DrawClock(VertexHelper vh) {
        bool warning = (long)reserve + step <= 5;
        bool hasStep = step > 0;
        string bankText = reserve.ToString(CultureInfo.InvariantCulture);
        string stepText = step.ToString(CultureInfo.InvariantCulture);
        float resolution = Mathf.Max(1, Metrics.atlasResolution);
        // Mahjong Soul's reference line keeps the step number compact, gives
        // the plus sign its own slot, and lets the bank number read smaller.
        // These three sizes are shared by every selectable font.
        float mainSize = 62f / Mathf.Max(1, profile.baseSize);
        float subSize = 32f / Mathf.Max(1, profile.baseSize);
        float plusSize = 30f / Mathf.Max(1, profile.baseSize) * 1.55f;
        float plusSlot = profile.frames[10].adv * plusSize;
        float gapBeforePlus = 5f;
        float gapAfterPlus = 8f;
        float stepSlot = MaxWidth(Mathf.Max(stepMax, step), mainSize);
        float bankSlot = MaxWidth(Mathf.Max(reserveMax, reserve), subSize);
        float stepRight = 98f - gapBeforePlus * .5f;
        float plusLeft = 98f + gapBeforePlus * .5f;
        float bankLeft = plusLeft + plusSlot + gapAfterPlus;
        float groupWidth = bankLeft + bankSlot - (stepRight - stepSlot);
        float globalScale = Mathf.Min(1f, 157f / groupWidth);
        stepRight = 98f + (stepRight - 98f) * globalScale;
        plusLeft = 98f + (plusLeft - 98f) * globalScale;
        bankLeft = 98f + (bankLeft - 98f) * globalScale;

        float baseline = 73f;
        float stepBottom = Bottom('5', mainSize * globalScale, resolution);
        float bankBaseline = baseline + stepBottom - Bottom('2', subSize * globalScale, resolution);
        float plusBaseline = baseline + stepBottom - Bottom('+', plusSize * globalScale, resolution);
        var colors = warning ? CountdownInks.Warning : CountdownInks.Choices[CountdownAppearance.ColorIndex];
        var mainColor = colors.Step;
        var bankColor = colors.Bank;
        Color shadowColor = new Color32(17, 24, 37, 198);

        mainSize *= globalScale;
        subSize *= globalScale;
        // Calibrate the fixed centres to the original 5 and the two digits of 20.
        float pitch = (profile.frames[2].adv + profile.frames[0].adv) * .5f;
        float mainUnits = stepRight - profile.frames[5].adv * mainSize * .5f;
        DrawNumber(vh, hasStep ? stepText : bankText, mainUnits, pitch, baseline, mainSize,
            hasStep ? mainColor : bankColor, shadowColor, resolution);
        if (!hasStep || reserve == 0) return;
        DrawCharacter(vh, 10, plusLeft, plusBaseline, plusSize * globalScale, bankColor, shadowColor, resolution);
        int bankPlaces = 1;
        for (int n = Mathf.Max(reserveMax, reserve); n >= 10; n /= 10) bankPlaces++;
        float bankUnits = bankLeft + (profile.frames[2].adv * .5f + (bankPlaces - 1) * pitch) * subSize;
        DrawNumber(vh, bankText, bankUnits, pitch, bankBaseline, subSize, bankColor, shadowColor, resolution);
    }

    float MaxWidth(int maximum, float scale) {
        // Match the authored maximum digit advance without walking every second
        // in a long server budget. All shorter lengths are covered as well.
        var advances = Metrics.layoutAdvances;
        string digits = maximum.ToString(CultureInfo.InvariantCulture);
        float widestDigit = 0;
        for (int i = 0; i < 10; i++) widestDigit = Mathf.Max(widestDigit, advances[i]);
        float best = (digits.Length - 1) * widestDigit, prefix = 0;
        for (int i = 0; i < digits.Length; i++) {
            int digit = digits[i] - '0';
            for (int j = i == 0 && digits.Length > 1 ? 1 : 0; j < digit; j++)
                best = Mathf.Max(best, prefix + advances[j] + (digits.Length - i - 1) * widestDigit);
            prefix += advances[digit];
        }
        return Mathf.Max(best, prefix) * scale;
    }

    float Bottom(char value, float scale, float resolution) {
        var frame = profile.frames[Glyph(value)];
        // Frame.oy is the top edge of the cropped glyph. DrawGlyph extends
        // by the full cropped height, so the baseline helper must use the
        // complete height as well.
        return (frame.oy + frame.h / resolution) * scale;
    }

    void DrawNumber(VertexHelper vh, string value, float unitsCenter, float pitch, float y, float scale,
        CountdownInks.Ramp fill, Color shadow, float resolution) {
        for (int i = 0; i < value.Length; i++) {
            int digit = value[i] - '0';
            int place = value.Length - 1 - i;
            float x = unitsCenter - (place * pitch + profile.frames[digit].adv * .5f) * scale;
            DrawCharacter(vh, digit, x, y, scale, fill, shadow, resolution);
        }
    }

    void DrawCharacter(VertexHelper vh, int index, float x, float y, float scale,
        CountdownInks.Ramp fill, Color shadow, float resolution) {
        float height = profile.frames[index].h * scale / resolution;
        DrawGlyph(vh, profile.inkFrames[index], x + height * .046f, y + height * .056f,
            scale, new CountdownInks.Ramp(shadow), resolution);
        DrawGlyph(vh, profile.inkFrames[index], x, y, scale, fill, resolution);
    }

    void DrawGlyph(VertexHelper vh, Frame frame, float x, float y,
        float scale, CountdownInks.Ramp tint, float resolution) {
        float x0 = left + (x + frame.ox * scale) * unit;
        float y0 = top - (y + frame.oy * scale) * unit;
        float x1 = x0 + frame.w / resolution * scale * unit;
        float y1 = y0 - frame.h / resolution * scale * unit;
        float u0 = frame.x / (float)atlas.width;
        float u1 = (frame.x + frame.w) / (float)atlas.width;
        float v0 = 1f - frame.y / (float)atlas.height;
        float v1 = 1f - (frame.y + frame.h) / (float)atlas.height;
        int start = vh.currentVertCount;
        vh.AddVert(new Vector3(x0, y1), tint.Bottom, new Vector2(u0, v1));
        vh.AddVert(new Vector3(x0, y0), tint.Top, new Vector2(u0, v0));
        vh.AddVert(new Vector3(x1, y0), tint.Top, new Vector2(u1, v0));
        vh.AddVert(new Vector3(x1, y1), tint.Bottom, new Vector2(u1, v1));
        float ym = Mathf.Lerp(y0, y1, .46f), vm = Mathf.Lerp(v0, v1, .46f);
        vh.AddVert(new Vector3(x0, ym), tint.Middle, new Vector2(u0, vm));
        vh.AddVert(new Vector3(x1, ym), tint.Middle, new Vector2(u1, vm));
        vh.AddTriangle(start, start + 4, start + 5);
        vh.AddTriangle(start, start + 5, start + 3);
        vh.AddTriangle(start + 4, start + 1, start + 2);
        vh.AddTriangle(start + 4, start + 2, start + 5);
    }
}


