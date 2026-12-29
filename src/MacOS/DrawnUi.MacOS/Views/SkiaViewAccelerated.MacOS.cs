using CoreAnimation;
using CoreGraphics;
using Metal;
using MetalKit;

namespace DrawnUi.Draw;

/// <summary>
/// The GPU surface of the native macOS head: a Metal view with a retained texture. Shared code recognises acceleration by
/// testing <c>CanvasView is SkiaViewAccelerated</c> and reading its GRContext.
/// </summary>
public class SkiaViewAccelerated : MTKView, IMTKViewDelegate, ISkiaDrawable
{
    private const int MaxFramesInFlight = 2;

    private static IMTLDevice? _device;
    private static IMTLCommandQueue? _queue;
    private static GRContext? _context;

    private readonly Guid _uid = Guid.NewGuid();
    private IMTLTexture? _texture;
    private long _requestedTime;
    private long _lastFrameNanos;
    private int _framesInFlight;
    private bool _withLayout;
    private long _resizedAt;

    /// <summary>Creates the view.</summary>
    public SkiaViewAccelerated() : base(CGRect.Empty, _device ??= MTLDevice.SystemDefault)
    {
        if (_context == null)
        {
            _queue = _device!.CreateCommandQueue();
            _context = GRContext.CreateMetal(new GRMtlBackendContext { DeviceHandle = _device.Handle, QueueHandle = _queue!.Handle });
        }

        ColorPixelFormat = MTLPixelFormat.BGRA8Unorm;
        FramebufferOnly = false; // the retained texture is copied into the drawable
        AutoResizeDrawable = true;
        Paused = true; // the hosting DrawnUiView draws on its display link
        EnableSetNeedsDisplay = false;
        Delegate = this;
    }

    /// <summary>The GPU context, one for all views.</summary>
    public GRContext? GRContext => _context;

    /// <summary>The Metal queue all views draw with: work put on it while a frame is painted runs before that frame.</summary>
    public IMTLCommandQueue? Queue => _queue;

    /// <summary>Paints one frame into the supplied surface.</summary>
    public Func<SKSurface, SKRect, bool>? OnDraw { get; set; }

    /// <summary>The surface of the frame being drawn.</summary>
    public SKSurface? Surface { get; private set; }

    /// <summary>Size of the surface in pixels.</summary>
    public SKSize CanvasSize => new((float)DrawableSize.Width, (float)DrawableSize.Height);

    /// <summary>Always true: this view renders on the GPU.</summary>
    public bool IsHardwareAccelerated => true;

    /// <summary>Smoothed frames per second.</summary>
    public double FPS { get; private set; }

    /// <summary>True while a frame is being painted.</summary>
    public bool IsDrawing { get; private set; }

    /// <summary>True once at least one frame has been painted.</summary>
    public bool HasDrawn { get; private set; }

    /// <summary>True when the last painted frame did not reach the screen: it needs another one.</summary>
    internal bool PresentMissed { get; private set; }

    /// <summary>Timestamp of the frame being drawn, in nanoseconds.</summary>
    public long FrameTime { get; private set; }

    Guid ISkiaDrawable.Uid => _uid;

    /// <summary>The hosting view takes the mouse.</summary>
    public override AppKit.NSView? HitTest(CGPoint point) => null;

    /// <summary>Paints one frame now; false when nothing was painted.</summary>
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

    /// <summary>
    /// Paints one frame that reaches the screen together with the size change being laid out, so the layer never shows an
    /// older, smaller picture in its new size. Not while a frame is being painted. False when nothing was painted.
    /// </summary>
    internal bool UpdateWithLayout()
    {
        _withLayout = PresentsWithTransaction = true;
        _resizedAt = Super.GetCurrentTimeNanos();
        try
        {
            // the display link gives its frames a time slightly ahead: time never runs backwards
            return Update(Math.Max(Super.GetCurrentTimeNanos(), FrameTime + 1));
        }
        finally
        {
            _withLayout = false;
        }
    }

    /// <summary>Redraws the view.</summary>
    public void InvalidateSurface() => Update();

