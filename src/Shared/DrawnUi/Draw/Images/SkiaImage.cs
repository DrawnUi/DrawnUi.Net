using DrawnUi.Infrastructure.Xaml;
 

namespace DrawnUi.Draw;

/// <summary>
/// Displays an image from a file or URL. Use Aspect to choose how the picture fits its bounds.
/// </summary>
[DebuggerDisplay("{DrawingRect.Width}x{DrawingRect.Height} {Source} {Tag}")]
public class SkiaImage : SkiaControl
{
    public SkiaImage()
    {
    }

    public SkiaImage(string source)
    {
        this.Source = FrameworkImageSourceConverter.FromInvariantString(source);
    }

    void CancelNextSource()
    {
        CancelLoading?.Cancel();
        LoadSource = null;

        // EraseChangedContent=false means "keep showing whatever I've got while the next source
        // loads". If a decoded bitmap is already staged in ApplyNewSource but hasn't been swapped
        // into LoadedSource yet (no Draw/SwapSources tick happened between the two SetImageSource
        // calls - e.g. a cache-hit's synchronous OnSuccess immediately triggering another Source
        // set), disposing it here kills the only picture we have before it ever painted a single
        // frame, defeating the flag. Leave it staged so the next SwapSources() still promotes and
        // shows it at least once; it gets disposed normally later (via SetImage/SwapSources) once
        // superseded by the new source's own decoded bitmap.
        if (!EraseChangedContent)
            return;

        var kill = ApplyNewSource;
        ApplyNewSource = null;
        if (kill != null)
        {
            if (SkiaImageManager.ReuseBitmaps)
                kill.ProtectBitmapFromDispose = true; //do not dispose shared cached image
            DisposeObject(kill);
        }
    }

    /// <summary>
    /// Uncached we hand over the rescaled SOURCE, which is rasterized at DISPLAY size and
    /// therefore spans <see cref="DisplayRect"/> — not the control box. AspectCover driven by
    /// height/width, zoom and offsets all make the two differ. Only a copy made at the current
    /// display size is handed over: after a size change the image draws the source as is or
    /// stretches the copy, and effects then snapshot what is drawn.
    /// </summary>
    public override CachedTexture CachedImage
    {
        get
        {
            if (RenderObject == null && ScaledSource?.Bitmap is { } scaled
                && scaled.Width == (int)Math.Round(DisplayRect.Width)
                && scaled.Height == (int)Math.Round(DisplayRect.Height))
            {
                return new CachedTexture(ScaledSource.Image, DisplayRect);
            }

            return base.CachedImage;
        }
    }

    public override void OnScaleChanged()
    {
        InvalidateImageFilter();
        InvalidateColorFilter();

        base.OnScaleChanged();
    }

    /// <summary>
    /// Set this to true for cases when your image is auto-sized and changing the source should re-measure it again.
    /// </summary>
    public bool HasUnstableSize { get; set; }

    /// <summary>
    /// Do not call this directly, set <see cref="ImageBitmap"/>.
    /// </summary>
    /// <param name="loaded"></param>
    protected virtual LoadedImageSource SetImage(LoadedImageSource loaded)
    {
        if (loaded == null)
        {
            Cleared?.Invoke(this, null);
            _needClearBitmap = true;
        }

        if (loaded == ApplyNewSource && loaded != null)
        {
            return loaded;
        }

        var killApplyNewSource = ApplyNewSource;
        ApplyNewSource = loaded;
        if (killApplyNewSource != null)
        {
            if (SkiaImageManager.ReuseBitmaps)
                killApplyNewSource.ProtectBitmapFromDispose = true; //do not dispose shared cached image
            DisposeObject(killApplyNewSource);
        }

        // see HasUnstableSize help for explanation
        if (NeedAutoSize && (HasUnstableSize || MeasuredSize.Pixels.Width < 1 || MeasuredSize.Pixels.Height < 1))
        {
            Invalidate();
        }
        else
        {
            Update();
        }

        return loaded;
    }

    /// <summary>
    /// Will render on an off-screen surface and return result. Contains all the effects and other rendering properties applied, size will correspond to source.
    /// </summary>
    /// <returns></returns>
    public virtual SKImage GetRenderedSource()
    {
        if (LoadedSource != null)
        {
            var size = GetDrawnSize(LoadedSource);
            var width = size.Width;
            var height = size.Height;

            using var surface = SKSurface.Create(new SKImageInfo(width, height));

            if (surface != null)
            {
                var context = new SkiaDrawingContext()
                {
                    Canvas = surface.Canvas,
                    Width = width,
                    Height = height
                };
                var destination = new SKRect(0, 0, width, height);
                var ctx = new DrawingContext(context, destination, 1, null);
                Render(ctx);
                surface.Flush();
                return surface.Snapshot();
            }
        }

        return null;
    }

    //public override bool WillClipBounds => true;
    public CancellationTokenSource CancelLoading;

    public LoadedImageSource LoadedSource
    {
        get => _loadedSource;
        set
        {
            if (value != _loadedSource)
            {
                _loadedSource = value;
                OnPropertyChanged();
            }
        }
    }

    public static bool LogEnabled = false;

    static void TraceLog(string message)
    {
        if (LogEnabled)
        {
#if WINDOWS
            Trace.WriteLine(message);
#else
            Console.WriteLine(message);
#endif
        }
    }

    #region PROPERTIES

    public static readonly BindableProperty UseAssemblyProperty = BindableProperty.Create(
        nameof(UseAssembly),
        typeof(object),
        typeof(SkiaImage),
        null,
        propertyChanged: (bindable, oldvalue, newvalue) =>
        {
            if (bindable is SkiaImage control && control.Source is FileImageSource)
            {
                control.SetImageSource(control.Source);
            }
        });

    /// <summary>
    /// An <see cref="System.Reflection.Assembly"/> or an assembly name. When set, a plain file path in
    /// <see cref="Source"/> ("Images/logo.png") loads as an embedded resource of that assembly
    /// ("AssemblyName.Images.logo.png"), the same way as "resource://Images.logo.png?assembly=AssemblyName".
    /// Urls and resource:// sources are not affected. Set it before Source, else the image loads again.
    /// </summary>
    public object UseAssembly
    {
        get { return GetValue(UseAssemblyProperty); }
        set { SetValue(UseAssemblyProperty, value); }
    }

    public static readonly BindableProperty AspectProperty = BindableProperty.Create(
        nameof(Aspect),
        typeof(TransformAspect),
        typeof(SkiaImage),
        TransformAspect.AspectCover,
        propertyChanged: NeedInvalidateMeasure);

    /// <summary>
    /// Controls how the image fits its bounds. The default, AspectCover, fills the area and crops excess edges.
    /// </summary>
    public TransformAspect Aspect
    {
        get { return (TransformAspect)GetValue(AspectProperty); }
        set { SetValue(AspectProperty, value); }
    }

    public static readonly BindableProperty VerticalAlignmentProperty = BindableProperty.Create(
        nameof(VerticalAlignment),
        typeof(DrawImageAlignment),
        typeof(SkiaImage),
        DrawImageAlignment.Center,
        propertyChanged: NeedDraw);

    public DrawImageAlignment VerticalAlignment
    {
        get { return (DrawImageAlignment)GetValue(VerticalAlignmentProperty); }
        set { SetValue(VerticalAlignmentProperty, value); }
    }

    public static readonly BindableProperty HorizontalAlignmentProperty = BindableProperty.Create(
        nameof(HorizontalAlignment),
        typeof(DrawImageAlignment),
        typeof(SkiaImage),
        DrawImageAlignment.Center,
        propertyChanged: NeedDraw);

    public DrawImageAlignment HorizontalAlignment
    {
        get { return (DrawImageAlignment)GetValue(HorizontalAlignmentProperty); }
        set { SetValue(HorizontalAlignmentProperty, value); }
    }

    //private static void OnSetSource(BindableObject bindable, object oldvalue, object newvalue)
    //{
    //	if (oldvalue != newvalue)
    //	{
    //		var me = bindable as SkiaImage;
    //		me?.SetSource(newvalue as string);
    //	}
    //}

    private static void OnSetSource(BindableObject bindable, object oldvalue, object newvalue)
    {
        if (oldvalue != newvalue)
        {
            if (oldvalue is UriImageSource uri && newvalue is UriImageSource newUri)
            {
                if (uri.Uri.IsSameAs(newUri.Uri))
                    return;
            }
            if (oldvalue is FileImageSource file && newvalue is FileImageSource newFile)
            {
                if (file.File.IsSameAs(newFile.File))
                    return;
            }

            var me = bindable as SkiaImage;
            me?.SetSource(newvalue as ImageSource);
        }
    }

    public static readonly BindableProperty SourceProperty = BindableProperty.Create(
        nameof(Source),
        typeof(ImageSource),
        typeof(SkiaImage),
        defaultValue: null, propertyChanged: OnSetSource);

    [System.ComponentModel.TypeConverter(typeof(FrameworkImageSourceConverter))]
    //[System.ComponentModel.TypeConverter(typeof(ImageSourceConverter))]
    /// <summary>
    /// Identifies the image to load, such as a bundled file or a URL.
    /// </summary>
    public ImageSource Source
    {
        get { return (ImageSource)GetValue(SourceProperty); }
        set { SetValue(SourceProperty, value); }
    }

