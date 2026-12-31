// DrawnUI.Web — SkiaSharp canvas bridge for pure WebAssembly (no Blazor).
// Ported from SkiaSharp.Views.Blazor SKHtmlCanvas.ts + SKHtmlCanvasInterop.cs.
//
// Two rendering paths:
//   GL (GPU)    — Emscripten GL.createContext → GRContext → SKSurface on framebuffer. Zero copy.
//   Raster (CPU)— 2D context + putImageData from pinned byte[] buffer.
//
// Export-friendly: designed so this could be contributed back as SkiaSharp.Views.Web.
//
// EVERY NEW EXPORT also goes into both __drawnuiWeb lists at the end of this file, or a page that loads this module
// twice runs that export on the second copy, which nothing wired.

// --- Emscripten aliases (resolved at runtime, not import-time) ---
function getGL() {
    // The Emscripten GL object is exposed on globalThis.SkiaSharpGL by the native
    // InterceptBrowserObjects() call (C#), linked via --js-library SkiaSharpInterop.js.
    // Do NOT probe Module.GL / getDotnetRuntime().Module.GL: GL is not in
    // EXPORTED_RUNTIME_METHODS, and accessing it ABORTS the .NET WASM runtime.
    return globalThis.SkiaSharpGL || null;
}
function getModule() {
    return globalThis.SkiaSharpModule || null;
}
function getGLctx() {
    const GL = getGL();
    if (!GL) return null;
    return (GL.currentContext && GL.currentContext.GLctx) || (typeof GLctx !== 'undefined' ? GLctx : null);
}

// --- Per-canvas view state (mirrors SKHtmlCanvas class) ---
const views = new Map(); // elementId → SKHtmlCanvasView

class SKHtmlCanvasView {
    constructor(htmlCanvas, renderFrameCallback) {
        this.htmlCanvas = htmlCanvas;
        this.renderFrameCallback = renderFrameCallback; // C# [JSExport] function
        this.glInfo = null;        // { context, fboId, stencil, sample, depth } or null for raster
        this.contextLost = false;  // WebGL context lost, no frames until the browser restores it
        this.renderLoopEnabled = false;
        this.renderLoopRequest = 0;
    }

    deinit() {
        this.setEnableRenderLoop(false);
    }

    requestAnimationFrame(renderLoop, width, height) {
        if (renderLoop !== undefined && this.renderLoopEnabled !== renderLoop)
            this.setEnableRenderLoop(renderLoop);

        if (width && height) {
            this.htmlCanvas.width = width;
            this.htmlCanvas.height = height;
        }

        if (this.renderLoopRequest !== 0 || this.contextLost)
            return;

        this.renderLoopRequest = window.requestAnimationFrame(() => {
            if (this.glInfo) {
                const GL = getGL();
                if (GL) GL.makeContextCurrent(this.glInfo.context);
            }

            if (this.renderFrameCallback) {
                this.renderFrameCallback();
            }
            this.renderLoopRequest = 0;

            if (this.renderLoopEnabled)
                this.requestAnimationFrame();
        });
    }

    setEnableRenderLoop(enable) {
        this.renderLoopEnabled = enable;
        if (enable) {
            this.requestAnimationFrame();
        } else if (this.renderLoopRequest !== 0) {
            window.cancelAnimationFrame(this.renderLoopRequest);
            this.renderLoopRequest = 0;
        }
    }

    // Raster path: blit byte[] to 2D context (pure WASM passes array, not pointer)
    putImageData(pixels, width, height) {
        if (this.glInfo || !pixels || width <= 0 || height <= 0)
            return false;

        const ctx2d = this.htmlCanvas.getContext('2d');
        if (!ctx2d) {
            console.error('Failed to obtain 2D canvas context.');
            return false;
        }

        this.htmlCanvas.width = width;
        this.htmlCanvas.height = height;

        const buffer = new Uint8ClampedArray(pixels.buffer || pixels, 0, width * height * 4);
        const imageData = new ImageData(buffer, width, height);
        ctx2d.putImageData(imageData, 0, 0);
        return true;
    }
}

// --- WebGL context creation (mirrors SKHtmlCanvas.createWebGLContext) ---
function createWebGLContext(htmlCanvas) {
    const contextAttributes = {
        alpha: 1,
        depth: 1,
        stencil: 8,
        antialias: 1,
        premultipliedAlpha: 1,
        preserveDrawingBuffer: 0,
        preferLowPowerToHighPerformance: 0,
        failIfMajorPerformanceCaveat: 0,
        majorVersion: 2,
        minorVersion: 0,
        enableExtensionsByDefault: 1,
        explicitSwapControl: 0,
        renderViaOffscreenBackBuffer: 0,
    };

    const GL = getGL();
    if (!GL) {
        console.error('Emscripten GL module not found. GPU rendering unavailable.');
        return null;
    }

    let ctx = GL.createContext(htmlCanvas, contextAttributes);
    if (!ctx && contextAttributes.majorVersion > 1) {
        console.warn('Falling back to WebGL 1.0');
        contextAttributes.majorVersion = 1;
        contextAttributes.minorVersion = 0;
        ctx = GL.createContext(htmlCanvas, contextAttributes);
    }
    if (ctx) enableRendererInfo(GL.getContext(ctx)?.GLctx);
    return ctx;
}

// Skia asks for the GPU's name (UNMASKED_RENDERER_WEBGL) when it makes its GPU context: a valid query only once this
// extension is enabled, else the browser logs INVALID_ENUM (an error in WebKit). Enabled again on a restored context.
function enableRendererInfo(gl) {
    try {
        if (gl && gl.getSupportedExtensions()?.includes('WEBGL_debug_renderer_info'))
            gl.getExtension('WEBGL_debug_renderer_info');
    } catch { /* no such extension here: Skia's query stays as it was */ }
}

// ============================================================================
// Exported functions — called from C# via [JSImport]
// ============================================================================

/**
 * Initialize a GPU (WebGL) canvas view. Returns GL info or null on failure.
 * Mirrors SKHtmlCanvas.initGL.
 */
