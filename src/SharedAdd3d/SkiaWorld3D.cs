#if OPENTK || BROWSER || WPF || WINUI || WINDOWS || WORLD3D_METAL || ANDROID || ADD3D_TESTS
#nullable enable
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using DrawnUi.Draw;
using SkiaSharp;
#if BROWSER
using System.Runtime.InteropServices.JavaScript;
#endif

namespace DrawnUi.Add3d;

#if BROWSER
// Observe display callbacks independently of scene updates, as in Rust web host.
internal static partial class WorldDisplay
{
    [JSImport("globalThis.requestAnimationFrame")]
    private static partial double Next([JSMarshalAs<JSType.Function<JSType.Number>>] Action<double> callback);
    static readonly double[] intervals = new double[30];
    static readonly Action<double> callback = Tick;
    static int count;
    static double previous = -1;
    internal static float Hz { get; private set; } = 60;
    static WorldDisplay() => Next(callback);
    static void Tick(double time)
    {
        if (previous >= 0) intervals[count++] = time - previous;
        previous = time;
        if (count < intervals.Length) { Next(callback); return; }
        Array.Sort(intervals);
        double hz = 1000 / intervals[count / 2];
        if (hz is >= 20 and <= 1000) Hz = (float)hz;
    }
}
#elif WPF || WINUI
internal static class WorldDisplay
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    static extern int GetDeviceCaps(IntPtr dc, int index);
    internal static readonly float Hz = PrimaryRefresh();
    static float PrimaryRefresh()
    {
        var dc = GetDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) return 60;
        try
        {
            int hz = GetDeviceCaps(dc, 116); // VREFRESH
            return hz > 1 ? hz : 60;
        }
        finally { ReleaseDC(IntPtr.Zero, dc); }
    }
}
#endif

/// <summary>World3D hosted in accelerated DrawnUI canvas. Link native World3D before use.
/// Build runs on canvas render thread. Frame updates transforms in registration order before drawing.
/// Mistakes in the app's scene (camera, transforms, callbacks) throw. When the user's device fails (driver, GPU memory, a
/// shader that does not build), the error is logged once, nothing is drawn here and World is null until the canvas has a new
/// GPU context; the rest of the canvas keeps drawing.</summary>
public class SkiaWorld3D : SkiaControl
{
    // Each assignment, including the same callback with corrected data, starts a new
    // attempt. Keep device failure tracking separate: changing data cannot repair a GPU.
    sealed class Builder(Action<World3DGl> run)
    {
        public readonly Action<World3DGl> Run = run;
        public (GRContext Context, Exception Error)? Rejected;
    }