    public static readonly BindableProperty ImageBitmapProperty = BindableProperty.Create(
        nameof(ImageBitmap),
        typeof(LoadedImageSource),
        typeof(SkiaImage),
        defaultValue: null,
        propertyChanged: OnSetInstancedBitmap);

    /// <summary>
    /// this is the source loaded, doesn't reflect any effects or any other rendering properties 
    /// </summary>
    public LoadedImageSource ImageBitmap
    {
        get { return (LoadedImageSource)GetValue(ImageBitmapProperty); }
        set { SetValue(ImageBitmapProperty, value); }
    }

    public static readonly BindableProperty RetryLoadingProperty = BindableProperty.Create(
        nameof(RetryLoading),
        typeof(int),
        typeof(SkiaImage),
        1);

    /// <summary>
    /// Tries after a failed load, waiting 1 s, 4 s, 15 s, then 15 s between them: 0 = none, N = up to N tries,
    /// -1 = until the source changes. Every control showing the same source shares one timer and one request.
    /// Failed images also load again when the network comes back (<see cref="SkiaImageManager.CanReload"/>),
    /// whatever this says. Default is 1.
    /// </summary>
    public int RetryLoading
    {
        get { return (int)GetValue(RetryLoadingProperty); }
        set { SetValue(RetryLoadingProperty, value); }
    }

    public static readonly BindableProperty LoadSourceOnFirstDrawProperty = BindableProperty.Create(
        nameof(LoadSourceOnFirstDraw),
        typeof(bool),
        typeof(SkiaImage),
        false,
        propertyChanged: OnLoadSourceChanged);

    /// <summary>
    /// Should the source be loaded on the first draw, useful for the first fast rendering of the screen and loading images after,
    /// default is False.
    /// Set this to False if you need an off-screen loading and to True to make the screen load faster.
    /// While images are loaded in async manner this still has its impact.
    /// Useful to set True for for SkiaCarousel cells etc..
    /// </summary>
    public bool LoadSourceOnFirstDraw
    {
        get { return (bool)GetValue(LoadSourceOnFirstDrawProperty); }
        set { SetValue(LoadSourceOnFirstDrawProperty, value); }
    }

    public static readonly BindableProperty RescalingQualityProperty = BindableProperty.Create(
        nameof(RescalingQuality),
        typeof(FilterQuality),
        typeof(SkiaImage),
        FilterQuality.Low,
        propertyChanged: NeedDraw);

    /// <summary>
    /// Default value is Low.
    /// </summary>
    public FilterQuality RescalingQuality
    {
        get { return (FilterQuality)GetValue(RescalingQualityProperty); }
        set { SetValue(RescalingQualityProperty, value); }
    }

    public static readonly BindableProperty CacheRescaledSourceProperty = BindableProperty.Create(
        nameof(CacheRescaledSource),
        typeof(bool),
        typeof(SkiaImage),
        true);

    /// <summary>
    /// Defines if we should cached the rescaled source when RescalingQuality is set or apply the quality on every draw instead. Default is true. You might want to set this to false for very fast changing source, like camera/video feed etc.
    /// </summary>
    public bool CacheRescaledSource
    {
        get { return (bool)GetValue(CacheRescaledSourceProperty); }
        set { SetValue(CacheRescaledSourceProperty, value); }
    }

    public static readonly BindableProperty RescaleSourceProperty = BindableProperty.Create(
        nameof(RescaleSource),
        typeof(bool),
        typeof(SkiaImage),
        false,
        propertyChanged: NeedInvalidateMeasure);

    /// <summary>
    /// Should rescale source if output viewport size changed and RescalingQuality>none. Default value is false.
    /// </summary>
    public bool RescaleSource
    {
        get { return (bool)GetValue(RescaleSourceProperty); }
        set { SetValue(RescaleSourceProperty, value); }
    }

    private static void OnLoadSourceChanged(BindableObject bindable, object oldvalue, object newvalue)
    {
        if (bindable is SkiaImage control)
        {
            control.LoadSourceIfNeeded();
        }
    }

    public static readonly BindableProperty PreviewBase64Property = BindableProperty.Create(nameof(PreviewBase64),
        typeof(string), typeof(SkiaImage), defaultValue: string.Empty
    );

    /// <summary>
    /// If setting in code-behind must be set BEFORE you change the Source
    /// </summary>
    public string PreviewBase64
    {
        get { return (string)GetValue(PreviewBase64Property); }
        set { SetValue(PreviewBase64Property, value); }
    }

    public override void OnWillDisposeWithChildren()
    {
        CancelLoading?.Cancel();
        LeaveRetry();

        Cleared = null;
        Error = null;
        Success = null;

        base.OnWillDisposeWithChildren();
    }

    public void SetSource(Func<CancellationToken, Task<Stream>> getStream)
    {
        var source = new StreamImageSource { Stream = getStream };
        SetImageSource(source);
    }

    public void SetSource(ImageSource source)
    {
        //until we implement 2-threads rendering this is needed for ImageDoubleBuffered cache rendering
        if (IsDisposing || IsDisposed)
            return;

        TraceLog($"[SkiaImage] Creating Source from {source}");
        SetImageSource(source);
    }

    public void SetSource(string source)
    {
        //until we implement 2-threads rendering this is needed for ImageDoubleBuffered cache rendering
        if (IsDisposing || IsDisposed)
            return;

        if (string.IsNullOrEmpty(source))
        {
            SetImageSource(null);
        }
        else
        {
            TraceLog($"[SkiaImage] Creating Source from {source}");
            //lastImageSource = source;
            var imageSource = FrameworkImageSourceConverter.FromInvariantString(source);
            //if (imageSource is UriImageSource uri)
            //{
            //	uri.CachingEnabled = true;
            //	uri.CacheValidity = TimeSpan.FromDays(1);
            //}
            SetImageSource(imageSource);
        }
    }

    public virtual void SetFromBase64(string input)
    {
        try
        {
            var pixelArray = Convert.FromBase64String(input);

            var bitmap = SKBitmap.Decode(pixelArray);

            ImageBitmap = new LoadedImageSource(bitmap)
            {
                ProtectBitmapFromDispose = SkiaImageManager.ReuseBitmaps
            };
            //was long ago SetImage(new InstancedBitmap(bitmap));
        }
        catch (Exception e)
        {
            Super.Log(e);
        }
    }

    private LoadedImageSource _applyNewSource;

    protected LoadedImageSource ApplyNewSource
    {
        get { return _applyNewSource; }
        set { _applyNewSource = value; }
    }

    private static void OnSetInstancedBitmap(BindableObject bindable, object oldvalue, object newvalue)
    {
        if (bindable is SkiaImage control)
        {
            control.SetImage(newvalue as LoadedImageSource);
        }
    }

    /// <summary>
    /// Use only if you know what to do, this internally just sets the new bitmap without any invalidations and not forcing an update.
    /// Usually you would set <see cref="ImageBitmap"/> instead.
    /// </summary>
    /// <param name="bitmap"></param>
    public LoadedImageSource SetBitmapInternal(SKBitmap bitmap, bool protectFromDispose = false)
    {
        return SetImage(new LoadedImageSource(bitmap)
        {
            ProtectFromDispose = protectFromDispose,
            ProtectBitmapFromDispose = SkiaImageManager.ReuseBitmaps || protectFromDispose
        });
    }

    public virtual LoadedImageSource SetImageInternal(SKImage image, bool protectFromDispose = false)
    {
        return SetImage(new LoadedImageSource(image)
        {
            ProtectFromDispose = protectFromDispose,
            ProtectBitmapFromDispose = SkiaImageManager.ReuseBitmaps || protectFromDispose
        });
    }

    private bool _IsLoading;

    /// <summary>
    /// True while the picture is loading.
    /// </summary>
    public bool IsLoading
    {
        get { return _IsLoading; }
        set
        {
            if (_IsLoading != value)
            {
                _IsLoading = value;
                OnPropertyChanged();
            }
        }
    }

    public Action LoadSource { get; protected set; }

    public virtual void StopLoading()
    {
        CancelLoading?.Cancel();
        LoadSource = null;
    }

    public virtual void ReloadSource()
    {
        if (LastSource != null)
            SetImageSource(LastSource);
    }

    public event EventHandler Cleared;

    protected virtual async Task<SKBitmap> LoadImageManagedAsync(ImageSource source, CancellationTokenSource cancel,
        LoadPriority priority = LoadPriority.Normal)
    {
        return await SkiaImageManager.Instance.LoadImageManagedAsync(source, cancel, priority);
    }

    /// <summary>
    /// Decodes a local file on the calling thread, manager cache first. Package files go through the
    /// platform file API, which completes synchronously for local assets on every MAUI head.
    /// </summary>
    protected virtual SKBitmap LoadLocalFileSync(string file, CancellationToken cancel)
    {
        return LoadLocalSync(new FileImageSource { File = file }, cancel);
    }

