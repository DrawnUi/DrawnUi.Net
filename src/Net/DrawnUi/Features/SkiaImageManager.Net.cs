using System.Collections.Concurrent;
using DrawnUi.Infrastructure.Models;
using DrawnUi.Infrastructure.Xaml;

namespace DrawnUi.Draw;

public partial class SkiaImageManager : IDisposable
{
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly SharedImageLoads _inFlight = new();
    private readonly ConcurrentDictionary<string, string> _registeredSources = new(StringComparer.OrdinalIgnoreCase);

    private sealed record CacheEntry(SKBitmap Bitmap, DateTimeOffset ExpiresAtUtc);

    public static bool LoadLocalAsync = true;
    /// <summary>
    /// On by default: images on the same source share the one decoded SKBitmap the cache holds (one copy in memory
    /// for any number of controls). SkiaImage never disposes or edits that shared bitmap. Code of your own that
    /// takes bitmaps from this manager (LoadImageAsync, LoadImageManagedAsync, GetFromCache) gets the shared one too:
    /// do not dispose or draw into it, or set this to false so every caller gets its own copy.
    /// </summary>
    public static bool ReuseBitmaps = true;
    public static int CacheLongevitySecs = 1800;
    public static string NativeFilePrefix = "file://";
    public static bool LogEnabled = false;
    public static bool UseCache { get; set; } = true;
    public static bool EnableHttpRetry = true;
    public static int HttpRetryMaxAttempts = 3;

    private static SkiaImageManager _instance;
    public static SkiaImageManager Instance => _instance ??= new SkiaImageManager();

    /// <summary>
    /// How many network image loads run at once; the others wait in line by <see cref="LoadPriority"/>.
    /// Files found on disk are not limited. Applies from the next load.
    /// </summary>
    public static int MaxParallelLoads { get; set; } = 8;

    /// <summary>
    /// Limits concurrent HTTP image loads to avoid memory/CPU pressure from many simultaneous
    /// decode operations. Browser fetch is non-blocking so without this all requests fire at once.
    /// </summary>
    private static readonly ImageLoadQueue NetworkQueue = new(() => MaxParallelLoads);

    /// <summary>
    /// Priority of the managed load running in this async flow, read by the network queue.
    /// </summary>
    private static readonly AsyncLocal<LoadPriority?> LoadingPriority = new();

    private static LoadPriority CurrentPriority => LoadingPriority.Value ?? LoadPriority.Normal;

    // the shared load's urgency (raised when a more urgent request joins it), or a fixed one for a load of its own
    private static readonly AsyncLocal<LoadUrgency> LoadingUrgency = new();

    private static LoadUrgency CurrentUrgency => LoadingUrgency.Value ?? new LoadUrgency(CurrentPriority);

    /// <summary>
    /// Network image loads running now, at most <see cref="MaxParallelLoads"/>.
    /// </summary>
    public int RunningCount => NetworkQueue.RunningCount;

    /// <summary>
    /// Network image loads waiting for a free slot.
    /// </summary>
    public int QueuedCount => NetworkQueue.QueuedCount;

    /// <summary>
    /// Opens a fully-buffered stream for any source (local asset or URL).
    /// </summary>
    public static async Task<Stream> OpenStreamAsync(string source, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(source))
            return null;

