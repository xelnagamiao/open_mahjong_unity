using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>固定官方牌组的设置预览；使用明确的资源系列，避免不同规则的牌号碰撞。</summary>
public sealed partial class CardFaceFamilyPreview : MonoBehaviour
{
    public enum Source { Hongque, Singapore, Malaysia, Vietnamese, Duocai }
    [Serializable] public sealed class Entry {
        public Source source;
        public int id;
        public CardFacePreviewSlot slot;
        public CardFacePreviewSlot tableSlot;
        public Vector2 handPosition, tablePosition;
    }
    public GameObject settings, previewRoot;
    public GameObject[] standardPreviewGroups;
    public RectTransform hongqueContent, expandedContent;
    public Entry[] hongqueEntries, expandedEntries;
    public CardFacePreviewSlot hongqueHandTemplate, hongqueTableTemplate, expandedHandTemplate, expandedTableTemplate;
    public ScrollRect scroll;
    public ScrollRect tableScroll;
    public RectTransform hongqueTableContent, expandedTableContent;
    public CardFaceLayoutPresentation.Row[] handRows, tableRows;
    public Button standardOption, handButton, tableButton;
    public TMP_Text optionLabel, previewTitle;
    public Image optionBackground, optionArtwork;
    public SingleTileAdjustmentPanel tileEditor;
    public CardFacePreviewReadingArea readingArea;
    int family;
    string editingPack;
    bool handDirty, tableDirty, refreshing;
    float handSaveAt, tableSaveAt;
    float extraSettingsHeight;
    readonly Dictionary<string, Button> hongqueCustomButtons = new Dictionary<string, Button>(StringComparer.Ordinal);
    readonly List<(RectTransform rect, float baseY)> shiftedSettingsChildren = new List<(RectTransform, float)>();
    bool capturedBasePositions;
    Button hongqueRenameButton, hongqueDeleteButton;
    HandSurfaceNameDialog hongqueNameDialog;
    MessagePrefab hongqueDeleteConfirmation;
    public float PreferredContentHeight => 706f + extraSettingsHeight;
    public bool IsShowingHongque => isActiveAndEnabled && family == 1;

    void Awake() {
        standardOption.onClick.AddListener(OnStandardOptionClicked);
        BindRows(handRows, false); BindRows(tableRows, true);
    }
    void OnStandardOptionClicked() {
        if (family == 1) {
            HongqueTilePackLibrary.SelectPack(HongqueTilePackLibrary.DefaultPackId, null, SceneConfigUi.ShowTip);
            return;
        }
        Refresh();
    }
    void OnHongquePackChanged() {
        FixedFacePack.ClearHongquePreviewCache();
        Refresh();
    }
    void OnEnable() {
        TileFaceResolver.OnPackChanged += Refresh;
        HandSurfaceLibrary.Changed += Refresh;
        HongqueTileVisual.OnPackChanged += OnHongquePackChanged;
        HongqueTilePackLibrary.Changed += OnHongquePackChanged;
        if (readingArea) readingArea.scroll.onValueChanged.AddListener(OnPreviewScrolled);
    }
    void OnDisable() {
        if (readingArea) readingArea.scroll.onValueChanged.RemoveListener(OnPreviewScrolled);
        TileFaceResolver.OnPackChanged -= Refresh;
        HandSurfaceLibrary.Changed -= Refresh;
        HongqueTileVisual.OnPackChanged -= OnHongquePackChanged;
        HongqueTilePackLibrary.Changed -= OnHongquePackChanged;
        if (hongqueDeleteConfirmation != null) hongqueDeleteConfirmation.CloseMessage();
        if (hongqueNameDialog != null) hongqueNameDialog.CloseWithOwner();
        Commit();
        ReleasePreview();
    }
    void OnApplicationQuit() => Commit();
    void Update() {
        if (handDirty && Time.unscaledTime >= handSaveAt) SaveGroup(false);
        if (tableDirty && Time.unscaledTime >= tableSaveAt) SaveGroup(true);
    }
    void BindRows(CardFaceLayoutPresentation.Row[] rows, bool isTable) {
        if (rows == null) return;
        FaceScaleSlider.Configure(rows[2].slider);
        for (int i = 0; i < 3; i++) {
            int axis = i;
            rows[i].slider.onValueChanged.AddListener(value => Change(isTable, axis, axis == 2 ? FaceScaleSlider.ToScale(value) * 100f : value));
            rows[i].reset.onClick.AddListener(() => {
                var value = TilePackLayoutConfig.Default(editingPack, isTable);
                Change(isTable, axis, (axis == 0 ? value.x : axis == 1 ? value.y : value.scale) * 100f);
                SaveGroup(isTable);
            });
        }
    }
    HandSurfaceLibrary.FaceLayout Group(bool isTable) => isTable ? TableFaceLayoutSettings.Get(editingPack) : HandFaceAdjustmentSettings.Get(editingPack);
    void Change(bool isTable, int axis, float percentage) {
        if (refreshing || family == 0 || string.IsNullOrEmpty(editingPack)) return;
        var value = Group(isTable);
        if (axis == 0) value.x = percentage / 100f;
        else if (axis == 1) value.y = percentage / 100f;
        else value.scale = percentage / 100f;
        if (isTable) {
            tableDirty = true; tableSaveAt = Time.unscaledTime + .3f;
            TableFaceLayoutSettings.Preview(editingPack, value);
        } else {
            handDirty = true; handSaveAt = Time.unscaledTime + .3f;
            HandFaceAdjustmentSettings.Preview(editingPack, value);
        }
    }
    void SaveGroup(bool isTable) {
        if (string.IsNullOrEmpty(editingPack)) return;
        if (isTable && tableDirty) { tableDirty = false; TableFaceLayoutSettings.Save(editingPack, Group(true)); }
        if (!isTable && handDirty) { handDirty = false; HandFaceAdjustmentSettings.Save(editingPack, Group(false)); }
    }
    void Commit() { SaveGroup(false); SaveGroup(true); }

