const observers = new WeakMap();

// SkiaSharp.Views.Blazor resizes the canvas bitmap the moment it learns a new size
// (SKHtmlCanvas.requestAnimationFrame(renderLoop, width, height) writes canvas.width/height) and
// draws on the NEXT animation frame. A new size arrives from a ResizeObserver, which the browser runs
// after this frame's animation callbacks and before painting, so that frame was painted with the
// freshly cleared bitmap: a one-frame blank after every resize (seen when a window resize settles).
// When a call really changes the bitmap size, draw right away in a microtask, still before the
// browser paints. Calls with an unchanged size (every normal frame) are untouched.
let skiaCanvasPatch = null;
let skiaHtmlCanvas = null;

// Skia asks for the GPU's name (UNMASKED_RENDERER_WEBGL) when it makes its GPU context: a valid query only once this
// extension is enabled, else the browser logs INVALID_ENUM (an error in WebKit). Enabled on every WebGL context
// SkiaSharp makes, on one it made already, and again on a restored context.
function enableRendererInfo(gl) {
    try {
        if (gl && gl.getSupportedExtensions()?.includes('WEBGL_debug_renderer_info'))
            gl.getExtension('WEBGL_debug_renderer_info');
    } catch { /* no such extension here: Skia's query stays as it was */ }
}

function patchRendererInfo(SKHtmlCanvas) {
    if (!SKHtmlCanvas || SKHtmlCanvas.createWebGLContext?.drawnUiRendererInfo) return;
    const original = SKHtmlCanvas.createWebGLContext;
    const patched = function (htmlCanvas) {
        const ctx = original.call(this, htmlCanvas);
        if (ctx) enableRendererInfo(SKHtmlCanvas.getGL().getContext(ctx)?.GLctx);
        return ctx;
    };
    patched.drawnUiRendererInfo = true;
    SKHtmlCanvas.createWebGLContext = patched;
    for (const canvas of document.querySelectorAll('canvas'))
        enableRendererInfo(canvas.GLctxObject?.GLctx);
}

function patchSkiaCanvasResize() {
    skiaCanvasPatch ??= import(new URL('./_content/SkiaSharp.Views.Blazor/SKHtmlCanvas.js', document.baseURI).href)
        .then(({ SKHtmlCanvas }) => {
            skiaHtmlCanvas = SKHtmlCanvas;
            patchRendererInfo(SKHtmlCanvas);
            const proto = SKHtmlCanvas?.prototype;
            if (!proto || proto.requestAnimationFrame.drawnUiResizePatch) return;
            const original = proto.requestAnimationFrame;
            const patched = function (renderLoop, width, height) {
                if (this.drawnUiContextLost) {   // no frames on a lost WebGL context, see onContextLost
                    if (renderLoop !== undefined) this.renderLoopEnabled = renderLoop;
                    return;
                }
                const canvas = this.htmlCanvas;
                const resized = !!(width && height && canvas && (canvas.width !== width || canvas.height !== height));
                original.call(this, renderLoop, width, height);
                if (!resized) return;
                queueMicrotask(() => {
                    if (!this.htmlCanvas || !this.renderFrameCallback) return;   // disposed meanwhile
                    if (this.glInfo) SKHtmlCanvas.getGL().makeContextCurrent(this.glInfo.context);
                    if (typeof this.renderFrameCallback === 'function') this.renderFrameCallback();
                    else this.renderFrameCallback.invokeMethod('Invoke');
                });
            };
            patched.drawnUiResizePatch = true;
            proto.requestAnimationFrame = patched;
        })
        .catch(() => { /* SkiaSharp not present or its layout changed: keep its own behavior */ });
    return skiaCanvasPatch;
}

// SkiaSharp.Views.Blazor sizes the canvas bitmap from clientWidth (whole CSS pixels) times the device pixel ratio,
// truncated. At fractional display scales (1.25, 1.5) that is often one pixel off the device pixels the canvas covers,
// so the browser resamples the whole bitmap and every glyph goes soft. Its size watcher now reports the CSS size that,
// times the ratio and truncated, is exactly the canvas's device-pixel box (ResizeObserver devicePixelContentBoxSize;
// where the browser lacks it, Safari, the fractional CSS size times the ratio, rounded). Where devicePixelRatio and
// the box disagree by more than 2% (DPR emulation, DevTools device mode, some zoom levels) the ratio SkiaSharp scales
// with (its DpiWatcher) is the box over the CSS size, so the layout keeps the page's width.
let skiaSizePatch = null;