    Builder? builder;
    /// <summary>Register geometry when a world is created. A rejected asset or empty build
    /// throws once per context. Assign Build again and redraw to retry with corrected data.</summary>
    public Action<World3DGl>? Build
    {
        get => builder?.Run;
        set => builder = value == null ? null : new Builder(value);
    }
#if ANDROID || IOS || MACCATALYST || (WINDOWS && !OPENTK && !WPF)
    /// <summary>Runs before each drawn frame, on the render thread: move the camera, change <see cref="Transforms"/>. The number is
    /// seconds since the world was created for the current graphics context, not the time since the last frame; it starts
    /// again from 0 when the context changes.</summary>
    public new Action<SkiaWorld3D, float>? Frame { get; set; }
#else
    /// <summary>Runs before each drawn frame, on the render thread: move the camera, change <see cref="Transforms"/>. The number is
    /// seconds since the world was created for the current graphics context, not the time since the last frame; it starts
    /// again from 0 when the context changes.</summary>
    public Action<SkiaWorld3D, float>? Frame { get; set; }
#endif
    /// <summary>Scale 3D only. Auto targets half display refresh, without limiting presentation.</summary>
    public bool AdaptiveResolution { get; set; }
    AdaptiveTiming3D adaptiveTiming = new();
    /// <summary>Downshift and upshift delays. Defaults to 250 ms and 6000 ms for both adaptive modes.</summary>
    public AdaptiveTiming3D AdaptiveTiming
    {
        get => adaptiveTiming;
        set { value.Validate(); adaptiveTiming = value; }
    }
    /// <summary>Override when host knows current monitor or measured browser refresh.</summary>
    public float? DisplayRefreshHz { get; set; }
    /// <summary>Frames per second AdaptiveResolution aims for. Null (default): half the display refresh rate.</summary>
    public float? TargetFps { get; set; }
    /// <summary>Opt into density-aware sizing while AdaptiveResolution is enabled.</summary>
    public Density3D? Density { get; set; }
    /// <summary>Lowest scale <see cref="AdaptiveResolution"/> may use. Default 0.55.</summary>
    public float MinimumScale { get; set; } = .55f;
    /// <summary>Highest scale <see cref="AdaptiveResolution"/> may use. Default 1.</summary>
    public float MaximumScale { get; set; } = 1f;
    /// <summary>Scale <see cref="AdaptiveResolution"/> uses now, on top of <see cref="Add3dSettings.RenderScale"/>. 1 while it is off.</summary>
    public float CurrentScale { get; private set; } = 1f;
    long lastSample;
    static float HostRefreshHz()
    {
#if WPF || WINUI || BROWSER
        return WorldDisplay.Hz;
#else
        float hz = Super.RefreshRate;
        return float.IsFinite(hz) && hz > 0 ? hz : 60;
#endif
    }
    /// <summary>Render exclusions applied after Frame, before warm-up and drawing. None restores configured effects.</summary>
    public WorldFeatures3D DisabledFeatures { get; set; }
    /// <summary>Horizontal capture height. Exclude SeaMirror to hide temporarily without losing configured height.</summary>
    public float? MirrorY { get; set; }
    /// <summary>Size of the horizontal capture: the picture's divided by this, 1 to 255. 1 is the sharpest, 10 a soft blur for choppy water.</summary>
    public int MirrorDivisor { get; set; } = 3;
    bool appliedVisibility, appliedOrtho, appliedFeatures, appliedMirror, appliedMirrorDivisor;
    int? refusedShadowSamples;
    bool shadowRefused;
    /// <summary>Optional view depth cap in world units. Applied before warm-up and rendering.</summary>
    public float? VisibilityDistance { get; set; }

    /// <summary>
    /// World units the control's height covers, without perspective (isometric views, plans). Null (default) =
    /// perspective. See <see cref="World3DGl.OrthoHeight"/>.
    /// </summary>
    public float? OrthoHeight { get; set; }

    /// <summary>
    /// Shadow-map samples per pixel for this world: 1, 4, 9 or 16 (see <see cref="World3DGl.ShadowSamples"/>). Null
    /// follows <see cref="Add3dSettings.ShadowSamples"/>, then the default, 4.
    /// </summary>
    public int? ShadowSamples { get; set; }

    public SkiaWorld3D()
    {
        Add3dSettings.Follow(this);
    }

