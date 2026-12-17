public static class DecisionButtonLettering {
    public static string Caption(string source, string rule, AppLanguage language) {
        string localized = PlatformText.GetContextual(source, rule, language);
        localized = ActionEffectRegistry.LocalizeShort(source, localized, language);
        return ShortButtonCaption(localized, language).Replace("\r", "").Replace("\n", "");
    }

    public static string WrapEnglish(string caption) {
        if (caption.Contains("\n")) return caption;
        int split = -1;
        for (int i = 1; i < caption.Length - 1; i++) {
            if (caption[i] == ' ' && (split < 0 || System.Math.Abs(2 * i - caption.Length) < System.Math.Abs(2 * split - caption.Length)))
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