function patchSkiaSizeWatcher() {
    skiaSizePatch ??= Promise.all([
        import(new URL('./_content/SkiaSharp.Views.Blazor/SizeWatcher.js', document.baseURI).href),
        import(new URL('./_content/SkiaSharp.Views.Blazor/DpiWatcher.js', document.baseURI).href),
    ])
        .then(([{ SizeWatcher }, { DpiWatcher }]) => {
            if (!SizeWatcher || !DpiWatcher || SizeWatcher.drawnUiDevicePixels) return;
            SizeWatcher.drawnUiDevicePixels = true;

            // the ratio of the last canvas reported; devicePixelRatio until a box disagrees with it
            let pixelRatio = null;
            const currentRatio = () => pixelRatio ?? (window.devicePixelRatio || 1);
            DpiWatcher.getDpi = currentRatio;
            DpiWatcher.update = () => {
                if (!DpiWatcher.callback) return;
                const current = currentRatio(), last = DpiWatcher.lastDpi;
                DpiWatcher.lastDpi = current;
                if (Math.abs(last - current) > 0.001) {
                    if (typeof DpiWatcher.callback === 'function') DpiWatcher.callback(last, current);
                    else DpiWatcher.callback.invokeMethod('Invoke', last, current);
                }
            };
            DpiWatcher.start = (callback) => {
                DpiWatcher.lastDpi = currentRatio();
                DpiWatcher.timerId = window.setInterval(DpiWatcher.update, 1000);
                DpiWatcher.callback = callback;
                return DpiWatcher.lastDpi;
            };
            if (DpiWatcher.timerId) { // already started with the original update: poll with this one
                window.clearInterval(DpiWatcher.timerId);
                DpiWatcher.timerId = window.setInterval(DpiWatcher.update, 1000);
            }

            const invoke = (element) => {
                const instance = element?.SizeWatcher;
                if (!instance || !instance.callback) return;
                const rect = element.getBoundingClientRect();
                const dpr = window.devicePixelRatio || 1;
                let ratio = dpr;
                let width = element.drawnUiDeviceBox?.[0], height = element.drawnUiDeviceBox?.[1];
                if (!width || !height) {
                    width = Math.round(rect.width * ratio);
                    height = Math.round(rect.height * ratio);
                } else if (rect.width > 0 && Math.abs(width / rect.width - dpr) > dpr * 0.02) {
                    ratio = width / rect.width;
                }
                pixelRatio = ratio === dpr ? null : ratio;
                DpiWatcher.update(); // the new ratio first, then the size, so the bitmap is the box
                const cssWidth = (width + 0.01) / ratio, cssHeight = (height + 0.01) / ratio;
                if (typeof instance.callback === 'function') instance.callback(cssWidth, cssHeight);
                else instance.callback.invokeMethod('Invoke', cssWidth, cssHeight);
            };

            const observer = new ResizeObserver((entries) => {
                for (const entry of entries) {
                    const box = entry.devicePixelContentBoxSize?.[0];
                    entry.target.drawnUiDeviceBox = box ? [box.inlineSize, box.blockSize] : null;
                    invoke(entry.target);
                }
            });
            const observe = (element) => {
                try { observer.observe(element, { box: 'device-pixel-content-box' }); }
                catch { observer.observe(element); }
            };

            // canvases already watched move to this observer, which reports them at once
            const previous = SizeWatcher.observer;
            SizeWatcher.elements ??= new Map();
            SizeWatcher.invoke = invoke;
            SizeWatcher.observer = { observe, unobserve: (element) => observer.unobserve(element) };
            if (previous) {
                previous.disconnect?.();
                for (const element of SizeWatcher.elements.values()) if (element) observe(element);
            }
        })
        .catch(() => { /* SkiaSharp not present or its layout changed: keep its own behavior */ });
    return skiaSizePatch;
}

// A lost WebGL context (GPU reset, driver update, too many contexts) comes back only if the loss is
// prevented. While it is lost SkiaSharp's canvas draws nothing. On restore the same WebGL object gets a
// new Emscripten GL handle (fresh extensions and object tables), .NET drops the lost Skia context
// (Canvas.OnWebGLContextRestored), then frames resume and draw everything again.
function onContextLost(e) {
    e.preventDefault();
    const view = e.target.SKHtmlCanvas;
    if (!view) return;
    view.drawnUiContextLost = true;
    if (view.renderLoopRequest !== 0) {
        window.cancelAnimationFrame(view.renderLoopRequest);
        view.renderLoopRequest = 0;
    }
    console.warn('DrawnUI: WebGL context lost');
}