export function initGL(elementId, callback, restoredCallback) {
    const canvasEl = document.getElementById(elementId);
    if (!canvasEl) {
        console.error(`Canvas element "${elementId}" not found`);
        return null;
    }

    const view = new SKHtmlCanvasView(canvasEl, callback);
    views.set(elementId, view);

    const ctx = createWebGLContext(canvasEl);
    if (!ctx) {
        console.error('Failed to create WebGL context');
        return null;
    }

    const GL = getGL();
    GL.makeContextCurrent(ctx);

    const GLctx = getGLctx();
    if (!GLctx) {
        console.error('Failed to get current WebGL context');
        return null;
    }

    const fbo = GLctx.getParameter(GLctx.FRAMEBUFFER_BINDING);
    view.glInfo = {
        context: ctx,
        fboId: fbo ? fbo.id : 0,
        stencil: GLctx.getParameter(GLctx.STENCIL_BITS),
        sample: 0,
        depth: GLctx.getParameter(GLctx.DEPTH_BITS),
    };

    // A lost context (GPU reset, driver update, too many contexts) comes back only if the loss is
    // prevented. On restore the same WebGL object gets a new Emscripten handle (fresh extensions and
    // object tables), C# abandons its Skia context, and the next frame draws everything again.
    canvasEl.addEventListener('webglcontextlost', (e) => {
        e.preventDefault();
        view.contextLost = true;
        if (view.renderLoopRequest !== 0) {
            window.cancelAnimationFrame(view.renderLoopRequest);
            view.renderLoopRequest = 0;
        }
        console.warn('DrawnUI.Web: WebGL context lost');
    });
    canvasEl.addEventListener('webglcontextrestored', () => {
        const GL = getGL();
        const old = GL.getContext(view.glInfo.context);
        const gl = old.GLctx, attributes = old.attributes;
        GL.deleteContext(view.glInfo.context); // before registering: it clears canvas.GLctxObject
        const handle = GL.registerContext(gl, attributes);
        GL.makeContextCurrent(handle);
        enableRendererInfo(gl);
        view.glInfo.context = handle;
        view.contextLost = false;
        if (restoredCallback) restoredCallback();
        console.warn('DrawnUI.Web: WebGL context restored');
        view.requestAnimationFrame();
    });

    console.log(`DrawnUI.Web GL init: fbo=${view.glInfo.fboId} stencil=${view.glInfo.stencil} depth=${view.glInfo.depth}`);
    return view.glInfo;
}

/**
 * Initialize a raster (CPU) canvas view. Returns true on success.
 */
export function initRaster(elementId, callback) {
    const canvasEl = document.getElementById(elementId);
    if (!canvasEl) {
        console.error(`Canvas element "${elementId}" not found`);
        return false;
    }

    const view = new SKHtmlCanvasView(canvasEl, callback);
    views.set(elementId, view);
    return true;
}

/** Deinitialize a canvas view. */
export function deinit(elementId) {
    const view = views.get(elementId);
    if (!view) return;
    view.deinit();
    views.delete(elementId);
}

/** Request a frame render. Optionally set render loop + resize. */
export function requestAnimationFrame(elementId, renderLoop, width, height) {
    const view = views.get(elementId);
    if (!view) return;
    view.requestAnimationFrame(renderLoop, width, height);
}

/** Enable/disable continuous render loop. */
export function setEnableRenderLoop(elementId, enable) {
    const view = views.get(elementId);
    if (!view) return;
    view.setEnableRenderLoop(enable);
}

/** Raster path: blit pixel buffer to canvas via putImageData. */
export function putImageData(elementId, pixels, width, height) {
    const view = views.get(elementId);
    if (!view) return;
    view.putImageData(pixels, width, height);
}

// ============================================================================
// Legacy compat — old initCanvas/getCanvasWidth etc. (used during bring-up)
// ============================================================================

let canvas = null;
let ctx = null;

// The canvas RunAsync was given (its element id); the old (width, height) call means "drawnui-canvas".
export function initCanvas(elementId) {
    const id = typeof elementId === 'string' ? elementId : 'drawnui-canvas';
    canvas = document.getElementById(id);
    if (!canvas) {
        console.error(`Canvas element with id "${id}" not found`);
        return;
    }
    // Do NOT acquire a 2D context here: a canvas can only ever hold ONE context
    // type. Grabbing '2d' permanently blocks the WebGL (GPU) path. The raster
    // fallback lazily acquires '2d' in putImageData only if GPU init fails.
    setupInputHandlers();
    reportCanvasSize();
}

export function getCanvasWidth() {
    return canvas ? canvas.clientWidth : 0;
}

export function getCanvasHeight() {
    return canvas ? canvas.clientHeight : 0;
}

export function getDevicePixelRatio() {
    return window.devicePixelRatio || 1;
}

// Absolute base URL (respects <base href>) so C# HttpClient can resolve relative
// font/asset paths. WasmFilesToBundle is a no-op in the .NET WASM SDK, so fonts are
// served as normal static web assets and fetched over HTTP, mirroring the Blazor path.
export function getBaseUrl() {
    return document.baseURI;
}

export function requestAnimationFrameLegacy() {
    window.requestAnimationFrame(handleFrame);
}

function handleFrame(timestamp) {
    if (onBrowserFrame) onBrowserFrame(timestamp);
}

// The canvas's real box in device pixels, from a ResizeObserver; null where the browser does not report it (Safari).
let _deviceBox = null;

// The bitmap matches the device pixels the canvas covers, so the browser shows it 1:1 (a bitmap one pixel off is
// resampled whole and every glyph goes soft at fractional display scales). Without the device box: the fractional
// CSS size times the ratio, rounded.
function reportCanvasSize() {
    if (!canvas) return;
    const rect = canvas.getBoundingClientRect();
    let pixelRatio = getDevicePixelRatio();
    let width = _deviceBox?.[0], height = _deviceBox?.[1];
    if (!width || !height) {
        width = Math.round(rect.width * pixelRatio);
        height = Math.round(rect.height * pixelRatio);
    } else if (rect.width > 0 && Math.abs(width / rect.width - pixelRatio) > pixelRatio * 0.02) {
        // the box and devicePixelRatio disagree (DPR emulation, device mode, some zoom levels): the scale follows
        // the box, or the layout would be wider or narrower than the page
        pixelRatio = width / rect.width;
    }
    canvas.width = width;
    canvas.height = height;
    // the CSS size .NET multiplies back by the ratio and truncates: exactly this bitmap
    if (onCanvasResize) onCanvasResize((width + 0.01) / pixelRatio, (height + 0.01) / pixelRatio, pixelRatio);
}

function watchCanvasSize() {
    if (typeof ResizeObserver !== 'function') {
        window.addEventListener('resize', reportCanvasSize);
        return;
    }
    const observer = new ResizeObserver(entries => {
        const box = entries[entries.length - 1].devicePixelContentBoxSize?.[0];
        _deviceBox = box ? [box.inlineSize, box.blockSize] : null;
        reportCanvasSize();
    });
    try {
        observer.observe(canvas, { box: 'device-pixel-content-box' });
    } catch {
        observer.observe(canvas); // no device-pixel box: the content box, sized from the CSS size
        window.addEventListener('resize', reportCanvasSize); // a ratio change without a CSS size change
    }
}

