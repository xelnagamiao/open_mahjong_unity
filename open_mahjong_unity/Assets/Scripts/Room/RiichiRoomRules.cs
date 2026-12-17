using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

internal static class RiichiRoomRules {
    internal sealed class Preset {
        public string Id, Label, Source, SubRule;
        public Dictionary<string, object> Room, Values;
    }

    private static JObject catalog;
    private static JObject Catalog => catalog ?? (catalog = JObject.Parse(
        Resources.Load<TextAsset>("RiichiRuleOptions")?.text
        ?? throw new InvalidOperationException("Missing RiichiRuleOptions catalog")));
    private static Preset[] presets;
    public static Preset[] Presets => presets ?? (presets = Catalog["presets"].Select(p => new Preset {
        Id = (string)p["id"], Label = (string)p["label"], Source = (string)p["source"],
        SubRule = (string)p["sub_rule"] ?? "riichi/standard",
        Room = Values(p["room"]), Values = Values(p["values"]),
    }).ToArray());

    private static object Value(JToken token) => token.Type == JTokenType.Integer ? (object)(int)token
        : token.Type == JTokenType.Boolean ? (object)(bool)token : (string)token;
    private static Dictionary<string, object> Values(JToken token) => ((JObject)token).Properties()
        .ToDictionary(p => p.Name, p => Value(p.Value));

    public static DetailedConfigDefinition CreateDefinition() {
        var options = Catalog["options"].Select(o => new DetailedConfigOption(
            (string)o["section"], (string)o["key"], (string)o["label"],
            o["choices"].Select(t => (string)t).ToArray(), o["values"].Select(Value).ToArray(), Value(o["default"])));
        var faces = new[] { 11, 19 }.Concat(Enumerable.Range(21, 9)).Concat(Enumerable.Range(31, 9))
            .Concat(Enumerable.Range(41, 7)).ToArray();
        string Name(int t) => t >= 41 ? "东南西北白发中"[t - 41].ToString()
            : "一二三四五六七八九"[t % 10 - 1].ToString() + "万筒索"[t / 10 - 1];
        options = options.Concat(new[] {
            new DetailedConfigOption("彩色宝牌", "kansai_color", "颜色", new[] { "蓝色", "金色" }, new object[] { "blue", "gold" }, "blue"),
            new DetailedConfigOption("彩色宝牌", "kansai_tile", "牌张", faces.Select(Name).ToArray(), faces.Cast<object>().ToArray(), 33)
        });
        return new DetailedConfigDefinition("riichi", new DetailedConfigPresentation(
            "立直麻将 · 规则设置", "规则预设", "自定义规则", "自定义规则", "规则配置", "默认"),
            options, Presets.Select(p => new DetailedConfigPreset(p.Label, p.Label, p.Values)));
    }

    public static string Help(string key) => Catalog["options"].FirstOrDefault(o => (string)o["key"] == key)?["help"]?.ToString() ?? "";
}