    /// <summary>
    /// Decodes a local source on the calling thread, outside the load queue: the queue hands its result back through the
    /// thread that asked, which would wait for itself here.
    /// </summary>
    private static SKBitmap LoadLocalSync(ImageSource source, CancellationToken cancel) =>
        SyncWait.For(() => SkiaImageManager.LoadImageOnPlatformAsync(source, cancel));

    /// <summary>
    /// The image drawn from a bitmap the manager handed over. With <see cref="SkiaImageManager.ReuseBitmaps"/> that
    /// bitmap is the one the cache shares: it is made immutable, so the image uses its pixels instead of a copy
    /// (Skia copies a mutable bitmap's pixels into every image made from it).
    /// </summary>
    static SKImage ImageFromLoadedBitmap(SKBitmap bitmap)
    {
        if (!SkiaImageManager.ReuseBitmaps)
            return SKImage.FromBitmap(bitmap);

        bitmap.SetImmutable();
        var image = SKImage.FromBitmap(bitmap);
        if (image != null)
            SharedBitmaps.AddOrUpdate(image, bitmap);
        return image;
    }

    /// <summary>
    /// The shared bitmap lives as long as an image made from it: once the cache limit took it out of the cache, the
    /// manager finds it again for the next control on the same source instead of decoding the file twice.
    /// </summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SKImage, SKBitmap> SharedBitmaps = new();

    /// <summary>
    /// Guards the source this control shows against a retry or a late load landing after the source changed:
    /// a source change, a retry and the hand-over of a loaded picture never interleave.
    /// </summary>
    readonly object _sourceLock = new();

    /// <summary>The source last given to <see cref="SetImageSource"/>.</summary>
    ImageSource _currentSource;

    public virtual void SetImageSource(ImageSource source)
    {
        lock (_sourceLock)
        {
            _currentSource = source;
            SetImageSourceLocked(source);
        }
    }

    void SetImageSourceLocked(ImageSource source)
    {
        //until we implement 2-threads rendering this is needed for ImageDoubleBuffered cache rendering
        if (IsDisposing || IsDisposed)
            return;

        // a "resource://" string assigned in C# arrives as a uri: read it as the embedded resource it names
        // (the original string, as the uri form lowercases the resource name)
        if (source is UriImageSource resourceUri && string.Equals(resourceUri.Uri?.Scheme, "resource", StringComparison.OrdinalIgnoreCase))
        {
            source = FrameworkImageSourceConverter.FromInvariantString(resourceUri.Uri.OriginalString);
        }

        if (source is FileImageSource plainFile && UseAssembly is { } useAssembly)
        {
            try
            {
                source = FrameworkImageSourceConverter.FromAssembly(plainFile.File, useAssembly);
            }
            catch (Exception e)
            {
                Super.Log(e);
                OnError(plainFile.File);
                return;
            }
        }

        StopLoading();

        // another source: out of the old one's retries and network-back reload
        if (_retrySource != null && (source == null || _retrySource != FrameworkImageSourceConverter.ConvertToString(source)))
            LeaveRetry();

        if (source == null)
        {
            TraceLog($"[SkiaImage] source is null");
            ClearBitmap();
            OnSuccess(null);
        }
        else
        {
            if (EraseChangedContent || Source == null)
            {
                ClearBitmap(); //erase old image..
            }

            CancelNextSource();

            if (!string.IsNullOrEmpty(PreviewBase64))
            {
                SetFromBase64(PreviewBase64);
                //Debug.WriteLine($"[SkiaImage] preview set");
            }

            if (!source.IsEmpty)
            {
                //maybe image is already cached?
                string uri = SkiaImageManager.GetUriFromImageSource(source);
                if (uri != null)
                {
                    var cachedBitmap = SkiaImageManager.Instance.GetFromCache(uri);
                    if (cachedBitmap != null)
                    {
                        SetImageInternal(ImageFromLoadedBitmap(cachedBitmap), SkiaImageManager.ReuseBitmaps);
                        //ImageBitmap = new LoadedImageSource(cachedBitmap)
                        //{
                        //    ProtectBitmapFromDispose = SkiaImageManager.ReuseBitmaps
                        //};
                        OnSuccess(uri);
                        return;
                    }
                }

                string url = FrameworkImageSourceConverter.ConvertToString(source);
                var cancel = new CancellationTokenSource();
                CancelLoading = cancel;
                IsLoading = true;

                if (!SkiaImageManager.LoadLocalAsync)
                {
                    //maybe its local image?
                    if (source is StreamImageSource || source is FileImageSource)
                    {
                        //load in sync mode
                        SKBitmap bitmap = null;
                        try
                        {
                            if (source is FileImageSource file)
                            {
                                // Sync means sync: decode the file on this thread. Going through the
                                // load queue and blocking on its task cost a ~50 ms poll tick per
                                // image (a page of grid tiles stalled the render thread for 600 ms)
                                // and could never return at all when the same file was already
                                // loading for another, since recycled, control.
                                bitmap = LoadLocalFileSync(file.File, cancel.Token);
                            }
                            else
                            {
                                bitmap = LoadLocalSync(source, cancel.Token);
                            }
                        }
                        catch (Exception e)
                        {
                            Super.Log(e);
                        }

                        if (bitmap != null)
                        {
                            //ImageBitmap = new LoadedImageSource(bitmap)
                            //{
                            //    ProtectBitmapFromDispose = SkiaImageManager.ReuseBitmaps
                            //};
                            SetImageInternal(ImageFromLoadedBitmap(bitmap), SkiaImageManager.ReuseBitmaps);
                            OnSuccess(uri);
                        }
                        else
                        {
                            OnError(url);
                        }

                        return;
                    }
                }

                //okay will load async then
                LastSource = source;

                //async loadinc
                LoadSource = async () =>
                {
                    try
                    {
                        if (LifecycleState == ControlLifecycleState.Destroyed)
                            return;

                        SKBitmap bitmap = null;
                        SkiaImageManager.Instance.CanReload -= OnCanReloadSource;

                        //while (bitmap == null && RetriesLeft > -1) TODO
                        {
                            if (cancel.Token.IsCancellationRequested)
                            {
                                //Debug.WriteLine($"[SkiaImage] {Id} loading canceled for {url} - ({retries})");
                                cancel?.Cancel();
                                IsLoading = false;
                                if (LogEnabled)
                                    TraceLog($"[SkiaImage] Canceled loading {source}");
                                return;
                            }

                            // true = loaded, false = failed, null = canceled / disposed (no event: a newer load owns the state)
                            async Task<bool?> LoadAction()
                            {
                                if (LifecycleState == ControlLifecycleState.Destroyed)
                                    return null;

                                try
                                {
                                    //bitmap = await SkiaImageManager.LoadImageOnPlatformAsync(source, cancel.Token);
                                    bitmap = await LoadImageManagedAsync(source, cancel);

                                    if (IsDisposing || IsDisposed)
                                    {
                                        cancel?.Cancel();
                                        IsLoading = false;
                                        TraceLog($"[SkiaImage] Canceled disposed image {source}");
                                        return null;
                                    }

                                    if (cancel.Token.IsCancellationRequested)
                                    {
                                        //Debug.WriteLine($"[SkiaImage] {Id} loading canceled for {url}");
                                        cancel?.Cancel();
                                        IsLoading = false;
                                        TraceLog($"[SkiaImage] Canceled already loaded {source}");
                                        if (bitmap != null && !SkiaImageManager.ReuseBitmaps)
                                        {
                                            DisposeObject(bitmap);
                                        }

                                        return null;
                                    }

                                    if (bitmap != null)
                                    {
                                        // the source can change on another thread right now: the picture goes in only
                                        // while this load is still the current one
                                        lock (_sourceLock)
                                        {
                                            if (cancel.Token.IsCancellationRequested)
                                            {
                                                if (!SkiaImageManager.ReuseBitmaps)
                                                    DisposeObject(bitmap);
                                                return null;
                                            }

                                            CancelLoading?.Cancel();
                                            ImageBitmap = new LoadedImageSource(bitmap)
                                            {
                                                ProtectBitmapFromDispose = SkiaImageManager.ReuseBitmaps
                                            }; //at the end will use SetImage(new InstancedBitmap(bitmap));
                                        }

                                        //TraceLog($"[SkiaImage] Loaded {source}");
                                        OnSuccess(uri);
                                        return true;
                                    }

                                    TraceLog($"[SkiaImage] Error loading {url} as {source} for tag {Tag} ");
                                    return false;

                                    //ClearBitmap(); //erase old image anyway even if EraseChangedContent is false
                                }
                                catch (TaskCanceledException)
                                {
                                    return null;
                                }
                                catch (Exception e)
                                {
                                    Super.Log(e);
                                    return false;
                                }
                                finally
                                {
                                    IsLoading = false;
                                }
                            }


                            // a load that succeeded already raised Success: Error only for a real failure
                            if (await LoadAction() == false)
                                OnError(url);
                        }
                    }
                    catch (Exception e)
                    {
                        TraceLog(e.Message);
                        OnError(url);
                    }
                };

                if (!LoadSourceOnFirstDraw)
                {
                    var action = LoadSource;
                    if (action != null)
                    {
                        if (action != null)
                        {
                            LoadSource = null;
                            Tasks.StartDelayedAsync(TimeSpan.FromMilliseconds(1),
                                async () => { await Task.Run(action); });
                        }
                    }
                }
                else
                {
                    Update();
                }
            }
            else
            {
                TraceLog($"[SkiaImage] Source already loaded {source}");

                OnSuccess(null);
            }
        }
    }

