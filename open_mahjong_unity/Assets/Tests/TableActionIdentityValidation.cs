#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.Linq;

public static class TableActionIdentityValidation {
    public static string Run() {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in RuleRegistry.All) {
            foreach (string word in new[] { "chi_left", "chi_mid", "chi_right", "peng", "gang", "angang", "jiagang",
                    "hu_first", "hu_second", "hu_third", "hu_self", "buhua" }) {
                var caption = StandardActionCaptions.Announcement(rule, word);
                var action = TableActionCatalog.Resolve(word, rule.RuleId, caption);
                Check(!string.IsNullOrEmpty(action?.Announcement), rule.RuleId + " missing call " + word);
            }
        }
        foreach (var word in new[] { "kawuxing_liangdao", "four_seas_buried", "xiangshan_visible_kong", "baoqing" })
            Check(TableActionCatalog.Resolve(word, null)?.Announcement != null, "missing call " + word);
        Check(TableActionCatalog.Find("four_seas_pass")?.Button == "不传" &&
            TableActionCatalog.Find("four_seas_pass").Announcement == null, "private pass");
        var visibleKong = new[] { 2,11,0,11,0,11,2,11 };
        Check(TableActionCatalog.MeldAnnouncement("angang", "xiangshan", visibleKong) == "xiangshan_visible_kong" &&
            TableActionCatalog.MeldAnnouncement("angang", "riichi", visibleKong) == "angang" &&
            TableActionCatalog.MeldAnnouncement("angang", "xiangshan", new[] { 2,11,2,11,2,11,2,11 }) == "angang",
            "visible kong must respect the rule and actual mask");
        var classic = new RuleManifest { RuleId = NewChineseGameState.RuleId, DefaultSubRule = NewChineseGameState.SubRule };
        Check(StandardActionCaptions.Resolve(classic, "hu_self") == "自摸" &&
            StandardActionCaptions.Announcement(classic, "hu_self") == "和", "new Chinese win button and announcement");
        classic.DefaultSubRule = SanhuaGameState.SubRule;
        Check(StandardActionCaptions.Announcement(classic, "hu_self") == "自摸", "unrelated subrule");
        foreach (var action in TableActionCatalog.All) {
            Check(ids.Add(action.Id) && TableActionCatalog.Find(action.Id) == action, "duplicate or unreachable " + action.Id);
            Check(action.Forms.Count > 0 && !string.IsNullOrWhiteSpace(action.Description), "missing guide or forms for " + action.Id);
            for (int i = 0; i < action.Forms.Count; i++) {
                var form = action.Forms[i];
                Check(form.Button != null || form.Announcement != null, "missing presentation role for " + action.Id);
                if (form.Button != null) CheckGuide(action, form.Button, false, i);
                if (form.Announcement != null) CheckGuide(action, form.Announcement, true, i);
            }
        }

        var continuation = TableActionCatalog.Resolve("changsha_kong_continue", "changsha");
        Check(continuation?.Announcement == "续杠收牌" && continuation.Forms.All(form => form.Button == null),
            "the Changsha continuation is a public event");
        foreach (string rule in new[] { "riichi", "classical", "duocai" }) {
            var draw = TableActionCatalog.Resolve("jiuzhongjiupai", rule);
            string caption = rule == "classical" ? "九老峰回" : "九种九牌";
            Check(draw?.Button == caption && draw.Forms.All(form => form.Announcement == null), rule + " abort request is a decision");
        }
        Check(TableActionCatalog.Resolve("pull_cut", "hongkong") == null, "ledger action registered as a table call");

        var reveal = TableActionCatalog.Resolve(FreeActionWords.Push, "free", "推牌");
        Check(FreeActionWords.PersistentButtons.Count(word => word == FreeActionWords.Push) == 1 && reveal?.Id == FreeActionWords.Push &&
            TableActionCatalog.Resolve(FreeActionWords.Push, "free", "收起") == reveal && TableActionCatalog.Find("free_stand") == null,
            "free table reveal and conceal use one persistent button");
        foreach (string word in new[] { "riichi", "riichi_cut" }) {
            Check(TableActionCatalog.Resolve(word, "hongkong", "报听", "heaven")?.Id == "report_ready", "thirteen-tile " + word);
            Check(TableActionCatalog.Resolve(word, "hongkong", "叮牌")?.Id == "ding", "sixteen-tile " + word);
            Check(TableActionCatalog.Resolve(word, "hongkong", "叮", "heaven")?.Id == "ding_initial", "heavenly " + word);
        }

        // W counts each numbered red tile twice. The ordinary three-tile sequence offers a different claim.
        var doubled = HongqueWScoring.Classify(new[] { 1001, 1001, 1002, 1002, 1003, 1003 });
        var ordinary = HongqueWScoring.Classify(new[] { 1001, 1002, 1003 });
        Check(doubled?.IsDouble == true && ordinary?.IsDouble == false, "W double and ordinary sequence");
        HongqueActionWords.RegisterAll();
        string candidateGroup = HongqueActionWords.GroupPrefix + doubled.Kind;
        var claim = TableActionCatalog.Resolve(candidateGroup, "hongque");
        Check(ActionWords.LabelOf(candidateGroup) == "双" && claim?.Button == "双" && claim.Announcement == "双" &&
            claim == TableActionCatalog.Resolve(HongqueActionWords.Double, "hongque") &&
            claim != TableActionCatalog.Resolve(HongqueActionWords.GroupPrefix + ordinary.Kind, "hongque"),
            "W double claim and its public announcement share an identity");

        int buttons = TableActionCatalog.All.Count(action => action.Button != null);
        int announcements = TableActionCatalog.All.Count(action => action.Announcement != null);
        return $"Validated {ids.Count} table actions, {buttons} action buttons and {announcements} seat announcements.";
    }

    static void CheckGuide(TableActionCatalog.Action action, string caption, bool announcement, int formIndex) {
        string[] lines = TableActionGuide.Format(action, caption, announcement, formIndex).Split('\n');
        string[] prefixes = { "出现　", announcement ? "桌上　" : "选择　", "举例　" };
        Check(!string.IsNullOrWhiteSpace(caption) && lines.Length == 4 && lines[0].StartsWith(caption, StringComparison.Ordinal),
            "missing title for " + action.Id);
        for (int i = 0; i < prefixes.Length; i++) {
            string line = lines[i + 1], prefix = prefixes[i];
            Check(line.StartsWith(prefix, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(line.Substring(prefix.Length)),
                "missing " + prefix.Trim() + " for " + action.Id);
        }
    }

    static void Check(bool passed, string detail) {
        if (!passed) throw new InvalidOperationException(detail);
    }
}
#endif
