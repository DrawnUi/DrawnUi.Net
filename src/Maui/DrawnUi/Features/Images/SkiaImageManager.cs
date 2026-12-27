using System.Collections.Concurrent;
using DrawnUi.Features.Images;
using DrawnUi.Infrastructure.Xaml;
using EasyCaching.Core;

namespace DrawnUi.Draw;

public partial class SkiaImageManager : IDisposable
{

    #region HELPERS

    /// <summary>
    /// Preloads an image from the given source.
    /// </summary>
    /// <param name="source">The image source to preload</param>
    public virtual async Task PreloadImage(ImageSource source, CancellationTokenSource cancel = default)
    {
        CancellationTokenSource localCancel = null;
        try
        {
            if (cancel == null)
            {
                localCancel = new CancellationTokenSource();
                cancel = localCancel;
            }

            if (source != null && !cancel.IsCancellationRequested)
            {
                await Preload(source, cancel);
            }
        }
        catch (Exception e)
        {
            Super.Log(e);
        }
        finally
        {
            localCancel?.Dispose();
        }
    }

    public virtual async Task PreloadImage(string source, CancellationTokenSource cancel = default)
    {
        CancellationTokenSource localCancel = null;
        try
        {
            if (cancel == null)
            {
                localCancel = new CancellationTokenSource();
                cancel = localCancel;
            }

            if (!string.IsNullOrEmpty(source) && !cancel.IsCancellationRequested)
            {
                await Preload(FrameworkImageSourceConverter.FromInvariantString(source), cancel);
            }
        }
        catch (Exception e)
        {
            Super.Log(e);
        }
        finally
        {
            localCancel?.Dispose();
        }
    }

    /// <summary>
    /// Loads the images into the cache at <see cref="LoadPriority.Low"/>, all queued at once.
    /// </summary>
    public virtual Task PreloadImages(IList<string> list, CancellationTokenSource cancel = default)
        => PreloadImages(list, LoadPriority.Low, cancel);

