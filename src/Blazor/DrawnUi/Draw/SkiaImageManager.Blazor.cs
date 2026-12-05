using System.Collections.Concurrent;
using DrawnUi.Infrastructure.Models;
using DrawnUi.Infrastructure.Xaml;
using System.IO;

namespace DrawnUi.Draw;

public partial class SkiaImageManager : IDisposable
{
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly SharedImageLoads _inFlight = new();
    private readonly ConcurrentDictionary<string, string> _registeredSources = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _initializeSemaphore = new(1, 1);

    /// <summary>
    /// How many network image loads run at once; the others wait in line by <see cref="LoadPriority"/>.
    /// Applies from the next load.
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

    public bool Initialized { get; private set; }

    public static void TraceLog(string message)
    {
        if (LogEnabled)
        {
            Console.WriteLine(message);
        }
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
        {
            throw new ArgumentException("Image source URL cannot be empty.", nameof(sourceUrl));
        }

        var cacheKey = NormalizeFilePath(sourceUrl);
        _registeredSources[cacheKey] = NormalizeRegisteredSource(sourceUrl);
    }

    public void RegisterImage(string alias, string sourceUrl)
    {
        if (string.IsNullOrWhiteSpace(alias))
        {
            throw new ArgumentException("Image alias cannot be empty.", nameof(alias));
        }

        if (string.IsNullOrWhiteSpace(sourceUrl))
        {
            throw new ArgumentException("Image source URL cannot be empty.", nameof(sourceUrl));
        }

        _registeredSources[NormalizeFilePath(alias)] = NormalizeRegisteredSource(sourceUrl);
    }

    public async Task InitializeAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        if (_registeredSources.Count == 0)
        {
            Initialized = true;
            return;
        }

        await _initializeSemaphore.WaitAsync(cancellationToken);
        try
        {
            var httpClient = services?.GetService<HttpClient>();
            if (httpClient == null)
            {
                Super.Log("[DRAWNUI] Blazor image preload skipped: HttpClient service was not found.", Microsoft.Extensions.Logging.LogLevel.Warning);
                return;
            }

            foreach (var registration in _registeredSources)
            {
                if (GetFromCacheInternal(registration.Key) != null)
                {
                    continue;
                }

                try
                {
                    var requestPath = ResolveRequestPath(registration.Value);
                    var bytes = await httpClient.GetByteArrayAsync(requestPath, cancellationToken);
                    var bitmap = SKBitmap.Decode(bytes);
                    if (bitmap == null)
                    {
                        Super.Log($"[DRAWNUI] Blazor image preload failed for {registration.Key} from {requestPath}", Microsoft.Extensions.Logging.LogLevel.Warning);
                        continue;
                    }

                    AddToCache(registration.Key, bitmap, CacheLongevitySecs);
                    if (!string.Equals(registration.Key, requestPath, StringComparison.OrdinalIgnoreCase))
                    {
                        AddToCache(requestPath, bitmap, CacheLongevitySecs);
                    }
                }
                catch (Exception e)
                {
                    Super.Log(e);
                }
            }

            Initialized = true;
        }
        finally
        {
            _initializeSemaphore.Release();
        }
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
        {
            return Task.FromResult<SKBitmap>(null);
        }

        var cacheKey = GetUriFromImageSource(source);
        if (UseCache && !string.IsNullOrEmpty(cacheKey))
        {
            var cached = GetFromCache(cacheKey); // a memory hit is never held, also during a fling
            if (cached != null)
            {
                TraceLog($"[BlazorSkiaImageManager] cache hit {cacheKey}");
                return Task.FromResult(cached);
            }
        }

