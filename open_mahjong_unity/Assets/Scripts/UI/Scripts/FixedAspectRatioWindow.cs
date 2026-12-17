#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
#define USE_WINAPI
#endif

using System;
#if USE_WINAPI
using System.Diagnostics;
using System.Runtime.InteropServices;
#endif
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 固定宽高比窗口
/// </summary>
public class FixedAspectRatio : MonoBehaviour {
    public float targetAspectRatio = 16f / 9f; // 例如 1.777
    [SerializeField] private Camera[] targetCameras;
    [SerializeField] private Canvas[] viewportCanvases;

    private const string BlackBarCanvasName = "FixedAspectRatio Black Bars";
#if USE_WINAPI
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT {
        public int left, top, right, bottom;
    }

    [DllImport("user32.dll")]
    private static extern System.IntPtr GetActiveWindow();

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const int GWL_WNDPROC = -4;
    private const uint WM_SIZING = 0x0214;
    private const uint WM_MOUSEACTIVATE = 0x0021;
    private const int HTCLIENT = 1;
    private const int MA_ACTIVATEANDEAT = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int x, y; }

    [DllImport("user32.dll")]
    private static extern int GetMessagePos();

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr window, ref POINT point);
    private const int WMSZ_LEFT = 1;
    private const int WMSZ_RIGHT = 2;
    private const int WMSZ_TOP = 3;
    private const int WMSZ_TOPLEFT = 4;
    private const int WMSZ_TOPRIGHT = 5;
    private const int WMSZ_BOTTOM = 6;
    private const int WMSZ_BOTTOMLEFT = 7;
    private const int WMSZ_BOTTOMRIGHT = 8;

    private static FixedAspectRatio activeInstance;
    private static readonly WndProcDelegate StaticWndProcDelegate = WindowProc;

    private IntPtr hwnd;
    private IntPtr originalWndProc;
#endif
    internal static bool HasNativeFocusClickProtection {
        get {
#if USE_WINAPI
            return activeInstance && activeInstance.originalWndProc != IntPtr.Zero;
#else
            return false;
#endif
        }
    }

    private RectTransform[] blackBars;
    private Rect lastBarRect = new Rect(-1f, -1f, 0f, 0f);
    private Camera[] cameraBuffer = Array.Empty<Camera>();

    void Start() {
#if USE_WINAPI
        if (!MobileViewportLayout.Enabled) {
            hwnd = GetUnityWindowHandle();
            HookWindowProc();
        }
#endif
        MobileViewportLayout.Install(gameObject, viewportCanvases);
        SetupBlackBars();
        ApplyCameraViewport();
    }

    private void Update() {
        ApplyCameraViewport();
    }

