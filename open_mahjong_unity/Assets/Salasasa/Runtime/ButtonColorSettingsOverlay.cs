using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Group = ActionButtonVisualRegistry.Group;

namespace Salasasa.Home
{
    public sealed class ButtonColorSettingsOverlay : MonoBehaviour
    {
        const int Columns = 7;
        const float CellHeight = 72f;
        const float Padding = 10f;
        readonly System.Random random = new System.Random();
        readonly List<Button> samples = new List<Button>();

        SettingsBakedPage page;
        RectTransform gallery;
        RuntimeColorPicker picker;
        const int StepSeconds = 5, BankSeconds = 20;
        CountdownDigits countdownPreview;
        static readonly string[] StyleNames = { "样式一", "样式二", "样式三", "样式四", "样式五", "样式六" };

        public void Bind(SettingsBakedPage target)
        {
            page = target;
            gallery = page.buttonSamples;
            // Scroll the gallery as one mesh batch. Pixel snapping each scaled
            // button independently makes its edges jump between adjacent pixels.
            var sampleCanvas = gallery.gameObject.AddComponent<Canvas>();
            sampleCanvas.overridePixelPerfect = true;
            sampleCanvas.pixelPerfect = false;
            gallery.gameObject.AddComponent<GraphicRaycaster>();
            BuildSamples();
            page.randomizeButtonSamples.onClick.AddListener(BuildSamples);
            countdownPreview = CountdownDigits.Create(page.countdownSample);
            page.countdownProgress.onValueChanged.AddListener(ShowPreviewTime);
            ShowPreviewTime(page.countdownProgress.value);
            RefreshOptions();
        }

        void ShowPreviewTime(float value)
        {
            int elapsed = Mathf.RoundToInt(value);
            int step = Mathf.Max(0, StepSeconds - elapsed);
            int bank = Mathf.Clamp(StepSeconds + BankSeconds - elapsed, 0, BankSeconds);
            countdownPreview.ShowPreview(step, bank, StepSeconds, BankSeconds);
        }

        void RefreshOptions()
        {
            if (!page) return;
            SetOptions("ButtonStyleRow", 3, ActionButtonB01bVisual.StyleIndex);
            SetOptions("CountdownFontRow", CountdownAppearance.FontNames.Length, CountdownAppearance.FontIndex);
            SetOptions("CountdownColorRow", CountdownAppearance.ColorNames.Length, CountdownAppearance.ColorIndex);
        }

        void SetOptions(string key, int count, int selected)
        {
            var dropdown = page.controls.Single(f => f.key == key).dropdown;
            dropdown.options = StyleNames.Take(count).Select(name => new TMP_Dropdown.OptionData(PlatformText.Get(name))).ToList();
            dropdown.SetValueWithoutNotify(selected);
            dropdown.RefreshShownValue();
        }

        void OnEnable()
        {
            ConfigManager.OnLanguageChanged += RefreshOptions;
            RefreshOptions();
        }

        void OnDisable()
        {
            ConfigManager.OnLanguageChanged -= RefreshOptions;
            if (picker && picker.isActiveAndEnabled) picker.Close();
        }

        void BuildSamples()
        {
            var entries = ActionButtonVisualRegistry.PreviewActions().ToArray();
            float slot = (gallery.rect.width - 2 * Padding) / Columns;
            int index = 0;
            foreach (Group group in Enum.GetValues(typeof(Group)))
            {
                Button button;
                if (index < samples.Count) button = samples[index];
                else
                {
                    button = MakeSample(group, slot, index);
                    samples.Add(button);
                }
                var label = button.GetComponentInChildren<LocalizedPlatformLabel>();
                var candidates = entries.Where(p => p.Value.group == group).ToArray();
                var alternatives = candidates.Where(p => p.Value.previewCaption != label.Source).ToArray();
                var pool = alternatives.Length > 0 ? alternatives : candidates;
                var sample = pool[random.Next(pool.Length)];
                label.SetSource(sample.Value.previewCaption);
                ActionButtonB01bVisual.Apply(button, label.GetComponent<TMP_Text>(), sample.Key, sample.Value.previewCaption, settingsPreview: true);
                index++;
            }
        }

