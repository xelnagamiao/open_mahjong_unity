using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 立直/报听选牌模式控制：进入后隐藏其他操作按钮容器，仅显示「返回」按钮，
/// 自家手牌按 selfRiichiCandidateCuts 限制可点（不可立直的切牌变暗）；
/// 合法手牌共用普通切牌的点击确认设置，确认后发送 riichi_cut；点击返回回到普通切牌状态；
/// TurnClock 在自家行动结束/超时/清空操作时统一退出选牌模式。
/// </summary>
public class RiichiCutSelectionController : MonoBehaviour {
    public static RiichiCutSelectionController Instance { get; private set; }

    [SerializeField] private GameObject riichiCutPanelRoot;
    [SerializeField] private Button backButton;

    public bool IsActive { get; private set; }
    private string backButtonOriginalText;

    private void Awake() {
        if (Instance != null && Instance != this) {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        if (riichiCutPanelRoot != null) riichiCutPanelRoot.SetActive(false);
        if (backButton != null) backButton.onClick.AddListener(ExitRiichiCutMode);
    }

    public void EnterRiichiCutMode() {
        if (IsActive) return;
        // 旧场景的取消面板可能没有按钮或引用；进入选牌前补齐并绑定本地返回操作。
        if (backButton == null && riichiCutPanelRoot != null) {
            backButton = riichiCutPanelRoot.GetComponentInChildren<Button>(true);
            if (backButton == null) {
                backButton = GameCanvas.Instance.CreateReadyCancelButton(riichiCutPanelRoot.transform);
            }
        }
        if (backButton != null) {
            backButton.onClick.RemoveListener(ExitRiichiCutMode);
            backButton.onClick.AddListener(ExitRiichiCutMode);
        }
        HandCardSelectionController.Instance.DisarmAll();
        TileCard.ClearPendingPointerState();
        IsActive = true;
        GameCanvas.Instance.SetActionButtonContainerVisible(false);
        if (riichiCutPanelRoot != null) riichiCutPanelRoot.SetActive(true);
        // 族改了报听用语（台麻"报听"）时同步改返回按钮；缺省"取消立直"由场景文案决定。
        string cancelText = RuleRegistry.Current?.ActionCaption?.Invoke("riichi_cut_cancel");
        if (backButton != null) {
            TMP_Text label = backButton.GetComponentInChildren<TMP_Text>(true);
            if (label != null) {
                if (cancelText != null) {
                    backButtonOriginalText = label.text;
                    label.text = cancelText;
                }
                ActionButtonB01bVisual.Apply(backButton, label, "riichi_cut_cancel", label.text);
            }
        }
        GameCanvas.Instance.RefreshHandTileSelectability();
    }

    public void ExitRiichiCutMode() {
        if (!IsActive) return;
        // 取消、超时或行动结束都不能将候选牌的第一次点击带到普通切牌/下次询问。
        HandCardSelectionController.Instance.DisarmAll();
        TileCard.ClearPendingPointerState();
        IsActive = false;
        if (riichiCutPanelRoot != null) riichiCutPanelRoot.SetActive(false);
        if (backButtonOriginalText != null && backButton != null) {
            TMP_Text label = backButton.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.text = backButtonOriginalText;
            backButtonOriginalText = null;
        }
        GameCanvas.Instance.SetActionButtonContainerVisible(true);
        GameCanvas.Instance.RefreshHandTileSelectability();
    }
}
