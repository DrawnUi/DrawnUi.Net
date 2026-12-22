using System.Diagnostics;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using SkiaSharp;

namespace DrawnUi.Draw;

/// <summary>
/// Hosts a DrawnUI <see cref="Canvas"/> on an HTML canvas element for pure WebAssembly.
/// Owns all browser glue: JS module import, the SkiaSharp renderer (<see cref="WebSkiaView"/>),
/// input routing, the requestAnimationFrame loop and resize. Apps never touch this directly —
/// they call <see cref="DrawnUiBuilderWebExtensions.RunAsync"/>.
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class BrowserHost
{
    private static WebSkiaView? _view;
    private static Canvas? _canvas;
    private static string? _elementId;
    private static Func<Canvas>? _factory;
    private static readonly Stopwatch _frameTimer = Stopwatch.StartNew();

    internal static async Task RunAsync(DrawnUiBuilder builder, string elementId, Func<Canvas> content)
    {
        // Register the JS module for C# [JSImport] bindings, then init core + fonts/assets. The address is resolved
        // against the page's base (<base href>), the same module main.js imports, so a site hosted under a
        // sub-path (GitHub Pages, /app/) finds it too.
        await JSHost.ImportAsync("drawnui-web", ModuleUrl("_content/DrawnUi.Web/drawnui-web.js"));
        WebTextInput.Init();
        Super.Init();
        await builder.BuildAsync();

        // Fonts registered via ConfigureFonts can't load from the Mono VFS (WasmFilesToBundle is a
        // no-op in the .NET WASM SDK), so fetch them over HTTP from static web assets, like Blazor.
        await SkiaFontManager.Instance.InitializeWebAsync(JsInterop.GetBaseUrl());

        // Images and SVGs with relative sources ("drawnui.svg") come from the same site.
        if (Uri.TryCreate(JsInterop.GetBaseUrl(), UriKind.Absolute, out var baseUri))
            SkiaImageManager.HttpBaseAddress = baseUri;

        // Copy of a selected SkiaLabel text goes to the browser clipboard.
        Super.SetClipboardText ??= text => _ = JsInterop.WriteClipboardText(text);

        // Wire DOM input listeners + read the element's CSS size / device pixel ratio.
        JsInterop.InitCanvas(elementId);
        JsInterop.UpdateCanvasSize();
        WebInput.RenderingScale = (float)PixelRatio;

        // Build the user's Canvas via the factory (remembered for Hot Reload rebuilds).
        _elementId = elementId;
        _factory = content;
        var canvas = content();

        // The renderer/handler is created from the Canvas: RenderingMode picks GPU vs raster.
        var view = new WebSkiaView(elementId, OnRenderFrame);
        view.SetDpi(PixelRatio);
        view.SetSize(_cssSize.IsEmpty ? new SKSize(JsInterop.CanvasWidth, JsInterop.CanvasHeight) : _cssSize);
        view.Init(preferGPU: canvas.RenderingMode == RenderingModeType.Accelerated);
        _view = view;

        AttachScene(canvas);
        view.SetEnableRenderLoop(true);

        // C# Hot Reload: rebuild the scene from the factory on metadata updates, reusing the same
        // WebSkiaView / GL context. Per-frame method-body edits already apply live. The runtime only
        // applies deltas during dev (dotnet watch / debug), so this is inert in a published app —
        // no debugger gate, so bare `dotnet watch` (no debugger) triggers it too.
        Super.HotReload += OnHotReload;
    }

    private static void OnHotReload(Type[] changed)
    {
        if (_view == null || _factory == null)
            return;

        RebuildScene();
    }

    /// <summary>
    /// Rebuilds the root <see cref="Canvas"/> from the factory passed to <c>RunAsync</c> and
    /// re-attaches it to the existing renderer. Used by C# Hot Reload; the previous tree is
    /// dropped (GC). Safe to call manually to force a full scene rebuild.
    /// </summary>
    public static void RebuildScene()
    {
        if (_view == null || _factory == null)
            return;

        AttachScene(_factory());
    }

    // Wire a freshly built Canvas to the live renderer: size, input target, gesture CSS, draw hook.
    private static void AttachScene(Canvas canvas)
    {
        if (canvas.WidthRequest <= 0)
            canvas.WidthRequest = _cssSize.IsEmpty ? JsInterop.CanvasWidth : _cssSize.Width;
        if (canvas.HeightRequest <= 0)
            canvas.HeightRequest = _cssSize.IsEmpty ? JsInterop.CanvasHeight : _cssSize.Height;

        // RenderingMode must be final BEFORE attach: align to the already-initialized view
        // (GPU if WebGL came up, else the raster fallback) so a rebuild can't re-init GL.
        canvas.RenderingMode = _view!.IsHardwareAccelerated
            ? RenderingModeType.Accelerated
            : RenderingModeType.Default;

        _canvas?.WatchKeyboard(false);
        _canvas = canvas;
        WebInput.TargetCanvas = canvas;
        canvas.WatchKeyboard(true); // SkiaScroll.AdaptToKeyboardAuto

        // Mirror Blazor Canvas GestureStyle at lib level: route Gestures mode to canvas/page CSS
        // (+ iOS swipe-away guard for Lock). Disabled = leave page defaults untouched.
        JsInterop.ApplyNoSelect(_elementId!); // every mode, as the Blazor canvas
        if (canvas.Gestures != GesturesMode.Disabled)
            JsInterop.ApplyGestureStyle(_elementId!, canvas.Gestures == GesturesMode.Lock);

        _view.OnDraw = (surface, rect) => canvas.RenderExternalSurface(surface, rect, Nanos());
        canvas.AttachCanvasView(_view);

        // screen readers and Tab: the ARIA overlay of the Blazor head
        WebAccessibility.Attach(canvas, _elementId!);

        // the browser window has the keyboard or not: a focused editor hides its caret meanwhile, as an <input> does
        if (!_watchingWindowFocus)
        {
            _watchingWindowFocus = true;
            JsWatchWindowFocus(active => _canvas?.SetWindowActive(active));
            JsWatchSystemTheme(dark => _canvas?.SetSystemTheme(dark ? global::DrawnUi.Views.SystemTheme.Dark : global::DrawnUi.Views.SystemTheme.Light));
            JsWatchFullscreen(Super.ReportFullscreen);
            Super.FullscreenHost = on => _ = SetPageFullscreen(on);
        }
    }

    private static bool _watchingWindowFocus;

    [JSImport("watchSystemTheme", "drawnui-web")]
    private static partial void JsWatchSystemTheme([JSMarshalAs<JSType.Function<JSType.Boolean>>] Action<bool> onChanged);

    [JSImport("watchFullscreen", "drawnui-web")]
    private static partial void JsWatchFullscreen([JSMarshalAs<JSType.Function<JSType.Boolean>>] Action<bool> onChanged);

    [JSImport("setPageFullscreen", "drawnui-web")]
    private static partial Task<bool> JsSetPageFullscreen(bool enabled);

    // Super.SetFullscreen: the page goes fullscreen; a refused request reports the state it stayed in
    private static async Task SetPageFullscreen(bool on)
    {
        try
        {
            Super.ReportFullscreen(await JsSetPageFullscreen(on));
        }
        catch (Exception e)
        {
            Super.Log(e);
        }
    }

    [JSImport("getStartRoute", "drawnui-web")]
    private static partial string JsGetStartRoute();

    [JSImport("setDocumentTitle", "drawnui-web")]
    private static partial void JsSetDocumentTitle(string title, string fallback);

    [JSImport("setRouteHash", "drawnui-web")]
    private static partial void JsSetRouteHash(string route, bool replace);

    [JSImport("watchRouteHash", "drawnui-web")]
    private static partial void JsWatchRouteHash([JSMarshalAs<JSType.Function<JSType.String>>] Action<string> onChanged);

    /// <summary>
    /// Keeps the page address and <paramref name="shell"/> in step, as the other web heads do: the address opens its
    /// screen at start (#/route, or a pre-rendered page's window.duiRoute, see SEO Pre-render), a page shown in the app
    /// writes #/route as a history entry, and browser Back / Forward or a typed link shows the screen it names.
    /// </summary>
    public static void FollowRoutes(SkiaShell shell, string appTitle = null)
    {
        var following = false;

        string RouteOf(string hash)
        {
            var first = hash.TrimStart('#').Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            return shell.Routes.ContainsKey(first) ? first : "";
        }

        async Task Show(string route)
        {
            if (route == shell.Route && shell.PopupsCount == 0)
                return;
            following = true;
            try
            {
                if (shell.PopupsCount > 0)
                {
                    // browser Back with a popup open: it closes, the page and its address stay
                    await shell.GoBackAsync();
                    JsSetRouteHash(RouteOf("#/" + shell.Route), false);
                    return;
                }
                if (route.Length == 0)
                    await shell.PopToRootAsync();
                else
                {
                    await shell.PopToRootAsync();
                    await shell.GoToAsync(route);
                }
            }
            catch (Exception e)
            {
                Super.Log(e);
            }
            finally
            {
                following = false;
            }
        }

        shell.RouteChanged += (_, route) =>
        {
            // the tab shows the screen's title, as its pre-rendered page does (appTitle as in ShellPrerender.RunIfRequested)
            if (appTitle != null)
                JsSetDocumentTitle(shell.PageTitle(route, appTitle), appTitle);
            if (!following)
                JsSetRouteHash(RouteOf("#/" + route), string.IsNullOrEmpty(route));
        };
        JsWatchRouteHash(hash => MainThread.BeginInvokeOnMainThread(() => _ = Show(RouteOf(hash))));

        var start = RouteOf(JsGetStartRoute());
        if (start.Length > 0)
        {
            // the catalog goes under the deep-linked page in the history, so browser Back lands there
            JsSetRouteHash("", true);
            JsSetRouteHash(start, false);
            _ = Show(start);
        }
    }

    [JSImport("watchWindowFocus", "drawnui-web")]
    private static partial void JsWatchWindowFocus([JSMarshalAs<JSType.Function<JSType.Boolean>>] Action<bool> onChanged);

    private static long Nanos() => _frameTimer.ElapsedTicks * (1_000_000_000L / Stopwatch.Frequency);

    // a path relative to the page's base address (document.baseURI), read before any module of ours is loaded
    private static string ModuleUrl(string relativePath)
    {
        using var document = JSHost.GlobalThis.GetPropertyAsJSObject("document");
        var baseUri = document?.GetPropertyAsString("baseURI");
        return Uri.TryCreate(baseUri, UriKind.Absolute, out var page)
            ? new Uri(page, relativePath).ToString()
            : "/" + relativePath;
    }

    private static void OnRenderFrame()
    {
        var nanos = Nanos();
        Super.OnBrowserFrame(nanos);   // tick DrawnUI animators
        _view?.SignalFrame(nanos);
        // Draw only when something changed: the canvas is dirty (any update, and always in Constant mode) or the view
        // was invalidated (a resize, a restored GPU context). The render loop keeps the animation clock running; a
        // page at rest draws nothing, as on the other hosts.
        if (_view != null && (_view.TakeDirty() | (_canvas?.IsDirty ?? true)))
            _view.OnRenderFrame();
    }

    /// <summary>
    /// Called by JS when the canvas element resizes (wired from main.js to this assembly).
    /// </summary>
    /// <param name="width">CSS width, fractional: times <paramref name="pixelRatio"/> it gives the canvas bitmap's width in device pixels.</param>
    /// <param name="height">CSS height, see <paramref name="width"/>.</param>
    /// <param name="pixelRatio">Device pixels per CSS pixel: devicePixelRatio, or the canvas's device-pixel box over its
    /// CSS size where the two disagree by more than 2% (DPR emulation, device mode, some zoom levels).</param>
    [JSExport]
    public static void OnCanvasResize(double width, double height, double pixelRatio)
    {
        JsInterop.OnCanvasResize((int)Math.Round(width), (int)Math.Round(height), pixelRatio);
        _cssSize = new SKSize((float)width, (float)height);
        _pixelRatio = pixelRatio;
        WebInput.RenderingScale = (float)pixelRatio;
        _view?.SetDpi(pixelRatio);
        _view?.SetSize(_cssSize);
        if (_canvas != null)
        {
            _canvas.WidthRequest = width;
            _canvas.HeightRequest = height;
        }
    }

    // The last CSS size reported with OnCanvasResize (fractional), empty before the first.
    private static SKSize _cssSize;

    // The pixel ratio that came with it: the device-pixel box over the CSS size where devicePixelRatio disagrees.
    private static double _pixelRatio;
    private static double PixelRatio => _pixelRatio > 0 ? _pixelRatio : JsInterop.DevicePixelRatio;
}

/// <summary>
/// Builder entry points for hosting DrawnUI in the browser.
/// </summary>
[SupportedOSPlatform("browser")]
public static class DrawnUiBuilderWebExtensions
{
    /// <summary>
    /// Builds DrawnUI and runs the given <see cref="Canvas"/> on the HTML canvas element
    /// with the given id, wiring rendering, input and the frame loop automatically.
    /// </summary>
    /// <param name="builder">The DrawnUI builder.</param>
    /// <param name="elementId">Id of the HTML &lt;canvas&gt; element to render into.</param>
    /// <param name="content">Factory that creates the root <see cref="Canvas"/>.</param>
    public static Task RunAsync(this DrawnUiBuilder builder, string elementId, Func<Canvas> content)
        => BrowserHost.RunAsync(builder, elementId, content);
}