        Button MakeSample(Group group, float slot, int index)
        {
            var go = new GameObject("Sample-" + group, typeof(RectTransform), typeof(Image), typeof(Button));
            var rect = (RectTransform)go.transform;
            rect.SetParent(gallery, false);
            SettingsStyleCollection.Place(rect, Padding + index % Columns * slot, Padding + index / Columns * CellHeight, slot - 4, CellHeight);
            var button = go.GetComponent<Button>();
            button.targetGraphic = go.GetComponent<Image>();
            button.colors = SettingsStyleCollection.InteractionColors();
            button.onClick.AddListener(() => OpenPicker(group));
            var hint = go.AddComponent<SettingsHintTarget>();
            hint.owner = page.GetComponent<SettingsPagePresentation>();
            hint.description = "点击按钮调整按钮颜色";
            var label = new GameObject("Caption", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            label.rectTransform.SetParent(rect, false);
            // The sprite includes transparent space above the face. Centre the caption on the face.
            SettingsStyleCollection.Place(label.rectTransform, 8, 17, rect.rect.width - 16, 48);
            label.font = page.title.font;
            label.fontStyle = FontStyles.Normal;
            label.fontSize = 25;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.raycastTarget = false;
            var localized = label.gameObject.AddComponent<LocalizedPlatformLabel>();
            localized.authoredAutoSize = true;
            localized.authoredSize = 25;
            localized.minimumSize = 12;
            return button;
        }

        void OpenPicker(Group group)
        {
            OpenColor(PlatformText.Get(ActionButtonVisualRegistry.GroupName(group)),
                ActionButtonVisualRegistry.Color(group), color => ActionButtonVisualRegistry.SetColor(group, color));
        }

        internal void OpenColor(string title, Color current, Action<Color> apply)
        {
            if (!picker) picker = CreatePicker();
            picker.Show(title, current, apply);
        }

        RuntimeColorPicker CreatePicker()
        {
            var source = FindFirstObjectByType<CardDesignColorControls>(FindObjectsInactive.Include);
            var modal = Instantiate(source.picker, page.stage, false);
            modal.name = "ButtonGroupColorPicker";
            var panel = (RectTransform)modal.title.transform.parent;
            panel.sizeDelta = new Vector2(456, 388);
            var header = new GameObject("Header", typeof(RectTransform), typeof(SettingsShapeGraphic)).GetComponent<SettingsShapeGraphic>();
            header.rectTransform.SetParent(panel, false);
            header.transform.SetAsFirstSibling();
            SettingsStyleCollection.Place(header.rectTransform, 0, 0, 456, 52);
            var accent = page.controls.Single(f => f.key == "TileCornerLabelsRow").choiceStates[1].fill;
            header.Paint(accent, Color.clear, 0, SettingsShapeGraphic.Shape.Square);
            header.raycastTarget = false;
            panel.GetComponent<Image>().color = page.panelSurface.color;
            modal.title.color = Color.white;
            modal.title.fontStyle = FontStyles.Normal;
            SettingsStyleCollection.Place(modal.title.rectTransform, 20, 6, 344, 40);
            SettingsStyleCollection.Place((RectTransform)modal.close.transform, 394, 8, 44, 36);
            SettingsStyleCollection.Place(modal.hueStrip.rectTransform, 20, 68, 416, 24);
            SettingsStyleCollection.Place(modal.saturationValue.rectTransform, 20, 108, 416, 208);
            SettingsStyleCollection.Place(modal.colorPreview.rectTransform, 20, 332, 48, 38);
            SettingsStyleCollection.Place((RectTransform)panel.Find("HexLabel"), 80, 332, 58, 38);
            panel.Find("HexLabel").GetComponent<TMP_Text>().color = page.title.color;
            SettingsStyleCollection.Place((RectTransform)modal.hex.transform, 142, 332, 294, 38);
            var input = modal.hex;
            var viewport = new GameObject("HexViewport", typeof(RectTransform), typeof(RectMask2D)).GetComponent<RectTransform>();
            viewport.SetParent(input.transform, false);
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = new Vector2(8, 0);
            viewport.offsetMax = new Vector2(-8, 0);
            input.textViewport = viewport;
            FitHexText(input.textComponent, viewport);
            if (input.placeholder is TMP_Text placeholder) FitHexText(placeholder, viewport);
            return modal;
        }

        static void FitHexText(TMP_Text text, RectTransform viewport)
        {
            var rect = text.rectTransform;
            rect.SetParent(viewport, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
            text.margin = Vector4.zero;
            text.alignment = TextAlignmentOptions.Left;
        }
    }
}