async function onContextRestored(e, dotNetRef) {
    const view = e.target.SKHtmlCanvas;
    if (!view?.glInfo) return;
    const GL = skiaHtmlCanvas?.getGL() ?? globalThis.SkiaSharpGL;
    const old = GL.getContext(view.glInfo.context);
    const gl = old.GLctx, attributes = old.attributes;
    GL.deleteContext(view.glInfo.context); // before registering: it clears canvas.GLctxObject
    const handle = GL.registerContext(gl, attributes);
    GL.makeContextCurrent(handle);
    enableRendererInfo(gl);
    view.glInfo.context = handle;
    await dotNetRef.invokeMethodAsync('OnWebGLContextRestored');
    view.drawnUiContextLost = false;
    console.warn('DrawnUI: WebGL context restored');
    view.requestAnimationFrame();
}

function isElementFullscreen(element, simulatedFullscreen) {
    return simulatedFullscreen === true || document.fullscreenElement === element || document.webkitFullscreenElement === element;
}

function isMobileBrowserCore() {
    const navigatorRef = globalThis.navigator;
    if (!navigatorRef) {
        return false;
    }

    if (typeof navigatorRef.userAgentData?.mobile === 'boolean') {
        return navigatorRef.userAgentData.mobile;
    }

    const userAgent = navigatorRef.userAgent || navigatorRef.vendor || '';
    if (/android|webos|iphone|ipad|ipod|blackberry|iemobile|opera mini|mobile/i.test(userAgent)) {
        return true;
    }

    const coarsePointer = globalThis.matchMedia?.('(pointer: coarse)')?.matches === true;
    const smallViewport = globalThis.matchMedia?.('(max-width: 900px)')?.matches === true;
    const hasTouch = (navigatorRef.maxTouchPoints || 0) > 1;

    return coarsePointer && smallViewport && hasTouch;
}

function notifyFullscreen(element, dotNetRef, simulatedFullscreen) {
    dotNetRef.invokeMethodAsync('OnFullscreenChanged', isElementFullscreen(element, simulatedFullscreen));
    dotNetRef.invokeMethodAsync('OnPageFullscreenChanged', isPageFullscreen());
}

/** Something on the page is fullscreen (Super.IsFullscreen). */
export function isPageFullscreen() {
    return !!(document.fullscreenElement || document.webkitFullscreenElement);
}

/**
 * Super.SetFullscreen: the page goes fullscreen, or leaves whatever is fullscreen. Browsers allow it only shortly
 * after the user's input; a refusal is logged and the state the page stayed in is returned.
 */
export async function setPageFullscreen(enabled) {
    const page = document.documentElement;
    try {
        if (enabled && !isPageFullscreen()) {
            const enter = page.requestFullscreen || page.webkitRequestFullscreen;
            if (enter) await enter.call(page);
        } else if (!enabled && isPageFullscreen()) {
            const exit = document.exitFullscreen || document.webkitExitFullscreen;
            if (exit) await exit.call(document);
        }
    } catch (e) {
        console.warn('DrawnUI fullscreen', e);
    }
    return isPageFullscreen();
}

function notifySize(element, dotNetRef, width, height) {
    const nextWidth = Math.max(1, width);
    const nextHeight = Math.max(1, height);
    dotNetRef.invokeMethodAsync('OnHostResized', nextWidth, nextHeight);
}

export function getHostSize(element) {
    const rect = element.getBoundingClientRect();
    return {
        width: Math.max(1, rect.width),
        height: Math.max(1, rect.height)
    };
}

export function isCanvasFullscreen(element) {
    if (!element) {
        return false;
    }

    const state = observers.get(element);
    return isElementFullscreen(element, state?.simulatedFullscreen === true);
}

export function isMobileBrowser() {
    return isMobileBrowserCore();
}

