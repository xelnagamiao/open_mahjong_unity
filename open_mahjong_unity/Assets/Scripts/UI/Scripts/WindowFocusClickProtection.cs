using System;
using UnityEngine;
using UnityEngine.EventSystems;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

[DefaultExecutionOrder(-10000)]
public sealed class WindowFocusClickProtection : MonoBehaviour {
    public static bool Enabled { get; private set; }
    public static bool MouseBlocked => Enabled && (cancelling || !focused || blockedThisFrame != 0);
    public static event Action<Vector2> ClickSuppressed;

    private static bool focused;
    private static bool cancelling;
    private static int blockedThisFrame;
    private static int heldButtons;
#if UNITY_WEBGL && !UNITY_EDITOR
    private static int browserBlurVersion;
    [DllImport("__Internal")] private static extern void SetWebGLFocusClickProtection(int enabled);
    [DllImport("__Internal")] private static extern int ReadWebGLFocusClickProtection(
        out int blurVersion, out float x, out float y);
#elif UNITY_STANDALONE || UNITY_EDITOR
    private static bool focusReturned;
    private static bool nativeActivation;
    private static int nativeButton;
    private static Vector2 nativePosition;
#endif

#if UNITY_STANDALONE || UNITY_WEBGL || UNITY_EDITOR
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Install() {
        Enabled = false;
        focused = true;
        cancelling = false;
        blockedThisFrame = heldButtons = 0;
#if UNITY_WEBGL && !UNITY_EDITOR
        browserBlurVersion = 0;
#else
        focusReturned = nativeActivation = false;
#endif
        DontDestroyOnLoad(new GameObject(nameof(WindowFocusClickProtection), typeof(WindowFocusClickProtection)));
    }
#endif

    public static void SetEnabled(bool value) {
#if UNITY_WEBGL && !UNITY_EDITOR
        Enabled = value;
        SetWebGLFocusClickProtection(value ? 1 : 0);
        int browserState = ReadWebGLFocusClickProtection(out browserBlurVersion, out _, out _);
        focused = (browserState & 1) != 0;
#elif UNITY_STANDALONE || UNITY_EDITOR
        Enabled = value;
        focused = Application.isFocused;
        focusReturned = nativeActivation = false;
#endif
        blockedThisFrame = heldButtons = 0;
    }

    // UI callbacks can be synthesized by Unity on focus loss. Only cancel mouse gestures.
    public static bool Blocks(PointerEventData pointer) => pointer.pointerId < 0 && MouseBlocked;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    public static void OnWindowsActivationClick(int button, Vector2 normalizedPosition) {
        nativeActivation = true;
        nativeButton = 1 << button;
        nativePosition = normalizedPosition;
    }
#endif

#if (UNITY_STANDALONE || UNITY_EDITOR) && !(UNITY_WEBGL && !UNITY_EDITOR)
    private void OnApplicationFocus(bool hasFocus) {
        if (!Enabled || focused == hasFocus) return;
        focused = hasFocus;
        focusReturned = hasFocus;
        if (!hasFocus) {
            nativeActivation = false;
            blockedThisFrame = heldButtons = 0;
            CancelMouseGestures();
        }
    }
#endif

    private void Update() {
        if (!Enabled) return;
#if UNITY_WEBGL && !UNITY_EDITOR
        int browserState = ReadWebGLFocusClickProtection(out int blurVersion, out float x, out float y);
        focused = (browserState & 1) != 0;
        if (browserBlurVersion != blurVersion) {
            browserBlurVersion = blurVersion;
            CancelMouseGestures();
        }
        // The page discards events before either Unity input backend sees them.
        if ((browserState & 2) != 0) ClickSuppressed?.Invoke(new Vector2(x * Screen.width, y * Screen.height));
#elif UNITY_STANDALONE || UNITY_EDITOR
        if (!focused) return;
        int down = 0, held = 0;
        for (int button = 0; button < 3; ++button) {
            if (Input.GetMouseButtonDown(button)) down |= 1 << button;
            if (Input.GetMouseButton(button)) held |= 1 << button;
        }
        // Retain the mask for the release frame so an up event cannot complete a gesture.
        // A fresh down on the same button proves a prior suppressed press already ended.
        blockedThisFrame = heldButtons & ~down;
        heldButtons = blockedThisFrame & held;
        if (nativeActivation) {
            Suppress(nativeButton, held, new Vector2(nativePosition.x * Screen.width, nativePosition.y * Screen.height));
            nativeActivation = false;
        } else if (focusReturned && !FixedAspectRatio.HasNativeFocusClickProtection) {
            // Platforms with only a focus callback can associate a same-frame press or a still-held button.
            int buttons = down | held;
            if (buttons != 0) Suppress(buttons, held, Input.mousePosition);
        }
        focusReturned = false;
#endif
    }

#if (UNITY_STANDALONE || UNITY_EDITOR) && !(UNITY_WEBGL && !UNITY_EDITOR)
    private static void Suppress(int buttons, int held, Vector2 position) {
        blockedThisFrame |= buttons;
        heldButtons |= buttons & held;
        ClickSuppressed?.Invoke(position);
    }
#endif

    internal static void CancelMouseGestures() {
        if (cancelling) return;
        cancelling = true;
        try {
            GameSceneMouseInputController.Instance?.CancelMouseGestures();
            HandCardDragController.Instance?.CancelMouseGesture();
            TileCard.ClearPendingMousePress();
            if (EventSystem.current && EventSystem.current.currentInputModule is FocusProtectedInputModule module)
                module.CancelMouseGestures();
        } finally {
            cancelling = false;
        }
    }
}