    /// <summary>
    /// The last source given to load, used by <see cref="ReloadSource"/>.
    /// </summary>
    public ImageSource LastSource { get; protected set; }

    public ImageSource ImageSource { get; protected set; }

    private static void NeedChangeColorFIlter(BindableObject bindable, object oldvalue, object newvalue)
    {
        if (bindable is SkiaImage control)
        {
            control.InvalidateColorFilter();
            NeedDraw(bindable, oldvalue, newvalue);
        }
    }

    private static void NeedChangeImageFilter(BindableObject bindable, object oldvalue, object newvalue)
    {
        if (bindable is SkiaImage control)
        {
            control.InvalidateImageFilter();
            NeedDraw(bindable, oldvalue, newvalue);
        }
    }

    public static readonly BindableProperty AddEffectProperty = BindableProperty.Create(
        nameof(AddEffect),
        typeof(SkiaImageEffect),
        typeof(SkiaImage),
        SkiaImageEffect.None,
        propertyChanged: NeedChangeColorFIlter);

    public SkiaImageEffect AddEffect
    {
        get { return (SkiaImageEffect)GetValue(AddEffectProperty); }
        set { SetValue(AddEffectProperty, value); }
    }

    public static readonly BindableProperty ColorTintProperty = BindableProperty.Create(
        nameof(ColorTint),
        typeof(Color),
        typeof(SkiaImage),
        Colors.Transparent,
        propertyChanged: NeedChangeColorFIlter);

    public Color ColorTint
    {
        get { return (Color)GetValue(ColorTintProperty); }
        set { SetValue(ColorTintProperty, value); }
    }

    public static readonly BindableProperty ZoomXProperty = BindableProperty.Create(
        nameof(ZoomX),
        typeof(double),
        typeof(SkiaImage),
        1.0,
        propertyChanged: NeedDraw);

    public double ZoomX
    {
        get { return (double)GetValue(ZoomXProperty); }
        set { SetValue(ZoomXProperty, value); }
    }

    public static readonly BindableProperty ZoomYProperty = BindableProperty.Create(
        nameof(ZoomY),
        typeof(double),
        typeof(SkiaImage),
        1.0,
        propertyChanged: NeedDraw);

    public double ZoomY
    {
        get { return (double)GetValue(ZoomYProperty); }
        set { SetValue(ZoomYProperty, value); }
    }

    public static readonly BindableProperty DarkenProperty = BindableProperty.Create(
        nameof(Darken),
        typeof(double),
        typeof(SkiaImage),
        0.2,
        propertyChanged: NeedChangeColorFIlter);

    /// <summary>
    /// For <see cref="AddEffect"/> Darken: the share of black added, 0 = as it is, 1 = black. Default 0.2.
    /// </summary>
    public double Darken
    {
        get { return (double)GetValue(DarkenProperty); }
        set { SetValue(DarkenProperty, value); }
    }

    public static readonly BindableProperty LightenProperty = BindableProperty.Create(
        nameof(Lighten),
        typeof(double),
        typeof(SkiaImage),
        0.2,
        propertyChanged: NeedChangeColorFIlter);

    /// <summary>
    /// For <see cref="AddEffect"/> Lighten: the share of white added, 0 = as it is, 1 = white. Default 0.2.
    /// </summary>
    public double Lighten
    {
        get { return (double)GetValue(LightenProperty); }
        set { SetValue(LightenProperty, value); }
    }

    public static readonly BindableProperty ContrastProperty = BindableProperty.Create(
        nameof(Contrast),
        typeof(double),
        typeof(SkiaImage),
        1.0,
        propertyChanged: NeedChangeColorFIlter);

    public double Contrast
    {
        get { return (double)GetValue(ContrastProperty); }
        set { SetValue(ContrastProperty, value); }
    }

    public static readonly BindableProperty BrightnessProperty = BindableProperty.Create(
        nameof(Brightness),
        typeof(double),
        typeof(SkiaImage),
        1.0,
        propertyChanged: NeedChangeColorFIlter);

    public double Brightness
    {
        get { return (double)GetValue(BrightnessProperty); }
        set { SetValue(BrightnessProperty, value); }
    }

    public static readonly BindableProperty GammaProperty = BindableProperty.Create(
        nameof(Gamma),
        typeof(double),
        typeof(SkiaImage),
        1.0,
        propertyChanged: NeedChangeColorFIlter);

    public double Gamma
    {
        get { return (double)GetValue(GammaProperty); }
        set { SetValue(GammaProperty, value); }
    }

    public static readonly BindableProperty BlurProperty = BindableProperty.Create(
        nameof(Blur),
        typeof(double),
        typeof(SkiaImage),
        0.0,
        propertyChanged: NeedChangeImageFilter);

    public double Blur
    {
        get { return (double)GetValue(BlurProperty); }
        set { SetValue(BlurProperty, value); }
    }

    public static readonly BindableProperty SaturationProperty = BindableProperty.Create(
        nameof(Saturation),
        typeof(double),
        typeof(SkiaImage),
        0.0,
        propertyChanged: NeedChangeColorFIlter);

    public double Saturation
    {
        get { return (double)GetValue(SaturationProperty); }
        set { SetValue(SaturationProperty, value); }
    }

    public static readonly BindableProperty InflateAmountProperty = BindableProperty.Create(
        nameof(InflateAmount),
        typeof(double),
        typeof(SkiaImage),
        0.0,
        propertyChanged: NeedDraw);

    public double InflateAmount
    {
        get { return (double)GetValue(InflateAmountProperty); }
        set { SetValue(InflateAmountProperty, value); }
    }

    public static readonly BindableProperty UseGradientProperty = BindableProperty.Create(
        nameof(UseGradient),
        typeof(bool),
        typeof(SkiaImage),
        false,
        propertyChanged: (bindable, oldvalue, newvalue) =>
        {
            if (bindable is SkiaImage control)
            {
                control._useGradient = (bool)newvalue;
                NeedDraw(bindable, oldvalue, newvalue);
            }
        });

    private bool _useGradient;

    /// <summary>
    /// Colors the image with a vertical gradient from <see cref="StartColor"/> (top) to <see cref="EndColor"/> (bottom),
    /// keeping the image alpha as the mask: the icon tint case. The gradient spans the visible part of the image.
    /// </summary>
    public bool UseGradient
    {
        get { return (bool)GetValue(UseGradientProperty); }
        set { SetValue(UseGradientProperty, value); }
    }

    public static readonly BindableProperty EraseChangedContentProperty = BindableProperty.Create(
        nameof(EraseChangedContent),
        typeof(bool),
        typeof(SkiaImage),
        false,
        propertyChanged: NeedDraw
    );

    /// <summary>
    /// Should we erase the existing image when another Source is set but wasn't applied yet (not loaded yet)
    /// </summary>
    public bool EraseChangedContent
    {
        get { return (bool)GetValue(EraseChangedContentProperty); }
        set { SetValue(EraseChangedContentProperty, value); }
    }

    public static readonly BindableProperty StartColorProperty = BindableProperty.Create(
        nameof(StartColor),
        typeof(Color),
        typeof(SkiaImage),
        Colors.DarkGray,
        propertyChanged: NeedDraw);

    /// <summary>
    /// Top color of the <see cref="UseGradient"/> gradient.
    /// </summary>
    public Color StartColor
    {
        get { return (Color)GetValue(StartColorProperty); }
        set { SetValue(StartColorProperty, value); }
    }

    public static readonly BindableProperty EndColorProperty = BindableProperty.Create(
        nameof(EndColor),
        typeof(Color),
        typeof(SkiaImage),
        Colors.Gray,
        propertyChanged: NeedDraw);

    /// <summary>
    /// Bottom color of the <see cref="UseGradient"/> gradient.
    /// </summary>
    public Color EndColor
    {
        get { return (Color)GetValue(EndColorProperty); }
        set { SetValue(EndColorProperty, value); }
    }

    public static readonly BindableProperty EffectBlendModeProperty = BindableProperty.Create(
        nameof(EffectBlendMode),
        typeof(SKBlendMode),
        typeof(SkiaImage),
        SKBlendMode.SrcIn,
        propertyChanged: NeedChangeColorFIlter);

    public SKBlendMode EffectBlendMode
    {
        get { return (SKBlendMode)GetValue(EffectBlendModeProperty); }
        set { SetValue(EffectBlendModeProperty, value); }
    }

    public static readonly BindableProperty HorizontalOffsetProperty = BindableProperty.Create(
        nameof(HorizontalOffset),
        typeof(double),
        typeof(SkiaImage),
        0.0,
        propertyChanged: NeedDraw);

    public double HorizontalOffset
    {
        get { return (double)GetValue(HorizontalOffsetProperty); }
        set { SetValue(HorizontalOffsetProperty, value); }
    }

