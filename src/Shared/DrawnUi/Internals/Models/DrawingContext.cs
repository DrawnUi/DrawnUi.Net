using System.Collections.Generic;
using System.Collections.Immutable;

namespace DrawnUi.Draw;

public struct DrawingContext
{

    public DrawingContext(SkiaDrawingContext ctx, SKRect destination, float scale, object arguments=null)
    {
        Context = ctx;
        Destination = destination;
        Scale = scale;
        Parameters = arguments;
    }

    public DrawingContext WithContext(SkiaDrawingContext ctx)
    {
        var copy = this;
        copy.Context = ctx;
        return copy;
    }

    public DrawingContext WithDestination(SKRect destination)
    {
        var copy = this;
        copy.Destination = destination;
        return copy;
    }

    public DrawingContext WithScale(float scale)
    {
        var copy = this;
        copy.Scale = scale;
        return copy;
    }

    public DrawingContext WithParameters(object arguments)
    {
        var copy = this;
        copy.Parameters = arguments;
        return copy;
    }

    /// <summary>
    /// The same context with <see cref="Alpha"/> multiplied by <paramref name="opacity"/>.
    /// </summary>
    public DrawingContext WithAlpha(float opacity)
    {
        var copy = this;
        copy._transparency = 1f - Alpha * Math.Clamp(opacity, 0f, 1f);
        return copy;
    }

    // stored as 1 - alpha, so a context made without it (default) draws at full opacity
    private float _transparency;

    /// <summary>
    /// Opacity folded into the draws instead of a layer (see <see cref="SkiaControl.FoldsOpacity"/>): a control that
    /// takes it multiplies it into its paints, an image cache into its blit. 1 everywhere else.
    /// </summary>
    public float Alpha => 1f - _transparency;

    /// <summary>
    /// Will add arguments to parameters, without removing those already existing if they have different keys. To replace all use `WithParameters`.
    /// </summary>
    /// <param name="values"></param>
    /// <returns></returns>
    public DrawingContext WithArguments(params KeyValuePair<string, object?>[]? values)
    {
        if (values == null)
        {
            return this;
        }

        IDictionary<string, object?> newParams;
        if (Parameters is IDictionary<string, object?> existingDict)
        {
            newParams = new Dictionary<string, object?>(existingDict);
        }
        else
        {
            newParams = new Dictionary<string, object?>();
        }

        foreach (var kvp in values)
        {
            newParams[kvp.Key] = kvp.Value;
        }

        return this.WithParameters(newParams);
    }

    public DrawingContext WithArgument(KeyValuePair<string, object?>? kvp)
    {
        if (kvp == null)
        {
            return this;
        }

        IDictionary<string, object?> newParams;
        if (Parameters is IDictionary<string, object?> existingDict)
        {
            newParams = new Dictionary<string, object?>(existingDict);
        }
        else
        {
            newParams = new Dictionary<string, object?>();
        }

        newParams[kvp.Value.Key] = kvp.Value.Value;

        return this.WithParameters(newParams);
    }

    /// <summary>
    /// Gets the argument associated with the specified key or returns null if not found.
    /// Example: `if (ctx.GetArgument(nameof(ContextArguments.Scale)) is float zoomedScale) {}`
    /// </summary>
    /// <param name="key"></param>
    /// <returns></returns>
    public object? GetArgument(string key)
    {
        if (Parameters is Dictionary<string, object?> dic)
        {
            return dic.GetValueOrDefault(key);
        }
        return null;
    }

    public DrawingContext CreateForRecordingImage(SKSurface surface, SKSize size)
    {
        var ctx = new SkiaDrawingContext()
        {
            IsVirtual = true,
            Width = size.Width,
            Height = size.Height,
            Superview = Context.Superview,
            Canvas = surface.Canvas,
            Surface = surface,
            FrameTimeNanos = Context.FrameTimeNanos,
            RecordedInFrame = (uint)(Context.Superview?.FrameNumber ?? 0),
        };
        // drawn 1:1 into the bitmap; an image cache takes a folded opacity at its blit
        var recording = this.WithContext(ctx);
        recording._transparency = 0;
        return recording;
    }

