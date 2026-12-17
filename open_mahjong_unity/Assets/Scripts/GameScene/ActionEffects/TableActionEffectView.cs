using UnityEngine;
using UnityEngine.UI;

// The same, unscaled composition is used by seats, swatches and the drag image.
public sealed class TableActionEffectView : MonoBehaviour {
    public const float Width=460, Height=172.5f;
    public Image backing,edge,face;
    public static TableActionEffectView Create(Transform parent,string name,float scale){
        var node=new GameObject(name,typeof(RectTransform),typeof(Image),typeof(TableActionEffectView));
        var view=node.GetComponent<TableActionEffectView>();
        var rect=(RectTransform)node.transform;
        rect.SetParent(parent,false);rect.sizeDelta=new Vector2(Width,Height);
        rect.localScale=Vector3.one*scale;
        view.backing=node.GetComponent<Image>();view.backing.raycastTarget=false;
        view.edge=Layer(rect,"字边");view.face=Layer(rect,"字面");
        return view;
    }
    static Image Layer(RectTransform parent,string name){
        var im=new GameObject(name,typeof(RectTransform),typeof(Image)).GetComponent<Image>();
        var r=im.rectTransform;r.SetParent(parent,false);r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;
        r.offsetMin=r.offsetMax=Vector2.zero;im.raycastTarget=false;return im;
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
    public void Bind(Sprite plate, Sprite outline, Sprite lettering, Color ink, Color ground,
        Vector2? size = null, Vector2 center = default) {
        backing.sprite = plate;
        edge.sprite = outline;
        face.sprite = lettering;
        backing.enabled = edge.enabled = face.enabled = lettering != null;
        PlaceLettering(edge, size, center);
        PlaceLettering(face, size, center);
        Tint(ink,ground,1);
    }
    public void Tint(Color ink,Color ground,float light){
        var shade=new Color(light,light,light,1);
        backing.color=ground*shade;edge.color=shade;face.color=ink*shade;
    }
}
