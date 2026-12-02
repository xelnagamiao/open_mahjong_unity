using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// 按钮色板和设置预览。身份、说明和默认色组来自 TableActionCatalog。
/// </summary>
public static class ActionButtonVisualRegistry {
    public enum Group {
        Chi, Peng, Gang, Flower, Ready, Cancel, Win, Tsumo, Pass, Other, Wan, Tiao, Tong
    }
    public sealed class Entry {
        public Group group;
        public string previewCaption;
        public string rule;
        public string when;
        public string example;
        public Entry(Group group, string rule, string when, string example) {
            this.group=group; this.rule=rule; this.when=when; this.example=example;
        }
        public string Description => string.IsNullOrEmpty(example) ? when : $"{rule}｜{when} 示例：{example}";
    }

    static readonly Entry fallback = new Entry(Group.Other,"通用按钮","当前规则提供了未单独登记的操作","由规则动作列表决定");
    static readonly Dictionary<string,Entry> catalog = new Dictionary<string,Entry>(StringComparer.Ordinal);
    static bool initialized;
    public static event Action ColorsChanged;
    static readonly Dictionary<Group,Color32> customColors = new Dictionary<Group,Color32>();

    public static void Initialize(GameCanvas.ActionButtonColorPresets presets) {
        EnsureRegistered();
        ApplyFixedPalette(presets);
    }

    static void EnsureRegistered() {
        if (initialized) return;
        initialized = true;
        foreach (var action in TableActionCatalog.All) {
            if (action.Button == null) continue;
            catalog.Add(action.Id, new Entry(action.DefaultGroup, action.Rule ?? "通用", action.Description, "")
                { previewCaption = action.Button });
        }
        LoadColors();
    }

    public static Entry Resolve(string action, string caption=null) {
        return ForButton(TableActionCatalog.Resolve(action, RuleRegistry.Current?.RuleId, caption));
    }
    internal static Entry ForButton(TableActionCatalog.Action definition) {
        EnsureRegistered();
        if (definition != null && catalog.TryGetValue(definition.Id, out var registered)) return registered;
        return fallback;
    }

    public static IEnumerable<KeyValuePair<string, Entry>> PreviewActions() {
        EnsureRegistered();
        foreach (var action in TableActionCatalog.All)
            if (catalog.TryGetValue(action.Id,out var entry))
                yield return new KeyValuePair<string,Entry>(action.Id,entry);
    }

    public static string GroupName(Group group) {
        switch (group) {
            case Group.Chi: return "吃牌组";
            case Group.Peng: return "碰牌组";
            case Group.Gang: return "杠牌组";
            case Group.Flower: return "补花组";
            case Group.Ready: return "报听组";
            case Group.Cancel: return "取消组";
            case Group.Win: return "点和组";
            case Group.Tsumo: return "自摸组";
            case Group.Pass: return "放弃组";
            case Group.Wan: return "定缺色1";
            case Group.Tiao: return "定缺色2";
            case Group.Tong: return "定缺色3";
            default: return "特殊组";
        }
    }
    public static Color32 Color(Group group) {
        EnsureRegistered();
        if (customColors.TryGetValue(group,out var custom)) return custom;
        switch (group) {
            case Group.Chi: return Hex("#10B721");
            case Group.Peng: return Hex("#24B4D1");
            case Group.Gang: return Hex("#4744CD");
            case Group.Flower: return Hex("#C46CD6");
            case Group.Ready: return Hex("#FFC14E");
            case Group.Cancel: return Hex("#8C8886");
            case Group.Win: return Hex("#FF4E4E");
            case Group.Tsumo: return Hex("#FF4E4E");
            case Group.Pass: return Hex("#211F1E");
            case Group.Wan: return Hex("#EB332A");
            case Group.Tiao: return Hex("#00D466");
            case Group.Tong: return Hex("#2487FF");
            default: return Hex("#D6976C");
        }
    }
    public static void SetColor(Group group, Color32 color) {
        if (Color(group).Equals(color)) return;
        customColors[group]=color; PlayerPrefs.SetString("ActionButton.VisualColor."+group, "#"+ColorUtility.ToHtmlStringRGB(color));
        PlayerPrefs.Save(); ApplyFixedPalette(GameCanvas.Instance ? GameCanvas.Instance.GetActionButtonColorPresetsForVisuals() : null);
        ActionButtonB01bVisual.RefreshColor(group);
        GameCanvas.Instance?.RefreshActionButtonColors();
        ColorsChanged?.Invoke();
    }
    static void LoadColors() {
        foreach(Group group in Enum.GetValues(typeof(Group))) {
            string value=PlayerPrefs.GetString("ActionButton.VisualColor."+group,"");
            if(ColorUtility.TryParseHtmlString(value,out var color)) customColors[group]=color;
        }
    }
    static Color32 Hex(string value) { ColorUtility.TryParseHtmlString(value,out var c); return c; }

    static void ApplyFixedPalette(GameCanvas.ActionButtonColorPresets p) {
        if (p==null) return;
        Set(p.chi,Group.Chi); Set(p.peng,Group.Peng); Set(p.gang,Group.Gang);
        Set(p.buzhang,Group.Other); Set(p.angang,Group.Gang); Set(p.jiagang,Group.Gang);
        Set(p.hu,Group.Win); Set(p.huSelf,Group.Tsumo); Set(p.buhua,Group.Flower);
        Set(p.jiuzhongjiupai,Group.Other); Set(p.riichi,Group.Ready);
        Set(p.pass,Group.Cancel); Set(p.fallback,Group.Other);
    }
    static readonly Dictionary<Group,GameCanvas.ActionButtonColorPreset> presets = new Dictionary<Group,GameCanvas.ActionButtonColorPreset>();
    public static GameCanvas.ActionButtonColorPreset Preset(Group group) {
        if (!presets.TryGetValue(group,out var preset)) presets.Add(group,preset=new GameCanvas.ActionButtonColorPreset());
        Set(preset,group);
        return preset;
    }
    static void Set(GameCanvas.ActionButtonColorPreset p, Group g) {
        if (p==null) return;
        Color32 c=Color(g), hi=UnityEngine.Color.Lerp(c,UnityEngine.Color.white,.18f);
        p.normalColor=c; p.highlightedColor=hi; p.pressedColor=new Color32(45,45,52,255);
        p.disabledColor=new Color32(45,45,52,128);
    }

}
