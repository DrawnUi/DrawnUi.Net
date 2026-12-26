using Newtonsoft.Json.Linq;

namespace DrawnUi.Draw;

/// <summary>
/// A texture together with WHERE it sits, in canvas pixels. The two halves are inseparable:
/// a cache surface is recorded over <see cref="CachedObject.Bounds"/>, which can be inflated
/// beyond the control box by effects/shadow margins, and <see cref="SkiaImage"/> hands over
/// its rescaled source, rasterized at DISPLAY size — neither starts at DrawingRect. Consumers
/// that sample the texture by screen coordinates (post-renderer effects) get it wrong unless
/// the origin travels with the image.
/// </summary>
public readonly struct CachedTexture
{
    public CachedTexture(SKImage image, SKRect bounds)
    {
        Image = image;
        Bounds = bounds;
    }

    public readonly SKImage Image;

    /// <summary>Canvas-space rect the texture was rasterized over. Its top-left is the texel (0,0).</summary>
    public readonly SKRect Bounds;

    public bool IsValid => Image != null && Image.Handle != 0;

    public static CachedTexture None => default;
}

public class CachedObject : ISkiaDisposable
{
    public int DataContext { get; set; }

    /// <summary>
    /// Logical (unexpanded) rect the content was recorded for. For image-backed caches
    /// <see cref="Bounds"/> is the surface area inflated by effects/shadow margins
    /// (see AggregatedEffectsMarginPixels) — any gesture translation or position-delta math
    /// must use THIS as the recorded origin, otherwise coordinates shift by the margin.
    /// For Operations caches Bounds is already logical (the destination), kept as-is.
    /// </summary>
    public SKRect LogicalBounds => Picture != null ? Bounds : RecordingArea;

    public SKPoint TranslateInputCoords(SKRect drawingRect)
    {
        // Use LastDestination (actual screen position where cache was drawn) if available
        var current = LastDestination.IsEmpty ? drawingRect : LastDestination;

        var offsetCacheX = current.Left - LogicalBounds.Left;
        var offsetCacheY = current.Top - LogicalBounds.Top;

        return new SKPoint(-offsetCacheX, -offsetCacheY);
    }

    public SKPoint CalculatePositionOffset(SKPoint drawingRect)
    {
        var offsetCacheX = drawingRect.X - LogicalBounds.Left;
        var offsetCacheY = drawingRect.Y - LogicalBounds.Top;

        return new SKPoint(offsetCacheX, offsetCacheY);
    }

    public SKPoint Test(SKRect drawingRect)
    {

        var offsetCacheX = Math.Abs(drawingRect.Left - Bounds.Left);
        var offsetCacheY = Math.Abs(drawingRect.Top - Bounds.Top);

        return new SKPoint(offsetCacheX, offsetCacheY);
    }

    /// <summary>
    /// Calculate offset where cache should be drawn
    /// </summary>
    /// <param name="destination"></param>
    /// <returns></returns>
    public SKPoint CalculateDrawingOffset(SKRect destination)
    {
        // Picture-backed caches (Operations AND OperationsFull) record in ABSOLUTE coords
        // (no -recordArea translate, unlike image caches), so the recorded origin Bounds.Left
        // must be subtracted here. Keying on Picture != null covers both — OperationsFull was
        // previously excluded (Type == Operations only) and fell into the image branch, so its
        // absolute origin was never removed and content drew at ~0,0.
        if (Picture != null)
        {
            var moveY = Bounds.Top - RecordingArea.Top;
            var moveX = Bounds.Left - RecordingArea.Left;
            var x = (float)(destination.Left - Bounds.Left + moveX);
            var y = (float)(destination.Top - Bounds.Top + moveY);
            return new SKPoint(x, y);
        }
        else
        {
            var moveY = Bounds.Top - RecordingArea.Top;
            var moveX = Bounds.Left - RecordingArea.Left;
            var x = (float)(destination.Left + moveX);
            var y = (float)(destination.Top + moveY);
            return new SKPoint(x, y);
        }
    }

    /// <summary>
    /// This will draw with destination corrected by offset that it had when was recorded
    /// </summary>
    /// <param name="canvas"></param>
    /// <param name="destination"></param>
    /// <param name="paint"></param>
    public void Draw(SKCanvas canvas, SKRect destination, SKPaint paint, FilterQuality quality)
    {
        Draw(canvas, destination, paint, SkiaSamplingOptions.GetSamplingOptions(quality, false));
    }