    /// <summary>Records the frame timestamp and updates the FPS average.</summary>
    public void SignalFrame(long nanoseconds)
    {
        if (_lastFrameNanos > 0 && nanoseconds > _lastFrameNanos)
            FPS = FPS * 0.9 + 1_000_000_000.0 / (nanoseconds - _lastFrameNanos) * 0.1;

        _lastFrameNanos = nanoseconds;
        FrameTime = nanoseconds;
    }

    void IMTKViewDelegate.DrawableSizeWillChange(MTKView view, CGSize size)
    {
    }

    void IMTKViewDelegate.Draw(MTKView view)
    {
        var width = (int)DrawableSize.Width;
        var height = (int)DrawableSize.Height;
        if (OnDraw == null || _context == null || _queue == null || Window == null || width <= 0 || height <= 0)
            return;

        // the GPU still holds the earlier frames: taking a drawable would block the main thread (a resize waits for it)
        if (!_withLayout && Volatile.Read(ref _framesInFlight) >= MaxFramesInFlight)
            return;

        // the frames between two steps of a resize go the same way as those of its layouts; waiting for the GPU to take each
        // frame costs time, so it ends with the resize
        if (PresentsWithTransaction && !_withLayout && Super.GetCurrentTimeNanos() - _resizedAt > 250_000_000)
            PresentsWithTransaction = false;

        IsDrawing = true;
        try
        {
            if (_texture == null || (int)_texture.Width != width || (int)_texture.Height != height)
            {
                _texture?.Dispose();
                _texture = _device!.CreateTexture(new MTLTextureDescriptor
                {
                    TextureType = MTLTextureType.k2D,
                    Width = (nuint)width,
                    Height = (nuint)height,
                    PixelFormat = ColorPixelFormat,
                    Usage = MTLTextureUsage.RenderTarget | MTLTextureUsage.ShaderRead,
                    StorageMode = MTLStorageMode.Private,
                    SampleCount = 1,
                });
            }

            using var target = new GRBackendRenderTarget(width, height, new GRMtlTextureInfo(_texture!.Handle));
            using var surface = SKSurface.Create(_context, target, GRSurfaceOrigin.TopLeft, SKColorType.Bgra8888);
            Surface = surface;
            SignalFrame(_requestedTime > 0 ? _requestedTime : Super.GetCurrentTimeNanos());
            OnDraw(surface, new SKRect(0, 0, width, height));
            surface.Flush();
            _context.Flush();
            HasDrawn = true;
            PresentMissed = !Present(width, height);
        }
        catch (Exception e)
        {
            Super.Log(e);
        }
        finally
        {
            Surface = null;
            IsDrawing = false;
        }
    }

    private bool Present(int width, int height)
    {
        var drawable = CurrentDrawable; // taken last: waiting for it overlaps the render
        if (drawable?.Texture == null || (int)drawable.Texture.Width != width || (int)drawable.Texture.Height != height)
            return false;

        using var buffer = _queue!.CommandBuffer();
        if (buffer == null)
            return false;

        using var blit = buffer.BlitCommandEncoder;
        blit.CopyFromTexture(_texture!, 0, 0, new MTLOrigin(0, 0, 0), new MTLSize(width, height, 1),
            drawable.Texture, 0, 0, new MTLOrigin(0, 0, 0));
        blit.EndEncoding();
        Interlocked.Increment(ref _framesInFlight);
        buffer.AddCompletedHandler(_ => Interlocked.Decrement(ref _framesInFlight));
        if (PresentsWithTransaction)
        {
            buffer.Commit();
            buffer.WaitUntilScheduled();
            CATransaction.Begin(); // during a layout this one belongs to the transaction that resizes the layer
            drawable.Present();
            CATransaction.Commit();
        }
        else
        {
            buffer.PresentDrawable(drawable);
            buffer.Commit();
        }

        return true;
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        OnDraw = null;
        if (disposing)
        {
            _texture?.Dispose();
            _texture = null;
        }

        base.Dispose(disposing);
    }
}
