namespace DrawnUi.Draw;

public partial class SkiaControl
{
    private readonly LimitedQueue<Action> _offscreenCacheRenderingQueue = new(1);

    // Supersession token for offscreen rendering. The latest scheduled offscreen render always wins;
    // earlier in-flight renders (which cannot be aborted mid-call) observe cancellation/supersession and
    // abandon their result instead of publishing it. Also tripped on dispose so a render in flight while the
    // control is being torn down bails before touching freed surfaces/children.
    private CancellationTokenSource _offscreenRenderCts;
    private long _offscreenRenderGeneration;
    private long _offscreenPublishedGeneration; // newest bake shown as RenderObject
    private long _offscreenCancelledGeneration; // bakes up to this one never publish

    /// <summary>
    /// Set on a thread while it records an offscreen (double-buffered) bake: a GPU cache made or drawn there
    /// would use the canvas GRContext off the thread that owns it, so GPU-cached controls paint live instead.
    /// </summary>
    [ThreadStatic] private static bool _recordingOffscreenBake;

    /// <summary>Token of the currently scheduled offscreen render (see <see cref="RenewOffscreenRenderToken"/>).</summary>
    public CancellationToken OffscreenRenderToken => _offscreenRenderCts?.Token ?? CancellationToken.None;

    /// <summary>
    /// Cancels the previous offscreen render (if any) and returns a fresh token + generation stamp for the new one.
    /// Long-running offscreen actions should poll the returned token at safe checkpoints and MUST NOT publish their
    /// result once it is cancelled or <see cref="IsOffscreenRenderSuperseded"/> returns true.
    /// </summary>
    public CancellationToken RenewOffscreenRenderToken(out long generation)
    {
        var previous = _offscreenRenderCts;
        var fresh = new CancellationTokenSource();
        _offscreenRenderCts = fresh;
        generation = Interlocked.Increment(ref _offscreenRenderGeneration);
        if (previous != null)
        {
            try
            {
                previous.Cancel();
            }
            catch
            {
                /* nop */
            }

            previous.Dispose(); // reading token.IsCancellationRequested after dispose is safe
        }

        return fresh.Token;
    }

    /// <summary>
    /// True once a newer offscreen render was scheduled after the one identified by <paramref name="generation"/>,
    /// or <see cref="CancelOffscreenRendering"/> was called after it was scheduled.
    /// </summary>
    public bool IsOffscreenRenderSuperseded(long generation) =>
        Interlocked.Read(ref _offscreenRenderGeneration) != generation
        || generation <= Interlocked.Read(ref _offscreenCancelledGeneration);

    /// <summary>Cancels any scheduled/in-flight offscreen render for this control without scheduling a new one.</summary>
    public void CancelOffscreenRendering()
    {
        // bakes scheduled so far, in flight or queued, no longer publish; each still clears its busy mark
        Interlocked.Exchange(ref _offscreenCancelledGeneration, Interlocked.Read(ref _offscreenRenderGeneration));
        try
        {
            _offscreenRenderCts?.Cancel();
        }
        catch
        {
            /* nop */
        }
    }

    /// <summary>
    /// What an <see cref="SkiaCacheType.ImageComposite"/> cache redrew the last time it was recorded.
    /// </summary>
    /// <param name="Partial">True when only the changed children, and the ones they overlap, were redrawn over the
    /// previous image; false for a full redraw (first record, size change, cache invalidated, too much changed).</param>
    /// <param name="Redrawn">The direct children painted by that record.</param>
    public readonly record struct CompositeRecord(bool Partial, IReadOnlyList<SkiaControl> Redrawn)
    {
        /// <summary>
        /// The areas erased and redrawn, in the recording's pixels: a whole changed child, or for a change deeper
        /// inside (a card in an uncached stack) only that control's area. Empty for a full record.
        /// </summary>
        public IReadOnlyList<SKRect> Areas { get; init; } = Array.Empty<SKRect>();

        /// <summary>The controls whose change was redrawn by area (deeper than the direct children). Empty when none.</summary>
        public IReadOnlyList<SkiaControl> Changed { get; init; } = Array.Empty<SkiaControl>();
    }

    /// <summary>
    /// The last record of this control's <see cref="SkiaCacheType.ImageComposite"/> cache: full or partial, and which
    /// children it redrew. For diagnostics and demos; set on the rendering thread when the cache is recorded.
    /// </summary>
    public CompositeRecord LastCompositeRecord { get; protected set; } = new(false, Array.Empty<SkiaControl>());

    /// <summary>
    /// A partial record whose areas cover more than this share of the composite, or more than
    /// <see cref="MaxCompositionAreas"/> areas, redraws everything instead: one full redraw costs less than many clipped ones.
    /// </summary>
    public const float MaxCompositionShare = 0.5f;

    /// <summary>The most areas a partial composite record redraws one by one before it redraws everything instead.</summary>
    public const int MaxCompositionAreas = 16;

    private List<SKRect> _compositionAreas;
    private SKPath _compositionClip;
    private HashSet<SkiaControl> _compositionClipped;

    /// <summary>
    /// During a partial composite record that redraws children only in part (a change deep inside one, a sibling the
    /// change reaches), the union of the erased areas: children in <see cref="RenderCompositionChild"/> draw only inside it. Null otherwise.
    /// </summary>
    protected SKPath CompositionClip { get; private set; }

    /// <summary>
    /// Draws a child of a composite record: whole, or clipped to <see cref="CompositionClip"/> when the change that
    /// made it dirty was deeper inside it, so pixels outside the changed areas stay as they were. Layouts call it
    /// for the dirty children of a partial record.
    /// </summary>
    protected void RenderCompositionChild(SkiaControl child, DrawingContext context)
    {
        if (CompositionClip == null || _compositionClipped == null || !_compositionClipped.Contains(child))
        {
            child.Render(context);
            return;
        }

        var canvas = context.Context.Canvas;
        var saved = canvas.Save();
        canvas.ClipPath(CompositionClip, SKClipOperation.Intersect, false); //rectangles, no antialiasing
        child.Render(context);
        canvas.RestoreToCount(saved);
    }

    // Where this control last painted its content. When it is only moved after that (its cache, or the composite above,
    // drawn at another place), the controls inside keep the places of that paint in their DrawingRect.
    private SKPoint _contentPaintedAt;

    /// <summary>
    /// The areas of the changes that reached the direct child <paramref name="child"/> from deeper inside: true when
    /// every change can be redrawn by area. False when the child itself changed, or a control on the way moves its
    /// content (a transform) or depends on all of it (a visual effect, a backdrop): the child is redrawn whole then.
    /// </summary>
    bool TryAddDeepAreas(SkiaControl child, List<SKRect> areas, List<SkiaControl> changed)
    {
        if (_compositeWhole != null && _compositeWhole.Contains(child))
            return false;
        if (_compositeDeep == null || !_compositeDeep.TryGetValue(child, out var origins) || origins.Count == 0)
            return false;
        if (child.HasTransform || child.VisualEffects.Count > 0 || child is SkiaBackdrop)
            return false;

        foreach (var origin in origins)
        {
            if (origin.IsDisposed || origin.IsDisposing)
                return false;

            // the way up from the change to the child: nothing on it may move or blend the content
            var control = origin;
            float movedX = 0, movedY = 0;
            while (control != child)
            {
                // to be measured again (a parent independent label with another text): its new size is not known yet
                if (control.HasTransform || control.NeedMeasure)
                    return false;
                if (control != origin && (control.VisualEffects.Count > 0 || control is SkiaBackdrop))
                    return false;
                control = control.Parent as SkiaControl;
                if (control == null)
                    return false; // detached since

                movedX += control.DrawingRect.Left - control._contentPaintedAt.X;
                movedY += control.DrawingRect.Top - control._contentPaintedAt.Y;
            }

            // the pixels it can paint, shadows and effects included, moved along with what holds it since it was painted
            var area = origin.DirtyRegion;
            if (area.Width <= 0 || area.Height <= 0)
                return false; // never drawn yet
            area.Offset(movedX, movedY);
            areas.Add(area);
            changed.Add(origin);
        }

        return true;
    }

    /// <summary>
    /// Sets up a partial record of an <see cref="SkiaCacheType.ImageComposite"/> cache: decides which children are
    /// redrawn and erases their areas in the previous image, and sets IsRenderingWithComposition = true if it can be
    /// partial. A child that changed itself is redrawn whole (its old area erased), and the siblings it overlaps are
    /// drawn again there. A change that came from deeper inside a child (a card inside an uncached stack) erases only that
    /// control's area and redraws the child clipped to it.
    /// </summary>
    /// <param name="ctx"></param>
    /// <summary>
    /// A changed child's areas: where it is now and, when it moved since, where it was last drawn (moved by Left /
    /// Top, its old place still holds its pixels).
    /// </summary>
    static void AddChildAreas(List<SKRect> areas, SkiaControl child)
    {
        var now = child.GetTransformedDirtyBounds();
        areas.Add(now);
        if (child.TryGetDrawnDirtyBounds(out var drawn) && drawn != now && !drawn.IsEmpty)
            areas.Add(drawn);
    }

    static bool IntersectsAny(List<SKRect> areas, SKRect bounds)
    {
        foreach (var area in areas)
            if (area.IntersectsWith(bounds))
                return true;
        return false;
    }