function setupInputHandlers() {
    if (!canvas) return;
    // Pointer coords must be canvas-relative: clientX/Y are viewport-relative, so subtract the
    // canvas bounding rect. Required whenever the canvas is not at the viewport origin (e.g. an
    // aspect-locked / centered / letterboxed canvas); harmless when it is at 0,0.
    const relX = e => e.clientX - canvas.getBoundingClientRect().left;
    const relY = e => e.clientY - canvas.getBoundingClientRect().top;
    const fingers = new Map(); // touch pointers counted as down: id -> its down event and its Touch.identifier
    let lastTouchDown = null;
    const press = e => {
        if (e.pointerType === 'touch') {
            fingers.set(e.pointerId, { at: e, touch: undefined });
            lastTouchDown = e;
        }
        onPointerDown?.(e.pointerId, relX(e), relY(e), e.button, e.buttons, e.pointerType ?? 'mouse');
    };
    canvas.addEventListener('pointerdown', press);
    canvas.addEventListener('pointermove', e => onPointerMove?.(e.pointerId, relX(e), relY(e), e.buttons, e.pointerType ?? 'mouse'));
    canvas.addEventListener('pointerup', e => {
        fingers.delete(e.pointerId);
        onPointerUp?.(e.pointerId, relX(e), relY(e), e.button, e.buttons, e.pointerType ?? 'mouse');
        if (e.pointerType !== 'mouse') {
            _updateTouchAction?.();
            touchUps.push(performance.now());
            if (touchUps.length > 2) touchUps.shift();
        }
    });
    // iOS Safari takes the second tap of a double tap for itself: no pointer or touch event for it, only click, click
    // and dblclick. A dblclick that follows ONE touch release (the other browsers deliver both taps first) brings that
    // tap back as a touch tap at its place, so a double tap reaches the controls (a 3D viewer's reset), as in
    // DrawnUi.React. For a mouse, or when both taps came, it adds nothing.
    const touchUps = [];
    canvas.addEventListener('dblclick', e => {
        const now = performance.now(), recent = touchUps.filter(t => now - t < 700);
        touchUps.length = 0;
        if (recent.length !== 1) return;
        const id = 2_000_000 + Math.floor(now);
        onPointerDown?.(id, relX(e), relY(e), 0, 1, 'touch');
        onPointerUp?.(id, relX(e), relY(e), 0, 0, 'touch');
    });
    canvas.addEventListener('pointercancel', e => { fingers.delete(e.pointerId); onPointerCancel?.(e.pointerId); if (e.pointerType !== 'mouse') _updateTouchAction?.(); });
    // The browser's own count of fingers decides who is down: iPhone Safari can take a running touch for its page swipe
    // and never report its end, and the next finger would count as the second one of a pinch. Whoever is still counted
    // when the first finger lands, or when no finger is left, is cancelled (a cancel is no tap).
    // One of two fingers can lose its end too while the other stays down: a counted finger whose touch is gone from the
    // list every touch event carries is cancelled; the finger a touchend is about ends with its own pointerup.
    const dropFingers = isLost => {
        const lost = [...fingers].filter(([, f]) => !isLost || isLost(f)).map(([id]) => id);
        if (!lost.length) return;
        for (const id of lost) fingers.delete(id);
        for (const id of lost) onPointerCancel?.(id);
        _updateTouchAction?.();
    };
    const matchTouches = e => {
        for (const t of e.changedTouches) {
            const far = f => Math.hypot(f.at.clientX - t.clientX, f.at.clientY - t.clientY);
            const near = [...fingers.values()].filter(f => f.touch === undefined).sort((a, b) => far(a) - far(b))[0];
            if (near) near.touch = t.identifier;
        }
    };
    const dropLostFingers = e => {
        const known = new Set([...e.touches, ...(e.type === 'touchend' ? e.changedTouches : [])].map(t => t.identifier));
        dropFingers(f => f.touch !== undefined && !known.has(f.touch));
    };
    window.addEventListener('pointerdown', e => { if (e.pointerType === 'touch' && e.isPrimary) dropFingers(); }, true);
    window.addEventListener('touchstart', e => {
        matchTouches(e);
        dropLostFingers(e);
        // one finger on the glass, but the browser called it the second: it starts anew as the first
        if (e.touches.length !== 1 || fingers.size < 2) return;
        dropFingers();
        press(lastTouchDown);
    }, { capture: true, passive: true });
    window.addEventListener('touchmove', dropLostFingers, { capture: true, passive: true });
    for (const name of ['touchend', 'touchcancel'])
        window.addEventListener(name, e => { if (e.touches.length) dropLostFingers(e); else dropFingers(); }, { capture: true, passive: true });
    window.addEventListener('pagehide', () => dropFingers());
    document.addEventListener('visibilitychange', () => { if (document.hidden) dropFingers(); });
    // Gestures="Enabled" shares the wheel with the page: the default is prevented only when a control used it
    canvas.addEventListener('wheel', e => { const used = moduleOnWheel?.(e.deltaX, e.deltaY, e.deltaMode, relX(e), relY(e), e.ctrlKey || e.metaKey); if (!_shareInput || used) e.preventDefault(); }, { passive: false });
    // right click / long press / Menu key: a control that handles ContextMenu suppresses the browser menu
    canvas.addEventListener('contextmenu', e => { if (onContextMenu?.(relX(e), relY(e), e.pointerType ?? 'mouse')) e.preventDefault(); });
    // while an editor's text input has the page focus (a tap's pointerup may just have given it), a press on the canvas
    // leaves it there: the drawn controls decide whether the editor keeps its focus. A touch makes no mouse events, whose
    // press would take the focus back to the page and close the on-screen keyboard.
    canvas.addEventListener('touchend', e => { if (textInputEl && document.activeElement === textInputEl) e.preventDefault(); }, { passive: false });
    canvas.addEventListener('mousedown', e => { if (textInputEl && document.activeElement === textInputEl) e.preventDefault(); });
    watchCanvasSize();
}

// ============================================================================
// Gesture lock — mirrors Blazor Canvas GestureStyle (Lock/Enabled) at lib level.
// Web has no AppoMobi TouchEffect to preventDefault the touch stream, so for Lock
// we also kill iOS rubber-band / edge-swipe-away via a non-passive touchmove guard
// + overscroll-behavior on the page. CSS-only (Enabled) costs nothing per frame.
// ============================================================================

let _shareInput = false;          // Gestures="Enabled": wheel and touch pans are shared with the page
let _updateTouchAction = null;    // recomputes the canvas touch-action from what the page can scroll
let _touchObserver = null;        // html / body ResizeObserver feeding _updateTouchAction
let _gestureGuardEl = null;       // canvas the guard is bound to
let _gestureGuardHandler = null;  // touchmove listener (non-passive)

