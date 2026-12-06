using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Group = ActionButtonVisualRegistry.Group;

namespace Salasasa.Home
{
    public sealed class ActionEffectSettingsPanel : MonoBehaviour
    {
        const float Gutter = 16;
        sealed class Sample
        {
            public Group group;
            public TableActionCatalog.Action[] actions;
            public int index;
            public TableActionEffectView view;
            public TMP_Text label;
        }

        readonly List<Sample> samples = new List<Sample>();
        TMP_Text groundLabel, hex, randomLabel;
        Image chip;
        SettingsBakedPage page;
        RectTransform Section => page.actionEffectsSection;

        internal void Bind(SettingsBakedPage host, ButtonColorSettingsOverlay picker)
        {
            page = host;
            float col = (Section.rect.width - 3 * Gutter) / 2;
            groundLabel = Label(Section, "GroundLabel", 20, TextAlignmentOptions.MidlineLeft);
            SettingsStyleCollection.Place(groundLabel.rectTransform, Gutter, 46, 122, 38);
            var ground = Control("Ground", Gutter + 128, col - 128, out hex);
            ground.onClick.AddListener(() => picker.OpenColor(PlatformText.Get("衬底色"),
                TableActionAppearance.Ground, TableActionAppearance.SetGround));
            hex.rectTransform.offsetMin = new Vector2(52, 0);
            hex.alignment = TextAlignmentOptions.MidlineLeft;
            chip = new GameObject("Swatch", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            chip.transform.SetParent(ground.transform, false);
            SettingsStyleCollection.Place(chip.rectTransform, 10, 8, 32, 22);
            chip.raycastTarget = false;
            var random = Control("Randomize", 2 * Gutter + col, col, out randomLabel);
            random.onClick.AddListener(Randomize);

            var grouped = new List<(Group group, TableActionCatalog.Action[] actions)>();
            foreach (Group group in Enum.GetValues(typeof(Group)))
            {
                var bucket = new List<TableActionCatalog.Action>();
                foreach (var action in TableActionCatalog.All)
                {
                    if (action.Announcement != null && TableActionAppearance.GroupFor(action) == group)
                        bucket.Add(action);
                }
                if (bucket.Count > 0) grouped.Add((group, bucket.ToArray()));
            }
            int columns = Mathf.Max(1, (grouped.Count + 1) / 2);
            float slot = (Section.rect.width - 2 * Gutter) / columns;
            for (int i = 0; i < grouped.Count; i++)
            {
                Group group = grouped[i].group;
                var actions = grouped[i].actions;
                var card = new GameObject("Sample-" + group, typeof(RectTransform), typeof(Image), typeof(Button)).GetComponent<Image>();
                card.transform.SetParent(Section, false);
                SettingsStyleCollection.Place(card.rectTransform, Gutter + i % columns * slot,
                    92 + i / columns * 80, slot - 6, 74);
                var tint = page.title.color; tint.a = .045f; card.color = tint;
                var button = card.GetComponent<Button>();
                button.targetGraphic = card;
                button.onClick.AddListener(() => picker.OpenColor(
                    PlatformText.Get(ActionButtonVisualRegistry.GroupName(group)) + " · " + PlatformText.Get("文字颜色"),
                    TableActionAppearance.Ink(group), color => TableActionAppearance.SetInk(group, color)));
                var hint = card.gameObject.AddComponent<SettingsHintTarget>();
                hint.owner = page.GetComponent<SettingsPagePresentation>();
                hint.description = "点击样例调整动作字色";
                var view = TableActionEffectView.Create(card.transform, "Preview", Mathf.Min(.40f, (slot - 6) / TableActionEffectView.Width));
                var rect = (RectTransform)view.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
                rect.anchoredPosition = new Vector2(0, -28);
                var label = Label(card.transform, "Group", 16, TextAlignmentOptions.Center);
                SettingsStyleCollection.Place(label.rectTransform, 3, 49, slot - 12, 24);
                samples.Add(new Sample { group = group, actions = actions, index = UnityEngine.Random.Range(0, actions.Length), view = view, label = label });
            }
            Refresh();
        }

        TMP_Text Label(Transform parent, string name, float size, TextAlignmentOptions alignment)
        {
            var text = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TMP_Text>();
            text.transform.SetParent(parent, false);
            text.font = page.title.font;
            text.fontStyle = FontStyles.Normal;
            text.fontSize = text.fontSizeMax = size;
            text.enableAutoSizing = true;
            text.fontSizeMin = 12;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.alignment = alignment;
            text.color = page.title.color;
            text.raycastTarget = false;
            return text;
        }

        Button Control(string name, float x, float width, out TMP_Text text)
        {
            var b = Instantiate(page.randomizeButtonSamples, Section, false);
            b.name = name;
            SettingsStyleCollection.Place((RectTransform)b.transform, x, 46, width, 38);
            b.onClick = new Button.ButtonClickedEvent();
            text = b.GetComponentInChildren<TMP_Text>(true);
            if (text.TryGetComponent<LocalizedPlatformLabel>(out var binding)) binding.enabled = false;
            text.rectTransform.anchorMin = Vector2.zero; text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.offsetMin = new Vector2(8, 0); text.rectTransform.offsetMax = new Vector2(-8, 0);
            text.fontStyle = FontStyles.Normal;
            text.alignment = TextAlignmentOptions.Center;
            text.enableAutoSizing = true; text.fontSizeMax = 20; text.fontSizeMin = 12;
            return b;
        }

        void OnEnable()
        {
            TableActionAppearance.ColorsChanged += RefreshColors;
            ConfigManager.OnLanguageChanged += Refresh;
            if (page) Refresh();
        }

        void OnDisable()
        {
            TableActionAppearance.ColorsChanged -= RefreshColors;
            ConfigManager.OnLanguageChanged -= Refresh;
        }

        static void Draw(Sample sample)
        {
            var action = sample.actions[sample.index];
            TableActionAppearance.Draw(sample.view, action, action.Announcement, action.Rule);
        }

        void Randomize()
        {
            foreach (var s in samples)
            {
                if (s.actions.Length < 2) continue;
                s.index = (s.index + UnityEngine.Random.Range(1, s.actions.Length)) % s.actions.Length;
                Draw(s);
            }
        }

        void Refresh()
        {
            if (!page) return;
            groundLabel.text = PlatformText.Get("衬底色");
            randomLabel.text = PlatformText.Get("随机动作");
            foreach (var s in samples)
            {
                s.label.text = PlatformText.Get(ActionButtonVisualRegistry.GroupName(s.group));
                Draw(s);
            }
            RefreshColors();
        }

        void RefreshColors()
        {
            if (!chip) return;
            var color = TableActionAppearance.Ground;
            chip.color = color;
            hex.text = "#" + ColorUtility.ToHtmlStringRGB(color);
            foreach (var s in samples) s.view.Tint(TableActionAppearance.Ink(s.group), color, 1);
        }
    }
}