    protected virtual void SetupRenderingWithComposition(DrawingContext ctx)
    {
        CompositionClip = null;

        if (IsCacheComposite)
        {
            DirtyChildrenInternal.Clear();
            _compositionClipped?.Clear();

            var previousCache = RenderObjectPrevious;

            if (previousCache != null && ctx.Context.IsRecycled) //not the first draw
            {
                IsRenderingWithComposition = true;

                //LogicalBounds: Bounds is inflated by effects margins, deltas must be margin-neutral
                var offset = new SKPoint(this.DrawingRect.Left - previousCache.LogicalBounds.Left,
                    DrawingRect.Top - previousCache.LogicalBounds.Top);

                //Super.Log($"[ImageComposite] {Tag} drawing cached at {offset}  {DrawingRect}");

                var areas = _compositionAreas ??= new();
                areas.Clear();
                var changed = new List<SkiaControl>();
                var deep = false;

                SKRect[] removedAreas = null;
                lock (DirtyChildrenTracker)
                {
                    if (_compositeRemovedAreas is { Count: > 0 })
                        removedAreas = _compositeRemovedAreas.ToArray();

                    var asSpans = CollectionsMarshal.AsSpan(DirtyChildrenTracker.GetList());
                    foreach (var item in asSpans)
                    {
                        DirtyChildrenInternal.Add(item);

                        var areasBefore = areas.Count;
                        var changedBefore = changed.Count;
                        if (TryAddDeepAreas(item, areas, changed))
                        {
                            deep = true;
                            (_compositionClipped ??= new()).Add(item);
                        }
                        else
                        {
                            areas.RemoveRange(areasBefore, areas.Count - areasBefore);
                            changed.RemoveRange(changedBefore, changed.Count - changedBefore);
                            AddChildAreas(areas, item);
                        }
                    }
                }

                var asSpan = RenderTree.AsSpans();
                if (removedAreas != null)
                {
                    // where removed children were drawn is erased too, wherever those objects are now
                    areas.AddRange(removedAreas);
                }
                if (deep)
                {
                    // a sibling over the erased areas is redrawn too, inside them only
                    foreach (var cell in asSpan)
                    {
                        if (DirtyChildrenInternal.Contains(cell.Control))
                            continue;
                        var bounds = cell.Control.GetTransformedDirtyBounds();
                        foreach (var area in areas)
                        {
                            if (area.IntersectsWith(bounds))
                            {
                                DirtyChildrenInternal.Add(cell.Control);
                                _compositionClipped.Add(cell.Control);
                                break;
                            }
                        }
                    }

                    float covered = 0;
                    foreach (var area in areas)
                        covered += area.Width * area.Height;

                    if (areas.Count > MaxCompositionAreas || covered > DrawingRect.Width * DrawingRect.Height * MaxCompositionShare)
                    {
                        // too much changed: one full redraw over a cleared image
                        previousCache.Surface.Canvas.Clear();
                        DirtyChildrenInternal.Clear();
                        _compositionClipped.Clear();
                        IsRenderingWithComposition = false;
                        LastCompositeRecord = new(false, Views.ToArray());
                        return;
                    }
                }
                else
                {
                    // Siblings that reach into an erased area are drawn again. One that is a bitmap only inside the
                    // erased areas: the rest of it stays, so nothing else is erased. Any other whole, its own area
                    // erased too (a backdrop in it reads what is around), which can reach further siblings.
                    bool found;
                    do
                    {
                        found = false;
                        foreach (var cell in asSpan)
                        {
                            var sibling = cell.Control;
                            if (DirtyChildrenInternal.Contains(sibling)
                                || !IntersectsAny(areas, sibling.GetTransformedDirtyBounds()))
                                continue;

                            DirtyChildrenInternal.Add(sibling);
                            if (sibling.IsCacheImage)
                            {
                                (_compositionClipped ??= new()).Add(sibling);
                            }
                            else
                            {
                                AddChildAreas(areas, sibling);
                                found = true;
                            }
                        }
                    } while (found);
                }

                var clipped = _compositionClipped is { Count: > 0 };
                if (clipped)
                {
                    _compositionClip ??= new();
                    _compositionClip.Reset();
                }

                var erased = new SKRect[areas.Count];
                for (var i = 0; i < areas.Count; i++)
                {
                    var clip = areas[i];
                    clip.Offset(offset);
                    //clip.Inflate(0.4f, 0.4f);

                    previousCache.Surface.Canvas.DrawRect(clip, PaintErase);
                    if (clipped)
                        _compositionClip.AddRect(clip);
                    erased[i] = clip;
                }

                if (clipped)
                    CompositionClip = _compositionClip;

                LastCompositeRecord = new(true, DirtyChildrenInternal.ToArray())
                {
                    Areas = erased,
                    Changed = changed.ToArray(),
                };
            }
            else
            {
                //Debug.WriteLine("[ImageComposite] was rebuild");
                IsRenderingWithComposition = false;
                LastCompositeRecord = new(false, Views.ToArray());
            }
        }
        else
        {
            IsRenderingWithComposition = false;
        }
    }

    public static readonly BindableProperty CacheSharingProperty = BindableProperty.Create(
        nameof(CacheSharing),
        typeof(CacheSharingType),
        typeof(SkiaControl),
        CacheSharingType.Default,
        propertyChanged: NeedDraw);

    /// <summary>
    /// When Shared, all instances of this control type on the same Canvas share one CachedObject
    /// instead of each allocating their own. Effective for the Operations, Image and GPU cache types.
    /// Individual control disposal does not release the shared cache;
    /// use Superview.SharedCache.Free&lt;T&gt;() or let the Canvas dispose it.
    /// </summary>
    public CacheSharingType CacheSharing
    {
        get => (CacheSharingType)GetValue(CacheSharingProperty);
        set => SetValue(CacheSharingProperty, value);
    }

    /// <summary>
    /// Cache sharing is supported for the Operations, Image and GPU cache types.
    /// </summary>
    private bool IsSharedCacheEligible => UsingCacheType is SkiaCacheType.Operations or SkiaCacheType.Image or SkiaCacheType.GPU;

    public static readonly BindableProperty AutoCacheProperty = BindableProperty.Create(nameof(AutoCache),
        typeof(bool),
        typeof(SkiaControl),
        false,
        propertyChanged: (b, o, n) => { if (b is SkiaControl c) c.OnAutoCacheChanged(); NeedDraw(b, o, n); });

    /// <summary>
    /// <see cref="AutoCache"/> was switched: a control that manages its own cache gives back the app's one when it goes off.
    /// </summary>
    protected virtual void OnAutoCacheChanged()
    {
    }

    /// <summary>
    /// Control will be responsible for controlling cache instead of using UseCache property.
    /// </summary>
    public bool AutoCache
    {
        get { return (bool)GetValue(AutoCacheProperty); }
        set { SetValue(AutoCacheProperty, value); }
    }

    public static readonly BindableProperty UseCacheProperty = BindableProperty.Create(nameof(UseCache),
        typeof(SkiaCacheType),
        typeof(SkiaControl),
        SkiaCacheType.None,
        propertyChanged: (b, o, n) => { if (b is SkiaControl c) c._useCache = (SkiaCacheType)n; NeedDraw(b, o, n); });

    // the property read on every draw keeps its value here too (a bindable read is a lookup)
    SkiaCacheType _useCache = SkiaCacheType.None;

    /// <summary>
    /// Never reuse the rendering result. Actually true for ScrollLooped SkiaLayout viewport container to redraw its content several times for creating a looped aspect.
    /// </summary>
    public SkiaCacheType UseCache
    {
        get { return _useCache; }
        set { SetValue(UseCacheProperty, value); }
    }

    public static readonly BindableProperty AllowCachingProperty = BindableProperty.Create(nameof(AllowCaching),
        typeof(bool),
        typeof(SkiaControl),
        true,
        propertyChanged: (b, o, n) => { if (b is SkiaControl c) c._allowCaching = (bool)n; NeedDraw(b, o, n); });

    bool _allowCaching = true;

    /// <summary>
    /// Might want to set this to False for certain cases.
    /// </summary>
    public bool AllowCaching
    {
        get { return _allowCaching; }
        set { SetValue(AllowCachingProperty, value); }
    }


    /// <summary>
    /// Used by the UseCacheDoubleBuffering process. 
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public CachedObject RenderObjectPrevious
    {
        get { return _renderObjectPrevious; }
        set
        {
            RenderObjectNeedsUpdate = false;
            if (_renderObjectPrevious != value)
            {
                var kill = _renderObjectPrevious;
                if (kill != null)
                {
                    if (kill.Surface != null)
                    {
                        if (value == null || value.Surface.Handle != _renderObjectPrevious.Surface.Handle)
                        {
                            //recycle surface
                            ReturnSurface(kill.Surface, kill.IsOnGpu);
                        }

                        kill.Surface = null;
                        //if (_renderObjectPrevious.Type == SkiaCacheType.ImageComposite)
                        //{
                        //    kill.Surface = null;
                        //    kill.Image = null;
                        //}
                    }

                    DisposeObject(kill);
                }

                _renderObjectPrevious = value;
            }
        }
    }

    /// <summary>
    /// The side of the surface an Image or GPU cache of <paramref name="pixels"/> is drawn into: rounded up to a step,
    /// so caches of nearby sizes (list rows of different heights) take the textures and pooled surfaces others left,
    /// instead of a new one each. The cache still draws only its own pixels.
    /// </summary>
    public static int CacheSurfaceSize(int pixels)
    {
        var step = pixels <= 256 ? 32 : pixels <= 1024 ? 64 : 128;
        return (pixels + step - 1) / step * step;
    }

    /// <summary>
    /// Largest texture side many phone GPUs accept. A cache bigger than this can cost a whole frame
    /// to draw on an accelerated canvas (measured: a 11392 px tall Image cache scrolled at 59 fps on a 90 Hz phone).
    /// </summary>
    public const int GpuTextureLimit = 8192;

    private bool _warnedTextureLimit;

    public SKSurface CreateSurface(int width, int height, bool isGpu)
    {
        SKSurface surface = null;
        if (Superview is DrawnView view)
        {
            if (!_warnedTextureLimit && view.IsUsingHardwareAcceleration
                && (width > GpuTextureLimit || height > GpuTextureLimit))
            {
                _warnedTextureLimit = true;
                Super.Log($"[Cache] {GetType().Name} {Tag} caches {width}x{height} px, past the {GpuTextureLimit} px GPU texture limit of many phones, which can cost a whole frame to draw. For tall scroll content use UseCache = Operations.");
            }

            surface = view.CreateSurface(width, height, isGpu);
        }

        if (surface == null) //fallback if gpu failed
        {
            //non-gpu
            var cacheSurfaceInfo = new SKImageInfo(width, height);
            surface = SKSurface.Create(cacheSurfaceInfo);
        }

        return surface;
    }

