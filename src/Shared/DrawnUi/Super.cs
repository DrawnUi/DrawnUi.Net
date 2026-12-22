global using SkiaSharp;
global using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;


namespace DrawnUi.Draw;

public partial class Super
{

    public static bool UseFrozenVisualLayers = false;

    /// <summary>
    /// Since we removed IHttpClientFactory for faster app startup on mobile
    /// one can set this delegate to be used to create a custom client that would be used for loading internet sources.
    /// </summary>
    /// <param name="services"></param>
    /// <returns></returns>
    public static Func<IServiceProvider, HttpClient> CreateHttpClient;

    /// <summary>
    /// Used by Tapped event handler, default is false
    /// </summary>
    public static bool SendTapsOnMainThread = false;

    /// <summary>
    /// Experimental for dev use. Set OffscreenRenderingAtCanvasLevel to true when this is true.
    /// Default is False
    /// </summary>
    public static bool Multithreaded = false;

    public static bool PreloadRegisteredFonts = false;

    /// <summary>
    /// When true, a control without a <see cref="SkiaControl.Tooltip"/> shows its <see cref="SkiaControl.AccessibilityHint"/>
    /// as a tooltip, or, when it has no hint and shows no text of its own (an icon button, an image), its
    /// <see cref="SkiaControl.AccessibilityLabel"/>: tooltips and screen readers share one text. Default false.
    /// </summary>
    public static bool TooltipsFromAccessibility { get; set; }

    /// <summary>Look and timing of tooltips in every canvas that has no <c>TooltipStyle</c> of its own.</summary>
    public static TooltipStyle TooltipStyle { get; set; } = new();

    /// <summary>
    /// Puts text on the system clipboard, used to copy a selected <see cref="SkiaLabel"/> text. MAUI and Blazor set it
    /// themselves; the WPF, OpenTK and WebAssembly hosts set it when they start. Null (headless) = copying does nothing.
    /// Replace it to route copies elsewhere.
    /// </summary>
    public static Action<string> SetClipboardText { get; set; } = DefaultClipboardWriter();

    static Action<string> DefaultClipboardWriter()
    {
#if !BROWSER && !DRAWNUI_NET
        return text => MainThread.BeginInvokeOnMainThread(() =>
            _ = Microsoft.Maui.ApplicationModel.DataTransfer.Clipboard.Default.SetTextAsync(text));
#elif BROWSER && !DRAWNUI_NET
        return BlazorClipboardWriter();
#else
        return null;
#endif
    }

    /// <summary>
    /// If set to True will process all ofscreen rendering in one background thread at canvas level, otherwise every control will launch its own background processing thread.
    /// Default is False
    /// </summary>
    public static bool OffscreenRenderingAtCanvasLevel { get; set; }

#if (!ONPLATFORM)

    protected static void SetupFrameLooper()
    {
        throw new NotImplementedException();
    }

#endif

    /// <summary>
    /// GPU memory Skia may keep for uploaded images and other GPU resources of a canvas (its resource cache budget),
    /// set when the canvas creates its GPU context. -1 (default) = 12 screens of 4-byte pixels (screen area x 48,
    /// the budget Android's own UI renderer uses); 0 = Skia's own default (256 MB); above 0 = that many bytes.
    /// A budget the app's cached images do not fit in makes Skia drop and upload them again every frame.
    /// Applied on Android for now.
    /// </summary>
    public static long GpuResourceCacheBytes { get; set; } = -1;

    /// <summary>
    /// Bytes of CPU drawing surfaces a canvas keeps for reuse by its caches (its surface pool). -1 (default) = 4 canvases
    /// of 4-byte pixels, at least 16 MB; above 0 = that many bytes; 0 = keep none.
    /// </summary>
    public static long SurfacePoolBytes { get; set; } = -1;

    /// <summary>The surface pool budget <see cref="SurfacePoolBytes"/> asks for on a canvas of this many pixels.</summary>
    public static long ResolveSurfacePoolBytes(long canvasPixels)
    {
        var setting = SurfacePoolBytes;
        if (setting >= 0)
            return setting;
        return Math.Max(16L * 1024 * 1024, canvasPixels * 4 * 4);
    }

    /// <summary>The budget <see cref="GpuResourceCacheBytes"/> asks for on a screen of this many pixels; 0 = leave Skia's default.</summary>
    public static long ResolveGpuResourceCacheBytes(long screenPixels)
    {
        var setting = GpuResourceCacheBytes;
        if (setting >= 0)
            return setting;
        return screenPixels > 0 ? screenPixels * 4 * 12 : 0;
    }

