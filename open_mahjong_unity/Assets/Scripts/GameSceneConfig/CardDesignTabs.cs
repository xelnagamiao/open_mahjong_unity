using UnityEngine;
using UnityEngine.UI;

/// <summary>只聚合原面板；样式、设置值和上传事件仍由原组件管理。</summary>
public sealed class CardDesignTabs : MonoBehaviour
{
    [SerializeField] private GameObject faceDesignRoot;
    [SerializeField] private GameObject cardDesignRoot;
    [SerializeField] private Button[] faceTabs;
    [SerializeField] private Button[] cardTabs;
    [SerializeField] private CardFaceConfigPanel facePanel;
    [SerializeField] private CardFaceBackgroundPanel backgroundPanel;
    [SerializeField] private CardBackConfigPanel backPanel;
    [SerializeField] private CardEdgePanel edgePanel;
    [SerializeField] private GameObject handImagesPage;
    [SerializeField] private GameObject tableFacePage;
    [SerializeField] private GameObject cardModelPreview;
    [SerializeField] private CardFaceScrollLayout scrollLayout;
    [SerializeField] private CardDesignScrollLayout cardScrollLayout;
    [SerializeField] private Button[] exportPackButtons;
    [SerializeField] private Button[] downloadPackButtons;

    private int faceTab;
    private int cardTab;
    public event System.Action PageChanged;
    public event System.Action<bool> PanelShown;
    public int SelectedFaceTab => faceTab;
    public int SelectedCardTab => cardTab;

    private void Awake()
    {
        if (exportPackButtons != null) foreach (var button in exportPackButtons) if (button != null)
            button.onClick.AddListener(ExportPack);
        if (downloadPackButtons != null) foreach (var button in downloadPackButtons) if (button != null)
            button.onClick.AddListener(() => {
                var font = button.GetComponentInChildren<TMPro.TMP_Text>(true)?.font;
                var familyPreview = GetComponentInChildren<CardFaceFamilyPreview>(true);
                string initialKind = familyPreview != null && familyPreview.IsShowingHongque
                    ? CardPackBrowser.KindHongque : CardPackBrowser.KindStandard;
                CardPackBrowser.Open(transform, font, facePanel.ImportZip,
                    (bytes, fileName) => HongqueTilePackLibrary.ImportWithDialog(transform, font, bytes, fileName),
                    initialKind);
            });
        for (int i = 0; i < faceTabs.Length; i++) {
            int tab = i;
            faceTabs[i].onClick.AddListener(() => ShowFace(tab));
        }
        for (int i = 0; i < cardTabs.Length; i++) {
            int tab = i;
            cardTabs[i].onClick.AddListener(() => ShowCard(tab));
        }
    }
    public void ExportPack()
    {
        foreach (var panel in GetComponentsInChildren<SingleTileAdjustmentPanel>(true)) panel.Close();
        Card3DPresetLibrary.Instance?.Flush();
        HandSurfaceLibrary.EnsureReady(() => CardPackExporter.Export(CardPackFileSave.Save, SceneConfigUi.ShowTip));
    }

    public void ShowFace(int tab)
    {
        ShowFace(tab, false);
    }

    public void RestoreFace() => ShowFace(faceTab, true);

    private void ShowFace(int tab, bool preserveSelection)
    {
        if (scrollLayout != null) {
            PageChanged?.Invoke();
            faceTab = 0;
            cardDesignRoot.SetActive(false);
            tableFacePage.SetActive(false);
            handImagesPage.SetActive(false);
            faceDesignRoot.SetActive(true);
            facePanel.ShowPanel();
            backgroundPanel.ShowPanel();
            scrollLayout.Show(preserveSelection);
            PanelShown?.Invoke(true);
            return;
        }
        // Keep existing direct callers of the former third face tab working.
        if (tab == 2) { ShowTableBackground(); return; }
        PageChanged?.Invoke();
        faceTab = Mathf.Clamp(tab, 0, faceTabs.Length - 1);
        cardDesignRoot.SetActive(false);
        facePanel.gameObject.SetActive(false);
        backgroundPanel.gameObject.SetActive(false);
        handImagesPage.SetActive(faceTab == 1);
        tableFacePage.SetActive(false);
        faceDesignRoot.SetActive(true);
        if (faceTab == 0) {
            if (preserveSelection) facePanel.RestorePanel();
            else facePanel.ShowPanel();
        }
        else { backgroundPanel.ShowPanel(); backgroundPanel.RefreshSolidColorUi(); }
        Select(faceTabs, faceTab);
        PanelShown?.Invoke(true);
    }

    public void ShowCard(int tab)
    {
        PageChanged?.Invoke();
        if (cardScrollLayout != null) {
            cardTab = 0;
            faceDesignRoot.SetActive(false);
            handImagesPage.SetActive(false);
            cardDesignRoot.SetActive(true);
            tableFacePage.SetActive(true);
            backgroundPanel.ShowPanel();
            backgroundPanel.RefreshSolidColorUi();
            backPanel.ShowPanel();
            backPanel.ReloadSaved();
            edgePanel.gameObject.SetActive(true);
            edgePanel.ReloadSaved();
            cardModelPreview.SetActive(true);
            cardScrollLayout.Show();
            PanelShown?.Invoke(false);
            return;
        }
        cardTab = Mathf.Clamp(tab, 0, cardTabs.Length - 1);
        faceDesignRoot.SetActive(false);
        backgroundPanel.HidePanel();
        handImagesPage.SetActive(false);
        backPanel.gameObject.SetActive(false);
        edgePanel.gameObject.SetActive(false);
        cardDesignRoot.SetActive(true);
        tableFacePage.SetActive(cardTab == 2);
        // All card tabs share this preview; keep its render resources alive while switching.
        cardModelPreview.SetActive(true);
        if (cardTab == 0) backPanel.ShowPanel();
        else if (cardTab == 1) edgePanel.gameObject.SetActive(true);
        else { backgroundPanel.ShowPanel(); backgroundPanel.RefreshSolidColorUi(); }
        Select(cardTabs, cardTab);
        PanelShown?.Invoke(false);
    }

    public void ShowTableBackground() => ShowCard(2);

    public void HidePanels()
    {
        PageChanged?.Invoke();
        faceDesignRoot.SetActive(false);
        cardDesignRoot.SetActive(false);
        backgroundPanel.HidePanel();
        handImagesPage.SetActive(false);
        tableFacePage.SetActive(false);
    }

    public void TrimPreviewPools()
    {
        scrollLayout?.TrimPreviewPools();
        cardModelPreview?.GetComponent<CardDesignModelPreview>()?.ReleasePreviewResources();
    }

    public void RefreshPanel()
    {
        if (faceDesignRoot.activeSelf) RestoreFace();
        else if (cardDesignRoot.activeSelf) ShowCard(cardTab);
    }

    private static void Select(Button[] buttons, int index)
    {
        // 与原「标准麻将牌 / 虹雀麻将牌」标签完全相同的颜色和点击方式。
        for (int i = 0; i < buttons.Length; i++)
            SceneConfigUi.SetButtonSelected(buttons[i], i == index);
    }
}