    /// <summary>
    /// Loads the images into the cache at the given priority, all queued at once: network loads run
    /// <see cref="MaxParallelLoads"/> at a time. Completes when every image is loaded or failed.
    /// </summary>
    public virtual async Task PreloadImages(IList<string> list, LoadPriority priority, CancellationTokenSource cancel = default)
    {
        CancellationTokenSource localCancel = null;
        try
        {
            if (cancel == null)
            {
                localCancel = new CancellationTokenSource();
                cancel = localCancel;
            }

            if (list.Count > 0 && !cancel.IsCancellationRequested)
            {
                var tasks = new List<Task>();
                foreach (var source in list)
                {
                    if (!cancel.IsCancellationRequested)
                    {
                        tasks.Add(Preload(source, cancel, priority));
                    }
                }

                if (tasks.Count > 0)
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
                    var task = Task.WhenAll(tasks);

                    try
                    {
                        // Either await completion or cancellation
                        await task.WaitAsync(cts.Token);
                    }
                    catch (OperationCanceledException) when (cts.Token.IsCancellationRequested)
                    {
                        // Expected cancellation, just return
                    }
                }
            }
        }
        catch (Exception e)
        {
            Super.Log(e);
        }
        finally
        {
            localCancel?.Dispose();
        }
    }


    public virtual async Task PreloadBanners<T>(IList<T> list, CancellationTokenSource cancel = default) where T : IHasBanner
    {
        CancellationTokenSource localCancel = null;
        try
        {
            if (cancel == null)
            {
                localCancel = new CancellationTokenSource();
                cancel = localCancel;
            }

            if (list.Count > 0 && !cancel.IsCancellationRequested)
            {
                var tasks = new List<Task>();
                foreach (var item in list)
                {
                    if (!cancel.IsCancellationRequested)
                    {
                        item.BannerPreloadOrdered = true;
                        tasks.Add(Preload(item.Banner, cancel));
                    }
                }

                if (tasks.Count > 0)
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
                    var task = Task.WhenAll(tasks);

                    try
                    {
                        // Either await completion or cancellation
                        await task.WaitAsync(cts.Token);
                    }
                    catch (OperationCanceledException) when (cts.Token.IsCancellationRequested)
                    {
                        // Expected cancellation, just return
                    }
                }
            }
        }
        catch (Exception e)
        {
            Super.Log(e);
        }
        finally
        {
            localCancel?.Dispose();
        }
    }


    #endregion

    /// <summary>
    /// Normally we load local images in a synchronous manner, and remote in async one. Set this to true if you want to load load images async too.
    /// </summary>
    public static bool LoadLocalAsync = false;

    /// <summary>
    /// On by default: images on the same source share the one decoded SKBitmap the cache holds (one copy in memory
    /// for any number of controls). SkiaImage never disposes or edits that shared bitmap. Code of your own that
    /// takes bitmaps from this manager (LoadImageAsync, LoadImageManagedAsync, GetFromCache) gets the shared one too:
    /// do not dispose or draw into it, or set this to false so every caller gets its own copy.
    /// </summary>
    public static bool ReuseBitmaps = true;

    /// <summary>
    /// Caching provider setting
    /// </summary>
    public static int CacheLongevitySecs = 1800; //30mins

    /// <summary>
    /// Convention for local files saved in native platform. Shared resources from Resources/Raw/ do not need this prefix.
    /// </summary>
    public static string NativeFilePrefix = "file://";

    public event EventHandler CanReload;

    private readonly IEasyCachingProvider _cachingProvider;

    public static bool LogEnabled = false;

    public static void TraceLog(string message)
    {
        if (LogEnabled)
        {
#if WINDOWS
			Trace.WriteLine(message);
#else
            Console.WriteLine("*******************************************");
            Console.WriteLine(message);
#endif
        }
    }

    static SkiaImageManager _instance;
    private static int _loadingTasksCount;
    private static int _queuedTasksCount;

    public static SkiaImageManager Instance
    {
        get
        {
            if (_instance == null)
                _instance = new SkiaImageManager();

            return _instance;
        }
    }

    public static bool UseCache { get; set; } = true;

    public SkiaImageManager()
    {
        if (UseCache)
        {
            var factory = Super.Services.GetService<IEasyCachingProviderFactory>();
            _cachingProvider = factory.GetCachingProvider("skiaimages");
        }

        var connected = Connectivity.Current.NetworkAccess;
        if (connected != NetworkAccess.Internet
            && connected != NetworkAccess.ConstrainedInternet)
        {
            IsOffline = true;
        }

        Tasks.StartDelayed(TimeSpan.FromMilliseconds(100), () =>
        {
            LaunchProcessQueue();
        });
    }

    /// <summary>
    /// How many network image loads run at once; the others wait in line by <see cref="LoadPriority"/>.
    /// Local files are not limited. Applies from the next load.
    /// </summary>
    public static int MaxParallelLoads { get; set; } = DefaultMaxParallelLoads();

    static int DefaultMaxParallelLoads()
    {
#if IOS
        if (DeviceInfo.DeviceType == DeviceType.Virtual)
        {
            return 5;
        }
#endif

#if ANDROID
        //since we dont use http factory on android..
        //Android HTTP Connection Pool: Default limit is ~5 connections per host
        return 5;
#else
        return 10;
#endif
    }

    private readonly ImageLoadQueue semaphoreLoad = new(() => MaxParallelLoads);

    /// <summary>
    /// Network image loads running now, at most <see cref="MaxParallelLoads"/>.
    /// </summary>
    public int RunningCount => semaphoreLoad.RunningCount;

    /// <summary>
    /// Image loads not started yet: waiting in the queue or for a free network slot.
    /// </summary>
    public int QueuedCount
    {
        get
        {
            lock (lockObject)
                return _queue.Count + _heldForFling.Count + semaphoreLoad.QueuedCount;
        }
    }

    private readonly object lockObject = new object();

    private bool _isLoadingLocked;
    public bool IsLoadingLocked
    {
        get => _isLoadingLocked;
        set
        {
            if (_isLoadingLocked != value)
            {
                _isLoadingLocked = value;
            }
        }
    }


    public void CancelAll()
    {
        //lock (lockObject)
        {
            while (_queue.Count > 0)
            {
                if (_queue.TryDequeue(out var item, out LoadPriority priority))
                    item.Cancel.Cancel();
            }
            lock (lockObject)
            {
                foreach (var (item, _) in _heldForFling)
                    item.Cancel.Cancel();
                _heldForFling.Clear();
            }
        }
    }

    public record QueueItem : IDisposable
    {
        private readonly bool _ownsCancel;

        public QueueItem(ImageSource source, CancellationTokenSource cancel, TaskCompletionSource<SKBitmap> task, bool ownsCancel = false)
        {
            Source = source;
            Cancel = cancel;
            Task = task;
            _ownsCancel = ownsCancel;
        }

        public ImageSource Source { get; init; }
        public CancellationTokenSource Cancel { get; init; }
        public TaskCompletionSource<SKBitmap> Task { get; init; }

        /// <summary>
        /// Place in line for a network slot.
        /// </summary>
        public LoadPriority Priority { get; init; } = LoadPriority.Normal;

        /// <summary>
        /// Loaded for <see cref="SharedImageLoads"/>: the result is handed over uncopied, every request copies it.
        /// </summary>
        internal bool Shared { get; init; }

        /// <summary>
        /// The shared load's urgency: raised by a more urgent request for the same picture, it moves the load forward.
        /// </summary>
        internal LoadUrgency Urgency { get; init; }

        public void Dispose()
        {
            if (_ownsCancel)
            {
                Cancel?.Dispose();
            }
        }
    }

    private readonly SortedDictionary<LoadPriority, Queue<QueueItem>> _priorityQueue = new();

    // highest priority first: LoadPriority.High has the largest value
    private readonly PriorityQueue<QueueItem, LoadPriority> _queue = new(Comparer<LoadPriority>.Create((a, b) => b.CompareTo(a)));

    // network downloads taken off the queue during a fling, put back in order when it ends
    private readonly List<(QueueItem Item, LoadPriority Priority)> _heldForFling = new();

    private readonly ConcurrentDictionary<string, Task<SKBitmap>> _trackLoadingBitmapsUris = new();
    private readonly ConcurrentDictionary<string, ConcurrentStack<QueueItem>> _pendingLoadsLow = new();
    private readonly ConcurrentDictionary<string, ConcurrentStack<QueueItem>> _pendingLoadsNormal = new();
    private readonly ConcurrentDictionary<string, ConcurrentStack<QueueItem>> _pendingLoadsHigh = new();

    private ConcurrentDictionary<string, ConcurrentStack<QueueItem>> GetPendingLoadsDictionary(LoadPriority priority)
    {
        return priority switch
        {
            LoadPriority.Low => _pendingLoadsLow,
            LoadPriority.Normal => _pendingLoadsNormal,
            LoadPriority.High => _pendingLoadsHigh,
            _ => _pendingLoadsNormal,
        };
    }


    /// <summary>
    /// Direct load, without any queue or manager cache, for internal use. Please use LoadImageManagedAsync instead.
    /// </summary>
    /// <param name="source"></param>
    /// <param name="token"></param>
    /// <returns></returns>
    public virtual Task<SKBitmap> LoadImageAsync(ImageSource source, CancellationToken token)
    {
        return LoadImageOnPlatformAsync(source, token);
    }

    /// <summary>
    /// Uses queue and manager cache
    /// </summary>
    /// <param name="source"></param>
    /// <param name="token"></param>
    /// <returns></returns>
    public virtual Task<SKBitmap> LoadImageManagedAsync(ImageSource source, CancellationTokenSource token, LoadPriority priority = LoadPriority.Normal)
        => LoadManagedAsync(source, token, priority, false);

    private readonly SharedImageLoads _sharedLoads = new();

    /// <param name="keep">A preload: the load runs to the end even when every other request lets the picture go.</param>
    private Task<SKBitmap> LoadManagedAsync(ImageSource source, CancellationTokenSource token, LoadPriority priority, bool keep)
    {

        var tcs = new TaskCompletionSource<SKBitmap>();

        string uri = null;

        if (!source.IsEmpty)
        {
            if (source is UriImageSource sourceUri)
            {
                uri = sourceUri.Uri.ToString();
            }
            else
                if (source is FileImageSource sourceFile)
                {
                    uri = sourceFile.File;
                }
                else
                    if (source is ImageSourceResourceStream stream)
                    {
                        uri = stream.Url;
                    }

            // 1 Try to get from cache
            var cacheKey = GetCacheKey(uri);

            if (_cachingProvider != null && !string.IsNullOrEmpty(cacheKey))
            {
                var cachedBitmap = _cachingProvider.Get<SKBitmap>(cacheKey);
                if (cachedBitmap.HasValue)
                {
                    if (ReuseBitmaps)
                    {
                        tcs.TrySetResult(cachedBitmap.Value);
                    }
                    else
                    {
                        tcs.TrySetResult(cachedBitmap.Value.Copy());
                    }
                    TraceLog($"ImageLoadManager: Returning cached bitmap for UriImageSource {uri}");

                    //if (pendingLoads.Any(x => x.Value.Count != 0))
                    //{
                    //    RunProcessQueue();
                    //}

                    return tcs.Task;
                }
            }
            TraceLog($"ImageLoadManager: Not found cached UriImageSource {uri}");

            // 2 put to queue
            var tuple = new QueueItem(source, token, tcs) { Priority = priority };

            if (uri == null)
            {
                //no queue, maybe stream
                TraceLog($"ImageLoadManager: DIRECT ExecuteLoadTask !!!");
                Tasks.StartDelayedAsync(TimeSpan.FromMicroseconds(1), async () =>
                {
                    await ExecuteLoadTask(tuple);
                });
            }
            else
            {
                // one load per picture, shared by every request for it: aborted only when the last one lets it go
                var wanted = token?.Token ?? CancellationToken.None;
                return SharedLoadCopy(token, _sharedLoads.Join(uri, (abort, urgency) =>
                {
                    var load = new TaskCompletionSource<SKBitmap>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var item = new QueueItem(source, abort, load) { Priority = priority, Shared = true, Urgency = urgency };
                    lock (lockObject)
                    {
                        _queue.Enqueue(item, urgency.Follow(raised => Requeue(item, raised)));
                    }
                    TraceLog($"ImageLoadManager: Enqueued {uri} (queue {_queue.Count})");
                    return load.Task;
                }, wanted, keep, priority));
            }
        }

        return tcs.Task;
    }

    // a load raised while still in the queue takes its new place; once dequeued it waits for a slot at its urgency
    void Requeue(QueueItem item, LoadPriority priority)
    {
        lock (lockObject)
        {
            if (_queue.Remove(item, out _, out _, ReferenceEqualityComparer.Instance))
            {
                _queue.Enqueue(item, priority);
                return;
            }

            // held during a fling: it goes back to the queue at the raised priority
            var held = _heldForFling.FindIndex(x => ReferenceEquals(x.Item, item));
            if (held >= 0)
                _heldForFling[held] = (item, priority);
        }
    }

    // the shared load hands one bitmap to every request: each gets its own copy unless bitmaps are reused
    async Task<SKBitmap> SharedLoadCopy(CancellationTokenSource token, Task<SKBitmap> shared)
    {
        SKBitmap bitmap;
        try
        {
            bitmap = await shared;
        }
        catch (OperationCanceledException) when (token != null && !token.IsCancellationRequested)
        {
            // CancelAll aborted the load under a request that still wanted it: the caller sees a cancel, not a failure
            token.Cancel();
            return null;
        }

        if (bitmap == null || ReuseBitmaps)
            return bitmap;
        return bitmap.Copy();
    }

    void LaunchProcessQueue()
    {
        Task.Run(async () =>
        {
            ProcessQueue();

        }).ConfigureAwait(false);
    }