    public void ReturnSurface(SKSurface surface)
    {
        if (Superview is DrawnView view)
        {
            view.ReturnSurface(surface);
        }
        else
        {
            DisposeObject(surface);
        }
    }

    internal void ReturnSurface(SKSurface surface, bool isGpu)
    {
        if (Superview is DrawnView view)
        {
            view.ReturnSurface(surface, isGpu);
        }
        else
        {
            DisposeObject(surface);
        }
    }

    CachedObject _renderObjectPrevious;

    /// <summary>
    /// The cached representation of the control.
    /// Will be used on redraws without calling Paint etc, until the control is requested to be updated.
    /// This WILL NOT raise PropertyChanged !!! (avoiding MAUI concurrent access conflict)
    /// Use OnCacheCreated (CacheCreated event) and OnCacheDestroyed (CacheDestroyed event).
    /// </summary>
    //[EditorBrowsable(EditorBrowsableState.Never)]
    public CachedObject RenderObject
    {
        get
        {
            if (Superview != null && CacheSharing == CacheSharingType.Shared && IsSharedCacheEligible &&
                Superview != null)
                return Superview.SharedCache.Get(GetType());
            return _renderObject;
        }
        set
        {
            if (Superview != null && CacheSharing == CacheSharingType.Shared && IsSharedCacheEligible &&
                Superview != null)
            {
                lock (LockDraw)
                {
                    if (value != null)
                    {
                        RenderObjectNeedsUpdate = false;
                        Superview.SharedCache.Set(GetType(), value);
                        OnCacheCreated();
                    }
                    else
                    {
                        // Don't clear shared cache on individual control dispose/invalidate.
                        // Mark this instance as needing re-render so CheckCachedObjectValid fails.
                        RenderObjectNeedsUpdate = true;
                        OnCacheDestroyed();
                    }

                    Monitor.PulseAll(LockDraw);
                }

                return;
            }

            RenderObjectNeedsUpdate = false;
            if (_renderObject != value)
            {
                //lock both RenderObjectPrevious and RenderObject
                lock (LockDraw)
                {
                    if (_renderObject != null) //if we already have something in actual cache then
                    {
                        if (UsesCacheDoubleBuffering
                            //|| UsingCacheType == SkiaCacheType.Image //to just reuse same surface
                            || IsCacheComposite)
                        {
                            RenderObjectPrevious = _renderObject; //send it to back for special cases
                        }
                        else
                        {
                            if (_renderObject.Surface != null && Superview is DrawnView view)
                            {
                                view.ReturnSurface(_renderObject.Surface, _renderObject.IsOnGpu);
                                _renderObject.Surface = null;
                            }

                            DisposeObject(_renderObject);
                        }
                    }

                    _renderObject = value;

                    if (value != null)
                    {
                        PixelsForeign = false; // fresh cache = pixels belong to the current BindingContext
                        OnCacheCreated();
                    }
                    else
                        OnCacheDestroyed();

                    Monitor.PulseAll(LockDraw);
                }
            }
        }
    }

    CachedObject _renderObject;

    protected virtual void OnCacheCreated()
    {
        CreatedCache?.Invoke(this, RenderObject);
    }

    protected virtual void OnCacheDestroyed()
    {
    }

    /// <summary>
    /// Indended to prohibit background rendering, useful for streaming controls like camera, gif etc. SkiaBackdrop has it set to True as well.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public virtual bool CanUseCacheDoubleBuffering
    {
        get
        {
#if WEB || BROWSER
            return false;
#else
            return true;
#endif
        }
    }

    /// <summary>
    /// Read-only computed flag for internal use.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool UsesCacheDoubleBuffering
    {
        get
        {
            return CanUseCacheDoubleBuffering
                   && Super.Multithreaded
                   || UsingCacheType == SkiaCacheType.ImageDoubleBuffered;
        }
    }

    public event EventHandler<CachedObject> CreatedCache;

    /// <summary>
    /// Diagnostics: GPU caches made by playing a picture the preparation worker recorded ahead.
    /// </summary>
    public static long CountGpuCachesFromPreparedPicture;

    public void DestroyRenderingObject()
    {
        RenderObject = null;
        RenderObjectPreviousNeedsUpdate = true;
    }

    /// <summary>
    /// Technical optional method for some custom logic. Actually used by SkiaMap only.
    /// </summary>
    /// <param name="ctx"></param>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <param name="cache"></param>
    public void DrawRenderObject(DrawingContext ctx, float x, float y, CachedObject cache = null)
    {
        cache ??= RenderObject;
        if (cache == null)
            return;
        var destinationRect = new SKRect(x, y, x + cache.LogicalBounds.Width, y + cache.LogicalBounds.Height);
        var context = AddPaintArguments(ctx).WithDestination(destinationRect);
        DrawRenderObjectInternal(context, cache);
    }

    public bool IsRenderObjectValid(SKSize size, CachedObject cache = null)
    {
        cache ??= RenderObject;

        if (cache == null || !CompareSize(cache.LogicalBounds.Size, size, 1))
            return false;

        return true;
    }

    /// <summary>
    /// Technical optional method for some custom logic. Will create as SKImage or SKPicture (asOperations=true).
    /// WIll not affect current RenderObject property.
    /// </summary>
    /// <param name="ctx"></param>
    /// <param name="area"></param>
    /// <param name="asOperations"></param>
    /// <returns></returns>
    public CachedObject CreateRenderedObject(DrawingContext ctx, SKRect area, bool asOperations)
    {
        var usingCacheType = asOperations ? SkiaCacheType.Operations : SkiaCacheType.Image;

        var renderObject = CreateRenderingObject(ctx, area, null, usingCacheType,
            (context) => { PaintWithEffects(context.WithDestination(area)); });

        return renderObject;
    }

    public void RasterizeToCache(DrawingContext ctx)
    {
        SkiaControl control = this;

        var destination = new SKRect(0, 0, float.PositiveInfinity, float.PositiveInfinity);

        var measuredSize = control.Measure(destination.Width, destination.Height, ctx.Scale);
        var size = measuredSize.Pixels;

        control.Arrange(
            new SKRect(0, 0, size.Width, size.Height),
            size.Width, size.Height, ctx.Scale);

        control.RenderObject = control.CreateRenderedObject(ctx, control.DrawingRect, false);
    }

    protected virtual bool CheckCachedObjectValid(CachedObject cache, SKRect recordingArea, SkiaDrawingContext context)
    {
        // In shared mode the per-instance RenderObjectNeedsUpdate flag is irrelevant — the shared
        // cache's existence and size are the only validity signals. Individual controls should call
        // Superview.SharedCache.Free<T>() to evict the shared entry and force a full re-render.
        bool isSharedMode = CacheSharing == CacheSharingType.Shared && IsSharedCacheEligible;

        if (cache != null && (!RenderObjectNeedsUpdate || isSharedMode))
        {
            if (cache.Surface != null && cache.Surface.Handle == 0)
            {
                return false; //maybe disposed by GC
            }

            if (!CompareSize(cache.RecordingArea.Size, recordingArea.Size, 1))
            {
                CacheValidity = CacheValidityType.SizeMismatch;
                return false;
            }

            // An image cache is recorded on a surface as big as the area plus the effects margin of the subtree
            // (shadows, a child's glow). When that margin changed (a button's glow on hover) the old surface has another
            // size and origin: reusing it drew the content offset by the margin's change, and an ImageComposite kept
            // that offset image (a whole list shown shifted for a second after hover-off).
            if (cache.Picture == null)
            {
                var area = GetCacheArea(recordingArea);
                if (!CompareSize(cache.Bounds.Size, area.Size, 1)
                    || Math.Abs((cache.RecordingArea.Left - cache.Bounds.Left) - (recordingArea.Left - area.Left)) > 0.5f
                    || Math.Abs((cache.RecordingArea.Top - cache.Bounds.Top) - (recordingArea.Top - area.Top)) > 0.5f)
                {
                    CacheValidity = CacheValidityType.EffectsMarginMismatch;
                    return false;
                }
            }

            // a picture replays the images blitted into it with the sampling chosen when it was recorded: smooth only
            // if it was going to be drawn distorted. Recorded again when that changed (a card with a cached child starts
            // to turn), else the turned child stayed pixel-sampled and jagged.
            // a picture holds the opacity folded into it (FoldsOpacity): recorded again when that changed (a fade)
            if (cache.Picture != null && Math.Abs(cache.RecordedAlpha - DrawingAlpha) > 0.001f)
            {
                CacheValidity = CacheValidityType.OpacityMismatch;
                return false;
            }

            if (cache.Picture != null && cache.HasImageBlits && cache.PlaybackDistorted != WillDrawDistorted(context))
            {
                CacheValidity = CacheValidityType.SamplingMismatch;
                return false;
            }

            //check hardware context maybe changed
            if (IsCacheGPU && cache.Surface != null &&
                cache.IsOnGpu &&
                context.Superview != null)
            {
                //hardware context might change if we returned from background or the WebGL context was restored..
                var gpu = context.Superview.GetGRContext();
                if (gpu == null || gpu.Handle != cache.GpuContextHandle)
                {
                    CacheValidity = CacheValidityType.GraphicContextMismatch;
                    return false;
                }
            }

            if (isSharedMode)
                RenderObjectNeedsUpdate = false; // sync per-instance flag when accepting shared cache

            CacheValidity = CacheValidityType.Valid;
            return true;
        }

        CacheValidity = CacheValidityType.Missing;
        return false;
    }

    /// <summary>
    /// A GPU-cached control drawn inside an offscreen bake: its GPU cache would use the canvas GRContext off the
    /// thread that owns it, so it paints live there.
    /// </summary>
    protected bool PaintsLiveInOffscreenBake => _recordingOffscreenBake && IsCacheGPU;

    public bool IsCacheGPU
    {
        get { return UsingCacheType is SkiaCacheType.GPU or SkiaCacheType.ImageCompositeGPU; }
    }