    public Camera3D Camera { get; set; } = new(new(0,0,6), Vector3.Zero, 50, .05f, 500);
    public Matrix4x4[] Transforms { get; private set; } = [];
    /// <summary>Optional simulation clock in seconds, shared by movement and motion blur.</summary>
    public float? SimulationTime { get; set; }
    /// <summary>MSAA of the main pass, up to <see cref="MsaaSamples"/>. On by default.</summary>
    public bool Msaa { get; set; } = true;
    /// <inheritdoc cref="World3DGl.Smaa"/>
    public bool? Smaa { get; set; }
    /// <inheritdoc cref="World3DGl.Sharpen"/>
    public float Sharpen { get; set; }
    /// <inheritdoc cref="World3DGl.SpecializedShaders"/>
    public bool SpecializedShaders { get; set; }
    int msaaSamples = 4;
    /// <summary>Main pass MSAA ceiling (2 or 4). Unsupported 2x falls back to 1x. Msaa off always wins.</summary>
    public int MsaaSamples
    {
        get => msaaSamples;
        set => msaaSamples = value is 2 or 4 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }
    /// <summary>Reflections of what is on the screen. Off by default. Costs extra passes.</summary>
    public bool ScreenReflections { get; set; }
    /// <summary>Quality of <see cref="ScreenReflections"/>. Fewer steps over a shorter distance cost less.</summary>
    public ScreenReflections3D ScreenReflectionSettings { get; set; } = new();
    /// <summary>The world being drawn. Null until the first draw creates it and while it is recreated for a new graphics
    /// context. Use it on the render thread, such as inside <see cref="Frame"/>, and do not keep it.</summary>
    public World3DGl? World { get; private set; }
#if WORLD3D_METAL && !IOS && !MACCATALYST && !MACOS
    internal GRMtlBackendContext? MetalBackend { get; set; }
#endif
    GRContext? context;

    /// <summary>The device failed World3D on this GPU context: nothing is drawn or tried on it any more.</summary>
    GRContext? failedContext;
    World3DDeviceException? failure;

    /// <summary>The failed warm-up is in the log: a first frame failing for the same cause adds no second line.</summary>
    bool warmupLogged;
    long start;
    TaskCompletionSource<WorldShaderWarmup>? pending;
    IProgress<WorldShaderWarmup>? observer;
    CancellationTokenRegistration cancellation;

    /// <summary>Call on UI thread before first frame. Keep control visible under splash.
    /// Each paint advances preparation on owning renderer. Concurrent calls share first request.</summary>
    public Task<WorldShaderWarmup> WarmUpAsync(IProgress<WorldShaderWarmup>? progress=null, CancellationToken token=default)
    {
        if(token.IsCancellationRequested)return Task.FromCanceled<WorldShaderWarmup>(token);
        if(pending!=null)return pending.Task;
        var job=new TaskCompletionSource<WorldShaderWarmup>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending=job;
        observer=progress;
        cancellation=token.Register(()=>job.TrySetCanceled(token));
        Update();
        return job.Task;
    }

    /// <summary>Logs the failure once and frees what the world holds. The next GPU context gets a new world.</summary>
    void Fail(GRContext gr, World3DDeviceException error)
    {
        failedContext = gr;
        failure = error;
        if (!warmupLogged)
            Super.Log(error);
        warmupLogged = false;
        FailWarmup();

        var world = World;
        World = null;
        context = null;
        try
        {
            world?.Dispose();
        }
        catch (InvalidOperationException)
        {
            world!.Abandon(); // its context is not current any more
        }
    }

    void FailWarmup()
    {
        if (pending == null)
            return;

        pending.TrySetException(failure!.InnerException ?? failure);
        ClearWarmup();
    }

    void ClearWarmup()
    {
        cancellation.Dispose();
        pending=null;
        observer=null;
    }

    bool Prepared(World3DGl world, int width, int height)
    {
        var job=pending;
        if(job==null)return true;
        if(job.Task.IsCanceled){
            ClearWarmup();
            world.CancelShaderWarmup();
            return true;
        }
        WorldShaderWarmup status;
        try
        {
            status=world.PollShaderWarmup(width,height,Camera,Transforms,SimulationTime??0,Msaa,ScreenReflections);
        }
        catch(InvalidOperationException e)
        {
            // warm-up failed: the task reports it, the world draws on and builds its programs when they are drawn
            Super.Log($"[SkiaWorld3D] {e.Message}");
            warmupLogged = true;
            ClearWarmup();
            job.TrySetException(e);
            return true;
        }
        observer?.Report(status);
        if(!status.Complete)
        {
            Update();
            Superview?.RequestNextFrame(); // Update() alone is skipped inside a draw on the desktop heads
            return false;
        }

        ClearWarmup();
        job.TrySetResult(status);
        return true;
    }