#if (!ONPLATFORM)

    public static async Task<SKBitmap> LoadImageOnPlatformAsync(ImageSource source, CancellationToken cancel)
    {
        throw new NotImplementedException();
    }

#endif



    private async Task ExecuteLoadTask(QueueItem queueItem)
    {
        if (queueItem != null)
        {
            //do not limit local file loads
            bool useSemaphore = queueItem.Source is UriImageSource;
            bool slotTaken = false;
            var cancel = queueItem.Cancel?.Token ?? CancellationToken.None;

            try
            {
                if (useSemaphore)
                {
                    // a load let go while waiting leaves the line at once
                    if (queueItem.Urgency != null)
                        await semaphoreLoad.WaitAsync(queueItem.Urgency, cancel);
                    else
                        await semaphoreLoad.WaitAsync(queueItem.Priority, cancel);
                    slotTaken = true;
                }

                TraceLog($"ImageLoadManager: LoadImageOnPlatformAsync {queueItem.Source}");

                SKBitmap bitmap = await LoadImageOnPlatformAsync(queueItem.Source, cancel);

                if (bitmap != null && cancel.IsCancellationRequested)
                {
                    bitmap.Dispose(); // let go while loading: neither shown nor cached
                    bitmap = null;
                }

                // Add the loaded bitmap to the context cache
                if (bitmap != null)
                {
                    if (queueItem.Source is UriImageSource sourceUri)
                    {
                        string uri = sourceUri.Uri.ToString();
                        // Add the loaded bitmap to the cache
                        if (_cachingProvider != null)
                        {
                            _cachingProvider.Set(GetCacheKey(uri), bitmap, TimeSpan.FromSeconds(CacheLongevitySecs));
                            OnCached(GetCacheKey(uri), bitmap, CacheLongevitySecs);
                        }
                        TraceLog($"ImageLoadManager: Loaded bitmap for UriImageSource {uri}");
                        // Remove the Task from the loadingBitmaps dictionary now that we're done loading this image
                        _trackLoadingBitmapsUris.TryRemove(uri, out _);
                    }
                    else
                        if (queueItem.Source is FileImageSource sourceFile)
                        {
                            string uri = sourceFile.File;

                            // Add the loaded bitmap to the cache
                            if (_cachingProvider != null)
                            {
                                _cachingProvider.Set(GetCacheKey(uri), bitmap, TimeSpan.FromSeconds(CacheLongevitySecs));
                                OnCached(GetCacheKey(uri), bitmap, CacheLongevitySecs);
                            }

                            TraceLog($"ImageLoadManager: Loaded bitmap for FileImageSource {uri}");
                            // Remove the Task from the loadingBitmaps dictionary now that we're done loading this image
                            _trackLoadingBitmapsUris.TryRemove(uri, out _);
                        }

                    if (ReuseBitmaps || queueItem.Shared)
                    {
                        queueItem.Task.TrySetResult(bitmap);
                    }
                    else
                    {
                        queueItem.Task.TrySetResult(bitmap.Copy());
                    }

                    //process pending requests
                    string pendingUri = null;
                    if (queueItem.Source is UriImageSource pendingSourceUri)
                    {
                        pendingUri = pendingSourceUri.Uri.ToString();
                    }
                    else if (queueItem.Source is FileImageSource sourceFile)
                    {
                        pendingUri = sourceFile.File;
                    }

                    if (pendingUri != null)
                    {
                        foreach (LoadPriority priority in Enum.GetValues(typeof(LoadPriority)))
                        {
                            var pendingLoads = GetPendingLoadsDictionary((LoadPriority)priority);
                            if (pendingLoads.TryGetValue(pendingUri, out var stack))
                            {
                                QueueItem pendingQueueItem;
                                while (stack.TryPop(out pendingQueueItem))
                                {
                                    if (ReuseBitmaps)
                                    {
                                        pendingQueueItem.Task.TrySetResult(bitmap);
                                    }
                                    else
                                    {
                                        pendingQueueItem.Task.TrySetResult(bitmap.Copy());
                                    }
                                    // Optional: Log or handle the unpaused task
                                }
                                // Clean up the dictionary entry if the stack is empty
                                if (stack.IsEmpty)
                                {
                                    pendingLoads.TryRemove(pendingUri, out _);
                                }
                            }
                        }
                    }
                }
                else
                {
                    // canceled, or the image could not be loaded: a failure resolves to null, so the image reports Error
                    if (queueItem.Cancel?.IsCancellationRequested == true)
                        queueItem.Task.TrySetCanceled();
                    else
                        queueItem.Task.TrySetResult(null);

                    FreedQueuedItem(queueItem);
                    ReleasePendingLoads(GetQueuedUri(queueItem));
                }


            }
            catch (Exception ex)
            {
                //TraceLog($"ImageLoadManager: Exception {ex}");

                if (ex is OperationCanceledException || ex is System.Threading.Tasks.TaskCanceledException)
                {
                    queueItem.Task.TrySetCanceled();
                }
                else
                {
                    Super.Log(ex);
                    queueItem.Task.TrySetException(ex);
                }

                FreedQueuedItem(queueItem);
                ReleasePendingLoads(GetQueuedUri(queueItem));
            }
            finally
            {
                if (slotTaken)
                    semaphoreLoad.Release();

                queueItem.Dispose();
            }
        }
    }

    static string GetQueuedUri(QueueItem queueItem)
    {
        return queueItem.Source switch
        {
            UriImageSource sourceUri => sourceUri.Uri.ToString(),
            FileImageSource sourceFile => sourceFile.File,
            _ => null
        };
    }

    /// <summary>
    /// The load that owned <paramref name="uri"/> ended without a bitmap (cancelled: its SkiaImage
    /// was recycled or got another source, or it failed). Requests for the same uri that arrived
    /// meanwhile were parked behind it and only ever resolved by its success, so they would wait
    /// forever, and a caller blocking on one of them synchronously (LoadLocalAsync = false) froze
    /// the render thread for good. The first live one takes the load over, the others park behind it.
    /// </summary>
    void ReleasePendingLoads(string uri)
    {
        if (string.IsNullOrEmpty(uri))
            return;

        foreach (LoadPriority priority in Enum.GetValues(typeof(LoadPriority)))
        {
            var pendingLoads = GetPendingLoadsDictionary(priority);
            if (!pendingLoads.TryRemove(uri, out var stack))
                continue;

            QueueItem next = null;
            var rest = new List<QueueItem>();
            while (stack.TryPop(out var pending))
            {
                if (pending.Cancel?.IsCancellationRequested == true)
                {
                    pending.Task.TrySetCanceled();
                }
                else if (next == null)
                {
                    next = pending;
                }
                else
                {
                    rest.Add(pending);
                }
            }

            if (next == null)
                continue;

            _trackLoadingBitmapsUris[uri] = next.Task.Task;
            if (rest.Count > 0)
            {
                var again = pendingLoads.GetOrAdd(uri, _ => new ConcurrentStack<QueueItem>());
                foreach (var item in rest)
                    again.Push(item);
            }

            lock (lockObject)
            {
                _queue.Enqueue(next, priority);
            }

            TraceLog($"ImageLoadManager: load of {uri} ended without a bitmap, handed over to a pending request");
        }
    }

    void FreedQueuedItem(QueueItem queueItem)
    {
        if (queueItem.Source is UriImageSource sourceUri)
        {
            _trackLoadingBitmapsUris.TryRemove(sourceUri.Uri.ToString(), out _);
        }
        else
            if (queueItem.Source is FileImageSource sourceFile)
            {
                _trackLoadingBitmapsUris.TryRemove(sourceFile.File, out _);
            }
    }

    public bool IsDisposed { get; protected set; }

    private QueueItem GetPendingItemLoadsForPriority(LoadPriority priority)
    {
        var pendingLoads = GetPendingLoadsDictionary(priority);
        foreach (var pendingPair in pendingLoads)
        {
            if (pendingPair.Value != null)
            {
                if (pendingPair.Value.Count != 0 && pendingPair.Value.TryPop(out var nextTcs))
                {
                    TraceLog($"ImageLoadManager: [UNPAUSED] task for {pendingPair.Key}");

                    return nextTcs;
                }
            }
        }
        return null;
    }

    private async void ProcessQueue()
    {
        while (!IsDisposed)
        {
            try
            {
                if (IsLoadingLocked)
                {
                    // during a fling only network downloads wait; files, resources and disk-cached pictures keep
                    // loading, so rows coming into view show them at once
                    QueueItem local = null;
                    lock (lockObject)
                    {
                        while (local == null && _queue.TryDequeue(out var item, out var itemPriority))
                        {
                            if (item.Source is UriImageSource web && NeedsNetwork(web.Uri))
                                _heldForFling.Add((item, itemPriority));
                            else
                                local = item;
                        }
                    }

                    if (local == null)
                    {
                        await Task.Delay(50);
                        continue;
                    }

                    Tasks.StartDelayedAsync(TimeSpan.FromMicroseconds(1), async () =>
                    {
                        await ExecuteLoadTask(local);
                    });
                    continue;
                }

                lock (lockObject)
                {
                    if (_heldForFling.Count > 0)
                    {
                        foreach (var (item, itemPriority) in _heldForFling)
                            _queue.Enqueue(item, itemPriority);
                        _heldForFling.Clear();
                    }
                }

                var freeSlots = MaxParallelLoads - semaphoreLoad.RunningCount;
                QueueItem queueItem = GetPendingItemLoadsForPriority(LoadPriority.High);
                if (queueItem == null && freeSlots > 1)
                    queueItem = GetPendingItemLoadsForPriority(LoadPriority.Normal);
                if (queueItem == null && freeSlots > 7)
                    queueItem = GetPendingItemLoadsForPriority(LoadPriority.Low);

                // If we didn't find a task in pendingLoads, try the main queue.
                lock (lockObject)
                {
                    if (queueItem == null && _queue.TryDequeue(out queueItem, out LoadPriority priority))
                    {
                        //if (queueItem!=null)
                        //    TraceLog($"[DEQUEUE]: {queueItem.Source} (queue {_queue.Count})");
                    }
                }

                if (queueItem != null)
                {
                    //the only really async that works okay 
                    Tasks.StartDelayedAsync(TimeSpan.FromMicroseconds(1), async () =>
                    {
                        await ExecuteLoadTask(queueItem);
                    });
                }
                else
                {
                    await Task.Delay(50);
                }
            }
            catch (Exception e)
            {
                Super.Log(e);
            }
            finally
            {

            }

        }


    }


    /// <summary>
    /// Cache keys are slash-agnostic: "/media/x.png", "media/x.png" and "media\x.png" address the same entry.
    /// Absolute URLs (containing "://") are left untouched.
    /// </summary>
    private static string GetCacheKey(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri) || uri.Contains("://"))
        {
            return uri;
        }

        var normalized = uri.Replace('\\', '/');
        if (normalized.StartsWith('/') && !normalized.StartsWith("//", StringComparison.Ordinal))
        {
            normalized = normalized.TrimStart('/');
        }

        return normalized;
    }

    public void UpdateInCache(string uri, SKBitmap bitmap, int cacheLongevityMinutes)
    {
        if (_cachingProvider != null)
        {
            _cachingProvider.Set(GetCacheKey(uri), bitmap, TimeSpan.FromMinutes(cacheLongevityMinutes));
            OnCached(GetCacheKey(uri), bitmap, cacheLongevityMinutes * 60.0);
        }
    }

    /// <summary>
    /// Returns false if key already exists
    /// </summary>
    /// <param name="uri"></param>
    /// <param name="bitmap"></param>
    /// <param name="cacheLongevityMinutes"></param>
    /// <returns></returns>
    public bool AddToCache(string uri, SKBitmap bitmap, int cacheLongevitySecs)
    {
        uri = GetCacheKey(uri);
        if (_cachingProvider == null || _cachingProvider.Exists(uri))
            return false;

        _cachingProvider.Set(uri, bitmap, TimeSpan.FromSeconds(cacheLongevitySecs));
        OnCached(uri, bitmap, cacheLongevitySecs);
        return true;
    }

    /// <summary>
    /// Drops the image from the cache, so the next load reads it again. Returns false when it was not cached.
    /// </summary>
    public bool RemoveFromCache(string uri)
    {
        if (_cachingProvider == null || string.IsNullOrWhiteSpace(uri))
            return false;

        uri = GetCacheKey(uri);
        OnRemoved(uri);
        if (!_cachingProvider.Exists(uri))
            return false;

        _cachingProvider.Remove(uri);
        return true;
    }

    /// <summary>
    /// Return bitmap from cache if existing, respects the `ReuseBitmaps` flag.
    /// </summary>
    /// <param name="url"></param>
    /// <returns></returns>
    public SKBitmap GetFromCache(string url)
    {
        var bitmap = GetFromCacheInternal(url);
        if (bitmap != null)
            return ReuseBitmaps ? bitmap : bitmap.Copy();
        return null;
    }

    /// <summary>
    /// Used my manager for cache organization. You should use `GetFromCache` for custom controls instead.
    /// </summary>
    /// <param name="url"></param>
    /// <returns></returns>
    public SKBitmap GetFromCacheInternal(string url)
    {
        if (_cachingProvider == null)
        {
            return null;
        }

        var key = GetCacheKey(url);
        var bitmap = _cachingProvider.Get<SKBitmap>(key)?.Value;
        if (_dropping)
            return bitmap;
        if (bitmap != null)
            OnUsed(key);
        else
            bitmap = FindDropped(key);
        return bitmap;
    }

    /// <summary>
    /// Loads the image into the cache at <see cref="LoadPriority.Low"/>.
    /// </summary>
    public Task Preload(ImageSource source, CancellationTokenSource cts) => Preload(source, cts, LoadPriority.Low);

    /// <summary>
    /// Loads the image into the cache at the given priority.
    /// </summary>
    public async Task Preload(ImageSource source, CancellationTokenSource cts, LoadPriority priority)
    {
        if (source.IsEmpty)
        {
            TraceLog($"Preload: Empty source");
            return;
        }
        string uri = GetUriFromImageSource(source);

        if (string.IsNullOrEmpty(uri))
        {
            TraceLog($"Preload: Invalid source {uri}");
            return;
        }

        var cacheKey = GetCacheKey(uri);

        // Check if the image is already cached or being loaded
        if (_cachingProvider != null && _cachingProvider.Get<SKBitmap>(cacheKey).HasValue)
        {
            TraceLog($"Preload: Image already cached for Uri {uri}");
            return;
        }

        try
        {
            await LoadManagedAsync(source, cts, priority, true);
        }
        catch (Exception ex)
        {
            TraceLog($"Preload: Exception {ex}");
        }
    }

    public static string GetUriFromImageSource(ImageSource source)
    {
        if (source is UriImageSource uriSource)
        {
            return uriSource.Uri.ToString();
        }
        if (source is FileImageSource fileSource)
        {
            return fileSource.File;
        }
        if (source is ImageSourceResourceStream resourceStream)
        {
            return resourceStream.Url;
        }
        if (source is StreamImageSource)
        {
            return Guid.NewGuid().ToString();
        }
        return null;
    }

    public void Dispose()
    {
        IsDisposed = true;

        Connectivity.Current.ConnectivityChanged -= OnConnectivityChanged;
    }

    public bool IsOffline { get; protected set; }

    private void OnConnectivityChanged(object sender, ConnectivityChangedEventArgs e)
    {
        var connected = e.NetworkAccess;
        bool isOffline = connected != NetworkAccess.Internet
                        && connected != NetworkAccess.ConstrainedInternet;
        if (IsOffline && !isOffline)
        {
            CanReload?.Invoke(this, null);
        }
        IsOffline = isOffline;
    }

    public static async Task<SKBitmap> LoadFromFile(string filename, CancellationToken cancel)
    {

        try
        {
            cancel.ThrowIfCancellationRequested();

            SKBitmap bitmap = SkiaImageManager.Instance.GetFromCacheInternal(filename);
            if (bitmap != null)
            {
                TraceLog($"ImageLoadManager: Loaded local bitmap from cache {filename}");
                return bitmap;
            }

            TraceLog($"ImageLoadManager: Loading local {filename}");

            cancel.ThrowIfCancellationRequested();

            if (filename.SafeContainsInLower(SkiaImageManager.NativeFilePrefix))
            {
                var fullFilename = filename.Replace(SkiaImageManager.NativeFilePrefix, "", StringComparison.InvariantCultureIgnoreCase);
                using var stream = new FileStream(fullFilename, FileMode.Open);
                cancel.Register(stream.Close);  // Register cancellation to close the stream
                bitmap = SKBitmap.Decode(stream);
            }
            else
            {
                // a query ("glass2.jpg?queue=3") is not part of the file name: it only makes a separate cache entry
                var query = filename.IndexOf('?');
                using var stream = await OpenLocalFileAsync(query > 0 ? filename[..query] : filename);
                bitmap = SKBitmap.Decode(stream);
            }

            cancel.ThrowIfCancellationRequested();

            if (bitmap != null)
            {
                TraceLog($"ImageLoadManager: Loaded local bitmap {filename}");

                if (SkiaImageManager.Instance.AddToCache(filename, bitmap, SkiaImageManager.CacheLongevitySecs))
                {
                    return ReuseBitmaps ? bitmap : bitmap.Copy();
                }
            }
            else
            {
                TraceLog($"ImageLoadManager: FAILED to load local {filename}");
            }

            return bitmap;

        }
        catch (OperationCanceledException)
        {
            TraceLog("ImageLoadManager loading was canceled.");
            return null;
        }
        catch (Exception e)
        {
            Super.Log($"LoadFromFile \"{filename}\" {e}");
        }

        return null;

    }

    /// <summary>
    /// Opens a stream for any source (native file, local asset, or URL).
    /// On MAUI the stream is returned directly without buffering.
    /// Mirrors <c>SkiaImageManager.OpenStreamAsync</c> on Blazor.
    /// </summary>
    public static async Task<Stream> OpenStreamAsync(string source, CancellationToken cancel = default)
    {
        if (source.SafeContainsInLower(NativeFilePrefix))
        {
            var fullFilename = source.Replace(NativeFilePrefix, "");
            return new FileStream(fullFilename, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme != "file")
        {
            // the stream owns the client: on iOS disposing the client ends its session while the body is still read
            var client = Super.Services.CreateHttpClient();
            try
            {
                return new ClientOwnedStream(await client.GetStreamAsync(uri, cancel), client);
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        return await OpenLocalFileAsync(source);
    }

    /// <summary>A response stream that disposes its HttpClient with itself.</summary>
    sealed class ClientOwnedStream(Stream inner, HttpClient client) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                client.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// A full path on disk opens that file; any other name is a file packaged with the app (Resources/Raw).
    /// </summary>
    static Task<Stream> OpenLocalFileAsync(string filename)
    {
        if (Path.IsPathRooted(filename) && File.Exists(filename))
            return Task.FromResult<Stream>(new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.Read));

        return FileSystem.OpenAppPackageFileAsync(filename);
    }

    /// <summary>
    /// Controls whether LoadImageFromInternetAsync retries a failed download (100, 200, 400 ms apart). Default true.
    /// </summary>
    public static bool EnableHttpRetry = true;

    /// <summary>
    /// Maximum number of retry attempts for HTTP image loading.
    /// Only applies when EnableHttpRetry is true.
    /// </summary>
    public static int HttpRetryMaxAttempts = 3;

    public static async Task<SKBitmap> LoadImageFromInternetAsync(UriImageSource uriSource, CancellationToken cancel)
    {
        if (!EnableHttpRetry)
        {
            // Fast path: no retry logic overhead
            return await LoadImageFromInternetAsyncSingle(uriSource, cancel);
        }

        // Retry path: only for iOS or when explicitly enabled
        for (int attempt = 0; attempt <= HttpRetryMaxAttempts; attempt++)
        {
            try
            {
                var result = await LoadImageFromInternetAsyncSingle(uriSource, cancel);
                if (result != null)
                    return result;

                // Null result (non-success status) - retry if attempts remain
                if (attempt < HttpRetryMaxAttempts)
                {
                    var delay = (int)Math.Pow(2, attempt) * 100; // 100ms, 200ms, 400ms
                    TraceLog($"[HTTP-Retry] Failed to load {uriSource.Uri}, retrying in {delay}ms (attempt {attempt + 1}/{HttpRetryMaxAttempts})");
                    await Task.Delay(delay, cancel);
                }
            }
            catch (TaskCanceledException)
            {
                // Cancellation requested - exit immediately without retry
                return null;
            }
            catch (Exception ex) when (attempt < HttpRetryMaxAttempts)
            {
                var delay = (int)Math.Pow(2, attempt) * 100; // 100ms, 200ms, 400ms
                TraceLog($"[HTTP-Retry] Exception loading {uriSource.Uri}: {ex.Message}, retrying in {delay}ms (attempt {attempt + 1}/{HttpRetryMaxAttempts})");
                await Task.Delay(delay, cancel);
            }
        }

        return null;
    }

    private static async Task<SKBitmap> LoadImageFromInternetAsyncSingle(UriImageSource uriSource, CancellationToken cancel)
    {
        try
        {
            if (SkiaImageManager.UseDiskCache)
            {
                var cached = SkiaImageManager.LoadFromDiskCache(uriSource.Uri);
                if (cached != null)
                    return cached;

                using HttpClient cacheClient = Super.Services.CreateHttpClient();
                return await SkiaImageManager.DownloadToDiskCacheAsync(cacheClient, uriSource.Uri, cancel);
            }

            using HttpClient client = Super.Services.CreateHttpClient();
            var response = await client.GetAsync(uriSource.Uri, cancel);
            if (response.IsSuccessStatusCode)
            {
                using (var stream = await response.Content.ReadAsStreamAsync(cancel))
                {
                    return SKBitmap.Decode(stream);
                }
            }
        }
        catch (TaskCanceledException)
        {

        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
        }
      
        return null;
    }
}
