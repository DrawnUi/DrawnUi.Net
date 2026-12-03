using System.Security.Cryptography;
using System.Text;

namespace DrawnUi.Draw;

/// <summary>
/// Disk cache of downloaded images, kept between app starts: the original bytes of each web image are saved as one
/// file named by a hash of its address, the least recently used files are deleted above <see cref="MaxBytes"/>,
/// nothing expires. Files are decoded by Skia straight from disk, so a cache hit allocates no managed buffer.
/// Used by <see cref="SkiaImageManager"/> for http(s) sources when <see cref="Enabled"/> is true.
/// </summary>
public static class ImageDiskCache
{
    /// <summary>
    /// Save downloaded images on disk and load them from there on later requests, also after an app restart.
    /// Default true, false in the browser (the browser caches web images itself).
    /// </summary>
    public static bool Enabled = !OperatingSystem.IsBrowser();

    /// <summary>
    /// Size limit of the cache folder in bytes. Default 250 MB. Above it the least recently used files are deleted
    /// in the background down to 90% of the limit.
    /// </summary>
    public static long MaxBytes = 250L * 1024 * 1024;

    static string _folder;
    static bool _folderCreated;

    /// <summary>
    /// Folder holding the cached files. Default: the platform's cache folder (MAUI), else the user's local app data,
    /// in a "drawnui-images" subfolder. Set it before the first image loads.
    /// </summary>
    public static string Folder
    {
        get => _folder ??= DefaultFolder();
        set
        {
            _folder = value;
            _folderCreated = false;
            _knownBytes = -1;
        }
    }

    static string DefaultFolder()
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
    public static string GetPath(Uri uri)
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

        return Path.Combine(Folder, Convert.ToHexString(hash[..16]));
    }

    /// <summary>
    /// The cached image of this address decoded, or null when it is not cached. A file that no longer decodes is deleted.
    /// </summary>
    public static SKBitmap TryLoad(Uri uri)
    {
        var path = GetPath(uri);
        if (!File.Exists(path))
            return null;

        var bitmap = SKBitmap.Decode(path);
        if (bitmap == null)
        {
            TryDelete(path);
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
    public static async Task<SKBitmap> DownloadAsync(HttpClient client, Uri uri, CancellationToken cancel)
    {
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (!response.IsSuccessStatusCode)
            return null;

        var path = GetPath(uri);
        if (!_folderCreated)
        {
            Directory.CreateDirectory(Folder);
            _folderCreated = true;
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
            Added(length);
            return bitmap;
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>
    /// Deletes every cached file.
    /// </summary>
    public static void Clear()
    {
        try
        {
            if (Directory.Exists(Folder))
                Directory.Delete(Folder, true);
        }
        catch (Exception e)
        {
            Super.Log(e);
        }

        _folderCreated = false;
        Interlocked.Exchange(ref _knownBytes, 0);
    }

    static long _knownBytes = -1; // -1 = folder not scanned yet
    static int _trimming;

    static void Added(long bytes)
    {
        var known = Interlocked.Read(ref _knownBytes);
        var total = known < 0 ? long.MaxValue : Interlocked.Add(ref _knownBytes, bytes);
        if (total > MaxBytes && Interlocked.Exchange(ref _trimming, 1) == 0)
            Task.Run(Trim);
    }

    /// <summary>
    /// Sums the folder and deletes the least recently used files down to 90% of <see cref="MaxBytes"/>; also removes
    /// temporary files an interrupted download left behind.
    /// </summary>
    static void Trim()
    {
        try
        {
            var dir = new DirectoryInfo(Folder);
            if (!dir.Exists)
            {
                Interlocked.Exchange(ref _knownBytes, 0);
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
                        TryDelete(file.FullName);
                    continue;
                }

                files.Add(file);
                total += file.Length;
            }

            if (total > MaxBytes)
            {
                var target = MaxBytes / 10 * 9;
                files.Sort((a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
                foreach (var file in files)
                {
                    if (total <= target)
                        break;
                    if (TryDelete(file.FullName))
                        total -= file.Length;
                }
            }

            Interlocked.Exchange(ref _knownBytes, total);
        }
        catch (Exception e)
        {
            Super.Log(e);
        }
        finally
        {
            Interlocked.Exchange(ref _trimming, 0);
        }
    }

    static bool TryDelete(string path)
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
