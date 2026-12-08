using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The same, unscaled composition is used by seats, swatches and the drag image.
public sealed class TableActionEffectView : MonoBehaviour {
    public const float Width=460, Height=172.5f;
    public Image backing,edge,face;
    public TMP_Text label;
    static readonly System.Collections.Generic.Dictionary<TMP_FontAsset,Material> brushInks=new System.Collections.Generic.Dictionary<TMP_FontAsset,Material>();

    public static TableActionEffectView Create(Transform parent,string name,float scale){
        var node=new GameObject(name,typeof(RectTransform),typeof(Image),typeof(TableActionEffectView));
        var view=node.GetComponent<TableActionEffectView>();
        var rect=(RectTransform)node.transform;
        rect.SetParent(parent,false);rect.sizeDelta=new Vector2(Width,Height);
        rect.localScale=Vector3.one*scale;
        view.backing=node.GetComponent<Image>();view.backing.raycastTarget=false;
        view.edge=Layer(rect,"字边");view.face=Layer(rect,"字面");
        view.label=new GameObject("题字",typeof(RectTransform),typeof(TextMeshProUGUI)).GetComponent<TMP_Text>();
        var caption=view.label;caption.rectTransform.SetParent(rect,false);
        caption.rectTransform.sizeDelta=new Vector2(239,97);caption.rectTransform.anchoredPosition=new Vector2(0,-1);
        caption.alignment=TextAlignmentOptions.MidlineGeoAligned;
        caption.fontWeight=FontWeight.Regular;caption.enableAutoSizing=true;caption.fontSizeMin=9;
        caption.richText=false;caption.raycastTarget=false;caption.lineSpacing=-9;
        return view;
    }
    static Image Layer(RectTransform parent,string name){
        var im=new GameObject(name,typeof(RectTransform),typeof(Image)).GetComponent<Image>();
        var r=im.rectTransform;r.SetParent(parent,false);r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;
        r.offsetMin=r.offsetMax=Vector2.zero;im.raycastTarget=false;return im;
    }
    static Material BrushInk(TMP_FontAsset font){
        if(!font || !font.material) return null;
        if(!brushInks.TryGetValue(font,out var brushMaterial) || !brushMaterial){
            try{
                brushInks[font]=brushMaterial=new Material(font.material);
                brushMaterial.SetColor("_OutlineColor",new Color32(38,35,43,255));
                brushMaterial.SetFloat("_OutlineWidth",.17f);brushMaterial.EnableKeyword("UNDERLAY_ON");
                brushMaterial.SetColor("_UnderlayColor",new Color32(38,35,43,220));
                brushMaterial.SetFloat("_UnderlayOffsetY",-.45f);
            }catch(System.Exception ex){
                Debug.LogWarning($"[TableActionEffectView] BrushInk material failed for '{font.name}': {ex.Message}");
                return font.material;
            }
        }
        return brushMaterial;
    }
    void PlaceLettering(Image layer, Vector2? size, Vector2 center){
        var rect = layer.rectTransform;
        if (size.HasValue) {
            rect.anchorMin = rect.anchorMax = Vector2.one * .5f;
            rect.sizeDelta = size.Value;
            rect.anchoredPosition = center;
        } else {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }
    public void Bind(Sprite plate,Sprite outline,Sprite lettering,string text,AppLanguage language,Color ink,Color ground,
        Vector2? size = null, Vector2 center = default){
        backing.sprite=plate;edge.enabled=face.enabled=lettering;label.gameObject.SetActive(!lettering);
        if(lettering){
            edge.sprite=outline;face.sprite=lettering;
            PlaceLettering(edge, size, center);
            PlaceLettering(face, size, center);
        }
        else{
            bool chinese=language==AppLanguage.SimplifiedChinese||language==AppLanguage.TraditionalChinese;
            var font=TableCaptionFont.For(language,text);
            if(!font || !font.material) font=PlatformTypography.ChineseRegular;
            if(!font || !font.material) font=TMP_Settings.defaultFontAsset;
            if(font) TableCaptionFont.ReportMissing(font,text,language);
            if(font){
                label.font=font;
                var mat=chinese?BrushInk(font):font.material;
                if(mat) label.fontSharedMaterial=mat;
            }
            bool cjkCaption=(chinese||language==AppLanguage.Japanese) && PlatformTypography.HasCjk(text);
            float scale=cjkCaption && text.Length==2 ? .88f : cjkCaption && text.Length==3 ? .93f : 1f;
            label.rectTransform.localScale=Vector3.one*scale;
            label.fontSizeMax=chinese?90:64;
            label.textWrappingMode=chinese?TextWrappingModes.NoWrap:TextWrappingModes.Normal;
            label.text=text;
        }
        Tint(ink,ground,1);
    }
    public void Tint(Color ink,Color ground,float light){
        var shade=new Color(light,light,light,1);
        backing.color=ground*shade;edge.color=shade;face.color=label.color=ink*shade;
    }
}