    public void Show(int selectedFamily) {
        Commit();
        if (tileEditor != null) tileEditor.Close();
        if (selectedFamily != family) ReleasePreview();
        family = selectedFamily;
        editingPack = family == 1 ? FixedFacePack.Hongque : family == 2 ? FixedFacePack.Expanded : null;
        bool special = family != 0;
        settings.SetActive(special); previewRoot.SetActive(special);
        for (int i = 0; i < standardPreviewGroups.Length; i++) standardPreviewGroups[i].SetActive(i == 0 || !special);
        hongqueContent.gameObject.SetActive(family == 1);
        expandedContent.gameObject.SetActive(family == 2);
        scroll.content = family == 1 ? hongqueContent : expandedContent;
        scroll.StopMovement(); scroll.verticalNormalizedPosition = 1f;
        hongqueTableContent.gameObject.SetActive(family == 1);
        expandedTableContent.gameObject.SetActive(family == 2);
        tableScroll.content = family == 1 ? hongqueTableContent : expandedTableContent;
        tableScroll.StopMovement(); tableScroll.verticalNormalizedPosition = 1f;
        if (readingArea != null) readingArea.ShowFamily(family);
        Refresh();
    }

    void ReleasePreview() {
        if (family == 0) return;
        if (optionArtwork) optionArtwork.sprite = null;
        if (optionBackground) optionBackground.sprite = null;
        if (hongqueHandTemplate && readingArea) {
            foreach (var gallery in galleries) gallery?.Clear();
        } else {
            var entries = family == 1 ? hongqueEntries : expandedEntries;
            if (entries != null) foreach (var entry in entries) {
                if (entry.slot) entry.slot.ClearArtwork();
                if (entry.tableSlot) entry.tableSlot.ClearArtwork();
            }
        }
        FixedFacePack.ReleasePreview(family == 1);
    }

