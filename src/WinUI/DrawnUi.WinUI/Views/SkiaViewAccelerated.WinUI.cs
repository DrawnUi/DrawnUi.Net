using DrawnUi.Views;

namespace DrawnUi.Draw;

/// <summary>
/// The GPU surface of the WinUI 3 head: the swap chain panel of the MAUI Windows head (OpenGL ES over Direct3D 11).
/// Shared code recognises acceleration by testing <c>CanvasView is SkiaViewAccelerated</c> and reading its GRContext.
/// </summary>
public partial class SkiaViewAccelerated : SKSwapChainPanelRetained, ISkiaDrawable
{
    private readonly Guid _uid = Guid.NewGuid();
    private long _requestedTime;
    private long _lastFrameNanos;

    /// <summary>Creates the view. GPU objects are created when it loads.</summary>
    public SkiaViewAccelerated()
    {
        IsHitTestVisible = false; // input is handled by the hosting DrawnUiElement
        PaintSurface += OnPaint;
    }

    /// <summary>Paints one frame into the supplied surface.</summary>
    public Func<SKSurface, SKRect, bool>? OnDraw { get; set; }

    /// <summary>The surface of the last frame.</summary>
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

    /// <summary>Paints one frame now. False when nothing was painted (no surface yet).</summary>
    public bool Update(long nanos = 0)
    {
        if (OnDraw == null || !Super.EnableRendering)
            return false;

        _requestedTime = nanos;
        var before = _lastFrameNanos;
        Invalidate();
        _requestedTime = 0;
        return _lastFrameNanos != before;
    }

    /// <summary>Records the frame timestamp and updates the FPS average.</summary>
    public void SignalFrame(long nanoseconds)
    {
        if (_lastFrameNanos > 0 && nanoseconds > _lastFrameNanos)
        {
            var instant = 1_000_000_000.0 / (nanoseconds - _lastFrameNanos);
            FPS = FPS * 0.9 + instant * 0.1; // exponential moving average
        }

        _lastFrameNanos = nanoseconds;
        FrameTime = nanoseconds;
    }

    // also raised by the panel itself, after a resize or a DPI change
    private void OnPaint(object? sender, SkiaSharp.Views.Windows.SKPaintGLSurfaceEventArgs e)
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
            IsDrawing = false;
        }
    }

    /// <summary>Stops painting; the panel releases its GPU objects when it unloads.</summary>
    public new void Dispose()
    {
        PaintSurface -= OnPaint;
        OnDraw = null;
        Surface = null;
        base.Dispose();
    }
}