// Gestures="Enabled" shares touch pans with the page like MAUI's Enabled inside a native scroll view: along an axis the
// page (or a scrolling ancestor) can scroll, the browser takes the pan and cancels the pointer; taps and the other axis
// stay on the canvas. A page that cannot scroll keeps every touch on the canvas. touch-action is read when a touch
// starts, so it is kept current ahead of time (attach, window / html / body resize, after every touch).
function pageScrollAxes(element) {
    const scrolls = (v) => v === 'auto' || v === 'scroll' || v === 'overlay';
    const clips = (v) => v === 'hidden' || v === 'clip';
    let x = false, y = false;
    for (let n = element.parentElement; n && n !== document.body && n !== document.documentElement; n = n.parentElement) {
        const st = getComputedStyle(n);
        if (!y && scrolls(st.overflowY) && n.scrollHeight > n.clientHeight + 1) y = true;
        if (!x && scrolls(st.overflowX) && n.scrollWidth > n.clientWidth + 1) x = true;
    }
    const root = document.scrollingElement || document.documentElement;
    const hs = getComputedStyle(document.documentElement), bs = getComputedStyle(document.body);
    if (!y && !clips(hs.overflowY) && !clips(bs.overflowY) && root.scrollHeight > root.clientHeight + 1) y = true;
    if (!x && !clips(hs.overflowX) && !clips(bs.overflowX) && root.scrollWidth > root.clientWidth + 1) x = true;
    // a canvas filling a framed document (a widget in an iframe): the page that scrolls is the parent, which a
    // cross-origin frame cannot inspect, so assume it scrolls vertically; horizontal pans and taps stay on the canvas
    if (!y && window.self !== window.top) y = true;
    return x && y ? 'pan-x pan-y' : y ? 'pan-y' : x ? 'pan-x' : 'none';
}

function detachTouchSharing() {
    if (_updateTouchAction) window.removeEventListener('resize', _updateTouchAction);
    _touchObserver?.disconnect();
    _touchObserver = null;
    _updateTouchAction = null;
}

function detachGestureGuard() {
    if (_gestureGuardEl && _gestureGuardHandler) {
        _gestureGuardEl.removeEventListener('touchmove', _gestureGuardHandler);
    }
    _gestureGuardEl = null;
    _gestureGuardHandler = null;
}

/**
 * The canvas draws its own selection and menus in every gesture mode: a long press never starts the browser's
 * text selection or callout on it.
 * @param {string} elementId canvas element id
 */
export function applyNoSelect(elementId) {
    const el = document.getElementById(elementId);
    if (!el) return;
    el.style.userSelect = 'none';
    el.style.webkitUserSelect = 'none';
    el.style.webkitTouchCallout = 'none';
}

/**
 * Apply gesture CSS to the canvas (and page) based on the DrawnUI Canvas.Gestures mode.
 * @param {string} elementId canvas element id
 * @param {boolean} lock true = GesturesMode.Lock, false = GesturesMode.Enabled
 */
export function applyGestureStyle(elementId, lock) {
    const el = document.getElementById(elementId);
    if (!el) {
        console.error(`applyGestureStyle: canvas "${elementId}" not found`);
        return;
    }

    Object.assign(el.style, { userSelect: 'none', webkitUserSelect: 'none', webkitTouchCallout: 'none', webkitTapHighlightColor: 'transparent' });
    _shareInput = !lock;
    detachTouchSharing();
    if (lock) {
        el.style.touchAction = 'none';
    } else {
        _updateTouchAction = () => { const pan = pageScrollAxes(el); if (el.style.touchAction !== pan) el.style.touchAction = pan; };
        _updateTouchAction();
        window.addEventListener('resize', _updateTouchAction);
        if (typeof ResizeObserver === 'function') {
            _touchObserver = new ResizeObserver(_updateTouchAction);
            _touchObserver.observe(document.documentElement);
            _touchObserver.observe(document.body);
        }
    }

    if (lock) {
        document.documentElement.style.overscrollBehavior = 'none';
        document.body.style.overscrollBehavior = 'none';

        detachGestureGuard();
        _gestureGuardEl = el;
        _gestureGuardHandler = e => e.preventDefault();
        el.addEventListener('touchmove', _gestureGuardHandler, { passive: false });
    } else {
        document.documentElement.style.overscrollBehavior = '';
        document.body.style.overscrollBehavior = '';
        detachGestureGuard();
    }
}

// ============================================================================
// Accessibility overlay — the Blazor Canvas ARIA overlay for pure WebAssembly: one invisible element per node of
// the accessibility snapshot over the canvas, in reading order. Screen readers read and activate them, Tab walks
// the interactive ones (one Tab stop per arrow-key group), Enter / Space activate, the arrow keys go to the node.
// Pointer input never lands on them (pointer-events: none): the canvas keeps every gesture. The canvas draws the
// keyboard focus ring (it follows scrolling every frame), so the elements have no outline.
// ============================================================================

let _a11y = null;

function ensureA11yStyles() {
    if (document.getElementById('drawnui-a11y-style')) return;
    const style = document.createElement('style');
    style.id = 'drawnui-a11y-style';
    // overflow: clip, not hidden: focusing a node outside the canvas must never scroll the overlay away from it
    style.textContent =
        '.drawnui-a11y-overlay{position:absolute;pointer-events:none;overflow:clip;}' +
        '.drawnui-a11y{position:absolute;background:transparent;color:transparent;font-size:0;' +
        'user-select:none;outline:none;}';
    document.head.appendChild(style);
}

/**
 * Creates the overlay after the canvas element (the next Tab stops of the page follow it) with the C# callbacks:
 * activate(id), key(id, key) -> used, focus(id), blur(id).
 */
export function a11yAttach(elementId, onActivate, onKey, onFocus, onBlur) {
    const canvasEl = document.getElementById(elementId);
    if (!canvasEl) return;
    a11yDetach();
    ensureA11yStyles();
    const overlay = document.createElement('div');
    overlay.className = 'drawnui-a11y-overlay';
    canvasEl.insertAdjacentElement('afterend', overlay);
    const place = () => {
        overlay.style.left = canvasEl.offsetLeft + 'px';
        overlay.style.top = canvasEl.offsetTop + 'px';
        overlay.style.width = canvasEl.clientWidth + 'px';
        overlay.style.height = canvasEl.clientHeight + 'px';
    };
    const observer = typeof ResizeObserver === 'function' ? new ResizeObserver(place) : null;
    observer?.observe(canvasEl);
    window.addEventListener('resize', place);
    place();
    _a11y = { overlay, map: new Map(), updating: false, place, observer, onActivate, onKey, onFocus, onBlur };
}

/** Reports the browser window gaining (true) or losing (false) the keyboard, once per change. */
/** Reports the system's dark (true) or light (false) appearance now, then once per change. */
export function watchSystemTheme(onChanged) {
    const query = window.matchMedia?.('(prefers-color-scheme: dark)');
    if (!query) return;
    query.addEventListener('change', e => onChanged(e.matches));
    onChanged(query.matches);
}

export function watchWindowFocus(onChanged) {
    window.addEventListener('focus', () => onChanged(true));
    window.addEventListener('blur', () => onChanged(false));
}

// Super.SetFullscreen / FullscreenChanged: the page fullscreen, every change reported (Esc and browser UI included)
function pageIsFullscreen() {
    return !!(document.fullscreenElement || document.webkitFullscreenElement);
}