    void Refresh() {
        if (family == 0 || !isActiveAndEnabled || refreshing) return;
        refreshing = true;
        try {
            string selectedHongque = family == 1 ? HongqueTilePackLibrary.SelectedPackId : "";
            optionLabel.text = family == 1 ? "虹雀麻将牌(标准)" : "拓展麻将牌(标准)";
            standardOption.GetComponent<CardSurfaceOptionView>().SetSelected(family != 1 || string.IsNullOrEmpty(selectedHongque));
            RefreshRows(handRows, Group(false)); RefreshRows(tableRows, Group(true));
            var source = family == 1 ? Source.Hongque : Source.Malaysia;
            int sample = FixedFacePack.Key(source, family == 1 ? 1001 : 61);
            // The built-in Hongque option card always previews the built-in default AX1, never the custom override.
            optionArtwork.sprite = family == 1
                ? BuiltinTileSprites.Hand("hongque", "AX1")
                : FixedFacePack.Load(editingPack, sample, false);
            optionArtwork.color = Color.white;
            optionArtwork.enabled = optionArtwork.sprite != null;
            optionArtwork.gameObject.SetActive(true);
            if (family == 1) {
                optionBackground.sprite = null; optionBackground.color = Color.clear;
                TileFaceFit.ApplyStandaloneHand(optionArtwork, optionBackground.rectTransform, sample, editingPack);
            } else {
                optionBackground.color = Color.white;
                optionBackground.sprite = TileFaceResolver.LoadHandBackground();
                TileFaceFit.ApplyHandArtwork(optionArtwork, optionBackground, sample, HandSurfaceLibrary.CurrentFaceLayout, editingPack);
            }
            optionBackground.preserveAspect = true;
            RefreshHongqueCustomOptions(selectedHongque);
            if (hongqueHandTemplate && readingArea) UpdateVisibleTiles(true);
            else {
                foreach (var entry in family == 1 ? hongqueEntries : expandedEntries) {
                    int key = FixedFacePack.Key(entry.source, entry.id);
                    FixedFacePack.ApplyPreview(entry.slot, editingPack, key, false);
                    FixedFacePack.ApplyPreview(entry.tableSlot, editingPack, key, true);
                }
            }
        } finally { refreshing = false; }
    }

    void CaptureBasePositionsIfNeeded() {
        if (capturedBasePositions || standardOption == null) return;
        capturedBasePositions = true;
        var parent = standardOption.transform.parent as RectTransform;
        if (parent == null) return;
        float standardBottomY = ((RectTransform)standardOption.transform).anchoredPosition.y - ((RectTransform)standardOption.transform).rect.height;
        for (int i = 0; i < parent.childCount; i++) {
            var child = parent.GetChild(i) as RectTransform;
            if (child == null || child == standardOption.transform) continue;
            if (child.anchoredPosition.y <= standardBottomY + 4f) {
                shiftedSettingsChildren.Add((child, child.anchoredPosition.y));
            }
        }
    }