    public DrawingContext CreateForRecordingOperations(SKPictureRecorder recorder, SKRect cacheRecordingArea)
    {
        var ctx = new SkiaDrawingContext()
        {
            IsVirtual = true,
            Width = cacheRecordingArea.Width,
            Height = cacheRecordingArea.Height,
            Superview = Context.Superview,
            Canvas = recorder.BeginRecording(cacheRecordingArea),
            Surface = Context.Surface,
            FrameTimeNanos = Context.FrameTimeNanos,
            RecordedInFrame = (uint)(Context.Superview?.FrameNumber ?? 0),
        };
        return this.WithContext(ctx);
    }

    /// <summary>
    /// Platform rendering context
    /// </summary>
    public SkiaDrawingContext Context {get; set; }

    /// <summary>
    /// Scale pixels/points to use for output
    /// </summary>
    public float Scale { get; set; }

    /// <summary>
    /// Destination to use for output
    /// </summary>
    public SKRect Destination { get; set; }

    /// <summary>
    /// Optional parameters
    /// </summary>
    public object? Parameters { get; set; }
}
 

public class RenderDrawingContext : SkiaDrawingContext
{

}

public enum ContextArguments
{
    Paint,
    Scale,
    Rect,
    Viewport,
    Plane,
    PlaneViewport,
    ShapePaint,
    Offset,
    Measure,
    Custom
}

public class SkiaDrawingContext
{
    public SKCanvas Canvas { get; set; }
    public SKSurface Surface { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public long FrameTimeNanos { get; set; }
    public DrawnView? Superview { get; set; }
    
    /// <summary>
    /// Recording cache
    /// </summary>
    public bool IsVirtual { get; set; }

    /// <summary>
    /// Reusing surface from previous cache
    /// </summary>
    public bool IsRecycled { get; set; }

    /// <summary>
    /// Canvas frame in which recording into this context began, 0 when it draws the frame itself. A background recording
    /// runs on while new frames begin: all it draws belongs to this one frame. uint fits the padding of this object, which is made for every record.
    /// </summary>
    internal uint RecordedInFrame { get; set; }

    /// <summary>
    /// Recording a picture that will be drawn scaled, turned, skewed or projected (the recording control's own
    /// transforms or an ancestor's): images blitted into it are recorded with smooth sampling.
    /// </summary>
    public bool PlaybackDistorted { get; set; }

    /// <summary>
    /// An image cache (or a picture holding one) was blitted here. A picture recorded with it is recorded again
    /// when its playback changes between distorted and straight.
    /// </summary>
    public bool HasImageBlits { get; set; }

    public SkiaDrawingContext Clone()
    {
        return new SkiaDrawingContext()
        {
            Superview = Superview,
            Width = Width,
            Height = Height,
            Canvas = this.Canvas,
            Surface = this.Surface,
            FrameTimeNanos = this.FrameTimeNanos,
            PlaybackDistorted = this.PlaybackDistorted,
        };
    }

    public SkiaDrawingContext CreateForRecordingImage(SKSurface surface, SKSize size)
    {
        return new SkiaDrawingContext()
        {
            IsVirtual = true,
            Width = size.Width,
            Height = size.Height,
            Superview = Superview,
            Canvas = surface.Canvas,
            Surface = surface,
            FrameTimeNanos = this.FrameTimeNanos,
            RecordedInFrame = (uint)(Superview?.FrameNumber ?? 0),
        };
    }

    public SkiaDrawingContext CreateForRecordingOperations(SKPictureRecorder recorder, SKRect cacheRecordingArea)
    {
        return new SkiaDrawingContext()
        {
            IsVirtual = true,
            Width = cacheRecordingArea.Width,
            Height = cacheRecordingArea.Height,
            Superview = Superview,
            Canvas = recorder.BeginRecording(cacheRecordingArea),
            Surface = this.Surface,
            FrameTimeNanos = this.FrameTimeNanos,
            RecordedInFrame = (uint)(Superview?.FrameNumber ?? 0),
        };
    }

    public static float DeviceDensity
    {
        get
        {
            return (float)DeviceDisplay.Current.MainDisplayInfo.Density;
        }
    }

    public static IServiceProvider Services
        =>
#if WINDOWS10_0_19041_0_OR_GREATER && !WINUI
            MauiWinUIApplication.Current.Services;
#elif ANDROID
            MauiApplication.Current.Services;
#elif IOS || MACCATALYST
            MauiUIApplicationDelegate.Current.Services;
#else
            null;


#endif


}