export function watchFullscreen(onChanged) {
    const report = () => onChanged(pageIsFullscreen());
    document.addEventListener('fullscreenchange', report);
    document.addEventListener('webkitfullscreenchange', report);
    report();
}

/** Browsers allow it only shortly after the user's input: a refusal is logged and the page's state returned. */
export async function setPageFullscreen(enabled) {
    const page = document.documentElement;
    try {
        if (enabled && !pageIsFullscreen()) {
            const enter = page.requestFullscreen || page.webkitRequestFullscreen;
            if (enter) await enter.call(page);
        } else if (!enabled && pageIsFullscreen()) {
            const exit = document.exitFullscreen || document.webkitExitFullscreen;
            if (exit) await exit.call(document);
        }
    } catch (e) {
        console.warn('DrawnUI.Web: fullscreen', e);
    }
    return pageIsFullscreen();
}

export function a11yDetach() {
    const a = _a11y;
    if (!a) return;
    _a11y = null;
    a.observer?.disconnect();
    window.removeEventListener('resize', a.place);
    a.overlay.remove();
}

function a11yCreate(id) {
    const el = document.createElement('div');
    el.className = 'drawnui-a11y';
    // a screen reader's click (its activation) on a node that takes input
    el.addEventListener('click', () => { if (el._interactive) _a11y?.onActivate(id); });
    el.addEventListener('keydown', e => {
        const a = _a11y;
        if (!a || !el._interactive) return;
        if (e.key === 'Enter' || e.key === ' ') {
            e.preventDefault(); // Space would scroll the page
            if (!e.repeat) a.onActivate(id);
            a11yUsedKey = e.code;
        } else if (A11Y_KEYS.has(e.key) && a.onKey(id, e.key)) {
            e.preventDefault(); // a slider stepped, or focus moved inside the group
            a11yUsedKey = e.code;
        }
    });
    // the Menu key, Shift+F10 or a screen reader's "show menu" on a focused node: its context menu, at its center
    el.addEventListener('contextmenu', e => {
        const a = _a11y;
        if (!a) return;
        const r = el.getBoundingClientRect(), o = a.overlay.getBoundingClientRect();
        if (onContextMenu?.(r.left + r.width / 2 - o.left, r.top + r.height / 2 - o.top, 'keyboard')) e.preventDefault();
    });
    // Tab from a focused editor passes through its element without focusing the editor again (see editorKeyDown);
    // the editor's own text input taking the page focus keeps the editor focused
    el.addEventListener('focus', () => { if (_a11y && !_a11y.updating && !tabbingFromEditor) _a11y.onFocus(id); });
    el.addEventListener('blur', e => {
        if (_a11y && !_a11y.updating && !(textInputEl && e.relatedTarget === textInputEl)) _a11y.onBlur(id);
    });
    return el;
}