    public static readonly BindableProperty VerticalOffsetProperty = BindableProperty.Create(
        nameof(VerticalOffset),
        typeof(double),
        typeof(SkiaImage),
        0.0,
        propertyChanged: NeedDraw);

    public double VerticalOffset
    {
        get { return (double)GetValue(VerticalOffsetProperty); }
        set { SetValue(VerticalOffsetProperty, value); }
    }

    public static readonly BindableProperty DrawWhenEmptyProperty = BindableProperty.Create(nameof(Tag),
        typeof(bool),
        typeof(SkiaImage),
        true, propertyChanged: NeedInvalidateMeasure);

    public bool DrawWhenEmpty
    {
        get { return (bool)GetValue(DrawWhenEmptyProperty); }
        set { SetValue(DrawWhenEmptyProperty, value); }
    }

    private static void OnSpriteSizeChanged(BindableObject bindable, object oldvalue, object newvalue)
    {
        if (bindable is SkiaImage control)
        {
            var w = (int)control.SpriteWidth;
            var h = (int)control.SpriteHeight;
            control._spriteCell = w > 0 && h > 0 ? new SKSizeI(w, h) : SKSizeI.Empty;
            NeedInvalidateMeasure(bindable, oldvalue, newvalue);
        }
    }

    /// <summary>
    /// Sprite cell size in source pixels, empty when the source is drawn whole.
    /// </summary>
    private SKSizeI _spriteCell;

    public static readonly BindableProperty SpriteHeightProperty = BindableProperty.Create(
        nameof(SpriteHeight),
        typeof(double),
        typeof(SkiaImage),
        0.0,
        propertyChanged: OnSpriteSizeChanged);

    /// <summary>
    /// Height of one sprite sheet cell in source pixels. With <see cref="SpriteWidth"/> above 0 the image shows
    /// only the cell picked by <see cref="SpriteIndex"/>, laid out by Aspect and alignment as if it were the whole image.
    /// </summary>
    public double SpriteHeight
    {
        get { return (double)GetValue(SpriteHeightProperty); }
        set { SetValue(SpriteHeightProperty, value); }
    }

    public static readonly BindableProperty SpriteWidthProperty = BindableProperty.Create(
        nameof(SpriteWidth),
        typeof(double),
        typeof(SkiaImage),
        0.0,
        propertyChanged: OnSpriteSizeChanged);

    /// <summary>
    /// Width of one sprite sheet cell in source pixels, see <see cref="SpriteHeight"/>.
    /// </summary>
    public double SpriteWidth
    {
        get { return (double)GetValue(SpriteWidthProperty); }
        set { SetValue(SpriteWidthProperty, value); }
    }

    public static readonly BindableProperty SpriteIndexProperty = BindableProperty.Create(
        nameof(SpriteIndex),
        typeof(int),
        typeof(SkiaImage),
        -1,
        propertyChanged: NeedDraw);

    /// <summary>
    /// Sprite sheet cell to draw when <see cref="SpriteWidth"/> and <see cref="SpriteHeight"/> are set. Cells are
    /// numbered from 0, left to right then top to bottom; partial cells at the right and bottom edges do not count.
    /// An index outside the sheet (the default -1 included) draws nothing.
    /// </summary>
    public int SpriteIndex
    {
        get { return (int)GetValue(SpriteIndexProperty); }
        set { SetValue(SpriteIndexProperty, value); }
    }

    #endregion

    public override bool CanDraw
    {
        get
        {
            if (Source == null)
            {
                return DrawWhenEmpty && base.CanDraw;
            }

            return base.CanDraw;
        }
    }

    bool _needClearBitmap;

    public virtual void ClearBitmap()
    {
        ImageBitmap = null;
        _needClearBitmap = true;
    }

    public virtual void OnError(string source)
    {
        HasError = true;
        Error?.Invoke(this, new ContentLoadedEventArgs(source));
        if (source != null && !IsDisposing && !IsDisposed)
        {
            _retrySource = source;
            SubscribeToCanReload();
            ImageRetries.Failed(source, this, RetryLoading);
        }
    }

    public virtual void OnSuccess(string source)
    {
        HasError = false;
        if (Interlocked.Exchange(ref _retrySource, null) is { } retried)
        {
            SkiaImageManager.Instance.CanReload -= OnCanReloadSource;
            ImageRetries.Loaded(retried);
        }
        else if (source != null)
            ImageRetries.Loaded(source); // controls waiting to retry this source take it now
        Success?.Invoke(this, new ContentLoadedEventArgs(source));
    }

    /// <summary>
    /// The source whose load failed and that this control still shows: retried by <see cref="RetryLoading"/>
    /// and reloaded when the network is back.
    /// </summary>
    string _retrySource;

    void LeaveRetry()
    {
        // taken once: the end of a load on a loader thread and a new source on another can both leave it
        if (Interlocked.Exchange(ref _retrySource, null) is not { } source)
            return;
        SkiaImageManager.Instance.CanReload -= OnCanReloadSource;
        ImageRetries.Leave(source, this);
    }

    /// <summary>
    /// Off the tree a failed image stops retrying; put back while still in error it tries once again.
    /// </summary>
    public override void OnParentChanged(IDrawnBase newvalue, IDrawnBase oldvalue)
    {
        base.OnParentChanged(newvalue, oldvalue);
        lock (_sourceLock)
        {
            if (newvalue == null)
                LeaveRetry();
            else if (oldvalue == null && HasError && _retrySource == null && _currentSource != null
                     && !IsDisposing && !IsDisposed)
                SetImageSourceLocked(_currentSource);
        }
    }

    /// <summary>
    /// A retry is due: the control loads its source again when it still shows that source with an error.
    /// </summary>
    internal bool RetryNow(string source)
    {
        lock (_sourceLock)
        {
            // the control still shows that source with an error: a source change takes the same lock
            if (!HasError || IsDisposing || IsDisposed || _retrySource != source || _currentSource == null
                || FrameworkImageSourceConverter.ConvertToString(_currentSource) != source)
                return false;
            SetImageSourceLocked(_currentSource);
            return true;
        }
    }

    protected virtual void SubscribeToCanReload()
    {
        SkiaImageManager.Instance.CanReload -= OnCanReloadSource;
        SkiaImageManager.Instance.CanReload += OnCanReloadSource;
    }

    private void OnCanReloadSource(object sender, EventArgs e)
    {
        lock (_sourceLock)
        {
            if (HasError && !IsDisposing && !IsDisposed && _currentSource != null)
                SetImageSourceLocked(_currentSource);
        }
    }

    /// <summary>
    /// True when loading failed.
    /// </summary>
    public bool HasError
    {
        get => _hasError;
        protected set
        {
            if (value == _hasError) return;
            _hasError = value;
            OnPropertyChanged();
        }
    }

    public event EventHandler<ContentLoadedEventArgs> Error;
    public event EventHandler<ContentLoadedEventArgs> Success;

    #region RENDERiNG

    /// <summary>
    /// Reusing this
    /// </summary>
    protected SKPaint ImagePaint;

    /// <summary>
    /// Reusing this
    /// </summary>
    public SKImageFilter PaintImageFilter;
    private SKImageFilter _lastImagePaintImageFilter;

    //will reuse
    SKPath _preparedClipBounds = null;

    /// <summary>
    /// Reusing this
    /// </summary>
    protected SKColorFilter PaintColorFilter;
    private SKColorFilter _lastImagePaintColorFilter;

    protected bool NeedInvalidateImageFilter { get; set; }

    public virtual void InvalidateImageFilter()
    {
        NeedInvalidateImageFilter = true;
    }

    protected bool NeedInvalidateColorFilter { get; set; }

    public virtual void InvalidateColorFilter()
    {
        NeedInvalidateColorFilter = true;
    }

