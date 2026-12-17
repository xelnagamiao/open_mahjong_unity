using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Salasasa.Home
{
    [Serializable]
    public sealed class SettingsChoiceAppearance
    {
        public Color fill,border,text;
        public float borderWidth,radius;
        public SettingsShapeGraphic.Shape shape;
        public ColorBlock interaction;
        public void Apply(Button button)
        {
            button.GetComponent<SettingsShapeGraphic>().Paint(fill,border,borderWidth,shape,radius);
            button.GetComponentInChildren<TMP_Text>(true).color=text;
            button.colors=interaction;
        }
    }
    [Serializable]
    public sealed class SettingsStyleField
    {
        public string key;
        public int category,section;
        public RectTransform root,control,choices;
        public TMP_Text label,value;
        public SettingsShapeGraphic surface,inputSurface,handleSurface,rowRule,choiceSurface;
        public InkGraphic dropdownChevron;
        public Slider slider;
        public TMP_Dropdown dropdown;
        [SerializeField] bool useSegments;
        public bool UseSegments {get=>useSegments;set=>useSegments=value;}
        public Button[] options;
        public SettingsChoiceAppearance[] choiceStates;
        public RectTransform ActiveInput=>UseSegments?choices:control;
    }
    [Serializable]
    public sealed class SettingsStyleSection
    {
        public RectTransform root,header;
        public TMP_Text title;
        public SettingsShapeGraphic surface,headerSurface,rule,accent;
    }
    public sealed partial class SettingsStyleCollection : MonoBehaviour
    {
        public const string StylePreference = "SettingsCollectionStyleV2";
        public const int DefaultVariant = 1;
        public static readonly int[] DisplayVariantOrder = { 1, 0, 2 };
        public static readonly string[] StyleNames={"暖色都市","夏日学院","夜色剧场"};
        public RectTransform stage,panel,content,close,reviewStrip;
        public TMP_Text title;
        public SettingsShapeGraphic panelSurface,panelShadow,headerSurface,titleAccent,divider,reviewSurface;
        public SettingsOrnamentGraphic ornament;
        public SettingsHandOrderPreview handPreview;
        public Button[] tabs,variants;
        public SettingsStyleField[] controls;
        public SettingsStyleSection[] sections;
        public TMP_FontAsset sans,bold;
        public CompleteLobbyController lobby;
        public SettingsBakedPage[] bakedPages;
        public Transform[] themeRoots;
        public bool UsesPagePrefabs => themeRoots != null && themeRoots.Length == 3;
        public bool IsBaked => UsesPagePrefabs || (bakedPages != null && bakedPages.Length == 9);
        static readonly string[] ThemeFolders = { "WarmCity", "SummerCampus", "NightTheatre" };
        static readonly string[] CategoryNames = { "Audio", "Gameplay", "Display" };
        public static string PageResource(int variant, int category) => $"SettingsPages/{ThemeFolders[variant]}/{CategoryNames[category]}";
        public int Variant {get;private set;}
        public int Category {get;private set;}
        public bool Ready {get;private set;}
        public SettingsBakedPage CurrentPage => currentPage;
        Vector2 measuredParent;
        bool synchronizing;
        readonly SettingsBakedPage[,] instances = new SettingsBakedPage[3,3];
        readonly Dictionary<string,int> lastValues = new Dictionary<string,int>();
        SettingsBakedPage currentPage;
        bool lastMeldEditable;

        void Awake()
        {
            if (!IsBaked) throw new InvalidOperationException("Settings pages have not been baked.");
            Variant = Mathf.Clamp(PlayerPrefs.GetInt(StylePreference, DefaultVariant), 0, 2);
            if (int.TryParse(CompleteLobbyEnvironment.Value("-settings-theme"), out var choice)) Variant = Mathf.Clamp(choice, 0, 2);
            if (int.TryParse(CompleteLobbyEnvironment.Value("-settings-page"), out var pageIndex)) Category = Mathf.Clamp(pageIndex, 0, 2);
        }

        void BindPage(SettingsBakedPage page)
        {
            for (int i = 0; i < page.tabs.Length; i++)
            {
                int category = i;
                page.tabs[i].onClick.AddListener(() => SelectCategory(category));
            }
            for (int i = 0; i < page.variants.Length; i++)
            {
                int variant = i;
                page.variants[i].onClick.AddListener(() => SelectVariant(variant));
            }
            page.close.GetComponent<Button>().onClick.AddListener(() => lobby.OpenHome());
            if (page.category == 2)
            {
                var colors = page.gameObject.AddComponent<ButtonColorSettingsOverlay>();
                colors.Bind(page);
                page.gameObject.AddComponent<ActionEffectSettingsPanel>().Bind(page, colors);
            }
            foreach (var field in page.controls)
            {
                if (field.slider)
                    field.slider.onValueChanged.AddListener(value => WriteSetting(field.key, Mathf.RoundToInt(value)));
                else
                {
                    field.dropdown.onValueChanged.AddListener(value => WriteSetting(field.key, value));
                    for (int i = 0; i < field.options.Length; i++)
                    {
                        int option = i;
                        field.options[i].onClick.AddListener(() => WriteSetting(field.key, option));
                    }
                }
            }
        }

        void Start()
        {
            Ready = true;
            if (isActiveAndEnabled) RefreshLayout();
        }

        void OnEnable()
        {
            ConfigManager.GameplaySettingsChanged += SyncVisibleControls;
            RuleRegistry.CurrentChanged += SyncVisibleControls;
            if (Ready) RefreshLayout();
        }

        void OnDisable()
        {
            ConfigManager.GameplaySettingsChanged -= SyncVisibleControls;
            RuleRegistry.CurrentChanged -= SyncVisibleControls;
        }

        void OnRectTransformDimensionsChange()
        {
            if (stage && ((RectTransform)transform).rect.size != measuredParent) Fit();
        }

        void Fit(){measuredParent=((RectTransform)transform).rect.size;stage.localScale=Vector3.one*Mathf.Max(.01f,Mathf.Min(measuredParent.x/1600,measuredParent.y/832));}
        public void SelectVariant(int index)
        {
            CloseDropdowns();
            Variant = Mathf.Clamp(index, 0, 2);
            PlayerPrefs.SetInt(StylePreference, Variant);
            if (isActiveAndEnabled && Ready) RefreshLayout();
        }

        public void SelectCategory(int index)
        {
            CloseDropdowns();
            Category = Mathf.Clamp(index, 0, 2);
            if (isActiveAndEnabled && Ready) RefreshLayout();
        }

        void CloseDropdowns()
        {
            if (currentPage)
                foreach (var view in currentPage.controls)
                    if (view.dropdown) view.dropdown.Hide();
        }

        internal static void LayoutPageFields(SettingsBakedPage page)
        {
            if (!page || page.controls == null || page.sections == null || !page.content) return;

            var originalSectionPositions = page.sections
                .Select(section => section.root.anchoredPosition)
                .ToArray();
            page.authoredControlPositions ??= new Dictionary<int, Vector2>();
            foreach (var field in page.controls)
                if (field.root && !page.authoredControlPositions.ContainsKey(field.root.GetInstanceID()))
                    page.authoredControlPositions.Add(field.root.GetInstanceID(), field.root.anchoredPosition);
            page.authoredSectionBottomPadding ??= MeasureSectionBottomPadding(page);
            var fieldRoots = new HashSet<RectTransform>(page.controls
                .Where(field => field.root)
                .Select(field => field.root));
            var fieldKeys = new HashSet<string>(page.controls.Select(field => field.key));
            foreach (var section in page.sections)
            {
                for (int i = 0; i < section.root.childCount; i++)
                {
                    var child = section.root.GetChild(i);
                    if (fieldRoots.Contains(child as RectTransform)
                        || !child.TryGetComponent<SettingsHintTarget>(out var hint)
                        || string.IsNullOrEmpty(hint.key)) continue;
                    child.gameObject.SetActive(fieldKeys.Contains(hint.key));
                }
            }

            var fieldsBySection = page.controls
                .Where(field => field.category == page.category)
                .GroupBy(field => field.section)
                .ToDictionary(group => group.Key, group => group.ToArray());

            for (int i = 0; i < page.sections.Length; i++)
            {
                var section = page.sections[i];
                if (page.actionEffectsSection && section.root == page.actionEffectsSection)
                {
                    section.root.gameObject.SetActive(true);
                    continue;
                }
                var fields = fieldsBySection.TryGetValue(i, out var sectionFields)
                    ? sectionFields
                        .OrderByDescending(field => page.authoredControlPositions[field.root.GetInstanceID()].y)
                        .ThenBy(field => page.authoredControlPositions[field.root.GetInstanceID()].x)
                        .ToArray()
                    : Array.Empty<SettingsStyleField>();
                var preview = page.handPreview && page.handPreview.transform.parent == section.root
                    ? page.handPreview.GetComponent<RectTransform>()
                    : null;
                bool hasAccessory = preview
                    || IsWithin(page.actionEffectsSection, section.root)
                    || IsWithin(page.buttonSamples, section.root)
                    || IsWithin(page.countdownSample, section.root)
                    || page.countdownProgress && IsWithin((RectTransform)page.countdownProgress.transform, section.root);
                float topPadding = (section.header ? section.header.rect.height : 32) + 6;

                if (!section.root || fields.Any(field => !field.root)) continue;
                if (fields.Length == 0 && !hasAccessory)
                {
                    section.root.gameObject.SetActive(false);
                    section.root.sizeDelta = new Vector2(section.root.sizeDelta.x, 0);
                    continue;
                }

                section.root.gameObject.SetActive(true);
                if (fields.Length == 0)
                {
                    LayoutAccessoryOnlySection(section, topPadding: section.header ? section.header.rect.height + 6 : 38);
                    continue;
                }

                float sectionWidth = section.root.rect.width;
                float fieldWidth = fields.Max(field => field.root.rect.width);
                int columns = Mathf.Max(1, Mathf.RoundToInt((sectionWidth + 12) / (fieldWidth + 12)));
                float rowHeight = fields.Max(field => field.root.rect.height);
                const float rowGap = 4;
                const float columnGap = 12;
                int rowCount = Mathf.CeilToInt(fields.Length / (float)columns);
                float gridHeight = topPadding + rowCount * rowHeight + (rowCount - 1) * rowGap;
                float cellWidth = (sectionWidth - (columns - 1) * columnGap) / columns;
                float existingGridBottom = fields
                    .Select(field => -field.root.anchoredPosition.y + field.root.rect.height * field.root.pivot.y)
                    .DefaultIfEmpty(topPadding)
                    .Max();
                float existingAccessoryBottom = 0;
                var fieldRootSet = new HashSet<RectTransform>(fields.Select(field => field.root));
                for (int childIndex = 0; childIndex < section.root.childCount; childIndex++)
                {
                    var child = section.root.GetChild(childIndex) as RectTransform;
                    if (!child || fieldRootSet.Contains(child) || child == section.surface.rectTransform
                        || child == section.header || child == section.rule.rectTransform
                        || child == section.accent.rectTransform || !child.gameObject.activeSelf) continue;
                    existingAccessoryBottom = Mathf.Max(existingAccessoryBottom,
                        -child.anchoredPosition.y + child.rect.height * child.pivot.y);
                }
                float accessoryShift = gridHeight - existingGridBottom;
                float accessoryBottom = 0;
                for (int childIndex = 0; childIndex < section.root.childCount; childIndex++)
                {
                    var child = section.root.GetChild(childIndex) as RectTransform;
                    if (!child || fieldRootSet.Contains(child) || child == section.surface.rectTransform
                        || child == section.header || child == section.rule.rectTransform
                        || child == section.accent.rectTransform || child == preview
                        || !child.gameObject.activeSelf) continue;
                    var position = child.anchoredPosition;
                    position.y -= accessoryShift;
                    child.anchoredPosition = position;
                    accessoryBottom = Mathf.Max(accessoryBottom,
                        -position.y + child.rect.height * child.pivot.y);
                }
                if (preview) accessoryBottom = Mathf.Max(accessoryBottom, gridHeight + 8 + preview.rect.height);
                float sectionHeight = Mathf.Max(gridHeight, accessoryBottom) + page.authoredSectionBottomPadding[i];

                for (int fieldIndex = 0; fieldIndex < fields.Length; fieldIndex++)
                {
                    var field = fields[fieldIndex];
                    field.root.SetParent(section.root, false);
                    field.root.gameObject.SetActive(true);
                    Place(field.root,
                        fieldIndex % columns * (cellWidth + columnGap),
                        topPadding + fieldIndex / columns * (rowHeight + rowGap),
                        cellWidth,
                        rowHeight);
                }

                if (preview)
                    Place(preview, 0, gridHeight + 8, sectionWidth, preview.rect.height);

                section.root.sizeDelta = new Vector2(section.root.sizeDelta.x, sectionHeight);
                Place(section.surface.rectTransform, 0, topPadding, sectionWidth, sectionHeight - topPadding);
            }

            var orderedSections = page.sections
                .Select((section, index) => new { section, index })
                .OrderByDescending(item => originalSectionPositions[item.index].y)
                .ToArray();
            float nextSectionTop = 0;
            foreach (var item in orderedSections)
            {
                if (!item.section.root.gameObject.activeSelf) continue;
                var rect = item.section.root;
                rect.anchoredPosition = new Vector2(originalSectionPositions[item.index].x, -nextSectionTop);
                nextSectionTop += rect.rect.height + 16;
            }

            float contentHeight = Mathf.Max(0, nextSectionTop - 16);
            page.content.sizeDelta = new Vector2(page.content.sizeDelta.x, contentHeight);
            ResizePageFrame(page, contentHeight);
        }

        static bool IsWithin(RectTransform rect, RectTransform parent)
            => rect && parent && (rect == parent || rect.IsChildOf(parent));

        static float[] MeasureSectionBottomPadding(SettingsBakedPage page)
        {
            var result = new float[page.sections.Length];
            for (int i = 0; i < page.sections.Length; i++)
            {
                var section = page.sections[i];
                if (page.actionEffectsSection && section.root == page.actionEffectsSection) continue;
                var fields = page.controls.Where(field => field.category == page.category && field.section == i).ToArray();
                float gridBottom = fields
                    .Where(field => field.root)
                    .Select(field => -field.root.anchoredPosition.y + field.root.rect.height * field.root.pivot.y)
                    .DefaultIfEmpty(0)
                    .Max();
                float accessoryBottom = 0;
                var fieldRoots = new HashSet<RectTransform>(fields.Where(field => field.root).Select(field => field.root));
                for (int childIndex = 0; childIndex < section.root.childCount; childIndex++)
                {
                    var child = section.root.GetChild(childIndex) as RectTransform;
                    if (!child || fieldRoots.Contains(child) || child == section.surface.rectTransform
                        || child == section.header || child == section.rule.rectTransform
                        || child == section.accent.rectTransform || !child.gameObject.activeSelf) continue;
                    accessoryBottom = Mathf.Max(accessoryBottom,
                        -child.anchoredPosition.y + child.rect.height * child.pivot.y);
                }
                if (page.handPreview && page.handPreview.transform.parent == section.root)
                {
                    var preview = page.handPreview.GetComponent<RectTransform>();
                    accessoryBottom = Mathf.Max(accessoryBottom,
                        -preview.anchoredPosition.y + preview.rect.height * preview.pivot.y);
                }
                result[i] = fields.Length == 0 && accessoryBottom == 0
                    ? 0
                    : Mathf.Max(0, section.root.rect.height - Mathf.Max(gridBottom, accessoryBottom));
            }
            return result;
        }

        static void LayoutAccessoryOnlySection(SettingsStyleSection section, float topPadding)
        {
            float accessoryTop = float.PositiveInfinity;
            float accessoryBottom = 0;
            for (int i = 0; i < section.root.childCount; i++)
            {
                var child = section.root.GetChild(i) as RectTransform;
                if (!child || child == section.surface.rectTransform || child == section.header
                    || child == section.rule.rectTransform || child == section.accent.rectTransform
                    || !child.gameObject.activeSelf) continue;
                float top = -child.anchoredPosition.y - child.rect.height * (1 - child.pivot.y);
                accessoryTop = Mathf.Min(accessoryTop, top);
                accessoryBottom = Mathf.Max(accessoryBottom,
                    -child.anchoredPosition.y + child.rect.height * child.pivot.y);
            }
            if (float.IsPositiveInfinity(accessoryTop)) return;

            float shift = topPadding - accessoryTop;
            for (int i = 0; i < section.root.childCount; i++)
            {
                var child = section.root.GetChild(i) as RectTransform;
                if (!child || child == section.surface.rectTransform || child == section.header
                    || child == section.rule.rectTransform || child == section.accent.rectTransform
                    || !child.gameObject.activeSelf) continue;
                var position = child.anchoredPosition;
                position.y -= shift;
                child.anchoredPosition = position;
            }

            float height = Mathf.Max(topPadding, accessoryBottom + shift);
            section.root.sizeDelta = new Vector2(section.root.sizeDelta.x, height);
            Place(section.surface.rectTransform, 0, topPadding, section.root.rect.width, height - topPadding);
        }

        static void ResizePageFrame(SettingsBakedPage page, float contentHeight)
        {
            var presentation = page.GetComponent<SettingsPagePresentation>();
            var scroll = presentation ? presentation.scroll : null;
            var scrollRect = scroll ? scroll.GetComponent<RectTransform>() : null;
            if (!page.panel || !scrollRect || !presentation.footer) return;

            const float topArea = 94;
            const float footerGap = 16;
            const float bottomMargin = 16;
            const float minimumPanelHeight = 360;
            const float maximumPanelHeight = 540;
            float footerHeight = presentation.footer.rect.height;
            float panelHeight = Mathf.Clamp(topArea + contentHeight + footerGap + footerHeight + bottomMargin,
                minimumPanelHeight, maximumPanelHeight);
            float bodyHeight = Mathf.Max(1, panelHeight - topArea - footerGap - footerHeight - bottomMargin);

            page.panel.sizeDelta = new Vector2(page.panel.sizeDelta.x, panelHeight);
            if (page.panelSurface) Place(page.panelSurface.rectTransform, 0, 0, page.panel.rect.width, panelHeight);
            if (page.panelShadow) Place(page.panelShadow.rectTransform, 4, 6, page.panel.rect.width, panelHeight);
            if (page.ornament) Place(page.ornament.rectTransform, 4, 4, page.panel.rect.width - 8, panelHeight - 8);

            var scrollPosition = scrollRect.anchoredPosition;
            scrollPosition.y = -topArea;
            scrollRect.anchoredPosition = scrollPosition;
            scrollRect.sizeDelta = new Vector2(scrollRect.sizeDelta.x, bodyHeight);

            var footerPosition = presentation.footer.anchoredPosition;
            footerPosition.y = -(panelHeight - footerHeight - bottomMargin);
            presentation.footer.anchoredPosition = footerPosition;

            if (scroll.verticalScrollbar)
            {
                var scrollbar = scroll.verticalScrollbar.GetComponent<RectTransform>();
                if (scrollbar)
                {
                    var scrollbarPosition = scrollbar.anchoredPosition;
                    scrollbarPosition.y = -topArea - 8;
                    scrollbar.anchoredPosition = scrollbarPosition;
                    scrollbar.sizeDelta = new Vector2(scrollbar.sizeDelta.x, Mathf.Max(1, bodyHeight - 16));
                }
            }
        }

        public void RefreshLayout(bool updateCanvases=true)
        {
            if (!IsBaked) return;
            ShowBakedPage(Variant, Category);
            LayoutPageFields(currentPage);
            SyncVisibleControls();
            Fit();
            if (updateCanvases) Canvas.ForceUpdateCanvases();
        }

        public void ShowBakedPage(int variant, int category)
        {
            Variant = Mathf.Clamp(variant, 0, 2);
            Category = Mathf.Clamp(category, 0, 2);
            var page = instances[Variant, Category];
            if (!page)
            {
                if (UsesPagePrefabs)
                {
                    var prefab = Resources.Load<GameObject>(PageResource(Variant, Category));
                    if (!prefab) throw new InvalidOperationException($"Missing settings page {Variant}/{Category}");
                    page = Instantiate(prefab, themeRoots[Variant], false).GetComponent<SettingsBakedPage>();
                    page.name = prefab.name;
                    page.GetComponent<SettingsPagePresentation>().settings = this;
                }
                else page = bakedPages.Single(p => p.variant == Variant && p.category == Category);
                if (Application.isPlaying) BindPage(page);
                instances[Variant, Category] = page;
            }
            if (!currentPage && !UsesPagePrefabs)
                foreach (var item in bakedPages) if (item != page) item.gameObject.SetActive(false);
            if (currentPage != page)
            {
                if (currentPage) currentPage.gameObject.SetActive(false);
                currentPage = page;
                lastValues.Clear();
            }
            stage=page.stage;panel=page.panel;content=page.content;close=page.close;reviewStrip=page.reviewStrip;title=page.title;
            panelSurface=page.panelSurface;panelShadow=page.panelShadow;headerSurface=page.headerSurface;
            titleAccent=page.titleAccent;divider=page.divider;reviewSurface=page.reviewSurface;ornament=page.ornament;
            tabs=page.tabs;variants=page.variants;sections=page.sections;controls=page.controls;handPreview=page.handPreview;
            if (!page.gameObject.activeSelf) page.gameObject.SetActive(true);
        }

        void SyncVisibleControls()
        {
            if (!currentPage || !ConfigManager.Instance || synchronizing) return;
            bool refreshPreview = false;
            synchronizing = true;
            try
            {
                foreach (var view in currentPage.controls)
                {
                    int value = ReadSetting(view.key);
                    bool editable = SettingEditable(view.key);
                    if (lastValues.TryGetValue(view.key, out int previous) && previous == value &&
                        (view.key != "MeldSpacingRow" || lastMeldEditable == editable)) continue;
                    lastValues[view.key] = value;
                    if (view.key == "MeldSpacingRow") lastMeldEditable = editable;
                    if (view.slider)
                    {
                        view.slider.SetValueWithoutNotify(value);
                        view.value.text = value + "%";
                    }
                    else
                    {
                        view.dropdown.SetValueWithoutNotify(value);
                        view.dropdown.interactable = editable;
                        if (view.UseSegments)
                            for (int i = 0; i < view.options.Length; i++)
                            {
                                var button = view.options[i];
                                button.interactable = editable;
                                view.choiceStates[(editable ? 0 : 2) + (value == i ? 1 : 0)].Apply(button);
                            }
                    }
                    refreshPreview |= view.key.StartsWith("HandSort", StringComparison.Ordinal) || view.key == "ConfigWhiteType";
                }
            }
            finally { synchronizing = false; }
            if (refreshPreview && handPreview) handPreview.Refresh();
        }
        public static ColorBlock InteractionColors()
        {var c=ColorBlock.defaultColorBlock;c.normalColor=Color.white;c.highlightedColor=new Color(.92f,.92f,.92f,1);c.pressedColor=new Color(.8f,.8f,.8f,1);c.selectedColor=Color.white;c.disabledColor=new Color(.7f,.7f,.7f,.75f);c.fadeDuration=.08f;return c;}
        static void SetText(TMP_Text text,TMP_FontAsset font,float size,Color color)
        {if(text.font!=font){text.font=font;text.fontSharedMaterial=font.material;}text.fontSize=size;text.fontStyle=FontStyles.Normal;text.color=color;text.raycastTarget=false;text.margin=Vector4.zero;}
        public static Color Hex(string value){ColorUtility.TryParseHtmlString("#"+value,out var c);return c;}
        static Color Alpha(Color color,float alpha){color.a=alpha;return color;}
        public static void Place(RectTransform rect,float x,float y,float width,float height)
        {rect.anchorMin=rect.anchorMax=new Vector2(0,1);rect.pivot=new Vector2(0,1);rect.anchoredPosition=new Vector2(x,-y);rect.sizeDelta=new Vector2(width,height);}
    }
}
