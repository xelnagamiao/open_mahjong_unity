using System;
using System.Collections.Generic;
using Group = ActionButtonVisualRegistry.Group;

/// <summary>Stable presentation identities shared by decisions, public announcements and their design tools.
/// Wire words, eligibility, candidate expansion and scoring remain owned by the rule.</summary>
public static class TableActionCatalog {
    public readonly struct Form {
        public readonly string Rule, Button, Announcement;
        public Form(string rule, string button, string announcement) {
            Rule=rule; Button=button; Announcement=announcement;
        }
    }
    public sealed class Action {
        public readonly string Id, Button, Announcement, Rule;
        public string Description => TableActionGuide.Summary(Id);
        public readonly Group DefaultGroup;
        internal readonly List<Form> forms = new List<Form>();
        public IReadOnlyList<Form> Forms => forms;
        internal Action(string id, Group group, string button, string announcement, string rule) {
            Id=id; DefaultGroup=group; Button=button; Announcement=announcement; Rule=rule;
            forms.Add(new Form(rule, button, announcement));
        }
    }

    static readonly Dictionary<string,Action> byId = new Dictionary<string,Action>(StringComparer.Ordinal);
    static readonly Dictionary<string,Action> byWord = new Dictionary<string,Action>(StringComparer.Ordinal);
    static readonly List<Action> entries = new List<Action>();
    public static IReadOnlyList<Action> All => entries;

    static void Add(string id, Group group, string button, string call, string rule, params string[] words) {
        var action = new Action(id, group, button, call, rule);
        byId.Add(id, action);
        byWord.Add(id, action);
        foreach (var word in words) byWord.Add(word, action);
        entries.Add(action);
    }

