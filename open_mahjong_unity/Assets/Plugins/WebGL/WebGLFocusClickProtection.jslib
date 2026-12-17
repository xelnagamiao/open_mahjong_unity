mergeInto(LibraryManager.library, {
    SetWebGLFocusClickProtection: function (enabled) {
        if (Module._omRemoveFocusClickProtection) Module._omRemoveFocusClickProtection();
        if (!enabled || !Module.canvas) return;

        var canvas = Module.canvas;
        var blurVersion = 0;
        var focused = document.hasFocus() && !document.hidden;
        var returning = false;
        var focusFrame = 0;
        var activeButtons = new Set();
        var suppressedClick = null;
        var pulse = null;
        var listeners = [];

        function listen(target, type, handler) {
            target.addEventListener(type, handler, { capture: true, passive: false });
            listeners.push([target, type, handler]);
        }

        function loseFocus() {
            if (focused) ++blurVersion;
            focused = returning = false;
            activeButtons.clear();
            suppressedClick = pulse = null;
            cancelAnimationFrame(focusFrame);
        }

        function gainFocus() {
            if (focused || document.hidden) return;
            focused = returning = true;
            // Browsers may dispatch focus just before the press that activated the page.
            // A return via a tab or shortcut settles before the player's next click.
            focusFrame = requestAnimationFrame(function () { returning = false; });
        }

        function suppress(event) {
            event.stopImmediatePropagation();
            if (event.cancelable) event.preventDefault();
        }

        function down(event) {
            if (event.pointerType && event.pointerType !== 'mouse') return;
            if (activeButtons.has(event.button)) {
                suppress(event);
                return;
            }
            suppressedClick = null;
            if (event.target !== canvas || (focused && !returning && document.hasFocus())) return;
            returning = false;
            activeButtons.add(event.button);
            suppressedClick = event.button;
            var rect = canvas.getBoundingClientRect();
            if (rect.width > 0 && rect.height > 0) {
                pulse = [(event.clientX - rect.left) / rect.width, (rect.bottom - event.clientY) / rect.height];
            }
            // Canceling the press can cancel the canvas's default focus action as well.
            if (document.activeElement !== canvas) canvas.focus({ preventScroll: true });
            returning = false;
            suppress(event);
        }

        function up(event) {
            if (event.pointerType && event.pointerType !== 'mouse') return;
            if (activeButtons.has(event.button)) suppress(event);
            // A browser can deliver both pointerup and the compatibility mouseup.
            if (event.type === 'mouseup') activeButtons.delete(event.button);
        }

        function click(event) {
            if (event.target === canvas && (event.button === suppressedClick || activeButtons.has(event.button))) {
                suppress(event);
                if (event.type !== 'contextmenu') activeButtons.delete(event.button);
            }
        }

        listen(window, 'blur', function (event) { if (event.target === window) loseFocus(); });
        listen(window, 'focus', function (event) { if (event.target === window) gainFocus(); });
        listen(document, 'visibilitychange', function () {
            if (document.hidden) loseFocus();
            else if (document.hasFocus()) gainFocus();
        });
        listen(window, 'pointerdown', function (event) {
            // If a compatibility mouseup was omitted, a new press starts a fresh gesture.
            activeButtons.delete(event.button);
            down(event);
        });
        listen(window, 'mousedown', down);
        listen(window, 'pointerup', up);
        listen(window, 'mouseup', up);
        listen(window, 'click', click);
        listen(window, 'auxclick', click);
        listen(window, 'contextmenu', click);

        Module._omReadFocusClickProtection = function (blurVersionPtr, xPtr, yPtr) {
            HEAP32[blurVersionPtr >> 2] = blurVersion;
            var state = focused ? 1 : 0;
            if (pulse) {
                HEAPF32[xPtr >> 2] = pulse[0];
                HEAPF32[yPtr >> 2] = pulse[1];
                pulse = null;
                state |= 2;
            }
            return state;
        };
        Module._omRemoveFocusClickProtection = function () {
            for (var i = 0; i < listeners.length; i++)
                listeners[i][0].removeEventListener(listeners[i][1], listeners[i][2], true);
            cancelAnimationFrame(focusFrame);
            delete Module._omRemoveFocusClickProtection;
            delete Module._omReadFocusClickProtection;
        };
        if (Module.deinitializers && !Module._omFocusClickProtectionCleanup) {
            Module._omFocusClickProtectionCleanup = true;
            Module.deinitializers.push(function () {
                if (Module._omRemoveFocusClickProtection) Module._omRemoveFocusClickProtection();
            });
        }
    },

    ReadWebGLFocusClickProtection: function (blurVersionPtr, xPtr, yPtr) {
        if (Module._omReadFocusClickProtection)
            return Module._omReadFocusClickProtection(blurVersionPtr, xPtr, yPtr);
        HEAP32[blurVersionPtr >> 2] = 0;
        return 1;
    }
});