    public virtual SkiaCacheType UsingCacheType
    {
        get
        {
            if (!AllowCaching || !Super.CacheEnabled)
            {
                return SkiaCacheType.None;
            }

            // read once: a bindable read takes a lock and a lookup, and this runs many times per control and frame
            var useCache = UseCache;

            if (CanUseCacheDoubleBuffering && Super.Multithreaded)
            {
                //if (Parent is SkiaControl)
                {
                    if (useCache == SkiaCacheType.None)
                        return SkiaCacheType.OperationsFull;
                }

                if (useCache == SkiaCacheType.ImageDoubleBuffered || useCache == SkiaCacheType.GPU)
                    return SkiaCacheType.Image;

                if (useCache == SkiaCacheType.ImageComposite || useCache == SkiaCacheType.ImageCompositeGPU)
                    return SkiaCacheType.Operations;
            }
            // FIX: removed ImageDoubleBuffered->Image downgrade in the non-multithreaded else branch.
            // It defeated async double-buffering (Super.Multithreaded is false by default) -> recycled cells
            // rebaked synchronously on the render thread = scroll lag. (regression from "improvements for cells")
            //else
            //if (useCache == SkiaCacheType.ImageDoubleBuffered)
            //    return SkiaCacheType.Image;

            if (useCache == SkiaCacheType.ImageDoubleBuffered && !CanUseCacheDoubleBuffering)
                return SkiaCacheType.Image;

            if (useCache == SkiaCacheType.Auto)
                return SkiaCacheType.Image;

            if (useCache == SkiaCacheType.GPU && !Super.GpuCacheEnabled)
                return SkiaCacheType.Image;

            if (useCache == SkiaCacheType.ImageCompositeGPU && !Super.GpuCacheEnabled)
                return SkiaCacheType.ImageComposite;

            //if (EffectPostRenderer != null 
            //    && (useCache == SkiaCacheType.None || useCache == SkiaCacheType.Operations))
            //    return SkiaCacheType.Image;

            if (useCache == SkiaCacheType.None && CanUseCacheDoubleBuffering && Super.Multithreaded &&
                Parent is SkiaControl)
                return SkiaCacheType.Operations;

            return useCache;
        }
    }

    public bool IsCacheComposite
    {
        get
        {
            return UsingCacheType is SkiaCacheType.ImageComposite or SkiaCacheType.ImageCompositeGPU;
        }
    }

    // Picture recorders kept per thread for the Operations caches: a new recorder costs SkiaSharp a set of tracking
    // objects every time, a kept one records again with the ones it has. A stack, since a recording can hold nested ones.
    [ThreadStatic] private static Stack<SKPictureRecorder> _recorders;

    private static SKPictureRecorder RentRecorder()
    {
        return (_recorders ??= new()).TryPop(out var recorder) ? recorder : new SKPictureRecorder();
    }

    private static void ReturnRecorder(SKPictureRecorder recorder, bool finished)
    {
        if (finished && _recorders.Count < 8)
            _recorders.Push(recorder);
        else
            recorder.Dispose(); // left in the middle of a recording, or enough kept
    }

    public virtual CachedObject CreateRenderingObject(
        DrawingContext context,
        SKRect recordingArea,
        CachedObject reuseSurfaceFrom,
        SkiaCacheType usingCacheType,
        Action<DrawingContext> action)
    {
        if (recordingArea.Height == 0 || recordingArea.Width == 0 || IsDisposed || IsDisposing)
        {
            return null;
        }

        CachedObject renderObject = null;

        try
        {
            var recordArea = GetCacheArea(recordingArea);

            //if (UsingCacheType == SkiaCacheType.OperationsFull)
            //{
            //    recordArea = destination;
            //}

            NeedUpdate =
                false; //if some child changes this while rendering to cache we will erase resulting RenderObject

            //GRContext grContext = null;

            if (usingCacheType == SkiaCacheType.Operations || usingCacheType == SkiaCacheType.OperationsFull)
            {
                var cacheRecordingArea = GetCacheRecordingArea(recordingArea);

                var cullRect = cacheRecordingArea;
                var expand = GetRenderingExpandPixels();
                if (expand.Left != 0 || expand.Top != 0 || expand.Right != 0 || expand.Bottom != 0)
                {
                    //BeginRecording's cull rect becomes the recording canvas's initial clip,
                    //so shadows/glow drawn beyond cacheRecordingArea would get cut here.
                    //Expand only the cull rect fed to the recorder - RecordingArea stored on
                    //CachedObject must stay unexpanded, it drives CalculateDrawingOffset's
                    //reposition delta and expanding it would shift content by the expand amount.
                    cullRect = new SKRect(
                        cacheRecordingArea.Left - (float)Math.Round(expand.Left),
                        cacheRecordingArea.Top - (float)Math.Round(expand.Top),
                        cacheRecordingArea.Right + (float)Math.Round(expand.Right),
                        cacheRecordingArea.Bottom + (float)Math.Round(expand.Bottom));
                }

                var recorder = RentRecorder();
                var recorded = false;
                try
                {
                    var recordingContext = context.CreateForRecordingOperations(recorder, cullRect);
                    var playbackDistorted = WillDrawDistorted(context.Context);
                    recordingContext.Context.PlaybackDistorted = playbackDistorted;

                    action(recordingContext);

                    SKPicture skPicture = recorder.EndRecording();
                    recorded = true;
                    renderObject = new(UsingCacheType, skPicture, context.Destination, cacheRecordingArea)
                    {
                        DataContext = this.ContextIndex,
                        PlaybackDistorted = playbackDistorted,
                        HasImageBlits = recordingContext.Context.HasImageBlits,
                        RecordedAlpha = recordingContext.Alpha
                    };
                }
                finally
                {
                    ReturnRecorder(recorder, recorded);
                }
            }
            else if (usingCacheType != SkiaCacheType.None)
            {
                var width = (int)recordArea.Width;
                var height = (int)recordArea.Height;

                bool needCreateSurface = !CheckCachedObjectValid(reuseSurfaceFrom, recordingArea, context.Context) ||
                                         usingCacheType == SkiaCacheType.GPU; //never reuse GPU surfaces

                SKSurface surface = null;

                if (!needCreateSurface)
                {
                    //reusing existing surface
                    surface = reuseSurfaceFrom.Surface;
                    if (surface == null || surface.Handle == 0)
                    {
                        Super.Log("CreateRenderingObject failed to reuse surface!");
                        return null; //would be totally unexpected
                    }

                    reuseSurfaceFrom.PreserveSourceFromDispose = true; //we will dispose that source in this new object

                    // a composite's old snapshot goes first: a surface drawn on while a snapshot of it lives copies its
                    // pixels (a raster one keeps both copies until it is disposed); the surface keeps its pixels for the
                    // composite. Other reused surfaces may still be on screen through that snapshot (double buffering).
                    if (IsCacheComposite)
                    {
                        reuseSurfaceFrom.Image?.Dispose();
                        reuseSurfaceFrom.Image = null;
                    }

                    if (!IsCacheComposite)
                        surface.Canvas.Clear();
                }
                else
                {
                    surface = IsCacheComposite
                        ? CreateSurface(width, height, IsCacheGPU)
                        : CreateSurface(CacheSurfaceSize(width), CacheSurfaceSize(height), IsCacheGPU);

                    // a new size needs the layout again; a new effects margin alone does not
                    if (IsCacheComposite && RenderObjectPrevious != null && CacheValidity != CacheValidityType.EffectsMarginMismatch)
                    {
                        InvalidateMeasure();
                    }
                }

                if (surface == null)
                {
                    return null; //would be totally unexpected
                }

                var recordingContext = context.CreateForRecordingImage(surface, recordArea.Size);

                recordingContext.Context.IsRecycled = !needCreateSurface;

                // Translate the canvas to start drawing at (0,0)

                recordingContext.Context.Canvas.Translate(-recordArea.Left, -recordArea.Top);

                //create empty NODE just for children to attach to
                if (Super.UseFrozenVisualLayers)
                {
                    VisualLayer = VisualLayer.CreateEmpty();
                }

                // Perform the drawing action, or play the drawing the preparation worker recorded ahead for a GPU cache
                var preparedPicture = usingCacheType == SkiaCacheType.GPU && _preparedGpuPicture != null
                    ? TakePreparedGpuPicture(recordingArea)
                    : null;
                if (preparedPicture != null)
                {
                    var canvas = recordingContext.Context.Canvas;
                    canvas.Save();
                    canvas.Translate(recordingArea.Left - preparedPicture.RecordingArea.Left,
                        recordingArea.Top - preparedPicture.RecordingArea.Top);
                    canvas.DrawPicture(preparedPicture.Picture);
                    canvas.Restore();
                    preparedPicture.Dispose();
                    Interlocked.Increment(ref CountGpuCachesFromPreparedPicture);
                }
                else
                {
                    action(recordingContext);
                }

                //surface.Canvas.Flush();

                recordingContext.Context.Canvas.Translate(recordArea.Left, recordArea.Top);
                // a GPU cache is drawn on the same GPU context later in the frame, which flushes once at its end (Skia
                // flushes by itself whenever GPU pixels are read back): a flush per recorded cache made every new
                // GPU-cached row a separate submit, costly on mobile GPUs
                if (surface.Context == null)
                    recordingContext.Context.Canvas.Flush();

                renderObject = new(usingCacheType, surface, recordArea, recordingArea, new SKSizeI(width, height))
                {
                    SurfaceIsRecycled = recordingContext.Context.IsRecycled, DataContext = this.ContextIndex
                };

                // An unchanged surface gives the same snapshot again, and SkiaSharp hands out the same SKImage for it:
                // the new cache owns it now, or disposing the cache it came from would dispose the image drawn from here
                // (an ImageComposite with nothing redrawn since, e.g. while a shader effect drew it, went blank).
                if (reuseSurfaceFrom != null)
                {
                    reuseSurfaceFrom.ForgetSnapshotOf(renderObject);
                }

                if (Super.UseFrozenVisualLayers && VisualLayer != null)
                {
                    var childrenNodes = this.VisualLayer.Children;
                    renderObject.Children = childrenNodes;
                }
            }


            //else we landed here with no cache type at all..
        }
        catch (Exception e)
        {
            Super.Log(e);
        }

        return renderObject;
    }

