public static class TableActionVoice {
    public static string Key(TableActionCatalog.Action action,string rule,string caption, string supplementalPrefix = "", RuleManifest manifest = null) {
        string id=action.Id;
        switch(id){
            case "xiangshan_visible_kong":return "gang";
            case "four_seas_bury":return id;
            case "kawuxing_liangdao":return null;
            case "knock_ready":return "ting";
            case "ding":case "ding_initial":return "ding";
            case "baoting_initial":return "tianting";
            case "riichi":return "riichi";
        }
        string wire=id=="chi"?"chi_left":id=="report_ready"?"riichi":id;
        if (manifest == null && !string.IsNullOrEmpty(rule))
            manifest = GameRecordManager.ResolveActionRuleManifest(rule);
        string ruleVoice=manifest?.ActionVoice?.Invoke(wire);
        if(!string.IsNullOrEmpty(ruleVoice))return ruleVoice;
        switch(id){
            case "chi":case "peng":case "gang":case "nuki":case "tianting":return id;
            case "angang":case "jiagang":case "buzhang":case "declare_kan":
            case "cc_special":case "cc_added":case "sy_xi":case "sy_wind":return "gang";
            case "report_ready":return caption=="听"?"ting":"baoting";
            case "hu":return rule=="riichi"?"rong":"hu";
            case "hu_self":return caption=="和"?"hu":"zimo";
            case "hu_flower":case "hu_special":return "zimo";
            case "hun_gang":case "hangzhou_ten_winds":case "sanjin":
            case "fuzhou_flower_win":case "qiangjin":return "hu";
            case "hangzhou_piao":return "piao";
            case "hongque_supplement":return "bupai";
            case "buhua":return caption=="杠"?"gang":"buhua";
            case "vn_replace":case "malaysia_fly":return "buhua";
            default:return supplementalPrefix+id;
        }
    }

}
