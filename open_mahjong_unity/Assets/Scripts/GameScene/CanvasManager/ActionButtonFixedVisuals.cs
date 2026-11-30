using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class GameCanvas {
    void ApplyFixedActionVisualButtons() {
        ApplyFixed(dingqueWanButton,"万");
        ApplyFixed(dingqueBingButton,"筒");
        ApplyFixed(dingqueTiaoButton,"条");
    }
    static void ApplyFixed(Button button,string caption) {
        if (!button) return;
        var label=button.GetComponentInChildren<TMP_Text>(true);
        if(label) ActionButtonB01bVisual.Apply(button,label,null,caption);
    }
}
