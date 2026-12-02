using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class GameCanvas {
    void ApplyFixedActionVisualButtons() {
        ApplyFixed(dingqueWanButton,"dingque_wan","万");
        ApplyFixed(dingqueBingButton,"dingque_bing","筒");
        ApplyFixed(dingqueTiaoButton,"dingque_tiao","条");
    }
    static void ApplyFixed(Button button,string action,string caption) {
        if (!button) return;
        var label=button.GetComponentInChildren<TMP_Text>(true);
        if(label) ActionButtonB01bVisual.Apply(button,label,action,caption);
    }
}