    public Action<DrawingContext, CachedObject> DelegateDrawCache { get; set; }

    public virtual void DrawRenderObjectInternal(
        DrawingContext ctx,
        CachedObject cache)
    {
        var destination = ctx.Destination;
        // New absolute offsets
        destination.Offset((float)(Left * ctx.Scale), (float)(Top * ctx.Scale));

        if (DelegateDrawCache != null)
        {
            DelegateDrawCache(ctx.WithDestination(destination), cache);
        }
        else
        {
            DrawRenderObject(ctx.WithDestination(destination), cache);
        }

        if (Super.UseFrozenVisualLayers && VisualLayer != null && cache.Children != null)
        {
            this.VisualLayer.AttachFromCache(cache);
        }
    }

    public bool IsCacheImage
    {
        get
        {
            var cache = UsingCacheType;
            return cache == SkiaCacheType.Image
                   || cache == SkiaCacheType.GPU
                   || cache == SkiaCacheType.ImageComposite
                   || cache == SkiaCacheType.ImageCompositeGPU
                   || cache == SkiaCacheType.ImageDoubleBuffered;
        }
    }

    public bool IsCacheOperations
    {
        get
        {
            var cache = UsingCacheType;
            return cache == SkiaCacheType.Operations
                   || cache == SkiaCacheType.OperationsFull;
        }
    }

    // Generation of the latest offscreen bake scheduled for THIS control while it is pending or painting, 0 when
    // none (double-buffered path). Only that bake clears it: an older bake finishing while a newer one is queued
    // leaves the control busy (it used to clear a plain flag, so the sync resize-rebuild below could paint the
    // control on the render thread while the newer bake painted it on a worker).
    private long _offscreenBakeBusyGeneration;

    internal bool OffscreenBakeBusy => Interlocked.Read(ref _offscreenBakeBusyGeneration) != 0;

    /// <summary>Marks a new offscreen bake as scheduled and returns its generation.</summary>
    long BeginOffscreenBake()
    {
        var generation = Interlocked.Increment(ref _offscreenRenderGeneration);
        Interlocked.Exchange(ref _offscreenBakeBusyGeneration, generation);
        return generation;
    }

    /// <summary>The bake of <paramref name="generation"/> ended: the control is idle unless a newer one is scheduled.</summary>
    void EndOffscreenBake(long generation)
        => Interlocked.CompareExchange(ref _offscreenBakeBusyGeneration, 0, generation);

    /// <summary>
    /// Records an offscreen bake of this control (on a worker, or inline in the browser). GPU-cached controls painted
    /// inside it paint live (<see cref="_recordingOffscreenBake"/>). It paints at <paramref name="paintDestination"/>,
    /// the control's rect when the bake was scheduled, as the in-frame path does: an OperationsFull record area is the
    /// canvas clip, and painting there filled the whole clip.
    /// </summary>
    // the frame context the bake running on this thread was queued with, and whether that frame draws distorted (read
    // on the drawing thread at queue time: see WillDrawDistorted)
    [ThreadStatic] private static SkiaDrawingContext _offscreenBakeFrameContext;
    [ThreadStatic] private static bool _offscreenBakeDistorted;

    CachedObject RecordOffscreenBake(DrawingContext clone, SKRect recordArea, SKRect paintDestination, bool distorted,
        SkiaCacheType? cacheType = null)
    {
        var was = _recordingOffscreenBake;
        var wasFrameContext = _offscreenBakeFrameContext;
        var wasDistorted = _offscreenBakeDistorted;
        _offscreenBakeFrameContext = clone.Context;
        _offscreenBakeDistorted = distorted;
        _recordingOffscreenBake = true;
        var canvas = Superview;
        canvas?.OffscreenBakeStarted();
        try
        {
            return CreateRenderingObject(clone, recordArea, RenderObjectPreparing, cacheType ?? UsingCacheType,
                (ctx) => { PaintWithEffects(ctx.WithDestination(paintDestination)); });
        }
        finally
        {
            canvas?.OffscreenBakeEnded();
            _recordingOffscreenBake = was;
            _offscreenBakeFrameContext = wasFrameContext;
            _offscreenBakeDistorted = wasDistorted;
        }
    }

    /// <summary>
    /// Double-buffered cache is NOT current: a rebake is flagged or an offscreen bake is in flight, so
    /// RenderObject (if any) holds the PREVIOUS visual state. Plane recorders (SkiaCachedStack) must not
    /// freeze such pixels into a band plane — the plane would serve the outdated cell state for its whole
    /// life (streaming-text cell: older/shorter text than already presented).
    /// </summary>
    public bool DoubleBufferedCacheIsStale
        => UsesCacheDoubleBuffering && (_needUpdateFrontCache || OffscreenBakeBusy);

    /// <summary>
    /// The control RESIZED while holding a cache: the cached pixels are valid but at a stale size, and the
    /// double-buffered path would otherwise draw a blank placeholder until the async rebake lands (a visible
    /// blink). Re-record synchronously at the new size instead — one render-thread paint, happening only on
    /// an actual resize of an already-cached control, never per-frame and never for cold (never-cached)
    /// controls, so scrolling smoothness is unaffected. Skipped while a background bake is painting us.
    /// </summary>
    bool TrySyncRebuildStaleSize(DrawingContext context, SKRect recordArea)
    {
        if (OffscreenBakeBusy)
            return false; // background bake owns painting this control right now — do not race it

        CreateRenderingObjectAndPaint(context, recordArea,
            _paintAtDrawingRect ??= ctx => PaintWithEffects(ctx.WithDestination(DrawingRect)));

        return RenderObject != null;
    }

    protected virtual bool UseRenderingObject(DrawingContext context, SKRect recordArea)
    {
        lock (LockDraw) //prevent conflicts with erasing cache after we decided to use it
        {
            var cache = RenderObject;
            var cacheOffscreen = RenderObjectPrevious;
            var needBuild = false;


            if (IsCacheComposite)
            {
                if (RenderObjectPreviousNeedsUpdate)
                {
                    IsRenderingWithComposition = false;

                    cacheOffscreen = null;
                    cache = null;
                    RenderObject = null;
                    RenderObjectPrevious = null;

                    RenderObjectPreviousNeedsUpdate = false;
                }
            }
            else
            {
                if (RenderObjectPrevious != null && RenderObjectPreviousNeedsUpdate)
                {
                    // 1.7.8.2 kept OffscreenRenderObject (the previous cache) DRAWABLE and blitted it while the
                    // new one baked async — cells never blanked, so no placeholder/sync-rebuild stall during
                    // scroll. Do NOT dispose/null it here; just flag a rebuild. The completed async bake swaps it.
                    RenderObjectPreviousNeedsUpdate = false;
                    needBuild = true;
                }
            }

            // GENUINE IN-PLACE RESIZE of a double-buffered cell (streaming text grew a line, image finished
            // loading — SAME BindingContext, so PixelsForeign is false): the 1.7.8.2 fast path below blits the
            // OLD-size cache and only rebakes async N frames later, drawing old-size pixels in the new-size slot
            // until the bake lands — then it snaps. That is the streaming "history jumps a line" flicker (and an
            // image-load grow blink). Rebuild SYNC at the new size THIS frame so pixels and layout agree
            // immediately — exactly what the (previously orphaned) TrySyncRebuildStaleSize was written for, and
            // what plain SkiaCacheType.Image already does via CheckCachedObjectValid's SizeMismatch path.
            // GATED to genuine resizes: a RECYCLE rebind marks PixelsForeign=true and keeps the async path — a
            // sync rebuild there is the ~150ms fling stall the fast path exists to avoid.
            if (cache != null && UsesCacheDoubleBuffering && !PixelsForeign && !OffscreenBakeBusy
                && !CompareSize(cache.RecordingArea.Size, recordArea.Size, 1)
                && TrySyncRebuildStaleSize(AddPaintArguments(context), recordArea))
            {
                return true; // fresh new-size cache built AND painted (CreateRenderingObjectAndPaint draws it)
            }

            // A recycled cell rebound to another item (PixelsForeign): both its caches still hold the previous
            // item's picture, never shown at the new slot. The placeholder shows until its own bake lands (that
            // clears PixelsForeign), and a bake is queued if none runs. A cell that asked to keep its pixels
            // across a rebind (SkiaDynamicDrawnCell.DestroyCacheOnContextChange = false, a chat) keeps them.
            if (PixelsForeign && UsesCacheDoubleBuffering && !KeepsPixelsAcrossRebind)
            {
                cache = null;
                cacheOffscreen = null;
                if (!OffscreenBakeBusy)
                    needBuild = true;
            }

            if (cache != null)
            {
                //CacheValidity will be set by CheckCachedObjectValid
                if (!UsesCacheDoubleBuffering && !CheckCachedObjectValid(cache, recordArea, context.Context))
                {
                    return false;
                }

                //draw existing front cache
                lock (LockDraw)
                {
                    // Blit the existing cache unconditionally (1.7.8.2 fast path). A size change just
                    // schedules an async rebake below (NeedUpdateFrontCache) — never a sync render-thread
                    // re-record, which stalls the frame ~150ms per cell on slow hardware during scroll.
                    // (A genuine in-place resize was already handled sync just above.)
                    DrawRenderObjectInternal(context, cache);

                    Monitor.PulseAll(LockDraw);
                }

                if (!UsesCacheDoubleBuffering || !NeedUpdateFrontCache)
                {
                    return true;
                }
            }
            else
            {
                CacheValidity = CacheValidityType.Missing;
            }

            if (UsesCacheDoubleBuffering)
            {
                lock (LockDraw)
                {
                    if (cache == null && cacheOffscreen != null)
                    {
                        // Blit the previous cache unconditionally (1.7.8.2 fast path); async rebake below
                        // adopts the new size — never a sync render-thread re-record during scroll.
                        DrawRenderObjectInternal(context, cacheOffscreen);
                    }
                    else if (cache == null)
                    {
                        // Nothing to show yet: the placeholder, every frame until the first bitmap lands (it used
                        // to show for one frame, then left a hole). A drawn cache never gets one painted over it
                        // (after a BindingContext change it did, for one frame). At the control's rect: an
                        // OperationsFull destination is the canvas clip.
                        DrawPlaceholderAsControl(context.WithDestination(DrawingRect));

                        // INVARIANT: painting a placeholder with NO cache and NO bake in flight
                        // means the rebuild signal was LOST (e.g. a recycle cancelled the offscreen
                        // bake after NeedUpdate was already consumed — cell frozen as a silhouette
                        // forever at idle, nothing left to trigger a redraw). Re-arm the build here:
                        // a placeholder frame must always have a bake scheduled behind it. Once per
                        // content (ExistingCacheWasRendered): a bake that comes back empty must not
                        // be retried every frame.
                        if (!ExistingCacheWasRendered && !OffscreenBakeBusy)
                            needBuild = true;
                    }

                    Monitor.PulseAll(LockDraw);
                }

                if (NeedUpdateFrontCache)
                {
                    needBuild = true;
                }

                NeedUpdateFrontCache = false;

                if (needBuild)
                {
                    QueueOffscreenBake(AddPaintArguments(context), recordArea, DrawingRect);
                }

                return !NeedUpdateFrontCache;
            }

            return false;
        }
    }