    /// <summary>
    /// This will draw with destination corrected by offset that it had when was recorded.
    /// Sampling applies to image-backed caches only; pass SkiaSamplingOptions.LinearNoMip when the canvas has scale/rotation transforms.
    /// </summary>
    /// <param name="canvas"></param>
    /// <param name="destination"></param>
    /// <param name="paint"></param>
    /// <param name="sampling"></param>
    public void Draw(SKCanvas canvas, SKRect destination, SKPaint paint, in SKSamplingOptions sampling)
    {
        LastDestination = destination;
        var drawAt = CalculateDrawingOffset(destination);

        try
        {
            if (Picture != null)
            {
                canvas.DrawPicture(Picture, drawAt.X, drawAt.Y, paint);
                LastDrawnAt = new(drawAt.X, drawAt.Y, Bounds.Width + drawAt.X, Bounds.Height + drawAt.Y);
            }
            else
            if (HasImage)
            {
                DrawImage(canvas, drawAt.X, drawAt.Y, paint, sampling);
                LastDrawnAt = new(drawAt.X, drawAt.Y, Bounds.Width + drawAt.X, Bounds.Height + drawAt.Y);
            }
        }
        catch (Exception e)
        {
            Super.Log(e);
        }
    }

    /// <summary>
    /// Draws a picture cache where <see cref="Draw(SKCanvas, SKRect, SKPaint, in SKSamplingOptions)"/> would draw it with an
    /// opaque source-over paint, without the paint: Skia draws a picture with a paint inside a layer, an offscreen render
    /// pass per cached control on a GPU (every SkiaLabel, Operations by default). Same pixels, as DrawnUI for Rust and
    /// React draw pictures.
    /// </summary>
    public void DrawPictureWithoutLayer(SKCanvas canvas, SKRect destination)
    {
        LastDestination = destination;
        var drawAt = CalculateDrawingOffset(destination);
        try
        {
            canvas.DrawPicture(Picture, drawAt.X, drawAt.Y);
            LastDrawnAt = new(drawAt.X, drawAt.Y, Bounds.Width + drawAt.X, Bounds.Height + drawAt.Y);
        }
        catch (Exception e)
        {
            Super.Log(e);
        }
    }

    /// <summary>
    /// Stores the canvas-relative draw position(x, y), not the actual destination rect, these are relative offsets for the drawing operation, not absolute screen position.
    /// </summary>
    public SKRect LastDrawnAt;

    /// <summary>
    /// Actual destination rect where cache was drawn (for gesture coordinate translation)
    /// </summary>
    public SKRect LastDestination;

    /// <summary>
    /// Will draw at exact x,y coordinated without any adjustments
    /// </summary>
    /// <param name="canvas"></param>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <param name="paint"></param>
    public void Draw(SKCanvas canvas, float x, float y, SKPaint paint, FilterQuality quality)
    {
        Draw(canvas, x, y, paint, SkiaSamplingOptions.GetSamplingOptions(quality, false));
    }

    /// <summary>
    /// Will draw at exact x,y coordinated without any adjustments.
    /// Sampling applies to image-backed caches only; pass SkiaSamplingOptions.LinearNoMip when the canvas has scale/rotation transforms.
    /// </summary>
    /// <param name="canvas"></param>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <param name="paint"></param>
    /// <param name="sampling"></param>
    public void Draw(SKCanvas canvas, float x, float y, SKPaint paint, in SKSamplingOptions sampling)
    {
        var destination = new SKRect(x, y, Bounds.Width + x, Bounds.Height + y);
        LastDestination = destination;

        try
        {
            if (Picture != null)
            {
                canvas.DrawPicture(Picture, x, y, paint);
                LastDrawnAt = new(x, y, Bounds.Width + x, Bounds.Height + y);
            }
            else
            if (HasImage)
            {
                DrawImage(canvas, x, y, paint, sampling);
                LastDrawnAt = new(x, y, Bounds.Width + x, Bounds.Height + y);
            }
        }
        catch (Exception e)
        {
            Super.Log(e);
        }
    }

    public CachedObject(SkiaCacheType type, SKPicture picture, SKRect bounds, SKRect recordingArea)
    {
        Type = type;
        Bounds = bounds;
        RecordingArea = recordingArea;
        Picture = picture;
    }

    public CachedObject(SkiaCacheType type, SKSurface surface, SKRect bounds, SKRect recordingArea)
        : this(type, surface, bounds, recordingArea, default)
    {
    }