    static TableActionCatalog() {
        Add("chi",Group.Chi,"吃","吃",null,"chi_left","chi_mid","chi_right","vn_chi","malaysia_chi");
        Add("peng",Group.Peng,"碰","碰",null,"vn_peng","malaysia_peng");
        Add("gang",Group.Gang,"杠","杠",null,"vn_gang");
        Add("angang",Group.Gang,"暗杠","暗杠",null);
        Add("jiagang",Group.Gang,"加杠","加杠",null);
        Add("riichi",Group.Ready,"立直","立直","riichi");
        Add("report_ready",Group.Ready,"报听","报听",null,"guizhou_ready","changsha_report_ready");
        Add("hu",Group.Win,"和","和",null,"hu_first","hu_second","hu_third","hongque_group:win");
        Add("hu_self",Group.Tsumo,"自摸","自摸",null,"hongque_win","hongque_win_choices");
        Add("buhua",Group.Flower,"补花","补花",null);
        Add("buzhang",Group.Other,"补张","补张","changsha","changsha_discard_buzhang");
        Add("nuki",Group.Flower,"拔北","拔北","riichi");
        Add("initial_hu",Group.Tsumo,"起手胡","起手胡",null);
        Add("hu_flower",Group.Tsumo,"花胡","花胡",null);
        Add("jiuzhongjiupai",Group.Other,"九种九牌",null,"riichi");
        Add("jiulaofenghui",Group.Other,"九老峰回",null,"classical");
        Add("knock_ready",Group.Ready,"敲牌","敲牌","shanghai");
        Add("ding",Group.Ready,"叮牌","叮","hongkong");
        Add("ding_initial",Group.Ready,"天叮","天叮","hongkong");
        Add("tianting",Group.Ready,"天听","天听","beijing");
        Add("baoting_initial",Group.Ready,"原报","原报","guizhou");
        Add("baoqing",Group.Ready,"报清","报清","sanhua");
        Add("kawuxing_liangdao",Group.Ready,"亮倒","亮倒","kawuxing");
        Add("xiangshan_visible_kong",Group.Gang,"亮暗杠","亮暗杠","xiangshan");
        Add("four_seas_transfer",Group.Other,"传牌",null,"new_chinese");
        Add("four_seas_pass",Group.Cancel,"不传",null,"new_chinese");
        Add("four_seas_bury",Group.Other,"埋牌","埋牌","new_chinese","four_seas_buried");
        Add("vn_claim",Group.Other,"吃碰杠",null,"vietnamese");
        Add("chi_ting",Group.Ready,"吃听",null,"new_chinese","chi_left_ting","chi_mid_ting","chi_right_ting","new_chinese_chi_ting");
        Add("changsha_open_hand",Group.Other,"明牌","明牌","changsha");
        Add("changsha_open_hand_ready",Group.Ready,"明牌+报听","明牌 + 报听","changsha");
        Add("changsha_blind_kong",Group.Gang,"闷杠","闷杠","changsha");
        Add("changsha_four_joy",Group.Other,"四喜","四喜","changsha");
        Add("changsha_kong_continue",Group.Other,null,"续杠收牌","changsha");
        Add("hangzhou_piao",Group.Other,null,"飘","hangzhou");
        Add("hangzhou_ten_winds",Group.Win,"十风和","十风和","hangzhou");
        Add("hongque_supplement",Group.Flower,"补牌","补牌","hongque");
        Add("hongque_rainbow",Group.Flower,"虹","虹","hongque","hongque_group:rainbow");
        Add("hongque_double",Group.Other,"双","双","hongque","hongque_group:double");
        Add("lajihe_eight_flowers",Group.Tsumo,null,"八花齐","shanghai");
        Add("hun_gang",Group.Gang,"混儿杠","混儿杠","beijing");
        Add("sy_xi",Group.Gang,"喜杠","喜杠","shenyang");
        Add("sy_wind",Group.Gang,"旋风杠","旋风杠","shenyang");
        Add("sy_reveal",Group.Other,"公示过蛋","公示过蛋","shenyang");
        Add("sanjin",Group.Tsumo,"三金倒","三金倒","fuzhou");
        Add("fuzhou_flower_win",Group.Tsumo,"花和","花和","fuzhou");
        Add("youjin",Group.Other,"游金","游金","fuzhou");
        Add("second_youjin",Group.Other,"二游","二游","fuzhou");
        Add("tingjin",Group.Other,"听金坎","听金坎","fuzhou");
        Add("qiangjin",Group.Other,"抢金","抢金","fuzhou");
        Add("nc_jingdiao",Group.Tsumo,"精吊","精吊","nanchang");
        Add("declare_kan",Group.Gang,null,"杠",null);
        Add("yixing_last_draw",Group.Other,"摸海底",null,"yixing");
        Add("vn_replace",Group.Flower,"补鬼","补鬼","vietnamese");
        Add("vn_bounce",Group.Flower,"弹鬼","弹鬼","vietnamese");
        Add("hu_special",Group.Tsumo,"无花无叶和","无花无叶和","vietnamese");
        Add("malaysia_fly",Group.Flower,"飞当花","飞当花","malaysia");
        Add("malaysia_redeem",Group.Flower,"赎飞","赎飞","malaysia");
        Add("cc_change_bao",Group.Other,"换宝",null,"changchun");
        Add("cc_special",Group.Gang,"特殊杠","特殊杠","changchun");
        Add("cc_added",Group.Gang,"加特殊杠","加特殊杠","changchun");

        Add("pass",Group.Cancel,"取消",null,null,"hongque_pass","sy_pass","cc_pass");
        Add("force_pass",Group.Pass,"放弃",null,null,"hongque_force_pass");
        Add("riichi_cut_cancel",Group.Cancel,"返回",null,null,"riichi_cancel","guizhou_ready_cancel");
        Add("dingque_wan",Group.Wan,"万",null,"sichuan");
        Add("dingque_tiao",Group.Tiao,"条",null,"sichuan");
        Add("dingque_bing",Group.Tong,"筒",null,"sichuan");
        Add("sea_bottom",Group.Other,"要海底",null,"changsha");
        Add("changsha_blind_reveal",Group.Other,"查看后继续",null,"changsha");
        Add("sy_hide",Group.Cancel,"不公示",null,"shenyang");
        Add("lajihe_flower_end",Group.Tsumo,"八花收分·流局",null,"shanghai");
        Add("lajihe_flower_continue",Group.Tsumo,"八花收分·继续",null,"shanghai");
        Add("free_draw",Group.Other,"摸牌",null,"free");
        Add("cc_draw",Group.Other,"摸牌",null,"changchun");
        Add("nc_draw",Group.Other,"摸牌",null,"nanchang");
        Add("free_push",Group.Other,"推牌",null,"free");
        Add("exchange_three",Group.Other,"确认",null,null);
        Add("exchange_skip",Group.Cancel,"不换",null,null,"changsha_no_exchange");
        Add("changsha_exchange_six",Group.Other,"确认",null,"changsha");
        Add("changsha_exchange_again",Group.Other,"再换一轮",null,"changsha");
        Add("xueliu_throw_three",Group.Other,"提交弃牌",null,"sichuan");

        // Same behaviour, different rule wording. Styles and localized overrides stay with the ID.
        byId["riichi"].forms.Add(new Form("duocai","立直","立直"));
        byId["report_ready"].forms.Add(new Form("shanxi","报听","听"));
        byId["gang"].forms.Add(new Form("changsha","开杠","开杠"));
        byId["angang"].forms.Add(new Form("changsha","开杠","开杠"));
        byId["jiagang"].forms.Add(new Form("changsha","开杠","开杠"));
        byId["angang"].forms.Add(new Form("wuhan","杠","杠"));
        byId["buhua"].forms.Add(new Form("wuhan",null,"杠"));
        byId["buhua"].forms.Add(new Form("jiujiang","补发财","补发财"));
        byId["hu"].forms.Add(new Form("riichi","荣","荣"));
        byId["hu"].forms.Add(new Form("free","和牌","和牌"));
        byId["hu_self"].forms.Add(new Form("riichi","自摸","自摸"));
        byId["hu_self"].forms.Add(new Form("guobiao","和","和"));
        byId["hu_self"].forms.Add(new Form("hongque","和","和"));
        byId["hu_self"].forms.Add(new Form(NewChineseGameState.SubRule,"自摸","和"));
        byId["hu_self"].forms.Add(new Form("free","自摸","自摸"));
        byId["chi"].forms.Add(new Form("hongque","吃","吃"));
        byId["peng"].forms.Add(new Form("hongque","碰","碰"));
        byId["gang"].forms.Add(new Form("hongque","杠","杠"));
        byId["jiuzhongjiupai"].forms.Add(new Form("duocai","九种九牌",null));
    }

