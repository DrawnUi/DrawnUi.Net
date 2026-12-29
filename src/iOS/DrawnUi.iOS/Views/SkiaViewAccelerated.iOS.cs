using SkiaSharp.Views.iOS;
using UIKit;

namespace DrawnUi.Draw;

/// <summary>
/// The GPU surface of the iOS head: the retained Metal view of the MAUI iOS head. Shared code recognises acceleration by
/// testing <c>CanvasView is SkiaViewAccelerated</c> and reading its GRContext.
/// </summary>
public partial class SkiaViewAccelerated : SKMetalViewRetained, ISkiaDrawable
{
    private readonly Guid _uid = Guid.NewGuid();
    private long _requestedTime;
    private long _lastFrameNanos;

    /// <summary>Creates the view.</summary>
    public SkiaViewAccelerated()
    {
        UserInteractionEnabled = false; // touches are handled by the hosting DrawnUiView
        BackgroundColor = UIColor.Clear;
        Opaque = false;
        PaintSurface += OnPaint;
    }

    /// <summary>Paints one frame into the supplied surface.</summary>
    public Func<SKSurface, SKRect, bool>? OnDraw { get; set; }

    /// <summary>Whether the host has what the first picture needs already at the first layout.</summary>
    internal Func<bool>? HostReady { get; init; }

    /// <summary>The surface of the frame being drawn.</summary>
    public SKSurface? Surface { get; private set; }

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

    /// <summary>
    /// Paints one frame now. False when nothing was painted: no window or size yet, or the GPU still holds the earlier frames.
    /// </summary>
    public bool Update(long nanos = 0)
    {
        if (OnDraw == null || !Super.EnableRendering)
            return false;

        _requestedTime = nanos;
        var before = _lastFrameNanos;
        Draw();
        _requestedTime = 0;
        return _lastFrameNanos != before;
    }

    /// <summary>Records the frame timestamp and updates the FPS average.</summary>
    public void SignalFrame(long nanoseconds)
    {
        if (_lastFrameNanos > 0 && nanoseconds > _lastFrameNanos)
            FPS = FPS * 0.9 + 1_000_000_000.0 / (nanoseconds - _lastFrameNanos) * 0.1;

        _lastFrameNanos = nanoseconds;
        FrameTime = nanoseconds;
    }

    private void OnPaint(object? sender, SKPaintMetalSurfaceEventArgs e)
    {
        if (OnDraw == null || !Super.EnableRendering)
            return;

        IsDrawing = true;
        try
        {
            Surface = e.Surface;
            SignalFrame(_requestedTime > 0 ? _requestedTime : Super.GetCurrentTimeNanos());
            OnDraw(e.Surface, new SKRect(0, 0, e.BackendRenderTarget.Width, e.BackendRenderTarget.Height));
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

    /// <inheritdoc/>
    protected override bool CanPreRender() => HostReady?.Invoke() ?? true;

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        PaintSurface -= OnPaint;
        OnDraw = null;
        base.Dispose(disposing);
    }
}