    /// <param name="pixels">The size of the cache's own pixels when the surface was made bigger (rounded up to a size
    /// step, see <see cref="SkiaControl.CacheSurfaceSize"/>), at its top-left; default when the surface is that size.</param>
    public CachedObject(SkiaCacheType type, SKSurface surface, SKRect bounds, SKRect recordingArea, SKSizeI pixels)
    {
        Type = type;
        Surface = surface;
        Bounds = bounds;
        RecordingArea = recordingArea;
        // the whole surface: a part of it would be copied into a texture of its exact size
        var snapshot = surface.Snapshot();
        pixels = new SKSizeI(Math.Min(pixels.Width, snapshot.Width), Math.Min(pixels.Height, snapshot.Height));
        if (pixels.Width > 0 && pixels.Height > 0 && (snapshot.Width != pixels.Width || snapshot.Height != pixels.Height))
        {
            _surfaceImage = snapshot;
            _pixels = pixels;
        }
        else
            _image = snapshot;
        GpuContext = surface.Context;
    }

    // An Image cache drawn into a bigger surface: the whole snapshot, its own pixels (_pixels) at the top-left. The blit
    // takes only those; Image is a copy of exactly them, made when first read (shader effects, app code).
    private SKImage _surfaceImage;
    private SKSizeI _pixels;
    private SKImage _image;

    /// <summary>Has a bitmap (an Image-type cache), without making the exact-size copy <see cref="Image"/> may make.</summary>
    /// <summary>The folded opacity a picture was recorded with (see <see cref="SkiaControl.FoldsOpacity"/>); 1 for an image, whose blit takes it.</summary>
    public float RecordedAlpha { get; set; } = 1f;

    public bool HasImage => _image != null || _surfaceImage != null;

    void DrawImage(SKCanvas canvas, float x, float y, SKPaint paint, in SKSamplingOptions sampling)
    {
        // Landing 1:1 on whole device pixels (a list row scrolling), the blit takes only its own texels from the bigger
        // bitmap. Anywhere else (turned, scaled, between pixels) the edge pixels would sample the transparent rest of the
        // bitmap, which SkiaSharp's source rect does not keep out: that draw uses the exact-size copy, same pixels as before.
        if (_surfaceImage != null && LandsOnWholePixels(canvas, x, y))
        {
            var src = SKRect.Create(_pixels.Width, _pixels.Height);
            canvas.DrawImage(_surfaceImage, src, SKRect.Create(x, y, _pixels.Width, _pixels.Height), sampling, paint);
            return;
        }

        var image = Image;
        if (image != null)
            canvas.DrawImage(image, x, y, sampling, paint);
    }

    static bool LandsOnWholePixels(SKCanvas canvas, float x, float y)
    {
        var m = canvas.TotalMatrix;
        if (m.ScaleX != 1 || m.ScaleY != 1 || m.SkewX != 0 || m.SkewY != 0 || m.Persp0 != 0 || m.Persp1 != 0 || m.Persp2 != 1)
            return false;
        var left = x + m.TransX;
        var top = y + m.TransY;
        return Math.Abs(left - MathF.Round(left)) < 0.001f && Math.Abs(top - MathF.Round(top)) < 0.001f;
    }

    /// <summary>
    /// An unchanged surface gives the same snapshot again, and SkiaSharp hands out the same SKImage for it: when
    /// <paramref name="next"/> got this cache's snapshot, it owns it now, so disposing this cache keeps it alive.
    /// </summary>
    internal void ForgetSnapshotOf(CachedObject next)
    {
        if (_image != null && (ReferenceEquals(_image, next._image) || ReferenceEquals(_image, next._surfaceImage)))
            _image = null;
        if (_surfaceImage != null && (ReferenceEquals(_surfaceImage, next._surfaceImage) || ReferenceEquals(_surfaceImage, next._image)))
            _surfaceImage = null;
    }