    protected override void Paint(DrawingContext ctx)
    {
        base.Paint(ctx);

        var source = LoadedSource;

        if (ImagePaint == null)
        {
            ImagePaint = new()
            {
                IsAntialias = true,
                IsDither = IsDistorted,
                //FilterQuality = SKFilterQuality.Medium
            };
        }

        if (NeedInvalidateImageFilter)
        {
            NeedInvalidateImageFilter = false;
            //var d = PaintImageFilter;
            PaintImageFilter = null;
            // do NOT reset _lastImagePaintImageFilter — guard detects (oldRef != null) and fires correctly
            //d?.Dispose(); //might be used in double buffered!
        }

        if (NeedInvalidateColorFilter)
        {
            NeedInvalidateColorFilter = false;
            //var d = PaintColorFilter;
            PaintColorFilter = null;
            // do NOT reset _lastImagePaintColorFilter — guard detects (oldRef != null) and fires correctly
            //d?.Dispose(); //might be used in double buffered!
        }

        if (source != null && !CheckIsGhost())
        {
            //ImageFilter
            if (PaintImageFilter == null && Blur > 0)
            {
                PaintImageFilter = SKImageFilter.CreateBlur((float)Blur, (float)Blur, SKShaderTileMode.Mirror);
            }

            ImagePaint.GuardImageFilter(ref _lastImagePaintImageFilter, PaintImageFilter);


            //ColorFilter
            if (PaintColorFilter == null)
            {
                PaintColorFilter = AddEffect switch
                {
                    SkiaImageEffect.Tint when ColorTint != Colors.Transparent
                        => SkiaImageEffects.Tint(ColorTint, EffectBlendMode),

                    SkiaImageEffect.Recolor when ColorTint != Colors.Transparent
                        => SkiaImageEffects.Recolor(ColorTint, (float)Contrast),

                    SkiaImageEffect.Darken when Darken != 0.0
                        => SkiaImageEffects.Darken((float)Darken),

                    SkiaImageEffect.BlackAndWhite
                        => SkiaImageEffects.Grayscale(),

                    SkiaImageEffect.Grayscale
                        => SkiaImageEffects.Grayscale2(),

                    SkiaImageEffect.Pastel
                        => SkiaImageEffects.Pastel(),

                    SkiaImageEffect.Lighten when Lighten != 0.0
                        => SkiaImageEffects.Lighten((float)Lighten),

                    SkiaImageEffect.Sepia
                        => SkiaImageEffects.Sepia(),

                    SkiaImageEffect.InvertColors
                        => SkiaImageEffects.InvertColors(),

                    SkiaImageEffect.Gamma when Gamma >= 0
                        => SkiaImageEffects.Gamma((float)Gamma),

                    SkiaImageEffect.Contrast when Contrast >= 1.0
                        => SkiaImageEffects.Contrast((float)Contrast),

                    SkiaImageEffect.Saturation when Saturation >= 0
                        => SkiaImageEffects.Saturation((float)Saturation),

                    SkiaImageEffect.Brightness when Brightness >= 1.0
                        => SkiaImageEffects.Brightness((float)Brightness - 1f), // 1 = as it is

                    SkiaImageEffect.TSL when BackgroundColor != Colors.Transparent
                        => SkiaImageEffects.TintSL(BackgroundColor, (float)Saturation, (float)Brightness,
                            this.EffectBlendMode),

                    SkiaImageEffect.HSL when BackgroundColor != Colors.Transparent
                        => SkiaImageEffects.HSL((float)Gamma, (float)Saturation, (float)Brightness,
                            this.EffectBlendMode),

                    _ => null
                };
            }

            ImagePaint.GuardColorFilter(ref _lastImagePaintColorFilter, PaintColorFilter);

            TransformAspect stretch = Aspect;
            DrawImageAlignment horizontal = HorizontalAlignment;
            DrawImageAlignment vertical = VerticalAlignment;

            if (ClipSource)
            {
                _preparedClipBounds ??= new SKPath();
                _preparedClipBounds.Reset();
                _preparedClipBounds.AddRect(ctx.Destination);
                var restore = ctx.Context.Canvas.Save();
                ClipSmart(ctx.Context.Canvas, _preparedClipBounds);

                DrawSource(ctx, source, stretch, horizontal, vertical, ImagePaint);

                ctx.Context.Canvas.RestoreToCount(restore);
            }
            else
            {
                DrawSource(ctx, source, stretch, horizontal, vertical, ImagePaint);
            }
        }
    }

    public bool ClipSource = true;
    object lockDraw = new();
    private bool _hasError;
    private RescaledBitmap _scaledSource;
    private LoadedImageSource _loadedSource;

    public virtual void LoadSourceIfNeeded()
    {
        if (LoadSourceOnFirstDraw)
        {
            var action = LoadSource;
            if (action != null)
            {
                LoadSource = null;
                Tasks.StartDelayedAsync(TimeSpan.FromMilliseconds(1), async () => { await Task.Run(action); });
            }
        }
    }

    public override void Invalidate()
    {
        base.Invalidate();

        Update();
    }

    /// <summary>
    /// returns whether should abort pipeline
    /// </summary>
    /// <returns></returns>
    protected virtual bool SwapSources(float scale)
    {
        LoadSourceIfNeeded();

        var apply = ApplyNewSource;

        if (apply != null && apply != LoadedSource || _needClearBitmap)
        {
            ApplyNewSource = null;
            var kill = LoadedSource;
            LoadedSource = apply; //eventually clears bitmap
            _needClearBitmap = false;
            if (apply != null)
            {
                var source = LoadedSource;
                {
                    if (kill != null)
                    {
                        if (SkiaImageManager.ReuseBitmaps)
                            kill.Bitmap = null;
                        DisposeObject(kill);
                    }

                    if (NeedAutoSize)
                    {
                        Invalidate(); //resize on next frame
                        if (LoadedSource == null)
                            return true;
                    }

                    if (DrawingRect == SKRect.Empty || source == null)
                    {
                        NeedMeasure = true;
                    }
                    else
                    {
                        //fast insert new image into presized rect
                        var size = GetDrawnSize(source);
                        SetAspectScale(size.Width, size.Height, DrawingRect, this.Aspect, scale);
                    }
                }
            }

            Update(); //gamechanger for doublebuffering and other complicated cases
        }

        return false;
    }

    protected override void Draw(DrawingContext context)
    {
        //until we implement 2-threads rendering this is needed for ImageDoubleBuffered cache rendering
        if (IsDisposing || IsDisposed)
            return;

        if (SwapSources(context.Scale))
            return;

        DrawUsingRenderObject(context, SizeRequest.Width, SizeRequest.Height);
    }

    protected override void OnLayoutChanged()
    {
        base.OnLayoutChanged();

        if (DrawingRect != SKRect.Empty && LoadSource != null)
        {
            var size = GetDrawnSize(LoadedSource);
            SetAspectScale(size.Width, size.Height, DrawingRect, this.Aspect, RenderingScale);
        }
    }

    public override void OnDisposing()
    {
        LeaveRetry();
        LastSource = null;
        CancelLoading?.Cancel();
        ClearBitmap();
        ImagePaint?.Dispose();
        PaintColorFilter?.Dispose();
        PaintImageFilter?.Dispose();
        _preparedClipBounds?.Dispose();
        LoadedSource?.Dispose();
        ImagePaint = null;
        PaintColorFilter = null;
        PaintImageFilter = null;
        LoadedSource = null;
        ScaledSource?.Dispose();
        ScaledSource = null;
        _fillShader?.Dispose();
        _fillShader = null;

        base.OnDisposing();
    }

    public SKPoint AspectScale { get; protected set; }

    public RescaledBitmap ScaledSource
    {
        get => _scaledSource;
        protected set { _scaledSource = value; }
    }

    public class RescaledBitmap : IDisposable
    {
        public SKBitmap Bitmap { get; set; }

        public SKImage _image;

        public SKImage Image
        {
            get
            {
                if (_image == null && Bitmap != null)
                {
                    _image = SKImage.FromBitmap(Bitmap);
                }

                return _image;
            }
        }

        public FilterQuality Quality { get; set; }

        public Guid Source { get; set; }

        public void Dispose()
        {
            Bitmap?.Dispose();
            _image?.Dispose();
        }
    }


    protected virtual void DrawSourceBitmap(DrawingContext ctx, SKBitmap bitmap, SKRect display, SKPaint paint, FilterQuality quality = FilterQuality.None)
    {
        if (quality != FilterQuality.None)
        {
            ctx.Context.Canvas.DrawBitmap(bitmap, display, SkiaSamplingOptions.GetSamplingOptions(quality, false), paint);
        }
        else
        {
            ctx.Context.Canvas.DrawBitmap(bitmap, display, paint);
        }
    }

    protected virtual void DrawSourceImage(DrawingContext ctx, SKImage image, SKRect display, SKPaint paint, FilterQuality quality = FilterQuality.None)
    {
        if (quality != FilterQuality.None)
        {
            ctx.Context.Canvas.DrawImage(image, display, SkiaSamplingOptions.GetSamplingOptions(quality, false), paint);
        }
        else
        {
            ctx.Context.Canvas.DrawImage(image, display, paint);
        }
    }