    public static Action Find(string id) => id != null && byId.TryGetValue(id, out var action) ? action : null;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    static readonly HashSet<string> missingPresentations = new HashSet<string>(StringComparer.Ordinal);
#endif
    [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
    internal static void ReportMissing(string presentation, string rule, string word) {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (string.IsNullOrEmpty(word)) return;
        int separator = word.IndexOf(':');
        string family = separator < 0 ? word : word.Substring(0, separator);
        if (missingPresentations.Add(presentation + "/" + rule + "/" + family))
            UnityEngine.Debug.LogWarning($"[TableActionCatalog] {rule} 的{presentation}尚未登记，实际动作词为 {word}");
#endif
    }

    // A flower frame includes the physical tile in both live play and replays.
    public static string ReplacementWord(string word, string rule, int? tile) {
        if (word != "buhua" || !tile.HasValue) return word;
        const int malaysiaFlyTile = 81;
        if (rule == "malaysia" && tile == malaysiaFlyTile) return "malaysia_fly";
        if (rule == "vietnamese" && Array.IndexOf(VietnameseShape.Jokers, tile.Value) >= 0) return "vn_replace";
        return word;
    }

    public static string MeldAnnouncement(string word, string rule, int[] mask) =>
        word == "angang" && rule == "xiangshan" && mask?.Length == 8 &&
        mask[0] == 2 && mask[2] == 0 && mask[4] == 0 && mask[6] == 2
            ? "xiangshan_visible_kong" : word;

    // The optional source caption is the rule's ORIGINAL, pre-localization wording. Only words
    // explicitly varying with rule state consult it, e.g. hu_self inside Hangzhou's ten-winds window.
    public static Action Resolve(string word, string rule, string sourceCaption = null, string qualifier = null) {
        if (string.IsNullOrEmpty(word)) return null;
        switch (word) {
            case "riichi": case "riichi_cut":
                if (rule == "guizhou" && qualifier == "hard_ready") return byId["baoting_initial"];
                if (rule == "hongkong" && qualifier == "heaven" && (sourceCaption == "叮" || sourceCaption == "叮牌")) return byId["ding_initial"];
                if (rule == "shanghai") return byId["knock_ready"];
                if (rule == "hongkong" && (sourceCaption == "叮" || sourceCaption == "叮牌")) return byId["ding"];
                return byId[string.IsNullOrEmpty(rule) || rule == "riichi" || rule == "duocai" ? "riichi" : "report_ready"];
            case "hu_self" when rule == "hangzhou" && sourceCaption == "十风和": return byId["hangzhou_ten_winds"];
            case "youjin" when rule == "fuzhou" && sourceCaption == "二游": return byId["second_youjin"];
            case "jiuzhongjiupai" when rule == "classical": return byId["jiulaofenghui"];
        }
        if (byWord.TryGetValue(word, out var found)) return found;
        int separator = word.IndexOf(':');
        if (separator < 0) return null;
        if (ChangshaExchangeSixActions.TryGetPresentationAction(word,out var changshaWord))
            return byWord.TryGetValue(changshaWord,out var declared)?declared:null;
        string prefix = word.Substring(0, separator);
        switch (prefix) {
            case "duocai_group":
                return byWord.TryGetValue(word.Substring(separator+1),out var meld)?meld:null;
            case "duocai_choice":
                string choice = DuocaiGameState.Active?.FindMeldChoice(word.Substring(separator+1))?.action;
                return choice != null && byWord.TryGetValue(choice,out var selectedMeld) ? selectedMeld : null;
            case "malaysia_chi": return byId["chi"];
            case "malaysia_peng": return byId["peng"];
            case "malaysia_redeem": return byId["malaysia_redeem"];
            case "hongque_kong": return byId["gang"];
            case "hongque_win": return byId["hu_self"];
            case "hongque_group": case "hongque_claim":
                // The rule resolves dynamic candidate IDs to a known kind before display.
                string kind = prefix == "hongque_group" ? word.Substring(separator+1) : HongqueActionWords.CandidateKind(word.Substring(separator+1));
                if (kind == "triplet") return byId["peng"];
                if (kind == "sequence") return byId["chi"];
                if (kind == "rainbow") return byId["hongque_rainbow"];
                if (kind == "double") return byId["hongque_double"];
                if (kind == "kong") return byId["gang"];
                if (kind == "win") return byId["hu"];
                break;
        }
        return null;
    }
}
