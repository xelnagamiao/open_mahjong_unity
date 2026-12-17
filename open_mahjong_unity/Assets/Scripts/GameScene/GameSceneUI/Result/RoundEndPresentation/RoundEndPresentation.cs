using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// 局终展示根控制器：统一处理自身操作区、倒牌、根节点渐显，以及子面板协程启动时机。
/// </summary>
public partial class RoundEndPresentation : MonoBehaviour {
    public static RoundEndPresentation Instance { get; private set; }

    [SerializeField] private GameObject selfGameplayControlRoot;
    [SerializeField] private CanvasGroup presentationCanvasGroup;

    [SerializeField] private float fadeInSeconds = RoundEndTiming.RoundEndPresentationFadeSeconds;
    [SerializeField] private float handRevealHoldSeconds = RoundEndTiming.RoundEndHandRevealSeconds;

    private Coroutine activeRoundEndCoroutine;
    private int presentationEpoch;

    public float FadeInSeconds => fadeInSeconds;
    public float HandRevealHoldSeconds => handRevealHoldSeconds;
    public int PresentationEpoch => presentationEpoch;

    private void Awake() {
        if (Instance != null && Instance != this) {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        if (presentationCanvasGroup == null) {
            presentationCanvasGroup = GetComponent<CanvasGroup>();
        }
        // Table controls use their own canvas at order 10. All round/match result
        // views must draw and receive clicks above those controls as one group.
        var resultCanvas = GetComponent<Canvas>();
        if (resultCanvas == null) resultCanvas = gameObject.AddComponent<Canvas>();
        UiCanvasLayers.Apply(resultCanvas, UiCanvasLayers.Board, UiCanvasLayers.SettlementOrder);
        if (GetComponent<UnityEngine.UI.GraphicRaycaster>() == null)
            gameObject.AddComponent<UnityEngine.UI.GraphicRaycaster>();
    }

    /// <summary>隐藏 2D 操作区；仅自家和牌时 revealSelfHand 为 true，会生成 3D 明牌。</summary>
    public void HideSelfGameplayControl(bool revealSelfHand = true) {
        selfGameplayControlRoot.SetActive(false);
        if (revealSelfHand) {
            Game3DManager.Instance.RefreshSelfFaceHandFromTileList();
        }
    }

    /// <summary>显示自身操作区；清空局终 3D 明牌，对局手牌仍由 2D 操作区展示。</summary>
    public void ShowSelfGameplayControlAndResyncHand3D() {
        presentationEpoch++;
        if (selfGameplayControlRoot != null) {
            selfGameplayControlRoot.SetActive(true);
        }
        Game3DManager.Instance?.ResetHandRevealAnimators();
        Game3DManager.Instance?.ClearSelf3DHandTiles();
    }

    /// <summary>停止当前局终流程。</summary>
    public void StopActiveSequence() {
        presentationEpoch++;
        if (activeRoundEndCoroutine != null) {
            StopCoroutine(activeRoundEndCoroutine);
            activeRoundEndCoroutine = null;
        }
    }

    /// <summary>切局硬清：停演出并收起渐显根（不 SetActive false，以免挡住自家操作区子节点）。</summary>
    public void HidePresentationVisual() {
        StopActiveSequence();
        if (presentationCanvasGroup != null) {
            presentationCanvasGroup.alpha = 0f;
        }
    }

    private void StartSequence(IEnumerator routine) {
        StopActiveSequence();
        int epoch = presentationEpoch;
        activeRoundEndCoroutine = StartCoroutine(RunWithEpoch(SettlementSync.PreserveContext(routine), epoch));
    }

    private IEnumerator RunWithEpoch(IEnumerator routine, int epoch) {
        try {
            while (presentationEpoch == epoch) {
                if (!routine.MoveNext()) yield break;
                if (presentationEpoch != epoch) yield break;
                yield return routine.Current;
            }
        } finally {
            (routine as IDisposable)?.Dispose();
            if (presentationEpoch == epoch) {
                activeRoundEndCoroutine = null;
            }
        }
    }

    public void ShowRecordRoot(bool fade) {
        PreparePresentationRoot(fade);
        if (fade) StartSequence(PlayPresentationFade(true));
        else StopActiveSequence();
    }

    private void PreparePresentationRoot(bool playPresentationEffects) {
        gameObject.SetActive(true);
        if (presentationCanvasGroup == null) {
            return;
        }
        presentationCanvasGroup.alpha = playPresentationEffects ? 0f : 1f;
    }

    private IEnumerator PlayPresentationFade(bool playPresentationEffects) {
        if (!playPresentationEffects || presentationCanvasGroup == null || fadeInSeconds <= 0f) {
            if (presentationCanvasGroup != null) {
                presentationCanvasGroup.alpha = 1f;
            }
            yield break;
        }

        float t = 0f;
        while (t < fadeInSeconds) {
            t += Time.deltaTime;
            presentationCanvasGroup.alpha = Mathf.Clamp01(t / fadeInSeconds);
            yield return null;
        }
        presentationCanvasGroup.alpha = 1f;
    }

    private IEnumerator PlayAfterFade(Action playAction, bool playPresentationEffects) {
        yield return PlayPresentationFade(playPresentationEffects);
        playAction();
        activeRoundEndCoroutine = null;
    }
}