    /// <summary>
    /// Queues a background bake of this control's double-buffered cache. A method of its own so the closure is
    /// allocated only when a bake is queued, not on every <see cref="UseRenderingObject"/> call.
    /// </summary>
    void QueueOffscreenBake(DrawingContext clone, SKRect recordArea, SKRect paintDestination)
    {
        // Each bake is stamped. A rapidly self-invalidating cell (a streaming AI bubble growing
        // word by word) queues several bakes as the text grows; without ordering, an OLDER bake
        // completing AFTER a newer one overwrites RenderObject with STALE content — the cell's text
        // visibly REVERTS (2 lines -> 1 line -> 2 again). Only a bake newer than the one shown
        // publishes. Direct increment (no CancellationTokenSource alloc) keeps the 180ms streaming
        // path cheap.
        long bakeGeneration = BeginOffscreenBake();
        var distorted = WillDrawDistorted(clone.Context); // drawing thread: the frame canvas is ours here
        PushToOffscreenRendering(() =>
        {
            try
            {
                //will be executed on background thread in parallel
                var prepared = RecordOffscreenBake(clone, recordArea, paintDestination, distorted);
                PublishOffscreenBake(prepared, bakeGeneration);
            }
            finally
            {
                EndOffscreenBake(bakeGeneration);
            }

            // UNCONDITIONAL wakeup: gating this on Parent.UpdateLocks lost the present
            // when the bake completed DURING the very frame that queued it (parent holds
            // LockUpdate while painting) — cache READY but no frame ever requested: static
            // content stayed a placeholder until user interaction (Sandbox car image).
            // A locked parent defers via _neededUpdate and LockUpdate(false) replays it.
            Repaint();
        });
    }

    /// <summary>
    /// Swaps a finished offscreen bake in as <see cref="RenderObject"/> when it is newer than the one shown: a control
    /// that keeps changing still shows every bake that finishes (only the newest scheduled one used to publish, so a
    /// control whose bakes took longer than a frame showed none while it kept changing). A bake older than the one
    /// shown, or cancelled (<see cref="CancelOffscreenRendering"/>, a recycled cell rebound to another item), is never
    /// drawn: its surface goes back to the pool and the object is disposed now instead of waiting for the GC.
    /// </summary>
    void PublishOffscreenBake(CachedObject prepared, long generation)
    {
        if (generation > Interlocked.Read(ref _offscreenPublishedGeneration)
            && generation > Interlocked.Read(ref _offscreenCancelledGeneration))
        {
            Interlocked.Exchange(ref _offscreenPublishedGeneration, generation);
            RenderObjectPreparing = prepared;
            if (prepared != null)
            {
                RenderObject = prepared;
                _renderObjectPreparing = null;
            }

            return;
        }

        if (prepared == null || ReferenceEquals(prepared, RenderObjectPreparing))
            return;

        if (prepared.Surface != null && !ReferenceEquals(prepared.Surface, RenderObjectPreparing?.Surface))
            ReturnSurface(prepared.Surface, prepared.IsOnGpu);
        prepared.Surface = null;
        DisposeObject(prepared);
    }

    /// <summary>
    /// Called by ImageDoubleBuffered cache rendering when no cache is ready yet.
    /// Other controls might use this too to draw placeholders when result is not ready yet.
    /// Default paints the control's own BackgroundColor (a cell keeps its silhouette), falling back
    /// to a faint translucent gray — never nothing: an empty default painted invisible HOLES where a
    /// cell's cache was still being prepared (or its rebuild was lost). Override for custom skeletons.
    /// </summary>
    /// <param name="context"></param>
    /// <summary>
    /// Draws <see cref="DrawPlaceholder"/> where the cache would be drawn: with the control's opacity, transforms and
    /// clip, like <see cref="DrawRenderObject(DrawingContext, CachedObject)"/>.
    /// </summary>
    public void DrawPlaceholderAsControl(DrawingContext context)
    {
        DrawWithClipAndTransforms(context, context.Destination, true, true, this,
            static (ctx, me) => me.DrawPlaceholder(ctx));
    }

    public virtual void DrawPlaceholder(DrawingContext context)
    {
        var color = BackgroundColor;
        if (color == null || color.Alpha <= 0.01)
        {
            color = PlaceholderFallbackColor;
        }

        using var paint = new SKPaint { Color = color.ToSKColor(), Style = SKPaintStyle.Fill };
        context.Context.Canvas.DrawRect(context.Destination, paint);
    }

    private static readonly Color PlaceholderFallbackColor = Color.FromRgba(128, 128, 128, 32);

    public CacheValidityType CacheValidity { get; protected set; }

    public enum CacheValidityType
    {
        Valid,
        Missing,
        SizeMismatch,
        GraphicContextMismatch,

        /// <summary>
        /// Same size, but the effects margin around it (shadows, a glow on a child) changed: the image surface was
        /// recorded with another margin, so it has another size and origin.
        /// </summary>
        EffectsMarginMismatch,

        /// <summary>
        /// A picture holding image blits was recorded for a straight (or a distorted) playback and is now drawn the
        /// other way: the images in it need the other sampling.
        /// </summary>
        SamplingMismatch,

        /// <summary>A picture was recorded with another folded opacity (see <see cref="SkiaControl.FoldsOpacity"/>).</summary>
        OpacityMismatch
    }

    public Action GetOffscreenRenderingAction()
    {
        var action = _offscreenCacheRenderingQueue.Pop();
        return action;
    }

    public void PushToOffscreenRendering(Action action, CancellationToken cancel = default)
    {
        if (Super.OffscreenRenderingAtCanvasLevel)
        {
            _offscreenCacheRenderingQueue.Push(action);
            Superview?.PushToOffscreenRendering(this, cancel);
        }
        else
        {
            _offscreenCacheRenderingQueue.Push(action);

            if (OperatingSystem.IsBrowser())
            {
                // Single-threaded WASM: there is no background thread — Task.Run work items execute
                // on the main thread between frames and can starve INDEFINITELY under continuous
                // requestAnimationFrame load (observed: with two lotties building every frame, the
                // first-queued control's pump never ran once, leaving it an empty box forever).
                // Total main-thread cost is identical either way, so drain synchronously instead —
                // guaranteed execution, no scheduler involved.
                DrainOffscreenQueueInline();
            }
            else
            {
                // DEDICATED workers, not Task.Run: offscreen bakes are latency-critical render work.
                // On the shared threadpool they queue behind everything else the app schedules at the
                // same moment (startup fetch/measure tasks), and the pool grows by ~1 thread/500ms —
                // cold cells then materialize ONE BY ONE over seconds (observed on-device, Release).
                // The per-control semaphore still serializes pumps of the same control.
                OffscreenRenderingService.Enqueue(this);
            }
        }
    }

    /// <summary>
    /// Dedicated worker threads draining controls' offscreen cache queues
    /// (<see cref="ProcessOffscreenCacheRenderingAsync"/>). Offscreen bakes must not compete with
    /// ordinary Task.Run work: threadpool injection latency serialized cold-cell first-bakes at
    /// app startup (cells appearing one after another). Bakes raster to CPU surfaces, no GRContext
    /// affinity, so plain background threads are safe.
    /// </summary>
    /// <summary>
    /// Set while a CellPreparationService worker is measuring this (templated cell) view off-thread.
    /// The render thread treats a flagged cell as not-yet-prepared (draws its placeholder instead of
    /// touching half-measured state). Volatile: written by the prep worker, read by the render thread.
    /// </summary>
    internal volatile bool IsPreparingOffthread;

    /// <summary>
    /// Set when a recycled templated cell is REBOUND to a different BindingContext (ViewsAdapter.AttachView):
    /// the caches (<see cref="RenderObject"/>/<see cref="RenderObjectPrevious"/>) still hold the PREVIOUS
    /// context's pixels. While set, the prepared-views stale-serve must NOT blit those caches (would paint
    /// the wrong item's content at this slot). Cleared when a fresh <see cref="RenderObject"/> is created.
    /// Volatile: written by prep worker / render thread, read by the render thread.
    /// </summary>
    internal volatile bool PixelsForeign;

    /// <summary>
    /// True when the control asked to keep its cached picture when rebound to another context (it then shows the
    /// old pixels until the new bake lands instead of its placeholder).
    /// </summary>
    internal virtual bool KeepsPixelsAcrossRebind => false;

    /// <summary>
    /// Atomic measure claim for templated cells: taken (0→1 via Interlocked) by whichever side measures
    /// this instance — the CellPreparationService worker or the render thread's gap-rescue inline
    /// measure — so the two can never measure the same view concurrently. Released back to 0 in finally.
    /// </summary>
    internal int MeasureClaim;

    internal static class OffscreenRenderingService
    {
        private static readonly System.Collections.Concurrent.BlockingCollection<SkiaControl> Work = new();
        private static int _started;