    /// <summary>
    /// Draws the loaded picture into its place, resized with RescalingQuality.
    /// </summary>
    protected virtual void DrawSource(
        DrawingContext ctx,
        LoadedImageSource source,
        TransformAspect stretch,
        DrawImageAlignment horizontal = DrawImageAlignment.Center,
        DrawImageAlignment vertical = DrawImageAlignment.Center,
        SKPaint paint = null)
    {
        try
        {
            if (AspectScale == SKPoint.Empty)
            {
                throw new ApplicationException("AspectScale is not set");
            }

            var dest = ctx.Destination;
            var scale = ctx.Scale;

            var aspectScaleX = AspectScale.X * (float)(ZoomX);
            var aspectScaleY = AspectScale.Y * (float)(ZoomY);

            var drawn = GetDrawnSize(source);

            SKRect display = CalculateDisplayRect(dest,
                aspectScaleX * drawn.Width, aspectScaleY * drawn.Height,
                horizontal, vertical);

            display.Inflate(new SKSize((float)InflateAmount, (float)InflateAmount));
            display.Offset((float)Math.Round(scale * HorizontalOffset), (float)Math.Round(scale * VerticalOffset));

            DisplayRect = display;

            TextureScale = new(dest.Width / display.Width, dest.Height / display.Height);

            if (_spriteCell.Width > 0 || stretch == TransformAspect.Tile || _useGradient)
            {
                DrawSourceRegion(ctx, source, display, stretch == TransformAspect.Tile, paint);
                return;
            }

            ReleaseFillShader();

            void DrawAsIs()
            {
                if (source.Bitmap != null)
                {
                    DrawSourceBitmap(ctx, source.Bitmap, display, paint, RescalingQuality);
                }
                else if (source.Image != null)
                {
                    DrawSourceImage(ctx, source.Image, display, paint, RescalingQuality);
                }
            }

            if (this.RescalingQuality != FilterQuality.None && CacheRescaledSource)
            {
                var targetWidth = (int)Math.Round(display.Width);
                var targetHeight = (int)Math.Round(display.Height);

                // Avoid rescaling if target size is very close to source size
                var sizeRatio = Math.Abs(targetWidth - source.Width) / (float)source.Width;
                if (sizeRatio < 0.05f) // Less than 5% difference
                {
                    // Skip rescaling for minimal size changes
                    DrawAsIs();
                    return;
                }

                if (ScaledSource == null
                    || ScaledSource.Source != source.Id
                    || ScaledSource.Quality != this.RescalingQuality
                    || RescaleSource && (ScaledSource.Bitmap.Width != targetWidth || ScaledSource.Bitmap.Height != targetHeight)
                    )
                {
                    SKBitmap bitmapToResize = null;
                    bool needsDispose = false;

                    if (source.Bitmap != null)
                    {
                        bitmapToResize = source.Bitmap;
                    }
                    else if (source.Image != null)
                    {
                        bitmapToResize = SKBitmap.FromImage(source.Image);
                        needsDispose = true;
                    }

                    if (bitmapToResize != null)
                    {
                        var targetSize = new SKSizeI(targetWidth, targetHeight);
                        bool isUpscaling = targetWidth > source.Width || targetHeight > source.Height;

                        SKBitmap resizedBmp = bitmapToResize.Resize(targetSize,
                            SkiaSamplingOptions.GetSamplingOptions(RescalingQuality, isUpscaling));

                        var kill = ScaledSource;

                        ScaledSource = new()
                        {
                            Source = source.Id,
                            Bitmap = resizedBmp,
                            Quality = RescalingQuality
                        };
                        kill?.Dispose();

                        if (needsDispose)
                        {
                            bitmapToResize.Dispose();
                        }
                    }
                }

                if (ScaledSource != null)
                {
                    DrawSourceBitmap(ctx, ScaledSource.Bitmap, display, paint);
                }
            }
            else
            {
                DrawAsIs();
            }
        }
        catch (Exception e)
        {
            Trace.WriteLine(e);
        }
    }

    /// <summary>
    /// Pixel size of what is drawn: the sprite cell when <see cref="SpriteWidth"/> and <see cref="SpriteHeight"/>
    /// are set, else the whole source. Aspect, alignment and auto-size all work from this size.
    /// </summary>
    protected SKSizeI GetDrawnSize(LoadedImageSource source)
    {
        return _spriteCell.Width > 0 ? _spriteCell : new SKSizeI(source.Width, source.Height);
    }

    /// <summary>
    /// Draws a sprite cell, the Tile aspect and the UseGradient tint. Runs only when one of them is set.
    /// Draws through an image shader of the drawn cell (no bleeding from neighbor cells when filtered),
    /// cached and rebuilt only when its inputs change.
    /// </summary>
    void DrawSourceRegion(DrawingContext ctx, LoadedImageSource source, SKRect display, bool tile, SKPaint paint)
    {
        var cell = new SKRectI(0, 0, source.Width, source.Height);
        if (_spriteCell.Width > 0)
        {
            var columns = source.Width / _spriteCell.Width;
            var count = columns * (source.Height / _spriteCell.Height);
            var index = SpriteIndex;
            if (index < 0 || index >= count)
            {
                return; // outside the sheet: nothing drawn
            }

            cell = SKRectI.Create(index % columns * _spriteCell.Width, index / columns * _spriteCell.Height,
                _spriteCell.Width, _spriteCell.Height);
        }

        // a rescaled copy of the whole source would be served as CachedImage to effects
        if (ScaledSource != null)
        {
            var kill = ScaledSource;
            ScaledSource = null;
            DisposeObject(kill);
        }

        var dest = ctx.Destination;
        var area = tile ? dest : display;
        if (area.IsEmpty)
        {
            return;
        }

        float gradientTop = 0, gradientBottom = 0;
        if (_useGradient)
        {
            // the gradient spans the visible part of the image
            var visible = tile ? dest : SKRect.Intersect(display, dest);
            if (visible.IsEmpty)
            {
                return;
            }

            gradientTop = visible.Top - display.Top;
            gradientBottom = visible.Bottom - display.Top;
        }

        // shader space starts at the display rect: moving the control alone keeps the shader
        var key = new FillShaderKey(source.Id, cell, tile, RescalingQuality,
            display.Width / cell.Width, display.Height / cell.Height,
            _useGradient, gradientTop, gradientBottom,
            _useGradient ? StartColor.ToSKColor() : SKColor.Empty,
            _useGradient ? EndColor.ToSKColor() : SKColor.Empty);

        if (_fillShader == null || key != _fillShaderKey)
        {
            ReleaseFillShader();
            _fillShader = CreateFillShader(source, key);
            _fillShaderKey = key;
        }

        if (_fillShader == null)
        {
            return;
        }

        paint ??= ImagePaint ??= new SKPaint { IsAntialias = true };
        paint.Shader = _fillShader;

        var canvas = ctx.Context.Canvas;
        var restore = canvas.Save();
        canvas.Translate(display.Left, display.Top);
        area.Offset(-display.Left, -display.Top);
        canvas.DrawRect(area, paint);
        canvas.RestoreToCount(restore);

        paint.Shader = null;
    }

    private readonly record struct FillShaderKey(Guid Source, SKRectI Cell, bool Tile, FilterQuality Quality,
        float ScaleX, float ScaleY, bool Gradient, float GradientTop, float GradientBottom, SKColor Start, SKColor End);

    private FillShaderKey _fillShaderKey;
    private SKShader _fillShader;

    static SKShader CreateFillShader(LoadedImageSource source, in FillShaderKey key)
    {
        var cell = key.Cell;
        var whole = cell.Left == 0 && cell.Top == 0 && cell.Width == source.Width && cell.Height == source.Height;

        SKImage drawn = source.Image;
        SKImage owned = null;
        if (drawn != null)
        {
            if (!whole)
            {
                drawn = owned = drawn.Subset(cell);
            }
        }
        else if (source.Bitmap != null)
        {
            if (whole)
            {
                drawn = owned = SKImage.FromBitmap(source.Bitmap);
            }
            else
            {
                // copies the cell only, not the whole sheet
                using var part = new SKBitmap();
                if (source.Bitmap.ExtractSubset(part, cell))
                {
                    drawn = owned = SKImage.FromBitmap(part);
                }
            }
        }

        using (owned)
        {
            if (drawn == null)
            {
                return null;
            }

            return CreateFillShader(drawn, key);
        }
    }

    static SKShader CreateFillShader(SKImage drawn, in FillShaderKey key)
    {
        var mode = key.Tile ? SKShaderTileMode.Repeat : SKShaderTileMode.Clamp;
        var shader = drawn.ToShader(mode, mode, SkiaSamplingOptions.GetSamplingOptions(key.Quality),
            SKMatrix.CreateScale(key.ScaleX, key.ScaleY));

        if (!key.Gradient)
        {
            return shader;
        }

        using (shader)
        using (var gradient = SKShader.CreateLinearGradient(new SKPoint(0, key.GradientTop), new SKPoint(0, key.GradientBottom),
                   new[] { key.Start, key.End }, SKShaderTileMode.Clamp))
        {
            // SrcIn: gradient colors, image alpha
            return SKShader.CreateBlend(SKBlendMode.SrcIn, shader, gradient);
        }
    }

    void ReleaseFillShader()
    {
        if (_fillShader != null)
        {
            DisposeObject(_fillShader);
            _fillShader = null;
        }
    }

    /// <summary>
    /// The viewport scaled source will be rendered into, can be different from the control output area. Will raise DisplayRectChanged event.
    /// </summary>
    SKRect _displayRect;
    public SKRect DisplayRect
    {
        get => _displayRect;
        set
        {
            if (_displayRect != value)
            {
                _displayRect = value;
                DisplayRectChanged?.Invoke(this, value);
            }
        }
    }

    public event EventHandler<SKRect> DisplayRectChanged;

    public SKPoint TextureScale { get; protected set; }
    public ScaledRect SourceImageSize { get; protected set; }

    protected virtual void SetAspectScale(int pxWidth, int pxHeight, SKRect dest, TransformAspect stretch, float scale)
    {
        var scaled = RescaleAspect(pxWidth, pxHeight, dest, stretch);

        SourceImageSize = ScaledRect.FromPixels(new SKRect(0, 0, pxWidth, pxHeight), scale);

        SourceWidth = SourceImageSize.Units.Width;
        SourceHeight = SourceImageSize.Units.Height;

        AspectScale = new SKPoint(scaled.X, scaled.Y);
    }