        if (source.SafeContainsInLower(NativeFilePrefix))
        {
            var fullFilename = source.Replace(NativeFilePrefix, "");
            return new FileStream(fullFilename, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        // Local asset (relative path, no URL scheme): on desktop heads (OpenTK/Net) raw assets live next to
        // the executable, NOT on a server. Resolve to a file BEFORE falling back to HTTP — otherwise the
        // relative path is handed to HttpClient and throws "invalid request URI / BaseAddress must be set"
        // (the SkiaGif symptom). Mirrors LoadFromFile's File.Exists-then-HTTP order. Web keeps working: it
        // has no local file, so it falls through to HTTP with BaseAddress set + wwwroot serving.
        if (!IsAbsoluteUrl(source))
        {
            var local = ResolveLocalFile(source);
            if (local != null)
                return new FileStream(local, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        var httpClient = GetHttpClient();

        await NetworkQueue.WaitAsync(CurrentUrgency, cancel);
        try
        {
            using var httpStream = await httpClient.GetStreamAsync(source, cancel);
            var ms = new MemoryStream();
            await httpStream.CopyToAsync(ms, cancel);
            ms.Position = 0;
            return ms;
        }
        finally
        {
            NetworkQueue.Release();
        }
    }

    public bool IsDisposed { get; protected set; }

    private readonly object _loadingLockStateGate = new();
    private bool _isLoadingLocked;
    private TaskCompletionSource<bool> _loadingUnlocked = CreateLoadingUnlockedSignal(completed: true);

    public bool IsLoadingLocked
    {
        get => _isLoadingLocked;
        set
        {
            TaskCompletionSource<bool> unlockedToSignal = null;
            var shouldRaiseCanReload = false;

            lock (_loadingLockStateGate)
            {
                if (_isLoadingLocked == value)
                {
                    return;
                }

                _isLoadingLocked = value;
                if (value)
                {
                    _loadingUnlocked = CreateLoadingUnlockedSignal();
                }
                else
                {
                    unlockedToSignal = _loadingUnlocked;
                    shouldRaiseCanReload = true;
                }
            }

            unlockedToSignal?.TrySetResult(true);
            if (shouldRaiseCanReload)
            {
                CanReload?.Invoke(this, EventArgs.Empty);
            }
        }
    }
    public bool IsOffline { get; protected set; }

    public event EventHandler CanReload;
    public bool Initialized { get; private set; } = true;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_registeredSources.Count == 0)
            return;

        var sources = _registeredSources.Values.Distinct().ToList();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await PreloadImages(sources, cts);
    }

    public static void TraceLog(string message)
    {
        if (LogEnabled)
            Console.WriteLine(message);
    }

    static int _cancelAllGeneration;

    /// <summary>
    /// Cancels the network loads still waiting for a free slot, as on MAUI: their callers' token sources are cancelled
    /// (a SkiaImage sees a cancel, not a failure). Loads already running finish.
    /// </summary>
    public void CancelAll()
    {
        Interlocked.Increment(ref _cancelAllGeneration);
        NetworkQueue.CancelWaiting();
    }

    async Task<SKBitmap> CancelledByCancelAll(Task<SKBitmap> load, CancellationTokenSource token)
    {
        var generation = Volatile.Read(ref _cancelAllGeneration);
        SKBitmap bitmap = null;
        try
        {
            bitmap = await load;
        }
        catch (OperationCanceledException) when (generation != Volatile.Read(ref _cancelAllGeneration))
        {
        }

        if (bitmap == null && generation != Volatile.Read(ref _cancelAllGeneration))
            token?.Cancel();
        return bitmap;
    }

    public void RegisterImage(string sourceUrl)
    {
        if (string.IsNullOrWhiteSpace(sourceUrl))
            throw new ArgumentException("Image source URL cannot be empty.", nameof(sourceUrl));

        var normalized = NormalizeFilePath(sourceUrl);
        _registeredSources[normalized] = normalized;
    }

    public void RegisterImage(string alias, string sourceUrl)
    {
        if (string.IsNullOrWhiteSpace(alias))
            throw new ArgumentException("Image alias cannot be empty.", nameof(alias));
        if (string.IsNullOrWhiteSpace(sourceUrl))
            throw new ArgumentException("Image source URL cannot be empty.", nameof(sourceUrl));

        _registeredSources[NormalizeFilePath(alias)] = NormalizeFilePath(sourceUrl);
    }

    public virtual Task<SKBitmap> LoadImageAsync(ImageSource source, CancellationToken token)
    {
        return LoadImageOnPlatformAsync(source, token);
    }

    public virtual Task<SKBitmap> LoadImageManagedAsync(ImageSource source, CancellationTokenSource token, LoadPriority priority = LoadPriority.Normal)
        => LoadManagedAsync(source, token, priority, false);

    /// <param name="keep">A preload: the load runs to the end even when every other request lets the picture go.</param>
    private Task<SKBitmap> LoadManagedAsync(ImageSource source, CancellationTokenSource token, LoadPriority priority, bool keep)
    {
        if (source == null || source.IsEmpty)
            return Task.FromResult<SKBitmap>(null);

        var cacheKey = GetUriFromImageSource(source);
        if (UseCache && !string.IsNullOrEmpty(cacheKey))
        {
            var cached = GetFromCache(cacheKey); // a memory hit is never held, also during a fling
            if (cached != null)
                return Task.FromResult(cached);
        }

        // during a fling only network downloads wait; files and disk-cached pictures keep loading
        if (IsLoadingLocked && source is UriImageSource web && NeedsNetwork(web.Uri))
            return LoadWhenUnlockedAsync(source, token, priority, keep);

        if (UseCache && !string.IsNullOrEmpty(cacheKey))
        {

            var wanted = token?.Token ?? CancellationToken.None;
            var shared = _inFlight.Join(cacheKey, (abort, urgency) => LoadAndCacheAsync(source, cacheKey, urgency, abort.Token), wanted, keep, priority);
            return CancelledByCancelAll(AwaitTrackedLoadAsync(shared), token);
        }

        return CancelledByCancelAll(LoadWithPriorityAsync(source, priority, token?.Token ?? CancellationToken.None), token);
    }

    private static async Task<SKBitmap> LoadWithPriorityAsync(ImageSource source, LoadPriority priority, CancellationToken cancel)
    {
        LoadingPriority.Value = priority; // async method: flows into this load only, the caller's value is kept
        LoadingUrgency.Value = null;
        return await LoadImageOnPlatformAsync(source, cancel);
    }

    private async Task<SKBitmap> LoadWhenUnlockedAsync(ImageSource source, CancellationTokenSource token, LoadPriority priority, bool keep)
    {
        var cancellationToken = token?.Token ?? CancellationToken.None;

        while (true)
        {
            Task waitForUnlock;
            lock (_loadingLockStateGate)
            {
                if (!_isLoadingLocked)
                    break;

                waitForUnlock = _loadingUnlocked.Task;
            }

            await waitForUnlock.WaitAsync(cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await LoadManagedAsync(source, token, priority, keep);
    }

    private static TaskCompletionSource<bool> CreateLoadingUnlockedSignal(bool completed = false)
    {
        var signal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (completed)
            signal.TrySetResult(true);
        return signal;
    }

    private async Task<SKBitmap> AwaitTrackedLoadAsync(Task<SKBitmap> shared)
    {
        var bitmap = await shared;
        if (bitmap == null)
            return null;
        return ReuseBitmaps ? bitmap : bitmap.Copy();
    }

    private async Task<SKBitmap> LoadAndCacheAsync(ImageSource source, string cacheKey, LoadUrgency urgency, CancellationToken cancellationToken)
    {
        LoadingUrgency.Value = urgency;
        LoadingPriority.Value = urgency.Priority;
        var bitmap = await LoadImageOnPlatformAsync(source, cancellationToken);
        if (bitmap != null && cancellationToken.IsCancellationRequested)
        {
            bitmap.Dispose(); // let go while decoding: neither shown nor cached
            return null;
        }

        if (bitmap == null)
            return null;
        AddToCache(cacheKey, bitmap, CacheLongevitySecs);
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
        if (source == null || source.IsEmpty)
            return;
        await LoadManagedAsync(source, cts, priority, true);
    }

    public virtual async Task PreloadImage(ImageSource source, CancellationTokenSource cancel = default)
    {
        using var localCancel = cancel == null ? new CancellationTokenSource() : null;
        await Preload(source, cancel ?? localCancel);
    }

    public virtual async Task PreloadImage(string source, CancellationTokenSource cancel = default)
    {
        using var localCancel = cancel == null ? new CancellationTokenSource() : null;
        if (!string.IsNullOrWhiteSpace(source))
            await Preload(FrameworkImageSourceConverter.FromInvariantString(source), cancel ?? localCancel);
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
        if (list == null || list.Count == 0)
            return;
        using var localCancel = cancel == null ? new CancellationTokenSource() : null;
        var cts = cancel ?? localCancel;
        var tasks = new List<Task>(list.Count);
        foreach (var source in list)
        {
            if (!string.IsNullOrWhiteSpace(source))
                tasks.Add(Preload(FrameworkImageSourceConverter.FromInvariantString(source), cts, priority));
        }

        try
        {
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException)
        {
        }
    }

    public virtual async Task PreloadBanners<T>(IList<T> list, CancellationTokenSource cancel = default) where T : IHasBanner
    {
        if (list == null || list.Count == 0)
            return;
        using var localCancel = cancel == null ? new CancellationTokenSource() : null;
        foreach (var item in list)
        {
            if ((cancel ?? localCancel).IsCancellationRequested)
                break;
            item.BannerPreloadOrdered = true;
            await PreloadImage(item.Banner, cancel ?? localCancel);
        }
    }

    /// <summary>
    /// Cache keys are slash-agnostic: "/media/x.png", "media/x.png" and "media\x.png" address the same entry.
    /// Absolute URLs (containing "://") are left untouched.
    /// </summary>
    private static string GetCacheKey(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri) || uri.Contains("://"))
            return uri;

        var normalized = uri.Replace('\\', '/');
        if (normalized.StartsWith('/') && !normalized.StartsWith("//", StringComparison.Ordinal))
            normalized = normalized.TrimStart('/');

        return normalized;
    }

    public void UpdateInCache(string uri, SKBitmap bitmap, int cacheLongevityMinutes)
    {
        if (string.IsNullOrWhiteSpace(uri) || bitmap == null)
            return;
        uri = GetCacheKey(uri);
        _cache[uri] = new CacheEntry(bitmap, DateTimeOffset.UtcNow.AddMinutes(cacheLongevityMinutes));
        OnCached(uri, bitmap, cacheLongevityMinutes * 60.0);
    }

    public bool AddToCache(string uri, SKBitmap bitmap, int cacheLongevitySecs)
    {
        if (!UseCache || string.IsNullOrWhiteSpace(uri) || bitmap == null)
            return false;
        uri = GetCacheKey(uri);
        CleanupExpired(uri);
        if (_cache.ContainsKey(uri))
            return false;
        _cache[uri] = new CacheEntry(bitmap, DateTimeOffset.UtcNow.AddSeconds(cacheLongevitySecs));
        OnCached(uri, bitmap, cacheLongevitySecs);
        return true;
    }

    /// <summary>
    /// Drops the image from the cache, so the next load reads it again. Returns false when it was not cached.
    /// </summary>
    public bool RemoveFromCache(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
            return false;
        uri = GetCacheKey(uri);
        OnRemoved(uri);
        return _cache.TryRemove(uri, out _);
    }

    public SKBitmap GetFromCache(string url)
    {
        var bitmap = GetFromCacheInternal(url);
        if (bitmap == null)
            return null;
        return ReuseBitmaps ? bitmap : bitmap.Copy();
    }

    public SKBitmap GetFromCacheInternal(string url)
    {
        if (!UseCache || string.IsNullOrWhiteSpace(url))
            return null;
        url = GetCacheKey(url);
        CleanupExpired(url);
        var bitmap = _cache.TryGetValue(url, out var cached) ? cached.Bitmap : null;
        if (_dropping)
            return bitmap;
        if (bitmap != null)
            OnUsed(url);
        else
            bitmap = FindDropped(url);
        return bitmap;
    }

    private void CleanupExpired(string url)
    {
        if (_cache.TryGetValue(url, out var cached) && cached.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            _cache.TryRemove(url, out _);
            OnRemoved(url);
        }
    }

    public static string GetUriFromImageSource(ImageSource source)
    {
        if (source is UriImageSource uriSource)
            return uriSource.Uri?.ToString();
        if (source is FileImageSource fileSource)
            return fileSource.File;
        if (source is ImageSourceResourceStream resourceStream)
            return resourceStream.Url;
        if (source is StreamImageSource)
            return Guid.NewGuid().ToString();
        return null;
    }

    public void Dispose()
    {
        IsDisposed = true;
        _inFlight.Clear();
        _cache.Clear();
    }

    public static async Task<SKBitmap> LoadFromFile(string filename, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(filename))
            return null;

        try
        {
            if (filename.StartsWith(NativeFilePrefix, StringComparison.OrdinalIgnoreCase))
                filename = filename.Substring(NativeFilePrefix.Length);

            var local = IsAbsoluteUrl(filename) ? null : ResolveLocalFile(filename);
            if (local != null)
            {
                await using var stream = File.OpenRead(local);
                return SKBitmap.Decode(stream);
            }

            var client = GetHttpClient();
            if (client != null)
            {
                await NetworkQueue.WaitAsync(CurrentUrgency, cancel);
                try
                {
                    var bytes = await client.GetByteArrayAsync(filename, cancel);
                    return SKBitmap.Decode(bytes);
                }
                finally
                {
                    NetworkQueue.Release();
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Super.Log(e);
        }

        return null;
    }

    public static async Task<SKBitmap> LoadImageFromInternetAsync(UriImageSource uriSource, CancellationToken cancel)
    {
        if (uriSource?.Uri == null)
            return null;

        if (!EnableHttpRetry)
            return await LoadImageFromInternetAsyncSingle(uriSource.Uri, cancel);

        var generation = Volatile.Read(ref _cancelAllGeneration);
        for (var attempt = 0; attempt <= HttpRetryMaxAttempts; attempt++)
        {
            try
            {
                var bitmap = await LoadImageFromInternetAsyncSingle(uriSource.Uri, cancel);
                if (bitmap != null)
                    return bitmap;
                if (generation != Volatile.Read(ref _cancelAllGeneration))
                    return null; // cancelled by CancelAll: no retry
                if (attempt < HttpRetryMaxAttempts)
                    await Task.Delay((int)Math.Pow(2, attempt) * 100, cancel);
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception e) when (attempt < HttpRetryMaxAttempts)
            {
                TraceLog($"[SkiaImageManager] retry {attempt + 1} for {uriSource.Uri}: {e.Message}");
                await Task.Delay((int)Math.Pow(2, attempt) * 100, cancel);
            }
        }

        return null;
    }

    private static async Task<SKBitmap> LoadImageFromInternetAsyncSingle(Uri uri, CancellationToken cancel)
    {
        try
        {
            if (SkiaImageManager.UseDiskCache)
            {
                var cached = SkiaImageManager.LoadFromDiskCache(uri);
                if (cached != null)
                    return cached;
            }

            var client = GetHttpClient();
            if (client == null)
                return null;
            await NetworkQueue.WaitAsync(CurrentUrgency, cancel);
            try
            {
                if (SkiaImageManager.UseDiskCache)
                    return await SkiaImageManager.DownloadToDiskCacheAsync(client, uri, cancel);

                var bytes = await client.GetByteArrayAsync(uri, cancel);
                return SKBitmap.Decode(bytes);
            }
            finally
            {
                NetworkQueue.Release();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Super.Log(e); }
        return null;
    }

    /// <summary>
    /// "native://name.png", the image a framework keeps for the app in its own place. WPF: a file with build action
    /// Resource (also as "pack://application:,,,/Images/logo.png"), else the file next to the app. OpenTK, DrawnUi.Net
    /// and the web: the same file a plain name loads (next to the app, or on the site).
    /// </summary>
    static string AppImageName(ImageSource source)
    {
        var text = source is UriImageSource uri ? uri.Uri?.OriginalString : (source as FileImageSource)?.File;
        if (text == null)
            return null;
        if (text.StartsWith("native://", StringComparison.OrdinalIgnoreCase))
            return text.Substring("native://".Length).Trim('/');
#if WPF
        if (text.StartsWith("pack://", StringComparison.OrdinalIgnoreCase))
            return text;
#endif
        return null;
    }

    static async Task<SKBitmap> LoadAppImageAsync(string name, CancellationToken cancel)
    {
#if WPF
        try
        {
            _ = System.IO.Packaging.PackUriHelper.UriSchemePack; // registers pack://
            var uri = name.StartsWith("pack://", StringComparison.OrdinalIgnoreCase)
                ? new Uri(name)
                : new Uri(name, UriKind.Relative);
            var info = System.Windows.Application.GetResourceStream(uri);
            if (info?.Stream != null)
            {
                using var resource = info.Stream;
                return SKBitmap.Decode(resource);
            }
        }
        catch (Exception)
        {
            // not one of the app's WPF resources: the file next to the app below
        }

        if (name.StartsWith("pack://", StringComparison.OrdinalIgnoreCase))
            return null;
#endif
        return await LoadFromFile(name, cancel);
    }

    public static async Task<SKBitmap> LoadImageOnPlatformAsync(ImageSource source, CancellationToken cancel)
    {
        if (source == null)
            return null;

        try
        {
            if (AppImageName(source) is { } appImage)
                return await LoadAppImageAsync(appImage, cancel);
            if (source is StreamImageSource streamSource)
            {
                using var stream = await streamSource.Stream(cancel);
                return stream == null ? null : SKBitmap.Decode(stream);
            }

            if (source is UriImageSource uriSource)
                return await LoadImageFromInternetAsync(uriSource, cancel);

            if (source is FileImageSource fileSource)
                return await LoadFromFile(fileSource.File, cancel);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Super.Log(e); }

        return null;
    }

    /// <summary>
    /// Base address for relative sources when no HttpClient is registered in <see cref="Super.Services"/>.
    /// The web head sets it to the page base URL, so "drawnui.svg" is fetched from the site like a font.
    /// </summary>
    public static Uri HttpBaseAddress { get; set; }

    private static HttpClient _ownHttpClient;

    /// <summary>
    /// The app's registered HttpClient, else one of our own: heads without a DI container (pure web,
    /// OpenTK) register none, and without this every relative or http image source silently failed.
    /// </summary>
    private static HttpClient GetHttpClient()
    {
        return Super.Services?.GetService<HttpClient>()
               ?? (_ownHttpClient ??= new HttpClient { BaseAddress = HttpBaseAddress });
    }

    private string ResolveRegisteredSource(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return path;
        return _registeredSources.TryGetValue(path, out var registered) ? registered : path;
    }

    private static string NormalizeFilePath(string filename)
    {
        if (string.IsNullOrWhiteSpace(filename))
            return string.Empty;
        return filename.Replace('\\', '/');
    }

    // Only http/https count as "fetch over the network". A bare relative path or a local OS path is NOT.
    private static bool IsAbsoluteUrl(string source) =>
        Uri.TryCreate(source, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    // Resolve a local asset path: as-is (CWD-relative) or relative to the executable's directory (where
    // Content/CopyToOutputDirectory assets land). Null when no local file exists (e.g. WASM, or a URL).
    // A query ("glass2.jpg?queue=3") is not part of the file name: it only makes a separate cache entry.
    private static string ResolveLocalFile(string source)
    {
        var query = source.IndexOf('?');
        if (query > 0)
            source = source[..query];
        if (File.Exists(source))
            return source;
        var combined = Path.Combine(AppContext.BaseDirectory, source);
        return File.Exists(combined) ? combined : null;
    }
}