    protected override void Paint(DrawingContext ctx)
    {
        try { PaintWorld(ctx); }
        catch(Exception error){
            pending?.TrySetException(error);
            ClearWarmup();
            throw;
        }
    }

    void PaintWorld(DrawingContext ctx)
    {
        base.Paint(ctx);
        var d = ctx.Destination;
        int w = (int)MathF.Round(d.Width), h = (int)MathF.Round(d.Height);
        var gr = Superview?.GetGRContext();
        if (gr == null) return;
        var image = RenderWorld(gr, w, h, ctx.Context.FrameTimeNanos);
        if (image != null) Renderer3D.Show(this, ctx.Context.Canvas, image, ref copy, true, d.Left, d.Top, w, h);
    }

#if ANDROID
    bool reportedUnavailable;
#endif
#if ANDROID || IOS || MACCATALYST || MACOS
    readonly MissingView3D missing = new();

    /// <summary>The canvas had no platform view (or no GPU device yet) while it painted: this frame is skipped, another one asked for.</summary>
    SKImage? NoView()
    {
        missing.AskAgain(this);
        return null;
    }
#endif

    SKImage? copy;

    internal SKImage? RenderWorld(GRContext gr, int w, int h, long frameTimeNanos)
    {
        var attempt = builder;
        if (w <= 0 || h <= 0 || attempt == null) return null;
        if (attempt.Rejected is { } rejected && gr == rejected.Context)
        {
            RejectWarmup(rejected.Error);
            return null;
        }
        attempt.Rejected = null;
        if (gr == failedContext)
        {
            FailWarmup(); // asked for after the failure
            return null;
        }

        try
        {
            return DrawWorld(gr, w, h, frameTimeNanos, attempt);
        }
        catch (World3DDeviceException e)
        {
            Fail(gr, e);
            return null;
        }
    }

    void RejectWarmup(Exception error)
    {
        if (pending == null) return;
        pending.TrySetException(error);
        ClearWarmup();
    }

