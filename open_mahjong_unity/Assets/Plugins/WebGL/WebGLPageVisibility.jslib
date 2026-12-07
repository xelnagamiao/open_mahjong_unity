mergeInto(LibraryManager.library, {
    InstallWebGLPageVisibility: function (gameObjectNamePtr) {
        if (typeof document === 'undefined') return;
        if (Module._omVisibilityInstalled) return;
        Module._omVisibilityInstalled = true;

        var targetName = UTF8ToString(gameObjectNamePtr);
        var hiddenAtMs = 0;
        var worker = null;
        var workerUrl = null;

        var notifyUnity = function (method, value) {
            try {
                if (typeof SendMessage === 'function') {
                    SendMessage(targetName, method, value);
                } else if (Module && typeof Module.SendMessage === 'function') {
                    Module.SendMessage(targetName, method, value);
                }
            } catch (e) {
                // Ignore if runtime is tearing down.
            }
        };

        var stopWorker = function () {
            if (worker) {
                try { worker.terminate(); } catch (e) {}
                worker = null;
            }
            if (workerUrl) {
                try { URL.revokeObjectURL(workerUrl); } catch (e) {}
                workerUrl = null;
            }
        };

        var startWorker = function () {
            stopWorker();
            if (typeof Worker === 'undefined' || typeof Blob === 'undefined' || typeof URL === 'undefined') return;
            try {
                var code = 'var id = setInterval(function(){ postMessage(1); }, 10000);';
                var blob = new Blob([code], { type: 'application/javascript' });
                workerUrl = URL.createObjectURL(blob);
                worker = new Worker(workerUrl);
                worker.onmessage = function () {
                    if (document.hidden) {
                        notifyUnity('OnWebGLBackgroundHeartbeat', '');
                    }
                };
            } catch (e) {
                stopWorker();
            }
        };

        var stopTitleFlash = function () {
            if (Module._omMatchTitleTimer) {
                clearInterval(Module._omMatchTitleTimer);
                Module._omMatchTitleTimer = null;
            }
            if (typeof Module._omOriginalDocTitle === 'string') {
                document.title = Module._omOriginalDocTitle;
                Module._omOriginalDocTitle = null;
            }
        };
        Module._omStopMatchTitleFlash = stopTitleFlash;

        var suspend = function () {
            if (!hiddenAtMs) {
                hiddenAtMs = Date.now();
                startWorker();
                notifyUnity('OnWebGLVisibilityChanged', '0');
            }
        };
        var resume = function () {
            stopTitleFlash();
            if (!document.hidden && hiddenAtMs) {
                var awayMs = Math.max(1, Date.now() - hiddenAtMs);
                hiddenAtMs = 0;
                stopWorker();
                notifyUnity('OnWebGLVisibilityChanged', String(awayMs));
            }
        };
        var onVisibilityChange = function () { if (document.hidden) suspend(); else resume(); };
        document.addEventListener('visibilitychange', onVisibilityChange);
        document.addEventListener('freeze', suspend);
        document.addEventListener('resume', resume);
        window.addEventListener('pagehide', suspend);
        window.addEventListener('pageshow', resume);
        if (document.hidden) suspend();
        if (Module.deinitializers) {
            Module.deinitializers.push(function () {
                document.removeEventListener('visibilitychange', onVisibilityChange);
                document.removeEventListener('freeze', suspend);
                document.removeEventListener('resume', resume);
                window.removeEventListener('pagehide', suspend);
                window.removeEventListener('pageshow', resume);
                stopWorker();
                stopTitleFlash();
                Module._omVisibilityInstalled = false;
            });
        }
    },

    NotifyWebGLMatchFound: function (volume) {
        if (typeof document === 'undefined' || !document.hidden) return;
        // 1. 网页标签标题闪烁提醒（切回前台自动恢复）
        try {
            if (!Module._omMatchTitleTimer) {
                Module._omOriginalDocTitle = document.title;
                var toggled = false;
                document.title = '【匹配成功！】' + Module._omOriginalDocTitle;
                Module._omMatchTitleTimer = setInterval(function () {
                    if (!document.hidden) {
                        if (Module._omStopMatchTitleFlash) Module._omStopMatchTitleFlash();
                        return;
                    }
                    toggled = !toggled;
                    document.title = toggled
                        ? Module._omOriginalDocTitle
                        : '【匹配成功！】' + Module._omOriginalDocTitle;
                }, 800);
            }
        } catch (e) {}

        // 2. 绕过被浏览器暂停的 Unity 主循环，直接使用 Web Audio 播放匹配成功提示音
        var gainLevel = Math.max(0, Math.min(1, Number(volume) || 0));
        if (gainLevel <= 0.001) return;
        try {
            var ctx = (typeof WEBAudio !== 'undefined' && WEBAudio.audioContext)
                ? WEBAudio.audioContext
                : (Module._omBgAudioCtx || null);
            if (!ctx) {
                var AudioCtx = window.AudioContext || window.webkitAudioContext;
                if (!AudioCtx) return;
                ctx = Module._omBgAudioCtx = new AudioCtx();
            }
            if (ctx.state === 'suspended' && typeof ctx.resume === 'function') {
                ctx.resume().catch(function () {});
            }
            var now = ctx.currentTime;
            var notes = [
                { freq: 880.0, start: 0.00, dur: 0.22 },
                { freq: 1318.51, start: 0.14, dur: 0.42 }
            ];
            for (var i = 0; i < notes.length; i++) {
                var n = notes[i];
                var osc = ctx.createOscillator();
                var gain = ctx.createGain();
                osc.type = 'triangle';
                osc.frequency.setValueAtTime(n.freq, now + n.start);
                gain.gain.setValueAtTime(0.0001, now + n.start);
                gain.gain.exponentialRampToValueAtTime(0.32 * gainLevel, now + n.start + 0.02);
                gain.gain.exponentialRampToValueAtTime(0.0001, now + n.start + n.dur);
                osc.connect(gain);
                gain.connect(ctx.destination);
                osc.start(now + n.start);
                osc.stop(now + n.start + n.dur + 0.02);
            }
        } catch (e) {}
    }
});