#if USE_WINAPI
    private void OnDestroy() {
        UnhookWindowProc();
    }

    private void HookWindowProc() {
        if (hwnd == IntPtr.Zero) return;
        activeInstance = this;
        IntPtr newWndProc = Marshal.GetFunctionPointerForDelegate(StaticWndProcDelegate);
        originalWndProc = SetWindowLongPtr(hwnd, GWL_WNDPROC, newWndProc);
    }

    private IntPtr GetUnityWindowHandle() {
        IntPtr mainWindowHandle = Process.GetCurrentProcess().MainWindowHandle;
        if (mainWindowHandle != IntPtr.Zero) {
            return mainWindowHandle;
        }

        return GetActiveWindow();
    }

    private void UnhookWindowProc() {
        if (originalWndProc != IntPtr.Zero) {
            SetWindowLongPtr(hwnd, GWL_WNDPROC, originalWndProc);
            originalWndProc = IntPtr.Zero;
        }
        if (activeInstance == this) {
            activeInstance = null;
        }
    }

    [AOT.MonoPInvokeCallback(typeof(WndProcDelegate))]
    private static IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam) {
        var instance = activeInstance;
        if (instance == null) {
            return IntPtr.Zero;
        }

        if (msg == WM_SIZING) {
            instance.ApplyAspectRatioToSizingRect(wParam.ToInt32(), lParam);
            return new IntPtr(1);
        }

        if (msg == WM_MOUSEACTIVATE && WindowFocusClickProtection.Enabled &&
            TrySuppressActivationClick(hWnd, lParam)) return new IntPtr(MA_ACTIVATEANDEAT);

        return CallWindowProc(instance.originalWndProc, hWnd, msg, wParam, lParam);
    }

    private static bool TrySuppressActivationClick(IntPtr window, IntPtr message) {
        int hit = (int)message.ToInt64();
        if ((hit & 0xffff) != HTCLIENT) return false;
        int button = (hit >> 16) switch {
            0x0201 or 0x0203 => 0,
            0x0204 or 0x0206 => 1,
            0x0207 or 0x0209 => 2,
            _ => -1
        };
        if (button < 0) return false;

        int position = GetMessagePos();
        var point = new POINT { x = (short)position, y = (short)(position >> 16) };
        if (ScreenToClient(window, ref point) && GetClientRect(window, out var rect) &&
            rect.right > rect.left && rect.bottom > rect.top) {
            var normalized = new Vector2((float)(point.x - rect.left) / (rect.right - rect.left),
                1f - (float)(point.y - rect.top) / (rect.bottom - rect.top));
            WindowFocusClickProtection.OnWindowsActivationClick(button, normalized);
        }
        return true;
    }

    private void ApplyAspectRatioToSizingRect(int sizingEdge, IntPtr rectPointer) {
        RECT rect = Marshal.PtrToStructure<RECT>(rectPointer);
        int width = GetRectWidth(rect);
        int height = GetRectHeight(rect);
        Vector2Int nonClientSize = GetNonClientSize();
        int clientWidth = Mathf.Max(1, width - nonClientSize.x);
        int clientHeight = Mathf.Max(1, height - nonClientSize.y);
        int targetWindowWidth = Mathf.RoundToInt(clientHeight * targetAspectRatio) + nonClientSize.x;
        int targetWindowHeight = Mathf.RoundToInt(clientWidth / targetAspectRatio) + nonClientSize.y;

        switch (sizingEdge) {
            case WMSZ_LEFT:
            case WMSZ_RIGHT:
                ResizeHeightFromCenter(ref rect, targetWindowHeight);
                break;
            case WMSZ_TOP:
            case WMSZ_BOTTOM:
                ResizeWidthFromCenter(ref rect, targetWindowWidth);
                break;
            case WMSZ_TOPLEFT:
                if (clientWidth > Mathf.RoundToInt(clientHeight * targetAspectRatio)) {
                    rect.left = rect.right - targetWindowWidth;
                } else {
                    rect.top = rect.bottom - targetWindowHeight;
                }
                break;
            case WMSZ_TOPRIGHT:
                if (clientWidth > Mathf.RoundToInt(clientHeight * targetAspectRatio)) {
                    rect.right = rect.left + targetWindowWidth;
                } else {
                    rect.top = rect.bottom - targetWindowHeight;
                }
                break;
            case WMSZ_BOTTOMLEFT:
                if (clientWidth > Mathf.RoundToInt(clientHeight * targetAspectRatio)) {
                    rect.left = rect.right - targetWindowWidth;
                } else {
                    rect.bottom = rect.top + targetWindowHeight;
                }
                break;
            case WMSZ_BOTTOMRIGHT:
                if (clientWidth > Mathf.RoundToInt(clientHeight * targetAspectRatio)) {
                    rect.right = rect.left + targetWindowWidth;
                } else {
                    rect.bottom = rect.top + targetWindowHeight;
                }
                break;
        }

        Marshal.StructureToPtr(rect, rectPointer, false);
    }

    private Vector2Int GetNonClientSize() {
        GetWindowRect(hwnd, out RECT windowRect);
        GetClientRect(hwnd, out RECT clientRect);
        int nonClientWidth = GetRectWidth(windowRect) - GetRectWidth(clientRect);
        int nonClientHeight = GetRectHeight(windowRect) - GetRectHeight(clientRect);
        return new Vector2Int(nonClientWidth, nonClientHeight);
    }