    SKImage CopyOwnPixels()
    {
        var info = new SKImageInfo(_pixels.Width, _pixels.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = (HasLiveGpuContext ? SKSurface.Create(GpuContext, false, info) : null) ?? SKSurface.Create(info);
        if (surface == null)
            return null;
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.DrawImage(_surfaceImage, 0, 0);
        return surface.Snapshot();
    }

    /// <summary>
    /// The GPU context the surface lives on, Zero for a CPU surface and once that context is destroyed.
    /// </summary>
    public IntPtr GpuContextHandle => GpuContext?.Handle ?? IntPtr.Zero;

    /// <summary>
    /// The GPU context the surface was made on, null for a CPU surface. Compare contexts by its Handle, which is Zero
    /// once it is destroyed (a new one can get the old address). Never read Surface.Context later instead: SkiaSharp then
    /// registers a stale object for the old address and hands it to the next context made there, releasing that one. It also
    /// looks the object up in its handle table on every read, too much for a validity check per cached control per frame.
    /// </summary>
    internal GRRecordingContext GpuContext { get; }

    /// <summary>The surface was made on a GPU context, which may be destroyed by now.</summary>
    internal bool IsOnGpu => GpuContext != null;

    private bool HasLiveGpuContext => GpuContextHandle != IntPtr.Zero;

    /// <summary>
    /// Image-only cache (no surface, no picture) — e.g. a plane rasterized OFF-thread into a worker-owned
    /// reusable surface whose snapshot is handed over; the object owns and disposes the image.
    /// </summary>
    public CachedObject(SkiaCacheType type, SKImage image, SKRect bounds, SKRect recordingArea)
    {
        Type = type;
        Image = image;
        Bounds = bounds;
        RecordingArea = recordingArea;
    }

    /// <summary>A unique id, made when first read: a new Guid per cache cost a system random call on every record.</summary>
    public Guid Id
    {
        get => _id == Guid.Empty ? _id = Guid.NewGuid() : _id;
        set => _id = value;
    }

    private Guid _id;
    private SKSurface surface;

    /// <summary>
    /// An existing surface was reused for creating this object
    /// </summary>
    public bool SurfaceIsRecycled { get; set; }

    /// <summary>
    /// A picture recorded to be drawn distorted (scaled, turned, skewed, projected): the images in it use smooth sampling.
    /// </summary>
    public bool PlaybackDistorted { get; set; }

    /// <summary>
    /// A picture that holds image blits, whose sampling was fixed when it was recorded.
    /// </summary>
    public bool HasImageBlits { get; set; }

    public SKPicture Picture { get; set; }

    /// <summary>
    /// The bitmap of an Image-type cache, exactly the cache's size. Use <see cref="HasImage"/> to only check for one.
    /// </summary>
    public SKImage Image
    {
        get
        {
            if (_image == null && _surfaceImage != null && !IsDisposed)
                _image = CopyOwnPixels();
            return _image;
        }
        set => _image = value;
    }

    /// <summary>
    /// The picture of a picture-backed cache (Operations, OperationsFull) drawn into an image, made on the first
    /// call and kept as long as this cache lives. Shader effects read it as their input texture, so on such a
    /// control they work on its own content, as on an Image cache. Null for image-backed caches.
    /// </summary>
    /// <param name="context">GPU context to make the image on, null for a CPU image</param>
    public SKImage GetPictureImage(GRContext context)
    {
        if (_pictureImage != null || Picture == null || IsDisposed)
            return _pictureImage;

        var width = (int)Math.Ceiling(Bounds.Width);
        var height = (int)Math.Ceiling(Bounds.Height);
        if (width <= 0 || height <= 0)
            return null;

        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = (context != null ? SKSurface.Create(context, false, info) : null) ?? SKSurface.Create(info);
        if (surface == null)
            return null;

        // drawn as Draw() would at a destination starting at 0,0: the image's origin is the control's top-left
        var drawAt = CalculateDrawingOffset(new SKRect(0, 0, Bounds.Width, Bounds.Height));
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.DrawPicture(Picture, drawAt.X, drawAt.Y);
        _pictureImage = surface.Snapshot();
        return _pictureImage;
    }

    private SKImage _pictureImage;

    public SKRect Bounds { get; set; }

    public SKRect RecordingArea { get; set; }

    public SkiaCacheType Type { get; protected set; }

    public void Dispose()
    {
        if (!IsDisposed)
        {
            IsDisposed = true;

            IsAlive = ObjectAliveType.Disposed;

            if (!PreserveSourceFromDispose)
            {
                Surface?.Dispose();
            }

            Picture?.Dispose();
            _image?.Dispose(); // todo crash was here
            _surfaceImage?.Dispose();
            _surfaceImage = null;
            _pictureImage?.Dispose();
            _pictureImage = null;
 
            Surface = null;
            Picture = null;
            _image = null;
        }
    }

    public bool IsDisposed { get; protected set; }

    public string Tag { get; set; }

    public bool PreserveSourceFromDispose { get; set; }

    public SKBitmap GetBitmap()
    {
        return SKBitmap.FromImage(Image);
    }

    public SKSurface Surface { get; set; }
   
    public List<VisualLayer> Children { get; set; }

    public ObjectAliveType IsAlive { get; set; }
}