// allowSnapshot is kept for the .NET caller's signature: the resize snapshot overlay it enabled is gone,
// the canvas now follows its host live instead of freezing at the old size until resizing stops.
export function attachCanvasHost(element, dotNetRef, allowSnapshot) {
    detachCanvasHost(element);
    patchSkiaCanvasResize();
    patchSkiaSizeWatcher();

    const state = {
        resizeObserver: null,
        onFullscreenChange: null,
        onSimulatedFullscreen: null,
        simulatedFullscreen: false,
        mutationObserver: null,
        onContextLost,
        onContextRestored: (e) => onContextRestored(e, dotNetRef),
    };

    // The browser delivers ResizeObserver callbacks at most once per frame, so passing every size on
    // keeps the canvas at the real size during a window drag (as the desktop heads do) without flooding.
    const resizeObserver = new ResizeObserver((entries) => {
        for (const entry of entries) {
            notifySize(entry.target, dotNetRef, entry.contentRect.width, entry.contentRect.height);
        }
    });

    const onFullscreenChange = () => {
        const rect = element.getBoundingClientRect();
        notifySize(element, dotNetRef, rect.width, rect.height);
        notifyFullscreen(element, dotNetRef, state.simulatedFullscreen);
    };

    // Handles CSS-simulated fullscreen for browsers/WebViews that don't support the Fullscreen API
    // (e.g. Telegram in-app browser, WKWebView on iOS). The app dispatches 'drawnui-simulated-fullscreen'
    // when it detects that requestFullscreen() is unavailable or fails.
    const onSimulatedFullscreen = (e) => {
        state.simulatedFullscreen = e.detail?.enabled === true;
        notifyFullscreen(element, dotNetRef, state.simulatedFullscreen);
    };

    state.resizeObserver = resizeObserver;
    state.onFullscreenChange = onFullscreenChange;
    state.onSimulatedFullscreen = onSimulatedFullscreen;
    state.mutationObserver = new MutationObserver(() => {});
    observers.set(element, state);

    resizeObserver.observe(element);
    state.mutationObserver.observe(element, { childList: true, subtree: true, attributes: true, attributeFilter: ['width', 'height', 'style'] });
    document.addEventListener('fullscreenchange', onFullscreenChange);
    document.addEventListener('webkitfullscreenchange', onFullscreenChange);
    document.addEventListener('drawnui-simulated-fullscreen', onSimulatedFullscreen);
    // capture: the events do not bubble, and the canvas inside the host may be replaced
    element.addEventListener('webglcontextlost', state.onContextLost, true);
    element.addEventListener('webglcontextrestored', state.onContextRestored, true);

    const rect = element.getBoundingClientRect();
    notifySize(element, dotNetRef, rect.width, rect.height);
    notifyFullscreen(element, dotNetRef, state.simulatedFullscreen);
}

export function detachCanvasHost(element) {
    const state = observers.get(element);
    if (!state) {
        return;
    }

    state.resizeObserver.disconnect();
    state.mutationObserver?.disconnect();
    document.removeEventListener('fullscreenchange', state.onFullscreenChange);
    document.removeEventListener('webkitfullscreenchange', state.onFullscreenChange);
    document.removeEventListener('drawnui-simulated-fullscreen', state.onSimulatedFullscreen);
    element.removeEventListener('webglcontextlost', state.onContextLost, true);
    element.removeEventListener('webglcontextrestored', state.onContextRestored, true);
    state.themeQuery?.removeEventListener('change', state.onThemeChange);
    observers.delete(element);
}

/** Reports the system's dark (true) or light (false) appearance now, then once per change, until detachCanvasHost. */
export function watchSystemTheme(element, dotNetRef) {
    const state = observers.get(element);
    if (!state || state.themeQuery || !window.matchMedia) {
        return;
    }

    state.themeQuery = window.matchMedia('(prefers-color-scheme: dark)');
    state.onThemeChange = (e) => dotNetRef.invokeMethodAsync('OnSystemThemeChanged', e.matches);
    state.themeQuery.addEventListener('change', state.onThemeChange);
    dotNetRef.invokeMethodAsync('OnSystemThemeChanged', state.themeQuery.matches);
}

export async function setCanvasFullscreen(element, enabled) {
    if (!element) {
        return false;
    }

    const state = observers.get(element);

    // If the Fullscreen API is not available (WebView, Telegram in-app browser, etc.),
    // honour the simulated state that was set via the 'drawnui-simulated-fullscreen' event.
    if (!document.fullscreenEnabled) {
        if (state) state.simulatedFullscreen = enabled;
        return enabled;
    }

    try {
        if (enabled) {
            if (isElementFullscreen(element, state?.simulatedFullscreen)) {
                return true;
            }

            if (document.fullscreenElement && document.fullscreenElement !== element) {
                await document.exitFullscreen();
            }

            if (element.requestFullscreen) {
                await element.requestFullscreen();
            } else if (element.webkitRequestFullscreen) {
                await element.webkitRequestFullscreen();
            }

            return isElementFullscreen(element, state?.simulatedFullscreen);
        }

        if (isElementFullscreen(element, state?.simulatedFullscreen)) {
            if (document.exitFullscreen) {
                await document.exitFullscreen();
            } else if (document.webkitExitFullscreen) {
                await document.webkitExitFullscreen();
            }
        }
    } catch {
    }

    return isElementFullscreen(element, state?.simulatedFullscreen);
}