#endif

    private void SetupBlackBars() {
        GameObject canvasObject = new GameObject(BlackBarCanvasName);
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        UiCanvasLayers.Apply(canvas, UiCanvasLayers.Feedback, short.MaxValue, false);

        blackBars = new RectTransform[4];
        for (int i = 0; i < blackBars.Length; i++) {
            GameObject barObject = new GameObject($"Black Bar {i}");
            barObject.transform.SetParent(canvasObject.transform, false);
            Image image = barObject.AddComponent<Image>();
            image.color = Color.black;
            image.raycastTarget = false;
            blackBars[i] = image.rectTransform;
        }
    }

    private void ApplyCameraViewport() {
        bool shouldLetterbox = ShouldLetterbox();
        float aspect = Screen.width / (float)Screen.height;
#if UNITY_ANDROID || UNITY_IOS
        if (aspect < 1f) aspect = 1f / aspect;
#endif
        Rect targetRect = shouldLetterbox ? GetTargetViewport(aspect) : new Rect(0f, 0f, 1f, 1f);
        if (MobileViewportLayout.HasGameArea && Screen.width > 0 && Screen.height > 0) {
            // Only the viewport changes. The authored camera lens and transform
            // stay untouched; UI shares this same letterboxed game rectangle.
            Rect safe = MobileViewportLayout.GameArea;
            targetRect = new Rect(safe.x / Screen.width, safe.y / Screen.height,
                safe.width / Screen.width, safe.height / Screen.height);
        }

        Camera[] cameras = targetCameras;
        int count = cameras == null ? 0 : cameras.Length;
        if (count == 0) {
            int required = Camera.allCamerasCount;
            if (cameraBuffer.Length < required) cameraBuffer = new Camera[required];
            count = Camera.GetAllCameras(cameraBuffer);
            cameras = cameraBuffer;
        }
        for (int i = 0; i < count; i++) {
            Camera camera = cameras[i];
            if (camera && !camera.targetTexture && camera.rect != targetRect) camera.rect = targetRect;
        }
        if (targetRect != lastBarRect) {
            ApplyBlackBars(targetRect);
            lastBarRect = targetRect;
        }
    }

    private void ApplyBlackBars(Rect targetRect) {
        SetBarAnchors(blackBars[0], new Vector2(0f, 0f), new Vector2(targetRect.xMin, 1f));
        SetBarAnchors(blackBars[1], new Vector2(targetRect.xMax, 0f), new Vector2(1f, 1f));
        SetBarAnchors(blackBars[2], new Vector2(targetRect.xMin, 0f), new Vector2(targetRect.xMax, targetRect.yMin));
        SetBarAnchors(blackBars[3], new Vector2(targetRect.xMin, targetRect.yMax), new Vector2(targetRect.xMax, 1f));
    }

    private void SetBarAnchors(RectTransform bar, Vector2 anchorMin, Vector2 anchorMax) {
        bar.anchorMin = anchorMin;
        bar.anchorMax = anchorMax;
        bar.offsetMin = Vector2.zero;
        bar.offsetMax = Vector2.zero;
    }

    private Rect GetTargetViewport(float screenAspectRatio) {
        if (screenAspectRatio > targetAspectRatio) {
            float width = targetAspectRatio / screenAspectRatio;
            return new Rect((1f - width) * 0.5f, 0f, width, 1f);
        }

        float height = screenAspectRatio / targetAspectRatio;
        return new Rect(0f, (1f - height) * 0.5f, 1f, height);
    }

    private bool ShouldLetterbox() {
        if (MobileViewportLayout.Enabled) return false;
#if UNITY_ANDROID || UNITY_IOS
        return true;
#else
        return false;
#endif
    }

#if USE_WINAPI
    private int GetRectWidth(RECT rect) {
        return rect.right - rect.left;
    }

    private int GetRectHeight(RECT rect) {
        return rect.bottom - rect.top;
    }

    private void ResizeHeightFromCenter(ref RECT rect, int targetHeight) {
        int centerY = (rect.top + rect.bottom) / 2;
        rect.top = centerY - targetHeight / 2;
        rect.bottom = rect.top + targetHeight;
    }

    private void ResizeWidthFromCenter(ref RECT rect, int targetWidth) {
        int centerX = (rect.left + rect.right) / 2;
        rect.left = centerX - targetWidth / 2;
        rect.right = rect.left + targetWidth;
    }

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong) {
        if (IntPtr.Size == 8) {
            return SetWindowLongPtr64(hWnd, nIndex, dwNewLong);
        }

        return new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));
    }
#endif
}