    protected override ScaledSize SetMeasuredAsEmpty(float scale)
    {
        AspectScale = SKPoint.Empty;

        return base.SetMeasuredAsEmpty(scale);
    }

    //public override void Arrange(SKRect destination, float widthRequest, float heightRequest, float scale)
    //{
    //    if (IsDisposed || !CanDraw)
    //        return;

    //    if (NeedMeasure)
    //    {
    //        var adjustedDestination = CalculateLayout(destination, widthRequest, heightRequest, scale);
    //        Measure(adjustedDestination.Width, adjustedDestination.Height, scale);
    //    }

    //    base.Arrange(destination, MeasuredSize.Units.Width, MeasuredSize.Units.Height, scale);
    //}

    public override bool AvoidRemeasuring(MeasureRequest request)
    {
        return request.IsSame && !NeedAutoSize;
    }

    public override ScaledSize OnMeasuring(float widthRequest, float heightRequest, float dscale)
    {
        //background measuring or invisible or self measure from draw because layout will never pass -1
        if (IsMeasuring || !CanDraw)
        {
            return MeasuredSize;
        }

        if (SwapSources(dscale))
            return MeasuredSize;

        var request = CreateMeasureRequest(widthRequest, heightRequest, dscale);
        if (AvoidRemeasuring(request))
        {
            return MeasuredSize;
        }

        if (request.WidthRequest == 0 || request.HeightRequest == 0)
        {
            InvalidateCacheWithPrevious();

            return SetMeasuredAsEmpty(request.Scale);
        }

        var widthConstraint = request.WidthRequest;
        var heightConstraint = request.HeightRequest;

        var drawnSize = LoadedSource != null ? GetDrawnSize(LoadedSource) : SKSizeI.Empty;

        if ((float.IsInfinity(widthConstraint) || float.IsInfinity(heightConstraint)) && LoadedSource != null)
        {
            var aspect = drawnSize.Width / (double)drawnSize.Height;
            if (widthConstraint > 0)
            {
                heightConstraint = (float)(widthConstraint / aspect);

                // the picture's proportions set the height only when the app did not
                if (SizeRequest.Height >= 0)
                {
                    heightConstraint = Math.Max(heightConstraint,
                        (float)(SizeRequest.Height * request.Scale + GetMarginsInPixels(request.Scale).VerticalThickness));
                }
            }
            else if (heightConstraint > 0)
            {
                widthConstraint = (float)(heightConstraint * aspect);
            }
        }

        if (widthConstraint < 0 || heightConstraint < 0)
        {
            //set auto-size from image using newly image dimensions
            //this is the case of one dimension being Fill or explicit and the other being Auto (-1)
            if (LoadedSource != null && (widthConstraint > 0 || heightConstraint > 0))
            {
                var aspect = drawnSize.Width / (double)drawnSize.Height;
                if (widthConstraint > 0)
                {
                    heightConstraint = (float)(widthConstraint / aspect);
                }
                else if (heightConstraint > 0)
                {
                    widthConstraint = (float)(heightConstraint * aspect);
                }
                //Invalidate(); //remeasure us - disabled works superfine so far!!!
            }
            else
            {
                //not setting NeedMeasure=false; to force remeasurement on next frame
                AspectScale = SKPoint.Empty;

                return ScaledSize.Default;
                //return ScaledSize.FromPixels(0, 0, request.Scale);
            }
        }

        if (widthConstraint == 0 || heightConstraint == 0)
        {
            InvalidateCacheWithPrevious();

            return SetMeasuredAsEmpty(request.Scale);
        }

        var constraints = GetMeasuringConstraints(new(widthConstraint, heightConstraint, request.Scale));

        //we measured no children, simulated !
        ContentSize = ScaledSize.FromPixels(constraints.Content.Width, constraints.Content.Height, request.Scale);

        //return SetMeasuredAdaptToContentSize(constraints, request.Scale);

        var width = AdaptWidthConstraintToContentRequest(constraints, ContentSize.Pixels.Width,
            HorizontalOptions.Expands);
        var height =
            AdaptHeightConstraintToContentRequest(constraints, ContentSize.Pixels.Height, VerticalOptions.Expands);

        if (LoadedSource != null)
        {
            try
            {
                SetAspectScale(drawnSize.Width, drawnSize.Height, constraints.Content, this.Aspect,
                    request.Scale);

                if (NeedAutoHeight)
                {
                    var newValue = SourceImageSize.Pixels.Height * this.AspectScale.Y;
                    height = AdaptHeightConstraintToContentRequest(constraints, newValue, VerticalOptions.Expands);
                }

                if (NeedAutoWidth)
                {
                    var newValue = SourceImageSize.Pixels.Width * this.AspectScale.X;
                    width = AdaptWidthConstraintToContentRequest(constraints, newValue, HorizontalOptions.Expands);
                }
            }
            catch (Exception e)
            {
                Super.Log(e);
                AspectScale = SKPoint.Empty;
            }
        }
        else
        {
            AspectScale = SKPoint.Empty;
        }

        return SetMeasured(width, height, false, false, request.Scale);
    }

    public override void InvalidateInternal()
    {
        base.InvalidateInternal();

        AspectScale = SKPoint.Empty;
    }

    #endregion

    /// <summary>
    /// From current set Source in points
    /// </summary>
    public float SourceWidth { get; protected set; }

    /// <summary>
    /// From current set Source in points
    /// </summary>
    public float SourceHeight { get; protected set; }

    protected virtual SKRect CalculateDisplayRect(SKRect dest,
        float destWidth, float destHeight,
        DrawImageAlignment horizontal, DrawImageAlignment vertical)
    {
        float x = 0;
        float y = 0;

        switch (horizontal)
        {
            case DrawImageAlignment.Center:
                x = (dest.Width - destWidth) / 2.0f;
                break;

            case DrawImageAlignment.Start:
                break;

            case DrawImageAlignment.End:
                x = dest.Width - destWidth;
                break;
        }

        switch (vertical)
        {
            case DrawImageAlignment.Center:
                y = (dest.Height - destHeight) / 2.0f;
                break;

            case DrawImageAlignment.Start:
                break;

            case DrawImageAlignment.End:
                y = dest.Height - destHeight;
                break;
        }

        x += dest.Left;
        y += dest.Top;

        return new SKRect(x, y, x + destWidth, y + destHeight);
    }
}

/// <summary>
/// Retries of failed image loads (<see cref="SkiaImage.RetryLoading"/>): one timer per source, shared by every
/// control showing it with an error. Same rules in DrawnUI for Rust and DrawnUi.React.
/// </summary>
static class ImageRetries
{
    sealed class Entry
    {
        public int Done;
        public System.Threading.Timer Timer;
        public readonly HashSet<SkiaImage> Controls = new();
        public readonly HashSet<SkiaImage> Out = new();
    }

    static readonly Dictionary<string, Entry> Entries = new();
    static readonly object Lock = new();

    /// <summary>The wait before try <paramref name="done"/> + 1: 1 s, 4 s, 15 s, then 15 s.</summary>
    internal static int DelayMs(int done) => done switch { 0 => 1000, 1 => 4000, _ => 15000 };

    internal static int Count
    {
        get { lock (Lock) return Entries.Count; }
    }

    public static void Failed(string source, SkiaImage control, int retries)
    {
        lock (Lock)
        {
            if (!Entries.TryGetValue(source, out var entry))
                Entries[source] = entry = new Entry();
            entry.Out.Remove(control);
            if (retries < 0 || entry.Done < retries)
                entry.Controls.Add(control);
            if (entry.Controls.Count == 0)
            {
                if (entry.Out.Count == 0)
                    Drop(source, entry);
                return;
            }
            entry.Timer ??= new System.Threading.Timer(_ => Due(source), null, DelayMs(entry.Done), Timeout.Infinite);
        }
    }

    static void Due(string source)
    {
        SkiaImage[] controls;
        lock (Lock)
        {
            if (!Entries.TryGetValue(source, out var entry))
                return;
            entry.Timer?.Dispose();
            entry.Timer = null;
            entry.Done++;
            controls = entry.Controls.ToArray();
            entry.Controls.Clear();
            foreach (var control in controls)
                entry.Out.Add(control);
        }

        foreach (var control in controls)
        {
            if (!control.RetryNow(source))
                Leave(source, control);
        }
    }

    public static void Leave(string source, SkiaImage control)
    {
        lock (Lock)
        {
            if (!Entries.TryGetValue(source, out var entry))
                return;
            entry.Controls.Remove(control);
            entry.Out.Remove(control);
            if (entry.Controls.Count == 0 && entry.Out.Count == 0)
                Drop(source, entry);
        }
    }

    /// <summary>The source loaded: controls still waiting for its retry take it now (from the cache).</summary>
    public static void Loaded(string source)
    {
        SkiaImage[] waiting;
        lock (Lock)
        {
            if (!Entries.TryGetValue(source, out var entry))
                return;
            waiting = entry.Controls.ToArray();
            Drop(source, entry);
        }

        foreach (var control in waiting)
            control.RetryNow(source);
    }

    static void Drop(string source, Entry entry)
    {
        entry.Timer?.Dispose();
        Entries.Remove(source);
    }
}