    SKImage? DrawWorld(GRContext gr, int w, int h, long frameTimeNanos, Builder attempt)
    {
#if ANDROID
        var platformView = PlatformCanvas.View(Superview);
        if (platformView == null || platformView is DrawnUi.Views.SkiaVulkanTextureView { GRContext: null } or DrawnUi.SkiaGLTexture { GRContext: null })
            return NoView();
        // the canvas draws with OpenGL where Vulkan is missing, switched off, or failed while the app ran
        var view = platformView as DrawnUi.Views.SkiaVulkanTextureView;
        var glView = platformView as DrawnUi.SkiaGLTexture;
        if (view == null && glView == null)
        {
            const string message = "World3D requires an accelerated canvas on Android.";
            if (!reportedUnavailable)
            {
                Super.Log($"[SkiaWorld3D] {message}");
                reportedUnavailable = true;
            }
            if (pending != null)
            {
                pending.TrySetException(new PlatformNotSupportedException(message));
                ClearWarmup();
            }
            return null;
        }
        reportedUnavailable = false;
        if (World == null || gr != context || !(view != null ? World.Owns(view) : World.Owns(glView!)))
#else
        if (World == null || gr != context)
#endif
        {
            World?.Abandon();
            World = null;
#if IOS || MACCATALYST || MACOS
            if (!PlatformCanvas.TryMetal(Superview, out var device, out var queue)) return NoView();
            var next = new World3DGl(gr, device.Handle, queue.Handle);
#elif WORLD3D_METAL
            if (MetalBackend == null) return null;
            var next = new World3DGl(gr, MetalBackend.DeviceHandle, MetalBackend.QueueHandle);
#elif ANDROID
            var next = view != null ? new World3DGl(view) : new World3DGl(glView!);
#else
            World3DGl next;
            try
            {
                next = new World3DGl(gr);
            }
            catch (PlatformNotSupportedException e)
            {
                throw new World3DDeviceException(e.Message, e);
            }
#endif
            try
            {
                try { attempt.Run(next); }
                catch (System.IO.InvalidDataException error)
                {
                    attempt.Rejected = (gr, error);
                    RejectWarmup(error);
                    throw;
                }
                if (next.Count == 0)
                {
                    var error = new ArgumentException("SkiaWorld3D.Build added no objects. Import a model or add fallback geometry before returning.", nameof(Build));
                    attempt.Rejected = (gr, error);
                    RejectWarmup(error);
                    throw error;
                }
                Transforms = new Matrix4x4[next.Count];
                next.InitializeTransforms(Transforms);
            }
            catch { next.Dispose(); throw; }
            World = next;
            appliedVisibility = appliedFeatures = appliedMirror = appliedMirrorDivisor = false;
            shadowRefused = false;
            context = gr;
            start = frameTimeNanos;
            lastSample = 0;
        }
        float seconds = (frameTimeNanos - start) * 1e-9f;
        Frame?.Invoke(this, seconds);
        var (rw,rh) = Add3dSettings.Scaled(w,h);
        ApplySettings(World);
        if(!Prepared(World,rw,rh)) { lastSample = 0; return null; }
        if (AdaptiveResolution)
        {
            if (World.AdaptiveTiming != AdaptiveTiming)
                World.AdaptiveTiming = AdaptiveTiming;
            float ms = lastSample > 0 && frameTimeNanos > lastSample ? (frameTimeNanos-lastSample)*1e-6f : 0;
            lastSample = frameTimeNanos;
            // The controller aims at half of the rate it is given.
            float hz = TargetFps is { } target ? target * 2 : DisplayRefreshHz ?? HostRefreshHz();
            // Global RenderScale already reduced rw/rh. Use matching point density.
            CurrentScale = Density is { } density
                ? World.SampleDensityResolution(hz, ms, rw, rh, (float)Math.Max(.01, RenderingScale) * rw / w,
                    density, MinimumScale, MaximumScale)
                : World.SampleResolution(hz, ms, MinimumScale, MaximumScale);
            // Match Rust f32::round for half-pixel dimensions (2622 × .75 → 1967).
            rw = Math.Max(1,(int)MathF.Round(rw*CurrentScale, MidpointRounding.AwayFromZero));
            rh = Math.Max(1,(int)MathF.Round(rh*CurrentScale, MidpointRounding.AwayFromZero));
        }
        else { CurrentScale = 1; lastSample = 0; }
        var image = World.Render(rw,rh,Camera,Transforms,SimulationTime??seconds,Msaa,ScreenReflections);
        warmupLogged = false;
        if (World.IsSkyBusy)
        {
            Update();
            Superview?.RequestNextFrame(); // Update() alone is skipped inside a draw on the desktop heads
        }

        return image;
    }

