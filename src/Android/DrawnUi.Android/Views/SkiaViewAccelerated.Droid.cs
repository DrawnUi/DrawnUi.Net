using Android.Content;
using Android.Opengl;
using DrawnUi.Vulkan;
using SKPaintGLSurfaceEventArgs = SkiaSharp.Views.Android.SKPaintGLSurfaceEventArgs;

namespace DrawnUi.Draw;

/// <summary>
/// The GPU surface of the Android head: the Vulkan view of the MAUI Android head where the device supports it, otherwise,
/// or when Vulkan fails on it, its OpenGL ES view. Both draw on a thread of their own. Shared code recognises acceleration
/// by testing <c>CanvasView is SkiaViewAccelerated</c> and reading its GRContext.
/// </summary>
public partial class SkiaViewAccelerated : ISkiaDrawable
{
    private readonly Context _context;
    private readonly Guid _uid = Guid.NewGuid();
    private IGpuTextureView? _gpu;
    private long _requestedTime;
    private long _lastFrameNanos;
    private bool _disposed;

    /// <summary>Creates the surface; <see cref="View"/> goes into the hosting view.</summary>
    public SkiaViewAccelerated(Context context)
    {
        _context = context;
        View = CreateView();
    }

    /// <summary>The Android view that shows the canvas.</summary>
    public Android.Views.View View { get; private set; }

    /// <summary>Raised on the UI thread with the old view when Vulkan failed and <see cref="View"/> is now an OpenGL one.</summary>
    public event EventHandler<Android.Views.View>? ViewReplaced;

    /// <summary>Paints one frame into the supplied surface, on the render thread.</summary>
    public Func<SKSurface, SKRect, bool>? OnDraw { get; set; }

    /// <summary>The surface of the frame being drawn.</summary>
    public SKSurface? Surface { get; private set; }

    /// <summary>Pixel size of the last frame.</summary>
    public SKSize CanvasSize { get; private set; }

    /// <summary>The Skia context drawing here, null until the first frame.</summary>
    public GRContext? GRContext => _gpu?.GRContext;

    /// <summary>Always true: this view renders on the GPU.</summary>
    public bool IsHardwareAccelerated => true;

    /// <summary>Smoothed frames per second.</summary>
    public double FPS { get; private set; }

    /// <summary>True while a frame is being painted.</summary>
    public bool IsDrawing { get; private set; }

    /// <summary>True once at least one frame has been painted.</summary>
    public bool HasDrawn { get; private set; }

    /// <summary>Timestamp of the frame being drawn, in nanoseconds.</summary>
    public long FrameTime { get; private set; }

    Guid ISkiaDrawable.Uid => _uid;

    /// <summary>Asks the render thread for a frame; <paramref name="nanos"/> is the time it will be on screen.</summary>
    public bool Update(long nanos = 0)
    {
        if (_disposed || !Super.EnableRendering)
            return false;

        Interlocked.Exchange(ref _requestedTime, nanos);
        _gpu?.RequestRender();
        return true;
    }

    /// <summary>Records the frame timestamp and updates the FPS average.</summary>
    public void SignalFrame(long nanoseconds)
    {
        if (_lastFrameNanos > 0 && nanoseconds > _lastFrameNanos)
            FPS = FPS * 0.9 + 1_000_000_000.0 / (nanoseconds - _lastFrameNanos) * 0.1;

        _lastFrameNanos = nanoseconds;
        FrameTime = nanoseconds;
    }

    private Android.Views.View CreateView()
    {
        if (DrawnExtensions.StartupSettings?.UseVulkan != false && VulkanGpu.IsAvailable)
        {
            var vulkan = new SkiaVulkanTextureView(_context);
            vulkan.VulkanFailed += OnVulkanFailed;
            return Connect(vulkan);
        }

        return Connect(new GlTextureView(_context));
    }

    private T Connect<T>(T view) where T : Android.Views.TextureView, IGpuTextureView
    {
        view.SetOpaque(false);
        view.PaintSurface += OnPaint;
        view.RenderMode = Rendermode.WhenDirty;
        _gpu = view;
        return view;
    }

    private void Release(Android.Views.View view)
    {
        if (view is IGpuTextureView gpu)
            gpu.PaintSurface -= OnPaint;
        if (view is SkiaVulkanTextureView vulkan)
            vulkan.VulkanFailed -= OnVulkanFailed;
    }

    // Vulkan is now off for the whole process, so the new view is an OpenGL one
    private void OnVulkanFailed(object? sender, string why)
    {
        if (_disposed)
            return;

        var failed = View;
        Release(failed);
        View = CreateView();
        ViewReplaced?.Invoke(this, failed);
        failed.Dispose();
    }

    private void OnPaint(object? sender, SKPaintGLSurfaceEventArgs e)
    {
        var draw = OnDraw;
        if (draw == null || !Super.EnableRendering)
            return;

        IsDrawing = true;
        try
        {
            Surface = e.Surface;
            CanvasSize = e.Info.Size;
            var time = Interlocked.Exchange(ref _requestedTime, 0);
            SignalFrame(time > 0 ? time : Super.GetCurrentTimeNanos());
            draw(e.Surface, new SKRect(0, 0, e.Info.Width, e.Info.Height));
            HasDrawn = true;
        }
        catch (Exception ex)
        {
            Super.Log(ex);
        }
        finally
        {
            Surface = null; // it lives for this paint only
            IsDrawing = false;
        }
    }

    /// <summary>Stops drawing and releases the view.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        OnDraw = null;
        Release(View);
        _gpu = null;
        View.Dispose();
    }

    private sealed class GlTextureView(Context context) : SkiaGLTexture(context), IGpuTextureView
    {
        /// <summary>Not used here: the canvas scales itself.</summary>
        public bool IgnorePixelScaling { get; set; }
    }
}
