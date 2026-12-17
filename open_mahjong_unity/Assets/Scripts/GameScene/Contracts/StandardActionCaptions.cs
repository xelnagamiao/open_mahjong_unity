/// <summary>
/// 回合制公共动作词的通用显示文字（按钮 / 飘字共用）。
/// 族要改字（长沙"开杠"、日麻"荣"、国标自摸"和"）走 RuleManifest.ActionCaption；族专有词走 ActionWords.Label。
/// </summary>
public static class StandardActionCaptions {
    public static string Caption(string word) {
        switch (word) {
            case "chi_left":
            case "chi_mid":
            case "chi_right":
                return "吃";
            case "peng": return "碰";
            case "gang": return "杠";
            case "angang": return "暗杠";
            case "jiagang": return "加杠";
            case "buzhang": return "补张";
            case "buhua": return "补花";
            case "nuki": return "拔北";
            case "jiuzhongjiupai": return "九种九牌";
            case "riichi":
            case "riichi_cut":
                return "立直";
            case "riichi_cut_cancel": return TableActionCatalog.Find("riichi_cut_cancel").Button;
            case "initial_hu": return "起手胡";
            case "hu_flower": return "花胡";
            case "hu_self": return "自摸";
            case "hu":
            case "hu_first":
            case "hu_second":
            case "hu_third":
                return "和";
            default:
                return string.Empty;
        }
    }

    // 只有桌上宣告使用与按钮不同的文字。按子规则匹配，避免同房间族共用文案。
    public static string Announcement(RuleManifest manifest, string word) {
        string caption = Resolve(manifest, word);
        if (manifest == null) return caption;
        var action = TableActionCatalog.Resolve(word, manifest.RuleId, caption);
        if (action != null)
            foreach (var form in action.Forms)
                if (form.Rule == manifest.DefaultSubRule && form.Announcement != null)
                    return form.Announcement;
        return caption;
    }

    /// <summary>清单覆盖 → 词表文案 → 通用文案。</summary>
    public static string Resolve(RuleManifest manifest, string word) {
        string caption = manifest?.ActionCaption?.Invoke(word);
        if (caption != null) return caption;
        if (word == "jiuzhongjiupai")
            return SpecialLiujuCaptions.JiuzhongjiupaiCaption(manifest?.RuleId ?? "riichi");
        caption = ActionWords.LabelOf(word);
        if (caption != null) return caption;
        return Caption(word);
    }
}