    /// <summary>
    /// False: windows that draw every frame (UpdateMode Constant) present without waiting for the screen's refresh, so a
    /// frame slower than one refresh is not held for the next one (3D apps). Frames tear. Set at startup, before the
    /// window opens. Where the platform cannot present unsynced (browsers, iOS, WPF, MAUI Windows) it does nothing.
    /// Today: the OpenTK head (DrawnUiWindow.ConstantVSync follows it unless set).
    /// </summary>
    public static bool ScreenSync { get; set; } = true;

    private static int _maxFps;

    /// <summary>
    /// Limits the rendering loop to this frame rate. 0 means unlimited (uses display refresh rate).
    /// on iOS this will work only in steps 60, 30, 20, 15, 12... if you set 35 ios would run at run 60.
    /// On Android you might want to set a bit higher like 35 to get around 30to and avoid never reaching 30.
    /// Can be changed at runtime on all platforms.
    /// </summary>
    public static int MaxFps
    {
        get => _maxFps;
        set
        {
            if (_maxFps == value) return;
            _maxFps = value;
            OnMaxFpsChanged(value);
        }
    }

    /// <summary>
    /// Rounds a requested frame cap to a cadence the display can actually present: only whole
    /// divisors of the refresh rate exist (60, 30, 20, 15, 12... on a 60Hz panel; 120, 60, 40,
    /// 30, 24, 20... on a 120Hz one). A value in between is not "approximately that" — every
    /// pacing layer resolves it its own way (a display link range that cannot be satisfied falls
    /// back to native, a view rounds, a skip guard divides), so the layers end up disagreeing.
    /// Snapping once, when the cap is set, keeps them all working from the same achievable rate.
    /// A cap of 0 (uncapped), or one set before the refresh rate is known, passes through.
    /// </summary>
    public static int SnapFps(int fps, float refreshRate)
    {
        if (fps <= 0)
            return 0;

        var refresh = (int)MathF.Round(refreshRate);
        if (refresh <= 0)
            return fps; //display rate not known yet, platform Init snaps again once it is

        if (fps >= refresh)
            return refresh;

        var best = refresh;
        var bestDelta = int.MaxValue;

        for (var divider = 1; divider <= refresh; divider++)
        {
            if (refresh % divider != 0)
                continue;

            var candidate = refresh / divider;
            var delta = Math.Abs(candidate - fps);

            //nearest achievable cadence, ties go to the faster one
            if (delta < bestDelta || (delta == bestDelta && candidate > best))
            {
                best = candidate;
                bestDelta = delta;
            }
        }

        return best;
    }

    static partial void OnMaxFpsChanged(int fps);

    /// <summary>
    /// Vsync-aligned timestamp (nanoseconds) of the frame currently being produced,
    /// stamped by the platform frame source (CADisplayLink on iOS/Mac). Animators must
    /// step with THIS clock, not wall-clock-at-execution: callback scheduling noise in
    /// an execution-time clock becomes velocity jitter in touch-tracked animations.
    /// 0 when the platform has no vsync clock — callers fall back to GetCurrentTimeNanos().
    /// </summary>
    public static long VsyncFrameTimeNanos;

    /// <summary>
    /// Integer display APIs report fractional NTSC-timing refresh rates truncated: a 59.94Hz panel
    /// reports 59, 29.97 reports 29, 119.88 reports 119. Pacing the render loop at the truncated
    /// integer undershoots vsync (~one dropped beat per 17s at "59"). For a near-integer reported rate
    /// in the known truncated set the exact rate is (reported + 1) * 1000 / 1001 — restore it.
    /// Already-fractional inputs and genuine integer rates pass through unchanged.
    /// </summary>
    public static float AdjustTruncatedRate(float reported)
    {
        if (MathF.Abs(reported - MathF.Round(reported)) > 0.001f)
            return reported; // already fractional = exact, not truncated

        switch ((int)MathF.Round(reported))
        {
            case 23:  // 23.976
            case 29:  // 29.97
            case 47:  // 47.952
            case 59:  // 59.94
            case 71:  // 71.928
            case 95:  // 95.904
            case 119: // 119.88
            case 143: // 143.856
            case 239: // 239.76
                return (MathF.Round(reported) + 1f) * 1000f / 1001f;
            default:
                return reported;
        }
    }

    /// <summary>
    /// Can optionally disable hardware-acceleration with this flag, for example on iOS you would want to avoid creating many metal views.
    /// </summary>
    public static bool CanUseHardwareAcceleration = true;

    /// <summary>
    /// When using accelerated rendering, enables CPU pre-rendering to show content immediately while GPU initializes.
    /// Set to false to skip software pre-render (saves memory but may show blank frame during GPU init).
    /// Default is true.
    /// </summary>
    public static bool IsPrerenderingEnabled = true;