const A11Y_STATES = ['aria-checked', 'aria-selected', 'aria-pressed'];
let a11yUsedKey = null; // the key a node of the overlay just used: the window's keydown reports it handled
const A11Y_KEYS = new Set(['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'Home', 'End', 'PageUp', 'PageDown']);

function a11ySet(el, name, value) {
    if (value === null || value === undefined || value === '') {
        if (el.hasAttribute(name)) el.removeAttribute(name);
    } else if (el.getAttribute(name) !== value) {
        el.setAttribute(name, value);
    }
}

// flags: 1 takes input, 2 Tab stop, 4 has a pressed state, 8 pressed, 16 has a range value, 32 vertical,
// 64 a control role that takes no input (unavailable), 128 the active modal, 256 has an expanded state, 512 expanded,
// 1024 a text field: its content is the typed text
function a11yApply(el, flags, nums, o, strs, s) {
    const interactive = (flags & 1) !== 0;
    el._interactive = interactive;
    a11ySet(el, 'role', strs[s]);
    const label = strs[s + 1];
    a11ySet(el, 'aria-label', label);
    const content = (flags & 1024) ? strs[s + 4] : label; // what a live region announces, a text field's value
    if (el.textContent !== content) el.textContent = content;
    a11ySet(el, 'title', strs[s + 2]);
    a11ySet(el, 'aria-live', strs[s + 3]);
    // the pressed state on the attribute its role is read from (aria-checked for a switch, see Aria.PressedStateAttribute)
    const state = (flags & 4) ? ((flags & 8) ? 'true' : 'false') : null;
    for (const name of A11Y_STATES) a11ySet(el, name, name === strs[s + 5] ? state : null);
    a11ySet(el, 'aria-disabled', (flags & 64) ? 'true' : null);
    // a control that opens something (a menu title, a dropdown): open or closed
    const expandable = (flags & 256) !== 0;
    a11ySet(el, 'aria-expanded', expandable ? ((flags & 512) ? 'true' : 'false') : null);
    a11ySet(el, 'aria-haspopup', expandable && strs[s] === 'menuitem' ? 'menu' : null);
    const value = (flags & 16) !== 0;
    a11ySet(el, 'aria-valuenow', value ? String(nums[o + 4]) : null);
    a11ySet(el, 'aria-valuemin', value ? String(nums[o + 5]) : null);
    a11ySet(el, 'aria-valuemax', value ? String(nums[o + 6]) : null);
    a11ySet(el, 'aria-valuetext', value ? strs[s + 4] : null);
    a11ySet(el, 'aria-orientation', value ? ((flags & 32) ? 'vertical' : 'horizontal') : null);
    // not a Tab stop: -1 still lets a screen reader's focus be moved here (refocus)
    a11ySet(el, 'tabindex', interactive && (flags & 2) ? '0' : '-1');
    el.style.left = nums[o] + 'px';
    el.style.top = nums[o + 1] + 'px';
    el.style.width = nums[o + 2] + 'px';
    el.style.height = nums[o + 3] + 'px';
}

/**
 * The snapshot, in reading order: ints = (id, flags) per node, nums = (left, top, width, height, now, min, max)
 * per node in CSS pixels, strs = (role, label, hint, live, value text, pressed attribute) per node. Elements are kept by id and moved
 * only when the order changed, so the focused one keeps its focus.
 */
export function a11yUpdate(ints, nums, strs) {
    const a = _a11y;
    if (!a) return;
    const active = document.activeElement;
    const focused = active && a.overlay.contains(active) ? active : null;
    a.updating = true;
    try {
        const count = ints.length / 2;
        const keep = new Set();
        let ref = a.overlay.firstChild;
        let modal = false;
        for (let i = 0; i < count; i++) {
            const id = ints[i * 2];
            if (ints[i * 2 + 1] & 128) {
                // the active modal: the overlay is the dialog, its controls are the elements inside it (aria-modal on a
                // separate element would hide them, as they are not its children)
                modal = true;
                a11ySet(a.overlay, 'role', strs[i * 6] || 'dialog');
                a11ySet(a.overlay, 'aria-label', strs[i * 6 + 1]);
                a11ySet(a.overlay, 'aria-modal', 'true');
                continue;
            }
            let el = a.map.get(id);
            if (!el) {
                el = a11yCreate(id);
                a.map.set(id, el);
            }
            keep.add(id);
            a11yApply(el, ints[i * 2 + 1], nums, i * 7, strs, i * 6);
            if (el !== ref) a.overlay.insertBefore(el, ref);
            else ref = ref.nextSibling;
        }
        for (const [id, el] of a.map) {
            if (!keep.has(id)) {
                el.remove();
                a.map.delete(id);
            }
        }
        if (!modal) {
            a.overlay.removeAttribute('role');
            a.overlay.removeAttribute('aria-label');
            a.overlay.removeAttribute('aria-modal');
        }
        // a moved element lost focus: give it back without telling C# (nothing changed for it)
        if (focused && focused.isConnected && document.activeElement !== focused) focused.focus({ preventScroll: true });
        // SEO Pre-render: the page's static copy goes once the live overlay exists
        if (count > 0) document.getElementById('dui-static')?.remove();
    } finally {
        a.updating = false;
    }
}

/** Keyboard or screen-reader focus moves to the node (arrow keys in a group, refocus after its page closed). */
export function a11yFocus(id) {
    _a11y?.map.get(id)?.focus({ preventScroll: true });
}

/** The node's list row went to another item: the page focus leaves its element. */
export function a11yBlur(id) {
    _a11y?.map.get(id)?.blur();
}

/** A live region changed: its new text at once, the snapshot follows within a second. */
export function a11yLive(id, text) {
    const el = _a11y?.map.get(id);
    if (!el) return;
    el.setAttribute('aria-label', text);
    el.textContent = text;
}

// ============================================================================
// Loading spinner — self-contained, no per-app HTML/CSS needed.
// ============================================================================

let loaderEl = null;

function ensureLoaderStyles() {
    if (document.getElementById('drawnui-loader-style')) return;
    const style = document.createElement('style');
    style.id = 'drawnui-loader-style';
    style.textContent =
        '.drawnui-loader{position:absolute;top:50%;left:50%;width:42px;height:42px;' +
        'margin:-21px 0 0 -21px;border:4px solid rgba(255,255,255,.15);' +
        'border-top-color:#4CC9F0;border-radius:50%;' +
        'animation:drawnui-spin .8s linear infinite;z-index:2147483647;}' +
        '@keyframes drawnui-spin{to{transform:rotate(360deg)}}' +
        '.drawnui-loader.drawnui-error{width:auto;height:auto;margin:0;' +
        'transform:translate(-50%,-50%);border:0;animation:none;' +
        'font:16px sans-serif;color:#FF5555;white-space:nowrap;}';
    document.head.appendChild(style);
}

/** Show a centered rotating spinner (injects element + styles on first call). */
export function showLoader() {
    ensureLoaderStyles();
    if (!loaderEl) {
        loaderEl = document.createElement('div');
        loaderEl.className = 'drawnui-loader';
        document.body.appendChild(loaderEl);
    }
    loaderEl.style.display = '';
    loaderEl.classList.remove('drawnui-error');
    loaderEl.textContent = '';
}

/** Hide the spinner (call when the app is ready). */
export function hideLoader() {
    if (loaderEl) loaderEl.style.display = 'none';
}

/** Replace the spinner with an error message. */
export function showError(message) {
    showLoader();
    loaderEl.classList.add('drawnui-error');
    loaderEl.textContent = message;
}

/**
 * Wire C# [JSExport] callbacks (called from main.js, JS→JS, no marshaling).
 */
export function setModuleExports(exports) {
    onBrowserFrame = exports.onBrowserFrame;
    onPointerDown = exports.onPointerDown;
    onPointerMove = exports.onPointerMove;
    onPointerUp = exports.onPointerUp;
    onPointerCancel = exports.onPointerCancel;
    moduleOnWheel = exports.onWheel;
    onContextMenu = exports.onContextMenu;
    onCanvasResize = exports.onCanvasResize;
    onKeyDown = exports.onKeyDown;
    onKeyUp = exports.onKeyUp;
    setupKeyboardHandlers();
    console.log('DrawnUI.Web: Module exports set up');
}

// DOM keys that would scroll the page — suppress default while DrawnUI handles them.
const PREVENT_DEFAULT_KEYS = new Set([
    'ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'Space',
]);

// DrawnUI only observes keys: a page element that has focus (an input, a textarea, a button...) keeps its
// keys, so Space types and the arrows move its caret. The page only stops scrolling when the key belongs
// to nobody else: its target is the page itself, a canvas or a node of the accessibility overlay.
function keyIsForDrawnUi(e) {
    const t = e.target;
    return !t || t === document.body || t === document.documentElement || t === window || t.tagName === 'CANVAS'
        || t === textInputEl || !!(t.closest && t.closest('.drawnui-a11y-overlay'));
}

// --- Text input for drawn editors ---
// A focused SkiaEditor has a real, invisible textarea with the page focus: a phone shows its on-screen keyboard, an
// input method (Chinese, Japanese, Korean, a phone keyboard's word suggestions) composes into it, and the browser
// repeats a held key. What it types goes to the editor as text (onTextInput) or as an editing key (onTextKey); the
// textarea keeps two spaces with its caret at the end, so a Backspace always has something to delete and is reported.
let textInputEl = null;
let textInputOwner = -1; // the overlay node id of the focused editor
let tabbingFromEditor = false;
let onTextInput = null;
let onTextKey = null;
let editorFocused = false;
let composing = '';
const TEXT_INPUT_REST = '  ';
// Keys the editor handles itself: the textarea does nothing with them (no deletion, no caret move, no focus move)
const EDITOR_KEYS = new Set([
    'Backspace', 'Delete', 'Enter', 'NumpadEnter',
    'ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'Home', 'End', 'PageUp', 'PageDown',
]);

function graphemes(s) {
    if (typeof Intl !== 'undefined' && Intl.Segmenter)
        return [...new Intl.Segmenter().segment(s)].map(x => x.segment);
    return [...s];
}

function restTextInput() {
    textInputEl.value = TEXT_INPUT_REST;
    textInputEl.setSelectionRange(TEXT_INPUT_REST.length, TEXT_INPUT_REST.length);
}

// The composition shown in the editor follows the input method: what changed since its last text is deleted and
// typed again, so the editor always shows the word being composed.
function applyComposition(next) {
    const before = graphemes(composing), after = graphemes(next);
    let same = 0;
    while (same < before.length && same < after.length && before[same] === after[same]) same++;
    for (let i = before.length - same; i > 0; i--) onTextKey?.('Backspace');
    if (after.length > same) onTextInput?.(after.slice(same).join(''));
    composing = next;
}

function editorKeyDown(e, used) {
    if (e.isComposing || e.keyCode === 229) return; // the input method has the key
    if (e.code === 'Tab') {
        // Tab and Shift+Tab move on from the editor's own overlay element, in the overlay's order: the page focus goes
        // there first, then the browser moves it as for any Tab (the editor gives its caret back when it leaves)
        const owner = _a11y?.map.get(textInputOwner);
        if (owner) {
            tabbingFromEditor = true;
            try { owner.focus({ preventScroll: true }); } finally { tabbingFromEditor = false; }
        }
        return;
    }
    const shortcut = e.ctrlKey || e.metaKey;
    if (EDITOR_KEYS.has(e.code) || (shortcut && e.code === 'KeyA')) e.preventDefault();
    onKeyDown?.(e.code, false, used, null); // its text comes from the textarea's input
}

// While the textarea has the page focus a screen reader is on it: it carries the field's name, text and hint, taken from
// the field's overlay element. Without the focus it is hidden from readers.
function nameTextInput(el, focused) {
    const owner = focused ? _a11y?.map.get(textInputOwner) : null;
    a11ySet(el, 'aria-hidden', focused ? null : 'true');
    a11ySet(el, 'aria-label', owner?.getAttribute('aria-label'));
    a11ySet(el, 'aria-description', owner && [owner.textContent.trim(), owner.getAttribute('title')].filter(x => x).join(', '));
}

function ensureTextInput() {
    if (textInputEl) return textInputEl;
    const el = document.createElement('textarea');
    el.className = 'drawnui-text-input';
    for (const [name, value] of [['autocomplete', 'off'], ['autocorrect', 'off'], ['autocapitalize', 'off'],
        ['spellcheck', 'false'], ['aria-hidden', 'true'], ['tabindex', '-1']])
        el.setAttribute(name, value);
    // 16px: iOS zooms the page into a focused field with a smaller font
    el.style.cssText = 'position:fixed;left:0;top:0;width:1px;height:1px;opacity:0;border:0;padding:0;margin:0;'
        + 'resize:none;overflow:hidden;font-size:16px;color:transparent;background:transparent;caret-color:transparent;'
        + 'pointer-events:none;z-index:-1';
    el.addEventListener('beforeinput', e => {
        switch (e.inputType) {
            case 'insertText':
                if (e.data) onTextInput?.(e.data);
                e.preventDefault();
                break;
            case 'insertLineBreak':
            case 'insertParagraph':
                onTextKey?.('Enter');
                e.preventDefault();
                break;
            case 'deleteContentBackward':
                if (!composing) {
                    onTextKey?.('Backspace');
                    e.preventDefault();
                }
                break;
            case 'deleteContentForward':
                onTextKey?.('Delete');
                e.preventDefault();
                break;
            case 'insertFromPaste':
            case 'insertFromDrop':
                e.preventDefault(); // the paste event typed it
                break;
        }
    });
    el.addEventListener('focus', () => nameTextInput(el, true));
    el.addEventListener('blur', () => nameTextInput(el, false));
    el.addEventListener('compositionstart', () => { composing = ''; });
    el.addEventListener('compositionupdate', e => applyComposition(e.data || ''));
    el.addEventListener('compositionend', e => {
        applyComposition(e.data || '');
        composing = '';
        restTextInput();
    });
    document.body.appendChild(el);
    textInputEl = el;
    restTextInput();
    return el;
}

/**
 * The editor's text callbacks, from C#: onText(text) types text, onKey(code) presses an editing key (a DOM
 * KeyboardEvent.code: Backspace, Delete, Enter).
 */
export function textInputAttach(onText, onKey) {
    onTextInput = onText;
    onTextKey = onKey;
    // Ctrl / Cmd + V in a focused editor: the browser's paste event carries the text, no permission needed
    document.addEventListener('paste', e => {
        if (!editorFocused || !keyIsForDrawnUi(e)) return;
        const text = e.clipboardData && e.clipboardData.getData('text/plain');
        e.preventDefault();
        if (text) onTextInput?.(text);
    });
}

// Focused by a touch (a phone's on-screen keyboard): the textarea stays in the page's corner, since over a field low on
// the screen iOS would pan the whole page to reveal it. Focused by the mouse or the keyboard: it sits at the field's
// bottom-left (its overlay element), where an input method (Chinese, Japanese, Korean) shows its candidates.
// It follows the field while the page scrolls: the overlay element moves with the drawn field.
let textInputFollow = null;
function placeTextInput(el, owner) {
    if (textInputFollow) {
        textInputFollow.disconnect();
        textInputFollow = null;
    }
    const place = () => {
        const r = owner ? owner.getBoundingClientRect() : null;
        const placed = r && r.width > 0;
        el.style.left = placed ? r.left + 'px' : '0px';
        el.style.top = placed ? Math.max(0, r.bottom - 1) + 'px' : '0px';
        return placed;
    };
    if (place() && typeof MutationObserver === 'function') {
        textInputFollow = new MutationObserver(place);
        textInputFollow.observe(owner, { attributes: true, attributeFilter: ['style'] });
    }
}

/**
 * A SkiaEditor took (true) or gave back (false) the keyboard: the textarea takes or gives back the page focus.
 * ownerId: the editor's overlay node, where Tab moves on from. soft: a touch focused it (a phone's on-screen keyboard).
 */
export function textInputFocus(focus, ownerId, soft) {
    editorFocused = focus;
    textInputOwner = focus ? ownerId : -1;
    const el = ensureTextInput();
    composing = '';
    if (focus) {
        placeTextInput(el, soft ? null : _a11y?.map.get(ownerId));
        if (document.activeElement !== el) el.focus({ preventScroll: true });
        else nameTextInput(el, true); // it moved from another field
        restTextInput();
    } else {
        placeTextInput(el, null);
        if (document.activeElement === el) el.blur();
    }
}

// The text a key types (one character: a letter, a digit, a space, an emoji, an AltGr character), null for other
// keys, shortcuts with Ctrl / Alt / Cmd and keys an input method composes.
function typedText(e) {
    const k = e.key;
    if (!k || e.isComposing || [...k].length !== 1) return null;
    const altGr = e.getModifierState && e.getModifierState('AltGraph');
    if (!altGr && (e.ctrlKey || e.altKey || e.metaKey)) return null;
    return k;
}

let keyboardAttached = false;
function setupKeyboardHandlers() {
    if (keyboardAttached) return;
    keyboardAttached = true;
    // Window-level: the WebGL canvas can't hold focus for key events.
    window.addEventListener('keydown', e => {
        const used = a11yUsedKey === e.code;
        a11yUsedKey = null;
        if (e.target === textInputEl) {
            editorKeyDown(e, used);
            return;
        }
        if (e.repeat) return;
        const forDrawnUi = keyIsForDrawnUi(e);
        if (PREVENT_DEFAULT_KEYS.has(e.code) && forDrawnUi) e.preventDefault();
        // a key DrawnUI used (KeyboardManager.LastKeyUsed) does nothing of the browser's own (Alt let go would put the
        // keyboard on the browser's menu)
        if (onKeyDown?.(e.code, !forDrawnUi, used, typedText(e)) === true && forDrawnUi) e.preventDefault();
    });
    window.addEventListener('keyup', e => {
        const forDrawnUi = keyIsForDrawnUi(e);
        if (PREVENT_DEFAULT_KEYS.has(e.code) && forDrawnUi) e.preventDefault();
        if (onKeyUp?.(e.code, !forDrawnUi) === true && forDrawnUi) e.preventDefault();
    });
}

// The on-screen keyboard's top edge in page points (the browser shrinks the visual viewport under it), NaN when none:
// to onTop whenever it changes. Pinch zoom shrinks the viewport too, so a zoomed page reports none.
export function keyboardWatch(onTop) {
    const vv = globalThis.visualViewport;
    if (!vv) return;
    let last;
    const report = () => {
        const bottom = vv.offsetTop + vv.height;
        const covered = window.innerHeight - bottom;
        const top = vv.scale > 1.05 || covered < 80 ? NaN : bottom; // under 80: the browser's own bars moving
        if (Object.is(top, last)) return;
        last = top;
        onTop(top);
    };
    vv.addEventListener('resize', report);
    vv.addEventListener('scroll', report);
    report();
}

/** The canvas's bottom edge in page points (the coordinates of keyboardWatch), NaN without a canvas. */
export function getCanvasBottom() {
    return canvas ? canvas.getBoundingClientRect().bottom : NaN;
}

let onBrowserFrame = null;
let onPointerDown = null;
let onPointerMove = null;
let onPointerUp = null;
let onPointerCancel = null;
let moduleOnWheel = null;
let onContextMenu = null;
let onCanvasResize = null;
let onKeyDown = null;
let onKeyUp = null;

// One copy per page. The app's main.js and DrawnUi.Web's C# both import this module; when their URLs differ (a
// cache-busting ?v= stamp on one of them) the browser loads it twice. Every copy after the first hands each of its
// exports over to the first copy's, so the callbacks main.js wires and the canvas, input and resize state C# sets up
// live in one place. Bound once at load: no cost per call.
// Keep both lists below complete: every export of this module is in each of them.
const _first = globalThis.__drawnuiWeb;
if (_first) {
    initGL = _first.initGL; initRaster = _first.initRaster; deinit = _first.deinit;
    requestAnimationFrame = _first.requestAnimationFrame; setEnableRenderLoop = _first.setEnableRenderLoop;
    putImageData = _first.putImageData; initCanvas = _first.initCanvas; getCanvasWidth = _first.getCanvasWidth;
    getCanvasHeight = _first.getCanvasHeight; getDevicePixelRatio = _first.getDevicePixelRatio;
    getBaseUrl = _first.getBaseUrl; requestAnimationFrameLegacy = _first.requestAnimationFrameLegacy;
    applyGestureStyle = _first.applyGestureStyle; a11yAttach = _first.a11yAttach;
    watchSystemTheme = _first.watchSystemTheme; watchWindowFocus = _first.watchWindowFocus;
    a11yDetach = _first.a11yDetach; a11yUpdate = _first.a11yUpdate; a11yFocus = _first.a11yFocus; a11yBlur = _first.a11yBlur;
    a11yLive = _first.a11yLive; showLoader = _first.showLoader; hideLoader = _first.hideLoader;
    showError = _first.showError; setModuleExports = _first.setModuleExports;
    textInputAttach = _first.textInputAttach; textInputFocus = _first.textInputFocus;
    keyboardWatch = _first.keyboardWatch; getCanvasBottom = _first.getCanvasBottom;
    watchFullscreen = _first.watchFullscreen; setPageFullscreen = _first.setPageFullscreen;
} else {
    globalThis.__drawnuiWeb = {
        initGL, initRaster, deinit, requestAnimationFrame, setEnableRenderLoop, putImageData, initCanvas,
        getCanvasWidth, getCanvasHeight, getDevicePixelRatio, getBaseUrl, requestAnimationFrameLegacy,
        applyGestureStyle, a11yAttach, watchSystemTheme, watchWindowFocus, a11yDetach, a11yUpdate, a11yFocus, a11yBlur,
        a11yLive, showLoader, hideLoader, showError, setModuleExports, textInputAttach, textInputFocus, keyboardWatch, getCanvasBottom,
        watchFullscreen, setPageFullscreen,
    };
}

/** SEO Pre-render's route -> page folder map (#dui-pages, every pre-rendered page has it); empty without one. */
function duiPages() {
    try {
        return JSON.parse(document.getElementById('dui-pages')?.textContent || '{}');
    } catch {
        return {};
    }
}

/** The screen the address names, as "#/route": its hash, else a pre-rendered page's folder (/pong-game/). */
// the app folder as the page loaded: a relative <base> (or none) would follow pushState to the screen's folder
const appBase = document.baseURI;

function currentRoute() {
    if (location.hash.length > 1) return location.hash;
    const base = new URL(appBase).pathname;
    if (!location.pathname.startsWith(base)) return '';
    const folder = location.pathname.slice(base.length).split('/')[0];
    const pages = duiPages();
    const route = Object.keys(pages).find(r => pages[r] === folder);
    return route ? '#/' + route : '';
}

/** The screen the address names at start: its hash, its pre-rendered folder, else the page's dui-route hint. */
export function getStartRoute() {
    const route = currentRoute();
    if (route) return route;
    const hint = document.querySelector('meta[name="dui-route"]')?.content || '';
    return hint ? '#/' + hint : '';
}

/** Writes the shown screen into the address, as a new history entry or in place: a pre-rendered screen gets its own
 * page's address (base + folder/), which reloads and shares with its own title and preview; others #/route; the home
 * screen the site's own address (<base href>). */
export function setRouteHash(route, replace) {
    const folder = route ? duiPages()[route] : '';
    const target = new URL(route ? (folder ? folder + '/' : '#/' + route) : '', appBase).href;
    if (location.href === target) return;
    if (replace) history.replaceState(null, '', target);
    else history.pushState(null, '', target);
}

// the site's own home title, known when the app opened on the home page
const homeTitle = currentRoute() || document.querySelector('meta[name="dui-route"]') ? null : document.title;

/** The tab title of the shown screen: its own title, else (home) the site's home title, else the fallback. */
export function setDocumentTitle(title, fallback) {
    const next = title || homeTitle || fallback;
    if (next && document.title !== next) document.title = next;
}

/** Calls back with the screen the address names ("#/route") when browser Back / Forward or a typed link changes it. */
export function watchRouteHash(onChanged) {
    window.addEventListener('popstate', () => onChanged(currentRoute()));
    window.addEventListener('hashchange', () => onChanged(currentRoute()));
}
