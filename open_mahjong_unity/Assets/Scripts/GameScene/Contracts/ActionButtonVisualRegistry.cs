using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// 视觉按钮注册表。ActionWords 只负责规则动作，注册表单独负责按钮的色组和说明。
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
        public string Description => $"{rule}｜{when} 示例：{example}";
    }

    static readonly Dictionary<string,Entry> exact = new Dictionary<string,Entry>(StringComparer.Ordinal);
    static readonly List<KeyValuePair<string,Entry>> prefixes = new List<KeyValuePair<string,Entry>>();
    static readonly Entry fallback = new Entry(Group.Other,"通用按钮","当前规则提供了未单独登记的操作","由规则动作列表决定");
    static bool initialized;
    static readonly Dictionary<Group,Color32> customColors = new Dictionary<Group,Color32>();

    public static void Initialize(GameCanvas.ActionButtonColorPresets presets) {
        EnsureRegistered();
        ApplyFixedPalette(presets);
    }

    static void EnsureRegistered() {
        if (initialized) return;
        initialized = true;
        RegisterDefaults();
        LoadColors();
    }

    public static void Register(string action, Group group, string rule, string when, string example, string previewCaption = null) {
        exact[action]=new Entry(group,rule,when,example) { previewCaption = previewCaption };
    }
    public static void RegisterPrefix(string prefix, Group group, string rule, string when, string example, string previewCaption = null) {
        prefixes.RemoveAll(pair=>pair.Key==prefix);
        prefixes.Add(new KeyValuePair<string,Entry>(prefix,new Entry(group,rule,when,example) { previewCaption = previewCaption }));
    }
    public static Entry Resolve(string action, string caption=null) {
        if (!string.IsNullOrEmpty(action) && exact.TryGetValue(action,out var entry)) return entry;
        if (!string.IsNullOrEmpty(action)) {
            foreach (var pair in prefixes)
                if (action.StartsWith(pair.Key,StringComparison.Ordinal)) return pair.Value;
        }
        if (caption=="杠" || caption=="暗杠" || caption=="加杠" || caption=="明杠" || caption=="开杠" || caption=="混儿杠" || caption=="喜杠" || caption=="旋风杠" || caption=="特殊杠") return new Entry(Group.Gang,"杠牌规则","当前规则允许该种杠牌时","按规则条件组成杠牌");
        if (caption=="补花") return new Entry(Group.Flower,"补花规则","摸到花牌并需要补花时","亮出花牌后补摸");
        if (caption=="放弃") return new Entry(Group.Pass,"规则放弃","规则要求放弃当前响应时","放弃");
        if (caption=="万") return new Entry(Group.Wan,"四川麻将","定缺阶段选择万作为本局缺门","玩家选择万门后提交定缺");
        if (caption=="条") return new Entry(Group.Tiao,"四川麻将","定缺阶段选择条作为本局缺门","玩家选择条门后提交定缺");
        if (caption=="筒") return new Entry(Group.Tong,"四川麻将","定缺阶段选择筒作为本局缺门","玩家选择筒门后提交定缺");
        if (caption=="立直" || caption=="报听" || caption=="原报" || caption=="天听")
            return new Entry(Group.Ready,"报听类规则","满足规则的报听或立直条件后声明","手牌进入听牌状态并确认声明");
        if (caption=="自摸") return new Entry(Group.Tsumo,"通用和牌","自己摸入的牌满足和牌条件","摸到完成和牌的牌");
        if (caption=="和" || caption=="荣" || caption=="胡") return new Entry(Group.Win,"通用和牌","他家舍牌满足和牌条件","对方打出你需要的和牌");
        if (caption=="取消" || caption=="返回" || caption=="不听") return new Entry(Group.Cancel,"通用取消","当前询问允许返回或跳过","退出当前选择");
        return fallback;
    }

    public static IEnumerable<KeyValuePair<string, Entry>> PreviewActions() {
        EnsureRegistered();
        foreach (var pair in exact)
            if (pair.Value.previewCaption != null) yield return pair;
        foreach (var pair in prefixes)
            if (pair.Value.previewCaption != null) yield return pair;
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
    static void Set(GameCanvas.ActionButtonColorPreset p, Group g) {
        if (p==null) return;
        Color32 c=Color(g), hi=UnityEngine.Color.Lerp(c,UnityEngine.Color.white,.18f);
        p.normalColor=c; p.highlightedColor=hi; p.pressedColor=new Color32(45,45,52,255);
        p.disabledColor=new Color32(45,45,52,128);
    }

    static void RegisterDefaults() {
        RegisterPrefix("chi",Group.Chi,"通用吃牌","上家舍牌可以组成顺子时","例如 234 可吃","吃");
        RegisterPrefix("malaysia_chi",Group.Chi,"马来西亚三人麻将","可吃时先显示吃，再展开具体牌组和飞牌替代","点开吃后选择牌面组合");
        Register("peng",Group.Peng,"通用碰牌","他家舍牌与手牌组成刻子时","三张相同牌","碰");
        RegisterPrefix("malaysia_peng",Group.Peng,"马来西亚三人麻将","可碰时先显示碰，再展开是否使用飞牌","点开碰后选择飞牌数量");
        Register("gang",Group.Gang,"通用杠牌","以明杠或规则指定的杠牌方式完成副露","他家舍牌组成明杠","杠");
        Register("angang",Group.Gang,"通用杠牌","手中四张相同牌且允许暗杠","自己回合声明暗杠","暗杠");
        Register("jiagang",Group.Gang,"通用杠牌","已碰出的刻子摸到第四张","补成加杠","加杠");
        Register("buzhang",Group.Other,"地方规则补张","规则询问可以补张时","长沙等规则补入规则牌","补张");
        Register("buhua",Group.Flower,"补花规则","摸到花牌并需要补花时","亮出花牌后补摸","补花");
        Register("jiuzhongjiupai",Group.Other,"日本立直麻将","首巡未被鸣牌且手牌有九种幺九牌时","申请九种九牌流局","九种九牌");
        Register("riichi_cut",Group.Ready,"日本立直麻将","选定打出的牌满足立直条件时","选择立直宣告牌");
        Register("riichi_cut_cancel",Group.Cancel,"日本立直麻将","还未提交立直选牌时返回","返回普通出牌","返回");
        Register("hu",Group.Win,"通用和牌","他家舍牌满足和牌条件时","荣和或胡","和");
        Register("hu_self",Group.Tsumo,"通用和牌","自己摸牌满足和牌条件时","自摸","自摸");
        Register("pass",Group.Cancel,"通用取消","当前询问允许跳过时","过或取消","取消");
        Register("force_pass",Group.Pass,"规则强制放弃","规则要求放弃当前响应时","放弃","放弃");
        Register("baoqing",Group.Ready,"散花天才麻将","满足报清条件时声明报清","手牌满足清牌条件","报清");
        Register("baoting_initial",Group.Ready,"贵州麻将","开局符合原报（硬报）条件时","起手直接原报");
        Register("guizhou_ready",Group.Ready,"贵州麻将","满足报听条件时声明报听","确认报听","报听");
        Register("guizhou_ready_cancel",Group.Cancel,"贵州麻将","规则允许撤回报听时","取消报听");
        Register("tianting",Group.Ready,"北京麻将","开局满足天听条件时","声明天听","天听");
        Register("changsha_report_ready",Group.Ready,"长沙麻将","规则询问报听时","选择报听");
        Register("changsha_open_hand_ready",Group.Ready,"长沙麻将","选择明牌并同时报听时","明牌+报听");
        Register("changsha_open_hand",Group.Ready,"长沙麻将","规则询问是否明牌时","明牌");
        Register("sea_bottom",Group.Other,"长沙麻将","海底牌询问时","要海底或不要");
        Register("nuki",Group.Other,"日本三人麻将","允许拔北且手中有北风时","拔北","拔北");
        Register("riichi",Group.Ready,"日本立直麻将","规则提供立直声明时","立直","立直");
        Register("dingque_wan",Group.Wan,"四川麻将","定缺阶段选择万门时","定缺万","万");
        Register("dingque_bing",Group.Tong,"四川麻将","定缺阶段选择筒门时","定缺筒","筒");
        Register("dingque_tiao",Group.Tiao,"四川麻将","定缺阶段选择条门时","定缺条","条");
        Register("declare_kan",Group.Gang,"多彩麻将","规则提供声明杠时","声明特殊杠");
        Register("rob_kan",Group.Win,"多彩麻将","他家加杠且可以抢杠和时","抢杠和");
        Register("hongque_double",Group.Other,"虹雀","合法候选是双顺或双刻时","点开后确认双牌组合");        Register("hun_gang",Group.Gang,"北京麻将","满足混儿杠条件时","持有规则要求的混儿牌组合","混儿杠");
        Register("cc_special",Group.Gang,"多彩麻将","规则提供特殊杠时","声明特殊杠");
        Register("cc_added",Group.Gang,"多彩麻将","已有特殊杠并可追加时","追加特殊杠");
        Register("sy_xi",Group.Gang,"沈阳麻将","满足喜杠组合时","声明喜杠");
        Register("sy_wind",Group.Gang,"沈阳麻将","满足旋风杠组合时","声明旋风杠");
        Register("yixing_last_draw",Group.Other,"宜兴麻将","进入摸海底询问时","摸海底");
        Register("malaysia_redeem",Group.Other,"马来西亚三人麻将","可以赎回飞牌时","赎飞");
        Register("malaysia_fly",Group.Flower,"马来西亚三人麻将","可以把飞牌当花时","飞当花","飞当花");
        Register("vn_replace",Group.Other,"越南麻将","可以补鬼时","补鬼");
        Register("vn_bounce",Group.Other,"越南麻将","可以弹鬼时","弹鬼");
        Register("vn_claim",Group.Other,"越南麻将","可以进行吃碰杠组合时","吃碰杠");
    }
}