    /// <summary>
    /// Raises a frame tick to every listener. A listener that throws is logged and skipped: one error must never end
    /// the frame loop or keep the other listeners from their frame.
    /// </summary>
    internal static void RaiseFrame(EventHandler handler, EventArgs args)
    {
        if (handler == null)
            return;
        foreach (var listener in handler.GetInvocationList())
        {
            try
            {
                ((EventHandler)listener)(null, args);
            }
            catch (Exception e)
            {
                Log(e);
            }
        }
    }

    /// <summary>
    /// Logs an exception at Error level. If a startup logger is configured, delegates to it; otherwise falls back to Trace/Console.
    /// </summary>
    /// <param name="e">The exception to log.</param>
    /// <param name="caller">The calling member name (optional).</param>
    public static void Log(Exception e, [CallerMemberName] string caller = null)
    {
        try
        {
            if (DrawnExtensions.StartupSettings != null)
            {
                // Prefer structured logging with exception when available
                DrawnExtensions.StartupSettings.Logger?.LogError(e, e?.Message ?? "Exception");
            }
        }
        catch
        {
            // ignore logger failures and fall back
        }
#if WINDOWS
        Trace.WriteLine(e);
#else
        Console.WriteLine(e);
#endif
    }


    public static void SetLocale(string lang)
    {
        var culture = CultureInfo.CreateSpecificCulture(lang);
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
    }


    public static bool Initialized
    {
        get => initialized;
        set
        {
            initialized = value;
            EnableRendering = value;
        }
    }

    protected static void InitShared()
    {
        SkiaFontManager.Instance.Initialize();

        if (DrawnExtensions.StartupSettings != null && DrawnExtensions.StartupSettings.Startup !=null)
        {
            DrawnExtensions.StartupSettings.Startup?.Invoke(Services);
        }
    }

    public static bool EnableRendering
    {
        get => enableRendering;
        set
        {
            enableRendering = value;
            if (value)
                NeedGlobalUpdate();
        }
    }

    private static bool _isRtl = false;
    /// <summary>
    /// RTL support UNDER CONSTRUCTION
    /// </summary>
    public static bool IsRtl
    {
        get => _isRtl;
        set
        {
            if (_isRtl != value)
            {
                _isRtl = value;
                NeedGlobalUpdate();
            }
        }
    }

    private static bool _fontSubPixels = true;
    /// <summary>
    /// Enables sub-pixel font rendering, might provide better antialiasing on some platforms. Default is True;
    /// </summary>
    public static bool FontSubPixelRendering
    {
        get => _fontSubPixels;
        set
        {
            if (_fontSubPixels != value)
            {
                _fontSubPixels = value;
                NeedGlobalUpdate();
            }
        }
    }




    /// <summary>
    /// Subscribe your navigation bar to react
    /// </summary>
    public static EventHandler InsetsChanged;

    private static IServiceProvider _services;
    private static bool _servicesFromHandler;

    private static Screen _screen;
    public static Screen Screen
    {
        get
        {
            if (_screen == null)
                _screen = new Screen();
            return _screen;
        }
    }

    /// <summary>
    /// Capping FPS,at 120
    /// </summary>
    public static float CapMicroSecs = 8333.333333f;

    public static long GetCurrentTimeMs()
    {
        double timestamp = Stopwatch.GetTimestamp();
        double nanoseconds = 1_000.0 * timestamp / Stopwatch.Frequency;
        return (long)nanoseconds;
    }

    public static long GetCurrentTimeNanos()
    {
        double timestamp = Stopwatch.GetTimestamp();
        double nanoseconds = 1_000_000_000.0 * timestamp / Stopwatch.Frequency;
        return (long)nanoseconds;
    }

    /// <summary>
    /// In DP
    /// </summary>
    public static double NavBarHeight { get; set; } = -1;

    /// <summary>
    /// In DP
    /// </summary>
    public static double StatusBarHeight { get; set; }

    /// <summary>
    /// In DP, actually Android only
    /// </summary>
    public static double NavigationBarHeight { get; set; }

    /// <summary>
    /// In DP
    /// </summary>
    public static double BottomTabsHeight { get; set; } = 56;



    public static double MaxFrameLengthMs { get; set; }

    /// <summary>
    /// The app fills the screen (<see cref="SetFullscreen"/>, F11, the browser's own fullscreen), as the host reported last.
    /// </summary>
    public static bool IsFullscreen { get; private set; }