        // in the browser every other load is a fetch: it waits while a list flings
        if (IsLoadingLocked)
        {
            return LoadWhenUnlockedAsync(source, token, priority, keep);
        }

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
                {
                    break;
                }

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
        {
            signal.TrySetResult(true);
        }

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
        {
            return null;
        }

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
        {
            return;
        }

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
        {
            await Preload(FrameworkImageSourceConverter.FromInvariantString(source), cancel ?? localCancel);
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
        if (list == null || list.Count == 0)
        {
            return;
        }

        using var localCancel = cancel == null ? new CancellationTokenSource() : null;
        var cts = cancel ?? localCancel;
        var tasks = list
            .TakeWhile(_ => !cts.IsCancellationRequested)
            .Where(source => !string.IsNullOrWhiteSpace(source))
            .Select(source => Preload(FrameworkImageSourceConverter.FromInvariantString(source), cts, priority))
            .ToList();
        if (tasks.Count > 0)
        {
            await Task.WhenAll(tasks);
        }
    }

    public virtual async Task PreloadBanners<T>(IList<T> list, CancellationTokenSource cancel = default) where T : IHasBanner
    {
        if (list == null || list.Count == 0)
        {
            return;
        }

        using var localCancel = cancel == null ? new CancellationTokenSource() : null;
        var cts = cancel ?? localCancel;
        var tasks = list
            .TakeWhile(_ => !cts.IsCancellationRequested)
            .Select(item =>
            {
                item.BannerPreloadOrdered = true;
                return PreloadImage(item.Banner, cts);
            })
            .ToList();
        if (tasks.Count > 0)
        {
            await Task.WhenAll(tasks);
        }
    }

    /// <summary>
    /// Cache keys are stored slash-agnostic: "/media/x.png" and "media/x.png" address the same entry.
    /// </summary>
    private static string GetCacheKey(string uri)
    {
        // Strip the root slash BEFORE normalizing: on WASM (unix path rules) a rooted
        // "/media/x.png" parses as an absolute file:// URI inside NormalizeFilePath and
        // would never match the relative "media/x.png" key the loaders store under.
        var normalized = uri.Replace('\\', '/');
        if (normalized.StartsWith('/') && !normalized.StartsWith("//", StringComparison.Ordinal))
        {
            normalized = normalized.TrimStart('/');
        }

        return NormalizeFilePath(normalized).TrimStart('/');
    }

    public void UpdateInCache(string uri, SKBitmap bitmap, int cacheLongevityMinutes)
    {
        if (string.IsNullOrWhiteSpace(uri) || bitmap == null)
        {
            return;
        }

        uri = GetCacheKey(uri);
        _cache[uri] = new CacheEntry(bitmap, DateTimeOffset.UtcNow.AddMinutes(cacheLongevityMinutes));
        OnCached(uri, bitmap, cacheLongevityMinutes * 60.0);
    }

    public bool AddToCache(string uri, SKBitmap bitmap, int cacheLongevitySecs)
    {
        if (!UseCache || string.IsNullOrWhiteSpace(uri) || bitmap == null)
        {
            return false;
        }

        uri = GetCacheKey(uri);
        CleanupExpired(uri);
        if (_cache.ContainsKey(uri))
        {
            return false;
        }

        _cache[uri] = new CacheEntry(bitmap, DateTimeOffset.UtcNow.AddSeconds(cacheLongevitySecs));
        OnCached(uri, bitmap, cacheLongevitySecs);
        return true;
    }

    /// <summary>
    /// Removes a cached bitmap by its key (e.g. a registered/aliased resource name).
    /// Returns true if an entry was removed.
    /// </summary>
    public bool RemoveFromCache(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
        {
            return false;
        }

        uri = GetCacheKey(uri);
        OnRemoved(uri);
        return _cache.TryRemove(uri, out _);
    }

    public SKBitmap GetFromCache(string url)
    {
        var bitmap = GetFromCacheInternal(url);
        if (bitmap == null)
        {
            return null;
        }

        return ReuseBitmaps ? bitmap : bitmap.Copy();
    }

