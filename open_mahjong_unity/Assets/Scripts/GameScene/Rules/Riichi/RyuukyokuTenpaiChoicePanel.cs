using UnityEngine;

public class RyuukyokuTenpaiChoicePanel : MonoBehaviour {
    public static RyuukyokuTenpaiChoicePanel Instance { get; private set; }

    [SerializeField] private GameObject root;
    [SerializeField] private RyuukyokuTenpaiChoiceButton tenpaiButton;
    [SerializeField] private RyuukyokuTenpaiChoiceButton notenButton;
    private bool _declareTenpai = true;
    private string _roundToken = "";
    private bool _initialized;

    private void Awake() {
        EnsureInitialized();
    }

    private void EnsureInitialized() {
        if (_initialized) return;
        _initialized = true;
        Instance = this;
        if (root == null) root = gameObject;
        var rect = (RectTransform)root.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(.77f, .368f);
        rect.pivot = Vector2.one * .5f;
        rect.anchoredPosition = Vector2.zero;
        rect.localScale = Vector3.one;
        rect.sizeDelta = new Vector2(268, 64);
        if (root.TryGetComponent<UnityEngine.UI.Image>(out var background)) background.enabled = false;
        GameCanvas.BuildTenpaiQuestion(rect);
        tenpaiButton.Configure(true);
        notenButton.Configure(false);
        tenpaiButton.Button.onClick.AddListener(ChooseTenpai);
        notenButton.Button.onClick.AddListener(ChooseNoten);
        root.SetActive(false);
    }

    public void ShowChoice() {
        EnsureInitialized();
        ResetSelectionIfRoundChanged();
        RefreshButtons();
        root.SetActive(true);
    }

    public void Hide() {
        EnsureInitialized();
        root.SetActive(false);
    }

    public void ResetSelectionForRound() {
        EnsureInitialized();
        _declareTenpai = true;
        _roundToken = BuildRoundToken();
        RefreshButtons();
    }

    private void ChooseTenpai() {
        SetDeclareTenpai(true);
    }

    private void ChooseNoten() {
        SetDeclareTenpai(false);
    }

    private void SetDeclareTenpai(bool declareTenpai) {
        _declareTenpai = declareTenpai;
        RefreshButtons();
        GameStateNetworkManager.Instance.SetRyuukyokuTenpai(_declareTenpai);
    }

    private void RefreshButtons() {
        tenpaiButton.SetSelected(_declareTenpai);
        notenButton.SetSelected(!_declareTenpai);
    }

    private void ResetSelectionIfRoundChanged() {
        string token = BuildRoundToken();
        if (_roundToken == token) return;
        _roundToken = token;
        _declareTenpai = true;
        RefreshButtons();
    }

    private string BuildRoundToken() {
        RiichiGameState state = RiichiGameState.Active;
        if (state == null) return "";
        return $"{TableMirror.Current.CurrentRound}:{state.Honba}";
    }
}

public partial class GameCanvas {
    internal static void BuildTenpaiQuestion(RectTransform parent) {
        var shade = SbrNode(parent, "TenpaiQuestionShade", new Vector2(456, 126));
        shade.anchoredPosition = new Vector2(0, 19);
        shade.SetAsFirstSibling();
        var image = shade.gameObject.AddComponent<UnityEngine.UI.Image>();
        image.raycastTarget = false;
        image.sprite = TenpaiShade();
        var title = SbrLabel(parent, "TenpaiQuestion", "流局是否听牌", new Vector2(380, 44),
            new Vector2(0, 52), 32, Color.white);
        title.enableAutoSizing = true;
        title.fontSizeMin = 18;
        title.fontSizeMax = 32;
    }

    private static Sprite tenpaiShade;
    private static Sprite TenpaiShade() {
        if (tenpaiShade) return tenpaiShade;
        // Same center opacity and horizontal fade as the exchange-three prompt.
        const int width = 128;
        var texture = new Texture2D(width, 1, TextureFormat.RGBA32, false) {
            name = "Tenpai question shade", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color32[width];
        for (int x = 0; x < width; x++) {
            float distance = Mathf.Min(x, width - 1 - x) / (width - 1f);
            pixels[x] = new Color32(10, 20, 26, (byte)Mathf.RoundToInt(188 * Mathf.Clamp01(distance / .19f)));
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        tenpaiShade = Sprite.Create(texture, new Rect(0, 0, width, 1), Vector2.one * .5f, 100, 0, SpriteMeshType.FullRect);
        tenpaiShade.hideFlags = HideFlags.HideAndDontSave;
        return tenpaiShade;
    }

    internal static void BuildTenpaiAnswer(RectTransform face, bool affirmative) {
        var label = SbrLabel(face, "Answer", affirmative ? "是" : "否", new Vector2(108, 54),
            Vector2.zero, 28, new Color32(32, 43, 43, 255));
        // Match the approved regular glyphs with symmetric subpixel ink coverage.
        foreach (float shift in new[] { -.56f, .56f }) {
            var ink = Instantiate(label, face, false);
            ink.rectTransform.anchoredPosition = new Vector2(shift, 0);
            ink.rectTransform.SetAsFirstSibling();
        }
    }
}