        public static void Enqueue(SkiaControl control)
        {
            EnsureWorkers();
            try
            {
                Work.Add(control);
            }
            catch (InvalidOperationException)
            {
                // completed adding (shutdown) — nothing to do
            }
        }

        static void EnsureWorkers()
        {
            if (Interlocked.Exchange(ref _started, 1) == 1)
                return;

            int workers = Math.Clamp(Environment.ProcessorCount / 2, 2, 4);
            for (int i = 0; i < workers; i++)
            {
                var thread = new Thread(WorkerLoop)
                {
                    IsBackground = true, Name = $"DrawnUi-OffscreenBake-{i}", Priority = ThreadPriority.AboveNormal,
                };
                thread.Start();
            }
        }

        static void WorkerLoop()
        {
            while (BakeNext())
            {
            }
        }

        // One control per call: a waiting worker holds no reference to the control it baked last (a foreach over
        // GetConsumingEnumerable kept it, and its page, alive in the enumerator's Current until the next item).
        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool BakeNext()
        {
            SkiaControl control;
            try
            {
                control = Work.Take();
            }
            catch (InvalidOperationException)
            {
                return false; // completed adding (shutdown)
            }

            try
            {
                if (control.IsDisposed || control.IsDisposing)
                    return true;

                // drains the control's own action queue; per-control semaphore keeps this safe
                // against a concurrent pump for the same control on another worker
                control.ProcessOffscreenCacheRendering();
            }
            catch (Exception e)
            {
                Super.Log(e);
            }

            return true;
        }
    }

    void DrainOffscreenQueueInline()
    {
        var action = _offscreenCacheRenderingQueue.Pop();
        while (!IsDisposed && !IsDisposing && action != null)
        {
            try
            {
                action.Invoke();
            }
            catch (Exception e)
            {
                Super.Log(e);
            }

            action = _offscreenCacheRenderingQueue.Pop();
        }
    }

    protected SemaphoreSlim semaphoreOffsecreenProcess = new(1);

    /// <summary>
    /// The bake threads' pump: waits for the semaphore on the calling thread. An async wait for a control another bake
    /// thread is pumping ends on the thread pool, so a busy pool held every bake thread.
    /// </summary>
    void ProcessOffscreenCacheRendering()
    {
        semaphoreOffsecreenProcess.Wait();
        try
        {
            DrainOffscreenQueueInline();
        }
        finally
        {
            semaphoreOffsecreenProcess.Release();
        }
    }

    public async Task ProcessOffscreenCacheRenderingAsync()
    {
        await semaphoreOffsecreenProcess.WaitAsync();

        try
        {
            if (_offscreenCacheRenderingQueue.Count == 0)
                return;

            Action action = _offscreenCacheRenderingQueue.Pop();
            while (!IsDisposed && !IsDisposing && action != null)
            {
                try
                {
                    action.Invoke();
                }
                catch (Exception e)
                {
                    Super.Log(e);
                }

                action = _offscreenCacheRenderingQueue.Pop(); // a throwing action is not run again
            }
        }
        finally
        {
            semaphoreOffsecreenProcess.Release();
        }
    }


    /// <summary>
    /// Used by the UseCacheDoubleBuffering process. This is the new cache beign created in background. It will be copied to RenderObject when ready.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public CachedObject RenderObjectPreparing

    {
        get { return _renderObjectPreparing; }
        set
        {
            RenderObjectNeedsUpdate = false;
            if (_renderObjectPreparing != value)
            {
                var previous = _renderObjectPreparing;
                _renderObjectPreparing = value;

                if (previous != null
                    && !ReferenceEquals(previous, RenderObject)
                    && !ReferenceEquals(previous, RenderObjectPrevious))
                {
                    DisposeObject(previous);
                }
            }
        }
    }

    CachedObject _renderObjectPreparing;

    /// <summary>
    /// Used by ImageDoubleBuffering cache
    /// </summary>
    protected bool NeedUpdateFrontCache
    {
        get => _needUpdateFrontCache;
        set => _needUpdateFrontCache = value;
    }

    private bool _RenderObjectPreviousNeedsUpdate;

    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool RenderObjectPreviousNeedsUpdate