    public SKBitmap GetFromCacheInternal(string url)
    {
        if (!UseCache || string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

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

    /// <summary>
    /// Opens a fully-buffered stream for any source (local asset or URL).
    /// On Blazor/WASM the HTTP concurrency limit is respected and the result is
    /// always a seekable <see cref="MemoryStream"/> so callers can use it immediately
    /// after the returned task completes without holding a connection open.
    /// </summary>
    public static async Task<Stream> OpenStreamAsync(string source, CancellationToken cancel = default)
    {
        source = ResolveRequestPath(source);

        if (source.SafeContainsInLower(NativeFilePrefix))
        {
            var fullFilename = source.Replace(NativeFilePrefix, "");
            return new FileStream(fullFilename, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        var httpClient = Super.Services?.GetService<HttpClient>()
            ?? throw new InvalidOperationException("[SkiaImageManager] HttpClient service was not found.");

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

    public static string GetUriFromImageSource(ImageSource source)
    {
        if (source is UriImageSource uriSource)
        {
            return uriSource.Uri?.ToString();
        }

        if (source is FileImageSource fileSource)
        {
            return NormalizeFilePath(fileSource.File);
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
        _inFlight.Clear();
        _cache.Clear();
    }

    public static async Task<SKBitmap> LoadFromFile(string filename, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(filename))
        {
            return null;
        }

        if (filename.SafeContainsInLower(NativeFilePrefix))
        {
            // a file the app wrote itself: .NET in the browser keeps those in memory
            try
            {
                using var stream = await OpenStreamAsync(filename, cancel);
                return SKBitmap.Decode(stream);
            }
            catch (Exception e)
            {
                Super.Log(e);
                return null;
            }
        }

        var cacheKey = NormalizeFilePath(filename);
        var sourcePath = ResolveRequestPath(Instance.ResolveRegisteredSource(cacheKey));
        var cached = Instance.GetFromCacheInternal(cacheKey);
        if (cached != null)
        {
            return ReuseBitmaps ? cached : cached.Copy();
        }

        try
        {
            var client = GetHttpClient();
            if (client == null)
            {
                return null;
            }

            await NetworkQueue.WaitAsync(CurrentUrgency, cancel);
            try
            {
                var bytes = await client.GetByteArrayAsync(sourcePath, cancel);
                var bitmap = DecodeBitmap(bytes);
                if (bitmap != null)
                {
                    Instance.AddToCache(cacheKey, bitmap, CacheLongevitySecs);
                    if (!string.Equals(cacheKey, sourcePath, StringComparison.OrdinalIgnoreCase))
                    {
                        Instance.AddToCache(sourcePath, bitmap, CacheLongevitySecs);
                    }
                    return ReuseBitmaps ? bitmap : bitmap.Copy();
                }
            }
            finally
            {
                NetworkQueue.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Super.Log(e);
        }

        return null;
    }

    public static async Task<SKBitmap> LoadImageFromInternetAsync(UriImageSource uriSource, CancellationToken cancel)
    {
        if (uriSource?.Uri == null)
        {
            return null;
        }

        if (!EnableHttpRetry)
        {
            return await LoadImageFromInternetAsyncSingle(uriSource.Uri, cancel);
        }

        var generation = Volatile.Read(ref _cancelAllGeneration);
        for (var attempt = 0; attempt <= HttpRetryMaxAttempts; attempt++)
        {
            try
            {
                var bitmap = await LoadImageFromInternetAsyncSingle(uriSource.Uri, cancel);
                if (bitmap != null)
                {
                    return bitmap;
                }

                if (generation != Volatile.Read(ref _cancelAllGeneration))
                {
                    return null; // cancelled by CancelAll: no retry
                }

                if (attempt < HttpRetryMaxAttempts)
                {
                    await Task.Delay((int)Math.Pow(2, attempt) * 100, cancel);
                }
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception e) when (attempt < HttpRetryMaxAttempts)
            {
                TraceLog($"[BlazorSkiaImageManager] retry {attempt + 1} for {uriSource.Uri}: {e.Message}");
                await Task.Delay((int)Math.Pow(2, attempt) * 100, cancel);
            }
        }

        return null;
    }

    private static async Task<SKBitmap> LoadImageFromInternetAsyncSingle(Uri uri, CancellationToken cancel)
    {
        try
        {
            var client = GetHttpClient();
            if (client == null)
            {
                return null;
            }

            await NetworkQueue.WaitAsync(CurrentUrgency, cancel);
            try
            {
                var bytes = await client.GetByteArrayAsync(uri, cancel);
                return DecodeBitmap(bytes);
            }
            finally
            {
                NetworkQueue.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Super.Log(e);
        }

        return null;
    }

    public static async Task<SKBitmap> LoadImageOnPlatformAsync(ImageSource source, CancellationToken cancel)
    {
        if (source == null)
        {
            return null;
        }

        try
        {
            // "native://name.png": the web has no images of its own besides the site's files, so it is the file a plain name loads
            if (source is UriImageSource nativeUri && nativeUri.Uri?.OriginalString is { } original
                && original.StartsWith("native://", StringComparison.OrdinalIgnoreCase))
            {
                return await LoadFromFile(original.Substring("native://".Length).Trim('/'), cancel);
            }

            if (source is StreamImageSource streamSource)
            {
                using var stream = await streamSource.Stream(cancel);
                return await DecodeBitmapAsync(stream, cancel);
            }

            if (source is UriImageSource uriSource)
            {
                return await LoadImageFromInternetAsync(uriSource, cancel);
            }

            if (source is FileImageSource fileSource)
            {
                return await LoadFromFile(fileSource.File, cancel);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Super.Log(e);
        }

        return null;
    }

    private static HttpClient GetHttpClient()
    {
        return Super.Services?.GetService<HttpClient>();
    }

    private static SKBitmap DecodeBitmap(byte[] bytes)
    {
        return bytes == null || bytes.Length == 0 ? null : SKBitmap.Decode(bytes);
    }

    private static async Task<SKBitmap> DecodeBitmapAsync(Stream stream, CancellationToken cancel)
    {
        if (stream == null)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancel);
        return DecodeBitmap(buffer.ToArray());
    }

    private string ResolveRegisteredSource(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        var normalizedPath = NormalizeFilePath(path);
        if (_registeredSources.TryGetValue(normalizedPath, out var registered))
        {
            return registered;
        }

        var fileName = Path.GetFileName(normalizedPath);
        if (!string.IsNullOrWhiteSpace(fileName) &&
            !string.Equals(fileName, normalizedPath, StringComparison.OrdinalIgnoreCase) &&
            _registeredSources.TryGetValue(fileName, out registered))
        {
            return registered;
        }

        return normalizedPath;
    }

    private static string NormalizeFilePath(string filename)
    {
        if (string.IsNullOrWhiteSpace(filename))
        {
            return string.Empty;
        }

        var normalized = filename.Replace('\\', '/');
        if (Uri.TryCreate(normalized, UriKind.Absolute, out var absoluteUri))
        {
            return absoluteUri.ToString();
        }

        if (normalized.StartsWith("wwwroot/", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[7..];
        }

        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        if (normalized == ".")
        {
            return string.Empty;
        }

        return normalized.Replace("//", "/");
    }

    private static string NormalizeRegisteredSource(string sourceUrl)
    {
        var normalized = NormalizeFilePath(sourceUrl);
        return normalized;
    }

    private static string ResolveRequestPath(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return source;
        }

        if (source.SafeContainsInLower(NativeFilePrefix))
        {
            return source;
        }

        if (Uri.TryCreate(source, UriKind.Absolute, out var absoluteUri))
        {
            return absoluteUri.ToString();
        }

        var normalized = NormalizeRegisteredSource(source);
        if (string.IsNullOrWhiteSpace(normalized) || normalized.StartsWith('/'))
        {
            return normalized;
        }

        var client = GetHttpClient();
        var baseUri = client?.BaseAddress;
        if (baseUri == null)
        {
            return normalized;
        }

        return new Uri(baseUri, normalized).ToString();
    }
}
