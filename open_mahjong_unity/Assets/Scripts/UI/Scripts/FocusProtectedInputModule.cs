using UnityEngine;
using UnityEngine.EventSystems;

public sealed class FocusProtectedInputModule : StandaloneInputModule {
    public override void UpdateModule() {
        if (WindowFocusClickProtection.Enabled && !eventSystem.isFocused)
            WindowFocusClickProtection.CancelMouseGestures();
        base.UpdateModule();
    }

    protected override MouseState GetMousePointerEventData(int id) {
        var mouse = base.GetMousePointerEventData(id);
        if (WindowFocusClickProtection.MouseBlocked) {
            for (int i = 0; i < 3; i++) {
                var button = mouse.GetButtonState((PointerEventData.InputButton)i).eventData;
                button.buttonState = PointerEventData.FramePressState.NotChanged;
                button.buttonData.scrollDelta = Vector2.zero;
            }
        }
        return mouse;
    }

    internal void CancelMouseGestures() {
        for (int id = kMouseLeftId; id >= kMouseMiddleId; id--) {
            var pointer = GetLastPointerEventData(id);
            if (pointer == null) continue;
            pointer.eligibleForClick = false;
            ExecuteEvents.Execute(pointer.pointerPress, pointer, ExecuteEvents.pointerUpHandler);
            if (pointer.dragging) {
                ExecuteEvents.Execute(pointer.pointerDrag, pointer, ExecuteEvents.cancelHandler);
                ExecuteEvents.Execute(pointer.pointerDrag, pointer, ExecuteEvents.endDragHandler);
            }
            pointer.pointerPress = pointer.rawPointerPress = pointer.pointerClick = pointer.pointerDrag = null;
            pointer.dragging = false;
            HandlePointerExitAndEnter(pointer, null);
            RemovePointerData(pointer);
        }
    }
}
