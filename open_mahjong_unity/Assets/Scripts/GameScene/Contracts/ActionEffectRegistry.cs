using System.Collections.Generic;

// Both the player and the visual studio resolve a rule's announced wording here.
public static class ActionEffectRegistry {
    public static string Localized(TableActionCatalog.Action action,string caption,string rule,AppLanguage language){
        if(language==AppLanguage.SimplifiedChinese)return LocalizeShort(caption,caption,language);
        string text=PlatformText.GetContextual(caption,rule,language);
        text=LocalizeShort(caption,text,language);
        if(caption=="九种九牌")text=DecisionButtonLettering.ShortButtonCaption(PlatformText.Get(caption,language),language);
        if(language==AppLanguage.English){
            if(caption=="荣")text="Ron";
            if(rule=="riichi"&&action.Id=="hu_self")text="Tsumo";
            if(action.Id=="riichi")text="Riichi";
            if(text==caption&&English.TryGetValue(caption,out var fallback))text=fallback;
        }
        return text;
    }
    public static string LocalizeShort(string source,string translated,AppLanguage language){
        if(string.IsNullOrEmpty(source))return translated;
        string key=source.Replace(" + ","+").Replace("\n+","+");
        // These studio captions have a revised spelling. Keep the original lookup
        // keys for the table protocol, translations and saved button assignments.
        if(key=="明牌+报听" || key=="明牌+報聽")return ShortCaptions["明牌+报听"][(int)language];
        if(key=="起手胡" || key=="花胡"){
            if(language==AppLanguage.SimplifiedChinese || language==AppLanguage.TraditionalChinese)
                return ShortCaptions[key][(int)language];
        }
        if((translated==source || PlatformTypography.HasCjk(translated??""))
            && ShortCaptions.TryGetValue(key,out var variants))return variants[(int)language];
        return translated;
    }
    static readonly Dictionary<string,string[]> ShortCaptions=new Dictionary<string,string[]>{
        {"亮倒",new[]{"亮倒","亮倒","Open Ready","Attente ouverte","Offenes Ting","Открытое ожидание","公開聴牌","Espera abierta"}},
        {"亮暗杠",new[]{"亮暗杠","亮暗槓","Show Kong","Kong dévoilé","Kong zeigen","Показать конг","暗槓公開","Mostrar kong"}},
        {"埋牌",new[]{"埋牌","埋牌","Bury","Enfouir","Vergraben","Скрыть","伏せ牌","Enterrar"}},
        {"传牌",new[]{"传牌","傳牌","Pass a tile","Transmettre","Weitergeben","Передать","牌を渡す","Pasar ficha"}},
        {"不传",new[]{"不传","不傳","Skip","Passer","Auslassen","Пропуск","見送り","Omitir"}},
        {"明牌+报听",new[]{"明牌报听","明牌報聽","Open Ready","Annonce à main ouverte","Offenes Ting","Открытое объявление","明示聴牌","Espera abierta"}},
        {"花胡",new[]{"花和","花和","Flower wins","Victoire par les fleurs","Blumengewinn","Победа цветами","花牌和了","Victoria con flores"}},
        {"起手胡",new[]{"起手和","起手和","Initial-hand win","Victoire initiale","Gewinn mit der Anfangshand","Победа с начальной рукой","配牌和了","Victoria inicial"}},
        {"叮",new[]{"叮","叮","Ding","Ding","Ding","Дин","ディン","Ding"}},
        {"听",new[]{"听","聽","Ready","En attente","Bereit","Готовность","聴牌","En espera"}},
        {"荣",new[]{"荣","榮","Ron","Ron","Ron","Рон","ロン","Ron"}},
        {"飘",new[]{"飘","飄","Float","Mise","Einsatz","Ставка","賭け","Apuesta"}},
        {"虹",new[]{"虹","虹","Rainbow","Arc-en-ciel","Regenbogen","Радуга","虹","Arcoíris"}},
        {"双",new[]{"双","雙","Double","Double","Doppelt","Двойной","ダブル","Doble"}}
    };
    static readonly Dictionary<string,string> English=new Dictionary<string,string>{
        {"明牌 + 报听","Open Ready"},{"四喜","Four Joys"},{"闷杠","Blind Kong"},{"叮","Ding"},{"飘","Float"},
        {"虹","Rainbow"},{"双","Double"},{"十风和","Ten Winds"},{"八花齐","Eight Flowers"},{"补发财","Replace Green Dragon"},
        {"明牌","Open Hand"},{"敲牌","Declare Ready"},{"听","Ready"},{"开杠","Declare Kong"},{"起手胡","Opening Win"},
        {"和牌","Win"},{"补张","Supplement"},{"补牌","Replacement Tile"},{"花胡","Flower Win"}
    };
}