    void RefreshHongqueCustomOptions(string selectedId) {
        CaptureBasePositionsIfNeeded();
        var parent = standardOption != null ? standardOption.transform.parent as RectTransform : null;
        if (parent == null) return;

        if (family != 1) {
            foreach (var btn in hongqueCustomButtons.Values) if (btn != null) btn.gameObject.SetActive(false);
            if (hongqueRenameButton != null) hongqueRenameButton.gameObject.SetActive(false);
            if (hongqueDeleteButton != null) hongqueDeleteButton.gameObject.SetActive(false);
            ApplyExtraSettingsHeight(0f);
            return;
        }

        var stdRect = (RectTransform)standardOption.transform;
        float baseX = stdRect.anchoredPosition.x;
        float baseY = stdRect.anchoredPosition.y;
        float cellW = stdRect.rect.width > 1f ? stdRect.rect.width : 198f;
        float cellH = stdRect.rect.height > 1f ? stdRect.rect.height : 80f;
        float stepX = cellW + 8f;
        float stepY = cellH + 6f;

        var entries = HongqueTilePackLibrary.GetEntries();
        var retained = new HashSet<string>(StringComparer.Ordinal);
        var nameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < entries.Count; i++) {
            var entry = entries[i];
            retained.Add(entry.id);
            if (!hongqueCustomButtons.TryGetValue(entry.id, out var button) || button == null) {
                button = Instantiate(standardOption, parent, false);
                button.name = "HongqueCustomPack_" + entry.id;
                button.onClick = new Button.ButtonClickedEvent();
                string capturedId = entry.id;
                button.onClick.AddListener(() => HongqueTilePackLibrary.SelectPack(capturedId, null, SceneConfigUi.ShowTip));
                hongqueCustomButtons[entry.id] = button;
            }
            int slotIndex = i + 1;
            var rt = (RectTransform)button.transform;
            rt.anchorMin = stdRect.anchorMin;
            rt.anchorMax = stdRect.anchorMax;
            rt.pivot = stdRect.pivot;
            rt.sizeDelta = new Vector2(cellW, cellH);
            rt.anchoredPosition = new Vector2(baseX + (slotIndex % 3) * stepX, baseY - (slotIndex / 3) * stepY);

            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null) {
                nameCounts.TryGetValue(entry.DisplayName, out int count);
                nameCounts[entry.DisplayName] = ++count;
                label.text = entry.DisplayName + (count > 1 ? " (" + count + ")" : "");
                label.richText = false;
                label.fontStyle = FontStyles.Normal;
                label.fontWeight = FontWeight.Regular;
                label.enableAutoSizing = true;
                label.fontSizeMax = 23;
                label.fontSizeMin = 16;
                label.textWrappingMode = TextWrappingModes.Normal;
                label.overflowMode = TextOverflowModes.Ellipsis;
            }
            UpdateCustomButtonThumbnail(button, entry.id);
            var optView = button.GetComponent<CardSurfaceOptionView>();
            if (optView != null) optView.SetSelected(entry.id == selectedId);
            button.gameObject.SetActive(true);
        }

        var removed = new List<string>();
        foreach (var pair in hongqueCustomButtons) {
            if (!retained.Contains(pair.Key)) {
                if (pair.Value != null) { pair.Value.gameObject.SetActive(false); Destroy(pair.Value.gameObject); }
                removed.Add(pair.Key);
            }
        }
        foreach (string id in removed) hongqueCustomButtons.Remove(id);

        int totalCards = 1 + entries.Count;
        int extraRows = Math.Max(0, (totalCards - 1) / 3);
        bool customSelected = retained.Contains(selectedId);
        EnsureHongqueActionButtons(parent, stdRect);
        float actionRowHeight = 0f;
        if (hongqueRenameButton != null && hongqueDeleteButton != null) {
            hongqueRenameButton.gameObject.SetActive(customSelected);
            hongqueDeleteButton.gameObject.SetActive(customSelected);
            if (customSelected) {
                float actionY = baseY - (extraRows + 1) * stepY - 2f;
                PositionActionButton((RectTransform)hongqueRenameButton.transform, stdRect, baseX, actionY, 108f, 36f);
                PositionActionButton((RectTransform)hongqueDeleteButton.transform, stdRect, baseX + 118f, actionY, 108f, 36f);
                actionRowHeight = 44f;
            }
        }
        ApplyExtraSettingsHeight(extraRows * stepY + actionRowHeight);
    }

    void UpdateCustomButtonThumbnail(Button button, string packId) {
        if (button == null || optionArtwork == null || optionBackground == null) return;
        string artworkName = optionArtwork.gameObject.name;
        string bgName = optionBackground.gameObject.name;
        Image targetArtwork = null, targetBg = null;
        foreach (var img in button.GetComponentsInChildren<Image>(true)) {
            if (img.gameObject == button.gameObject) continue;
            if (img.gameObject.name == artworkName) targetArtwork = img;
            else if (img.gameObject.name == bgName) targetBg = img;
        }
        if (targetBg != null) { targetBg.sprite = null; targetBg.color = Color.clear; }
        if (targetArtwork == null) return;
        HongqueTilePackLibrary.LoadThumbnail(packId, sprite => {
            if (targetArtwork == null) return;
            targetArtwork.sprite = sprite != null ? sprite : BuiltinTileSprites.Hand("hongque", "AX1");
            targetArtwork.color = Color.white;
            targetArtwork.preserveAspect = true;
            if (targetBg != null) {
                TileFaceFit.ApplyStandaloneHand(targetArtwork, targetBg.rectTransform, FixedFacePack.Key(Source.Hongque, 1001), FixedFacePack.Hongque);
            }
        });
    }

    void EnsureHongqueActionButtons(RectTransform parent, RectTransform stdRect) {
        if (hongqueRenameButton != null && hongqueDeleteButton != null) return;
        var font = optionLabel != null ? optionLabel.font : null;
        hongqueRenameButton = CreateMiniActionButton(parent, "HongquePackRename", "重命名", font, SceneConfigUi.CardHeaderAction, RenameSelectedHongquePack);
        hongqueDeleteButton = CreateMiniActionButton(parent, "HongquePackDelete", "删除", font, new Color32(148, 52, 52, 255), ConfirmDeleteSelectedHongquePack);
    }

    static Button CreateMiniActionButton(RectTransform parent, string name, string caption, TMP_FontAsset font, Color color, UnityEngine.Events.UnityAction onClick) {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        var image = go.GetComponent<Image>();
        image.color = color;
        var button = go.GetComponent<Button>();
        button.targetGraphic = image;
        SceneConfigUi.ConfigureButtonFeedback(button, color);
        button.onClick.AddListener(onClick);
        var textGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        textGo.layer = parent.gameObject.layer;
        textGo.transform.SetParent(go.transform, false);
        var textRect = (RectTransform)textGo.transform;
        textRect.anchorMin = Vector2.zero; textRect.anchorMax = Vector2.one;
        textRect.offsetMin = textRect.offsetMax = Vector2.zero;
        var text = textGo.GetComponent<TextMeshProUGUI>();
        text.font = font; text.text = caption; text.fontSize = 20;
        text.color = Color.white; text.fontStyle = FontStyles.Normal; text.fontWeight = FontWeight.Regular;
        text.alignment = TextAlignmentOptions.Center; text.raycastTarget = false;
        return button;
    }

    static void PositionActionButton(RectTransform rt, RectTransform stdRect, float x, float y, float w, float h) {
        rt.anchorMin = stdRect.anchorMin;
        rt.anchorMax = stdRect.anchorMax;
        rt.pivot = stdRect.pivot;
        rt.sizeDelta = new Vector2(w, h);
        rt.anchoredPosition = new Vector2(x, y);
    }

    void ApplyExtraSettingsHeight(float extra) {
        extraSettingsHeight = extra;
        foreach (var item in shiftedSettingsChildren) {
            if (item.rect == null) continue;
            var pos = item.rect.anchoredPosition;
            pos.y = item.baseY - extra;
            item.rect.anchoredPosition = pos;
        }
        var scrollLayout = GetComponentInParent<CardFaceScrollLayout>();
        if (scrollLayout != null && family != 0) {
            scrollLayout.RefreshSettingsHeight(PreferredContentHeight);
        }
    }

    void RenameSelectedHongquePack() {
        string id = HongqueTilePackLibrary.SelectedPackId;
        if (string.IsNullOrEmpty(id) || hongqueNameDialog != null) return;
        string currentName = HongqueTilePackLibrary.DisplayName(id);
        hongqueNameDialog = HandSurfaceNameDialog.Open(transform, optionLabel != null ? optionLabel.font : null,
            "重命名虹雀牌面", currentName, null, (name, close, error) => {
                if (!HongqueTilePackLibrary.Rename(id, name, out var reason)) { error(reason); return; }
                close();
            });
    }

    void ConfirmDeleteSelectedHongquePack() {
        string id = HongqueTilePackLibrary.SelectedPackId;
        if (string.IsNullOrEmpty(id) || hongqueDeleteConfirmation != null || NotificationManager.Instance == null) return;
        string name = HongqueTilePackLibrary.DisplayName(id);
        hongqueDeleteConfirmation = NotificationManager.Instance.ShowConfirmation("删除虹雀牌面",
            "确定删除“" + name + "”吗？\n删除后当前虹雀牌面将恢复为官方标准牌面。",
            () => {
                HongqueTilePackLibrary.Delete(id,
                    () => SceneConfigUi.ShowTip("已删除虹雀牌面"),
                    SceneConfigUi.ShowTip);
            }, "删除", "返回");
    }

    static void RefreshRows(CardFaceLayoutPresentation.Row[] rows, HandSurfaceLibrary.FaceLayout value) {
        for (int i = 0; i < 3; i++) {
            float number = i == 0 ? value.x : i == 1 ? value.y : value.scale;
            rows[i].slider.SetValueWithoutNotify(i == 2 ? FaceScaleSlider.ToPosition(number) : number * 100f);
            rows[i].value.text = (number * 100f).ToString("0.#") + "%";
        }
    }
}