    {
        get { return _RenderObjectPreviousNeedsUpdate; }
        set
        {
            if (_RenderObjectPreviousNeedsUpdate != value)
            {
                _RenderObjectPreviousNeedsUpdate = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>
    /// Should delete RenderObject when starting new frame rendering
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool RenderObjectNeedsUpdate

    {
        get { return _renderObjectNeedsUpdate; }

        set
        {
            if (value)
                _cacheInvalidations++; // only compared for a change: a lost concurrent increment still changes it
            if (_renderObjectNeedsUpdate != value)
            {
                _renderObjectNeedsUpdate = value;
            }
        }
    }

    bool _renderObjectNeedsUpdate = true;
    long _cacheInvalidations;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void InvalidateCache()
    {
        RenderObjectNeedsUpdate = true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void InvalidateCacheWithPrevious()
    {
        InvalidateCache();

        if (IsCacheComposite)
        {
            RenderObjectPreviousNeedsUpdate = true;
        }
    }

    /// <summary>
    /// Used for the Operations cache type to record inside the changed area, if your control is not inside the DrawingRect due to transforms/translations. This is NOT changing the rendering object 
    /// </summary>
    protected virtual SKRect GetCacheRecordingArea(SKRect drawingRect)
    {
        return drawingRect;
    }

    /// <summary>
    /// Normally cache is recorded inside DrawingRect, but you might want to expand this to include shadows around, for example.
    /// </summary>
    protected virtual SKRect GetCacheArea(SKRect value)
    {
        var expand = GetRenderingExpandPixels();
        if (expand.Left != 0 || expand.Top != 0 || expand.Right != 0 || expand.Bottom != 0)
        {
            return new(
                value.Left - (float)Math.Round(expand.Left),
                value.Top - (float)Math.Round(expand.Top),
                value.Right + (float)Math.Round(expand.Right),
                value.Bottom + (float)Math.Round(expand.Bottom)
            );
        }

        return value;
    }

    /// <summary>
    /// Returns true if had drawn.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="widthRequest"></param>
    /// <param name="heightRequest"></param>
    /// <param name="destination"></param>
    /// <param name="scale"></param>
    /// <returns></returns>
    public virtual bool DrawUsingRenderObject(DrawingContext context,
        float widthRequest, float heightRequest)
    {
        if (IsDisposed || IsDisposing || !IsVisible)
            return false;

        Arrange(context.Destination, widthRequest, heightRequest, context.Scale);

        bool willDraw = !CheckIsGhost();
        if (willDraw)
        {
            if (UsingCacheType != SkiaCacheType.None && !PaintsLiveInOffscreenBake)
            {
                var destination = DrawingRect;
                var recordArea = destination;
                if (UsingCacheType == SkiaCacheType.OperationsFull)
                {
                    recordArea = context.Context.Canvas.LocalClipBounds;
                    destination = recordArea;
                }

                //paint from cache; the paint arguments are added where a cache gets painted, not for a blit
                var clone = context.WithDestination(destination);

                if (TryUseExistingRenderingObjectOrCreateNewAndPaint(clone, recordArea))
                {
                    ExistingCacheWasRendered = true;
                }
            }
            else
            {
                // NO CACHE, DIRECT PAINT
                DrawDirectInternal(context, DrawingRect);
            }
        }

        FinalizeDrawingWithRenderObject(context); //NeedUpdate will go false

        return willDraw;
    }


    // The paint callbacks of a record, made once per control: a record does not allocate a new delegate.
    Action<DrawingContext> _paintAtDrawingRect, _recordPaint;

    /// <summary>
    /// Bakes the double-buffered cache of a cell the preparation worker has just bound and measured, before the
    /// cell is drawn: when it scrolls in, its bitmap is ready instead of a placeholder. Runs off the render thread,
    /// so it never reads the frame canvas (no distortion check: a list cell is drawn undistorted).
    /// </summary>
    /// <summary>
    /// A double-buffered cell parked in a recycling pool drops its previous bitmap: that one is only drawn while the same
    /// item rebakes on screen, which a parked cell never does. Its surface goes back to the canvas surface pool.
    /// </summary>
    internal void DropPreviousCacheWhenParked()
    {
        if (!UsesCacheDoubleBuffering || _renderObjectPrevious == null)
            return;

        lock (LockDraw)
            RenderObjectPrevious = null;
    }

    /// <summary>
    /// A cell whose cache the preparation worker can make ahead of the viewport: double-buffered (baked on the bake
    /// workers), or a plain CPU bitmap (recorded on the preparation thread). Not on single-threaded WebAssembly, where
    /// preparation runs inside the frame.
    /// </summary>
    internal bool CanBakeAhead
    {
        get
        {
#if BROWSER || WEB
            return false;
#else
            return UsesCacheDoubleBuffering || UsingCacheType == SkiaCacheType.Image;
#endif
        }
    }

    /// <summary>
    /// A GPU-cached cell: the preparation worker binds and measures it ahead of the viewport like a <see cref="CanBakeAhead"/>
    /// cell, and its cache is recorded at its first draw (a GPU surface belongs to the render thread). Not on
    /// single-threaded WebAssembly, where preparation runs inside the frame.
    /// </summary>
    internal bool PreparesAheadWithoutBake
    {
        get
        {
#if BROWSER || WEB
            return false;
#else
            return UsingCacheType == SkiaCacheType.GPU;
#endif
        }
    }

    /// <summary>
    /// Records the plain CPU-bitmap cache of a pooled cell the preparation worker has just bound and measured, on that
    /// thread, so the cell is drawn from its bitmap when it scrolls in instead of rasterizing in that frame. Child GPU
    /// caches paint live into it, as in a background bake.
    /// </summary>
    /// <summary>
    /// The cache was recorded ahead for the current content while the cell sat in the pool: the next attach to its
    /// layout keeps it (redraw only) instead of invalidating it. Cleared on that attach.
    /// </summary>
    internal bool CacheMadeAheadForAttach;

    internal void RecordCacheForPreparedCell(DrawingContext clone, SKRect recordArea)
    {
        var created = RecordOffscreenBake(clone, recordArea, recordArea, false);
        if (created == null)
            return;

        lock (LockDraw)
        {
            RenderObject = created;
            RenderObjectNeedsUpdate = false;
            CacheMadeAheadForAttach = true;
        }
    }

    // a GPU-cached pool cell's drawing, recorded ahead by the preparation worker for its current content, and the
    // invalidation count it was recorded at: the render thread plays it into the cell's new GPU surface instead of
    // painting the cell there (see PreparesAheadWithoutBake)
    CachedObject _preparedGpuPicture;
    long _preparedGpuPictureStamp;

    internal bool HasPreparedGpuPicture => _preparedGpuPicture != null && _preparedGpuPictureStamp == _cacheInvalidations;

    /// <summary>
    /// Records the drawing of a GPU-cached pooled cell the preparation worker has just bound and measured, on that thread:
    /// at its first draw the render thread only plays it into the new GPU surface (a GPU surface belongs to the render
    /// thread) instead of going through the cell's controls in that frame.
    /// </summary>
    internal void RecordPictureForPreparedGpuCell(DrawingContext clone, SKRect recordArea)
    {
        long stamp;
        lock (LockDraw)
        {
            RenderObjectNeedsUpdate = true; // the GPU cache is made from the picture at the first draw
            stamp = _cacheInvalidations;
        }

        var created = RecordOffscreenBake(clone, recordArea, recordArea, false, SkiaCacheType.Operations);
        if (created?.Picture == null)
        {
            created?.Dispose();
            return;
        }

        lock (LockDraw)
        {
            if (stamp != _cacheInvalidations || IsDisposed)
            {
                created.Dispose();
                return;
            }

            _preparedGpuPicture?.Dispose();
            _preparedGpuPicture = created;
            _preparedGpuPictureStamp = stamp;
            CacheMadeAheadForAttach = true;
        }
    }

    /// <summary>
    /// The picture recorded ahead for this content at this size, or null; the caller owns it.
    /// </summary>
    CachedObject TakePreparedGpuPicture(SKRect recordingArea)
    {
        CachedObject prepared;
        long stamp;
        lock (LockDraw)
        {
            prepared = _preparedGpuPicture;
            stamp = _preparedGpuPictureStamp;
            _preparedGpuPicture = null;
        }

        if (prepared == null)
            return null;

        if (stamp == _cacheInvalidations && IsPreparedPictureCurrent(prepared, recordingArea))
            return prepared;

        prepared.Dispose();
        return null;
    }

    bool IsPreparedPictureCurrent(CachedObject prepared, SKRect recordingArea)
        => Math.Abs(prepared.RecordingArea.Width - recordingArea.Width) < 0.5f
           && Math.Abs(prepared.RecordingArea.Height - recordingArea.Height) < 0.5f;

    internal void QueueBakeForPreparedCell(DrawingContext clone, SKRect recordArea)
    {
        var paintDestination = DrawingRect;
        long bakeGeneration = BeginOffscreenBake();
        PushToOffscreenRendering(() =>
        {
            try
            {
                var prepared = RecordOffscreenBake(clone, recordArea, paintDestination, false);
                PublishOffscreenBake(prepared, bakeGeneration);
            }
            finally
            {
                EndOffscreenBake(bakeGeneration);
            }

            Repaint();
        });
    }

    public void PrepareOffscreenCache(DrawingContext clone, SKRect recordArea)
    {
        //use cloned struct in another thread
        var paintDestination = DrawingRect;
        long bakeGeneration = BeginOffscreenBake();
        var distorted = WillDrawDistorted(clone.Context); // drawing thread: the frame canvas is ours here
        PushToOffscreenRendering(() =>
        {
            try
            {
                //will be executed on background thread in parallel
                var prepared = RecordOffscreenBake(clone, recordArea, paintDestination, distorted);
                PublishOffscreenBake(prepared, bakeGeneration);
            }
            finally
            {
                EndOffscreenBake(bakeGeneration);
            }

            // The offscreen bake changed this control's PIXELS without going through Update():
            // a parent that caches OVER us (composite/plane) must be told, or it keeps serving
            // its old snapshot with our placeholder/stale content until an unrelated
            // invalidation. Bare Repaint() only scheduled a frame — the parent's cache stayed
            // valid, so the frame blitted the same stale plane (visible as gaps/stale cells
            // while scrolling a plane-cached list).
            // UNCONDITIONAL: gating on Parent.UpdateLocks lost the wakeup when the bake finished
            // during the queuing frame (parent locked mid-paint) — placeholder frozen until user
            // interaction. A locked parent defers via _neededUpdate; LockUpdate(false) replays.
            Parent?.UpdateByChild(this);
        });
    }

    /// <summary>
    /// Returns true if existing cache was rendered, without creating new one and painting it.
    /// </summary>
    /// <returns></returns>
    public virtual bool TryUseExistingRenderingObjectOrCreateNewAndPaint(DrawingContext ctx, SKRect recordArea)
    {
        if (!UseRenderingObject(ctx, recordArea))
        {
            //record to cache and paint
            var painting = AddPaintArguments(ctx);
            if (UsesCacheDoubleBuffering)
            {
                // UseRenderingObject already drew the cache, the previous one or the placeholder
                PrepareOffscreenCache(painting, recordArea);
            }
            else
            {
                CreateRenderingObjectAndPaint(painting, recordArea,
                    _paintAtDrawingRect ??= ctx => PaintWithEffects(ctx.WithDestination(DrawingRect)));
            }

            return false;
        }
        else
        {
            return true;
        }
    }

    public virtual VisualLayer? PrepareNode(DrawingContext context, float widthRequest, float heightRequest)
    {
        //this will measure too if needed including deeper
        Arrange(context.Destination, widthRequest, heightRequest, context.Scale);

        bool willDraw = !CheckIsGhost();
        if (willDraw)
        {
            CreateTransformationMatrix(context.Context, DrawingRect);
            var node = CreateRenderedNode(DrawingRect, context.Scale);

            //note UsesCacheDoubleBuffering is going deprecated with 2 passes rendering tree
            //and new logic for ImageCacheComposite needs to be implemented for nodes
            if (UsingCacheType != SkiaCacheType.None)
            {
                var destination = DrawingRect;
                var recordArea = destination;
                if (UsingCacheType == SkiaCacheType.OperationsFull)
                {
                    recordArea = context.Context.Canvas.LocalClipBounds;
                }

                var clone = AddPaintArguments(context).WithDestination(destination);
                CachedObject cache = null;
                if (RenderObject == null || !CheckCachedObjectValid(RenderObject, recordArea, clone.Context))
                {
                    cache = CreateRenderingObject(clone, recordArea, RenderObjectPrevious, UsingCacheType,
                        _recordPaint ??= PaintWithEffects);
                }

                node.Cache = cache;
            }

            // todo doubling children nodes for some reason
            foreach (var child in Views)
            {
                if (child.CanDraw)
                {
                    var childNode = child.PrepareNode(context, SizeRequest.Width, SizeRequest.Height);
                    if (childNode != null)
                    {
                        node.Children.Add(childNode);
                    }
                }
            }

            return node;
        }

        return null;
    }

    /// <summary>
    ///  Not using cache
    /// </summary>
    /// <param name="context">context.Destination can be bigger than drawingRect</param>
    /// <param name="drawingRect">normally equal to DrawingRect</param>
    public virtual void DrawDirectInternal(DrawingContext context, SKRect drawingRect)
    {
        // NO CACHE, DIRECT PAINT: post-renderers get the control's own area, as when it is cached
        var clone = AddPaintArguments(context).WithDestination(drawingRect);
        DrawWithClipAndTransforms(clone, drawingRect, true, true, (control: this, destination: drawingRect),
            static (ctx, s) => s.control.PaintDirect(ctx, s.destination));
    }

    void PaintDirect(DrawingContext ctx, SKRect destination)
    {
        PaintWithEffects(ctx);

        foreach (var postRenderer in EffectPostRenderers)
        {
            if (postRenderer is SkiaShaderEffect shader)
                shader.ControlArea = destination;
            postRenderer.Render(ctx.WithDestination(destination));
        }
    }

    /// <summary>
    /// This is NOT calling FinalizeDraw()!
    /// parameter 'area' Usually is equal to DrawingRect
    /// </summary>
    /// <param name="context"></param>
    /// <param name="recordArea"></param>
    /// <param name="action"></param>
    protected void CreateRenderingObjectAndPaint(
        DrawingContext context,
        SKRect recordingArea,
        Action<DrawingContext> action)
    {
        if (recordingArea.Width <= 0 || recordingArea.Height <= 0 || float.IsInfinity(recordingArea.Height) ||
            float.IsInfinity(recordingArea.Width) || IsDisposed || IsDisposing)
        {
            return;
        }

        if (RenderObject != null && !UsesCacheDoubleBuffering)
        {
            //we might come here with an existing RenderingObject if UseRenderingObject returned False
            RenderObject = null;
        }

        RenderObjectNeedsUpdate = false;

        CachedObject oldObject = null; //reusing this
        if (UsesCacheDoubleBuffering)
        {
            oldObject = RenderObject;
        }
        else

            //tried to reuse surface for image SkiaCacheType.Image
            //but is seems to be GCed after GC hits randomly  along with some other object, like shader or something unsure
            //so safer not to reusage at this stage
        if (IsCacheComposite) //_ || UsingCacheType == SkiaCacheType.Image)
        {
            oldObject = RenderObjectPrevious;
        }

        if (oldObject is ISkiaDisposable reused && reused.IsAlive != ObjectAliveType.Alive)
        {
            oldObject = null;
        }

        var created = CreateRenderingObject(context, recordingArea, oldObject, UsingCacheType, action);

        if (created == null)
        {
            return;
        }

        var notValid = RenderObjectNeedsUpdate;
        RenderObject = created;

        if (RenderObject != null)
        {
            DrawRenderObjectInternal(context.WithDestination(RenderObject.RecordingArea), RenderObject);
        }
        else
        {
            notValid = true;
        }

        if (NeedUpdate || notValid) //someone changed us while rendering inner content
        {
            InvalidateCache();
            //Update();
        }
    }
}