    /// <summary>
    /// Raised on the UI thread when the app fills the screen (true) or goes back to its window (false): after
    /// <see cref="SetFullscreen"/>, and when the user or the system changes it (the browser's Esc, a window restored).
    /// Once per change. Hosts: Windows (WPF, OpenTK, MAUI), Mac Catalyst, the browser (Blazor, DrawnUi.Web).
    /// </summary>
    public static event EventHandler<bool> FullscreenChanged;

    /// <summary>
    /// The app fills the screen (true) or goes back to its window (false). Desktop: a borderless window over its
    /// monitor, then back to the window's size and place. Browser: the page goes fullscreen; ask from a tap or a key
    /// handler (browsers allow it only right after the user's input), the user leaves with Esc. A refused request
    /// reports the state the app stayed in. Phones: nothing (see <c>DrawnUiStartupSettings.MobileIsFullscreen</c>).
    /// </summary>
    public static void SetFullscreen(bool on) => FullscreenHost?.Invoke(on);

    /// <summary>
    /// Set by the platform host that owns the app's window: applies <see cref="SetFullscreen"/>. Apps do not set it.
    /// </summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public static Action<bool> FullscreenHost { get; set; }

    /// <summary>
    /// Called by the platform host, on the UI thread, with the fullscreen state the window or page is in now:
    /// updates <see cref="IsFullscreen"/> and raises <see cref="FullscreenChanged"/> when it changed.
    /// </summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public static void ReportFullscreen(bool on)
    {
        if (IsFullscreen == on)
            return;
        IsFullscreen = on;
        FullscreenChanged?.Invoke(null, on);
    }

    public static ThermalState ThermalState { get; private set; } = ThermalState.Unknown;

    public static event EventHandler<ThermalState> ThermalStateChanged;

    private static void OnThermalStateChanged(ThermalState state)
    {
        if (ThermalState == state)
            return;

        Debug.WriteLine($"[SUPER] Thermal state changed: {state}");

        ThermalState = state;
        ThermalStateChanged?.Invoke(null, state);
    }

    /// <summary>
    /// Raised after a control was added to or removed from another (AddSubView / RemoveSubView), with
    /// that parent, on the thread that changed it. For development tools that mirror the control tree,
    /// such as the DrawnUI Designer agent; nothing subscribes to it by default.
    /// </summary>
    public static event EventHandler<SkiaControl> ChildrenChanged;

    /// <summary>
    /// Raises <see cref="ChildrenChanged"/> for <paramref name="parent"/>; a null check when nobody listens.
    /// </summary>
    internal static void RaiseChildrenChanged(SkiaControl parent) => ChildrenChanged?.Invoke(null, parent);

    /// <summary>
    /// App was launched and UI is ready to be created
    /// </summary>
    public static event EventHandler OnNativeAppCreated;

    public static event EventHandler OnNativeAppPaused;

    public static event EventHandler OnNativeAppResumed;

    public static event EventHandler OnNativeAppDestroyed;

    public static Size InitialWindowSize;


    static bool _attachedToWindow;


    public static void OnCreated()
    {
        InBackground = false;

        OnNativeAppCreated?.Invoke(null, EventArgs.Empty);
    }

    public static void OnWentBackground()
    {
        InBackground = true;
        OnNativeAppPaused?.Invoke(null, EventArgs.Empty);
    }

