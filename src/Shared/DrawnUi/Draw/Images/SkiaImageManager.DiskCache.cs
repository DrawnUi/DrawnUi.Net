using System.Security.Cryptography;
using System.Text;

namespace DrawnUi.Draw;

/// <summary>
/// Disk cache of downloaded images, kept between app starts: the original bytes of each web image are saved as one
/// file named by a hash of its address, the least recently used files are deleted above <see cref="DiskCacheMaxBytes"/>,
/// nothing expires. Files are decoded by Skia straight from disk, so a cache hit allocates no managed buffer.
/// Used for http(s) sources when <see cref="UseDiskCache"/> is true; decoded pictures stay in the memory cache above it.
/// </summary>
public partial class SkiaImageManager
{
    /// <summary>
    /// Save downloaded images on disk and load them from there on later requests, also after an app restart.
    /// Default true, false in the browser (the browser caches web images itself).
    /// </summary>
    public static bool UseDiskCache { get; set; } = !OperatingSystem.IsBrowser();

    /// <summary>
    /// Size limit of the cache folder in bytes. Default 250 MB. Above it the least recently used files are deleted
    /// in the background down to 90% of the limit.
    /// </summary>
    public static long DiskCacheMaxBytes { get; set; } = 250L * 1024 * 1024;

    static string _diskFolder;
    static bool _diskFolderCreated;

    /// <summary>
    /// Folder holding the cached files. Default: the platform's cache folder (MAUI), else the user's local app data,
    /// in a "drawnui-images" subfolder. Set it before the first image loads.
    /// </summary>
    public static string DiskCacheFolder
    {
        get => _diskFolder ??= DefaultDiskCacheFolder();
        set
        {
            _diskFolder = value;
            _diskFolderCreated = false;
            _diskKnownBytes = -1;
        }
    }

    static string DefaultDiskCacheFolder()
    {
#if !BROWSER && !DRAWNUI_NET
        return Path.Combine(Microsoft.Maui.Storage.FileSystem.CacheDirectory, "drawnui-images");
#else
        var app = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "app";
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), app,
            "drawnui-images");
#endif
    }

    /// <summary>
    /// The cache file of this address (it may not exist).
    /// </summary>
    public static string GetDiskCachePath(Uri uri)
    {
        var url = uri.AbsoluteUri;
        Span<byte> hash = stackalloc byte[32];
        var max = Encoding.UTF8.GetMaxByteCount(url.Length);
        if (max <= 1024)
        {
            Span<byte> utf8 = stackalloc byte[max];
            SHA256.HashData(utf8[..Encoding.UTF8.GetBytes(url, utf8)], hash);
        }
        else
        {
            SHA256.HashData(Encoding.UTF8.GetBytes(url), hash);
        }

        return Path.Combine(DiskCacheFolder, Convert.ToHexString(hash[..16]));
    }

    /// <summary>
    /// True when loading this address has to go to the network: an http(s) address that is not in the disk cache.
    /// While a list flings (<see cref="IsLoadingLocked"/>) only these loads wait; files, app resources and disk-cached
    /// pictures keep loading, so rows coming into view show them at once (as Glide and Coil hold only network loads).
    /// </summary>
    public static bool NeedsNetwork(Uri uri)
    {
        if (uri == null || !uri.IsAbsoluteUri || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return false;
        return !UseDiskCache || !File.Exists(GetDiskCachePath(uri));
    }

    /// <summary>
    /// The cached image of this address decoded, or null when it is not cached. A file that no longer decodes is deleted.
    /// </summary>
    public static SKBitmap LoadFromDiskCache(Uri uri)
    {
        var path = GetDiskCachePath(uri);
        if (!File.Exists(path))
            return null;

        var bitmap = SKBitmap.Decode(path);
        if (bitmap == null)
        {
            TryDeleteDiskFile(path);
            return null;
        }

        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow); // least recently used order for the trim
        }
        catch (Exception)
        {
            // read-only or gone meanwhile: the image is loaded anyway
        }

        return bitmap;
    }

    /// <summary>
    /// Downloads the image into the cache and returns it decoded, or null when the request fails or the data is not
    /// an image (nothing is cached then). The bytes go from the network to the file through a pooled buffer.
    /// </summary>
    public static async Task<SKBitmap> DownloadToDiskCacheAsync(HttpClient client, Uri uri, CancellationToken cancel)
    {
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (!response.IsSuccessStatusCode)
            return null;

        var path = GetDiskCachePath(uri);
        if (!_diskFolderCreated)
        {
            Directory.CreateDirectory(DiskCacheFolder);
            _diskFolderCreated = true;
        }

        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            long length;
            await using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1,
                             FileOptions.Asynchronous))
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancel);
                await stream.CopyToAsync(file, cancel);
                length = file.Length;
            }

            var bitmap = SKBitmap.Decode(temp);
            if (bitmap == null)
                return null;

            File.Move(temp, path, true);
            DiskCacheAdded(length);
            return bitmap;
        }
        finally
        {
            TryDeleteDiskFile(temp);
        }
    }

    /// <summary>
    /// Deletes every cached file.
    /// </summary>
    public static void ClearDiskCache()
    {
        try
        {
            if (Directory.Exists(DiskCacheFolder))
                Directory.Delete(DiskCacheFolder, true);
        }
        catch (Exception e)
        {
            Super.Log(e);
        }

        _diskFolderCreated = false;
        Interlocked.Exchange(ref _diskKnownBytes, 0);
    }

    static long _diskKnownBytes = -1; // -1 = folder not scanned yet
    static int _diskTrimming;

    static void DiskCacheAdded(long bytes)
    {
        var known = Interlocked.Read(ref _diskKnownBytes);
        var total = known < 0 ? long.MaxValue : Interlocked.Add(ref _diskKnownBytes, bytes);
        if (total > DiskCacheMaxBytes && Interlocked.Exchange(ref _diskTrimming, 1) == 0)
            Task.Run(TrimDiskCache);
    }

    /// <summary>
    /// Sums the folder and deletes the least recently used files down to 90% of <see cref="DiskCacheMaxBytes"/>; also removes
    /// temporary files an interrupted download left behind.
    /// </summary>
    static void TrimDiskCache()
    {
        try
        {
            var dir = new DirectoryInfo(DiskCacheFolder);
            if (!dir.Exists)
            {
                Interlocked.Exchange(ref _diskKnownBytes, 0);
                return;
            }

            var files = new List<FileInfo>();
            long total = 0;
            var staleTemp = DateTime.UtcNow.AddHours(-1);
            foreach (var file in dir.EnumerateFiles())
            {
                if (file.Name.EndsWith(".tmp", StringComparison.Ordinal))
                {
                    if (file.LastWriteTimeUtc < staleTemp)
                        TryDeleteDiskFile(file.FullName);
                    continue;
                }

                files.Add(file);
                total += file.Length;
            }

            if (total > DiskCacheMaxBytes)
            {
                var target = DiskCacheMaxBytes / 10 * 9;
                files.Sort((a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
                foreach (var file in files)
                {
                    if (total <= target)
                        break;
                    if (TryDeleteDiskFile(file.FullName))
                        total -= file.Length;
                }
            }

            Interlocked.Exchange(ref _diskKnownBytes, total);
        }
        catch (Exception e)
        {
            Super.Log(e);
        }
        finally
        {
            Interlocked.Exchange(ref _diskTrimming, 0);
        }
    }

    static bool TryDeleteDiskFile(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