    /// <summary>What this control sets, handed to its world before it draws or prepares a state.</summary>
    void ApplySettings(World3DGl world)
    {
        if (DisabledFeatures != WorldFeatures3D.None || appliedFeatures)
        {
            world.DisabledFeatures = DisabledFeatures;
            appliedFeatures = DisabledFeatures != WorldFeatures3D.None;
        }
        if (MirrorY.HasValue || appliedMirror)
        {
            world.MirrorY = MirrorY;
            appliedMirror = MirrorY.HasValue;
        }
        if (MirrorDivisor != 3 || appliedMirrorDivisor)
        {
            world.MirrorDivisor = MirrorDivisor;
            appliedMirrorDivisor = MirrorDivisor != 3;
        }
        if (VisibilityDistance.HasValue || appliedVisibility)
        {
            world.VisibilityDistance = VisibilityDistance;
            appliedVisibility = VisibilityDistance.HasValue;
        }
        if (OrthoHeight.HasValue || appliedOrtho)
        {
            world.OrthoHeight = OrthoHeight;
            appliedOrtho = OrthoHeight.HasValue;
        }
        var shadowSamples = ShadowSamples ?? Add3dSettings.ShadowSamples;
        if ((shadowSamples.HasValue || world.ShadowSamples.HasValue) && shadowSamples != world.ShadowSamples && !(shadowRefused && shadowSamples == refusedShadowSamples))
        {
            try
            {
                world.ShadowSamples = shadowSamples;
                shadowRefused = false;
            }
            catch (InvalidOperationException e)
            {
                // the native world refused it: keep drawing with the samples it has, ask again only for another value
                (shadowRefused, refusedShadowSamples) = (true, shadowSamples);
                Super.Log($"[SkiaWorld3D] shadow samples {shadowSamples?.ToString() ?? "default"} not applied: {e.Message}");
            }
        }
        if (world.ScreenReflectionSettings != ScreenReflectionSettings)
            world.ScreenReflectionSettings = ScreenReflectionSettings;
        world.MsaaSamples = MsaaSamples;
        world.Smaa = Smaa;
        world.Sharpen = Sharpen;
        world.SpecializedShaders = SpecializedShaders;
    }

    /// <summary>
    /// Makes a coming state of the scene ready while the current one keeps drawing, so the change itself does not pause
    /// (weather, time of day, a quality level). Call it from <see cref="Frame"/>. The change runs at once on a copy of the
    /// world; when <see cref="IsStateReady"/> says so, make the same change for real. See
    /// <see cref="World3DGl.PrepareState"/> for what it can change.
    /// <para>What is set on this control (<see cref="DisabledFeatures"/>, <see cref="Smaa"/> and the others) is set on the
    /// world inside the change, and on this control when the state is ready.</para>
    /// </summary>
    /// <param name="change">What the state changes, made on the world it gets.</param>
    /// <param name="msaa">MSAA the state will be drawn with. Null: <see cref="Msaa"/>.</param>
    /// <param name="screenReflections">Screen reflections the state will be drawn with. Null: <see cref="ScreenReflections"/>.</param>
    /// <returns>The state, to dispose once the change is made. Null while there is no world: nothing to wait for.</returns>
    public PreparedState3D? PrepareState(Action<World3DGl> change, bool? msaa = null, bool? screenReflections = null)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (World == null)
            return null;

        ApplySettings(World);
        var state = World.PrepareState(change, msaa ?? Msaa, screenReflections ?? ScreenReflections);
        Update();
        return state;
    }

    /// <summary>
    /// The state can be drawn without a pause. Ask from <see cref="Frame"/>; while the answer is false this control keeps
    /// drawing, preparation moves on with its frames. True for null, and for a state of a world that is gone.
    /// </summary>
    public bool IsStateReady(PreparedState3D? state)
    {
        if (state == null || World == null || World.IsStateReady(state))
            return true;

        Update();
        return false;
    }

    DrawnUi.Views.DrawnView? watched;
    public override void SuperViewChanged()
    {
        base.SuperViewChanged();
        if (watched != null) watched.PropertyChanged -= CanvasChanged;
        watched = Superview;
        if (watched != null) watched.PropertyChanged += CanvasChanged;
    }

    void CanvasChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DrawnUi.Views.DrawnView.CanvasView) && watched?.CanvasView == null)
            Release();
    }

    void Release()
    {
        pending?.TrySetCanceled();
        ClearWarmup();
        if (context != null && (context.Handle == IntPtr.Zero || context.IsAbandoned)) World?.Abandon();
        else World?.Dispose();
        context = null;
        if (builder != null) builder.Rejected = null;
        failedContext = null;
        failure = null;
        World = null;
    }

    public override void OnDisposing()
    {
        if (watched != null) watched.PropertyChanged -= CanvasChanged;
        watched = null;
        copy?.Dispose();
        copy = null;
        Release();
        base.OnDisposing();
    }
}
#endif