    public static void OnWentForeground()
    {
        InBackground = false;
        //NeedGlobalUpdate();
        OnNativeAppResumed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Maui App was launched and UI is ready to be consumed
    /// </summary>
    public static Action OnMauiAppCreated;


    /// <summary>
    /// This will force recalculate canvas visibility in ViewTree and update those visible. Also when GRContext changes, all references must be cleared to avoid crash on next draw
    /// </summary>
    public static event EventHandler NeedGlobalRefresh;


    /// <summary>
    /// This will force recalculate canvas visibility in ViewTree and update those visible. Also when GRContext changes, all references must be cleared to avoid crash on next draw
    /// </summary>
    public static void NeedGlobalUpdate()
    {
        NeedGlobalRefresh?.Invoke(null, null);
    }

    static RestartingTimer<object> _timerStopRenderingInBackground;

    private static bool _inBackground;
    private static bool initialized;
    private static bool enableRendering;

    public static bool InBackground
    {
        get
        {
            return _inBackground;
        }
        protected set
        {
            if (_inBackground != value)
            {
                _inBackground = value;
                if (value)
                {
                    SetStopRenderingInBackgroundWithDelay(2000);
                }
                else
                {
                    StopRenderingInBackground = false;
                }
            }
        }
    }

    static void SetStopRenderingInBackgroundWithDelay(int ms)
    {
        if (_timerStopRenderingInBackground == null)
        {
            _timerStopRenderingInBackground = new(TimeSpan.FromMilliseconds(ms), (arg) =>
            {
                if (InBackground)
                    StopRenderingInBackground = true;
            });
            _timerStopRenderingInBackground.Start(null);
        }
        else
        {
            _timerStopRenderingInBackground.Restart(null);
        }
    }

    public static bool StopRenderingInBackground { get; set; }

    private static void OnVisualTreeChanged(object sender, VisualTreeChangeEventArgs e)
    {
        //#if DEBUG
        //            Trace.WriteLine($"[VisualTreeChanged] parent {e.Parent} child {e.Child} index {e.ChildIndex}");
        //#endif

        //int failures = 0;
        //var parentSourInfo = e.Parent == null ? null : VisualDiagnostics.GetSourceInfo(e.Parent);
        //var childSourceInfo = VisualDiagnostics.GetSourceInfo(e.Child);
        //if (childSourceInfo == null)
        //    failures++;
        //if (e.Parent != null && parentSourInfo == null)
        //    failures++;
        //if (e.Parent != null && e.ChildIndex == -1)
        //    failures++;

        //if (failures > 0)
        //    Trace.WriteLine($"[VisualTreeChanged] failures: {failures}");

    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void RunOnMainThreadAndWait(Action action, CancellationToken cancellationToken = default)
    {
        var tcs = new TaskCompletionSource();
        MainThread.InvokeOnMainThreadAsync(() =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                action();
                tcs.SetResult();
            }
            catch (OperationCanceledException)
            {
                tcs.TrySetCanceled(cancellationToken);
            }
            catch (Exception e)
            {
                tcs.SetException(e);
            }
        });
        tcs.Task.Wait(cancellationToken);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static async Task RunOnMainThreadAndWaitAsync(Func<Task> asyncAction, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (MainThread.IsMainThread)
        {
            await asyncAction();
        }
        else
        {
            var tcs = new TaskCompletionSource<bool>();
            // Register a callback to handle cancellation
            using (cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken)))
            {
                MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        await asyncAction();
                        tcs.TrySetResult(true);
                    }
                    catch (OperationCanceledException)
                    {
                        tcs.TrySetCanceled(cancellationToken);
                    }
                    catch (Exception e)
                    {
                        tcs.TrySetException(e);
                    }
                });

                await tcs.Task.ConfigureAwait(false);
            }
        }
    }

    public static bool CacheEnabled { get; set; } = true;

    public static bool GpuCacheEnabled { get; set; } = true;

    public static string UserAgent { get; set; } = "Mozilla/5.0 AppleWebKit Chrome Mobile Safari";

    public static int SkiaGeneration = 3;

    static readonly Queue<Func<Task>> _offscreenCacheRenderingQueue = new(1024);
    private static bool _processingOffscrenRendering;
    private static DeviceOrientation deviceOrientation;
    private static int deviceRotation;

    public static void EnqueueBackgroundTask(Func<Task> asyncAction)
    {
        _offscreenCacheRenderingQueue.Enqueue(asyncAction);
    }

    protected static async Task ProcessBackgroundQueue()
    {
        if (_processingOffscrenRendering)
            return;

        _processingOffscrenRendering = true;

        while (_processingOffscrenRendering)
        {
            _offscreenCacheRenderingQueue.TryDequeue(out var action);
            if (action != null)
            {
                action().ConfigureAwait(false);
            }

            await Task.Yield();
        }

    }

    public static event EventHandler<int> RotationChanged;

    /// <summary>
    /// Degrees
    /// </summary>
    public static int DeviceRotation
    {
        get => deviceRotation;
        set
        {
            if (deviceRotation != value)
            {
                deviceRotation = value;
                RotationChanged?.Invoke(null, value);
            }
        }
    }

    public static event EventHandler<DeviceOrientation> OrientationChanged;

    public static DeviceOrientation DeviceOrientation
    {
        get => deviceOrientation;
        set
        {
            if (deviceOrientation != value)
            {
                Debug.WriteLine($"[SUPER] {value}");
                deviceOrientation = value;
                OrientationChanged?.Invoke(null, value);
            }
        } 
    }

    public static int DeviceRotationSnap
    {
        get
        {
            switch (DeviceOrientation)
            {
                case DeviceOrientation.LandscapeLeft:
                    return 270;
                case DeviceOrientation.LandscapeRight:
                    return 90;
                case DeviceOrientation.PortraitUpsideDown:
                    return 180;
                case DeviceOrientation.Portrait:
                default:
                    return 0;
            }
        }
    }
}
