using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using DrawnUi.Draw;
using SkiaSharp;

namespace DrawnUi.Maps;

/// <summary>Tile pictures shared by every map of the app: memory, then disk (not in the browser), then the server.</summary>
internal static class MapTiles
{
    // about 64 MB decoded, several screens of a dense phone
    private const int Capacity = 256;

    private sealed class Entry
    {
        public SKImage Image;

        public long Used;
    }

    private static readonly object Sync = new();

    private static readonly Dictionary<(string Template, TileKey Tile), Entry> Ready = new();

    private static readonly Dictionary<(string Template, TileKey Tile), Task<bool>> Loading = new();

    private static readonly Dictionary<(string Template, TileKey Tile), (int Times, long NextMs)> Failed = new();

    private static readonly ConcurrentDictionary<string, HttpClient> Clients = new();

    private static long _clock;

    private static bool _refusedLogged;

    /// <summary>Tests replace the network.</summary>
    internal static Func<HttpMessageHandler> CreateHandler = () => new HttpClientHandler();

    internal static SKImage Find(TileSource source, TileKey tile)
    {
        lock (Sync)
        {
            if (!Ready.TryGetValue((source.Template, tile), out var entry))
                return null;

            entry.Used = ++_clock;
            return entry.Image;
        }
    }

    /// <summary>Milliseconds until a failed tile may be asked for again, 0 = now: 1, 2, 4... seconds, up to a minute.</summary>
    internal static long RetryInMs(TileSource source, TileKey tile)
    {
        lock (Sync)
        {
            return Failed.TryGetValue((source.Template, tile), out var failure)
                ? Math.Max(0, failure.NextMs - Environment.TickCount64)
                : 0;
        }
    }

    /// <summary>True when the picture is here. Never throws.</summary>
    internal static Task<bool> Load(TileSource source, TileKey tile)
    {
        var key = (source.Template, tile);
        lock (Sync)
        {
            if (Ready.ContainsKey(key))
                return Task.FromResult(true);

            if (Loading.TryGetValue(key, out var task))
                return task;

            // the browser has one thread, a pool task would wait behind its frames
            task = OperatingSystem.IsBrowser() ? LoadCore(source, tile) : Task.Run(() => LoadCore(source, tile));
            if (!task.IsCompleted)
                Loading[key] = task;

            return task;
        }
    }

    /// <summary>For tests: waits for the downloads still running, so none lands in the next test, then forgets everything.</summary>
    internal static void Clear()
    {
        while (true)
        {
            Task[] running;
            lock (Sync)
                running = Loading.Values.ToArray();

            if (running.Length == 0)
                break;

            Task.WaitAll(running);
        }

        lock (Sync)
        {
            Ready.Clear();
            Failed.Clear();
        }

        Clients.Clear();
    }

    private static async Task<bool> LoadCore(TileSource source, TileKey tile)
    {
        var key = (source.Template, tile);
        SKImage image = null;
        try
        {
            image = await Read(source, source.GetUri(tile));
        }
        catch (Exception e)
        {
            Super.Log($"[SkiaMap] tile {tile.Z}/{tile.X}/{tile.Y}: {e.Message}");
        }

        lock (Sync)
        {
            Loading.Remove(key);
            if (image == null)
            {
                var times = Failed.TryGetValue(key, out var failure) ? failure.Times + 1 : 0;
                Failed[key] = (times, Environment.TickCount64 + Math.Min(60_000, 1000L << Math.Min(times, 6)));
                return false;
            }

            Failed.Remove(key);
            if (Ready.Count >= Capacity)
            {
                // not disposed: a recorded frame may still hold the picture
                foreach (var old in Ready.OrderBy(pair => pair.Value.Used).Take(Capacity / 4).Select(pair => pair.Key).ToArray())
                    Ready.Remove(old);
            }

            Ready[key] = new Entry
            {
                Image = image,
                Used = ++_clock,
            };
            return true;
        }
    }

    private static async Task<SKImage> Read(TileSource source, Uri uri)
    {
        var client = Clients.GetOrAdd(source.UserAgent, CreateClient);
        if (!SkiaImageManager.UseDiskCache)
        {
            using var response = await client.GetAsync(uri);
            response.EnsureSuccessStatusCode();
            using var encoded = SKImage.FromEncodedData(await response.Content.ReadAsByteArrayAsync());
            return encoded?.ToRasterImage(true); // decoded here, not in the middle of a frame
        }

        // read without the image manager's "last used" stamp: the file's time is the time of the download
        var path = SkiaImageManager.GetDiskCachePath(uri);
        var saved = new FileInfo(path);
        if (saved.Exists && DateTime.UtcNow - saved.LastWriteTimeUtc < source.MaxAge && ToImage(SKBitmap.Decode(path)) is { } fresh)
            return fresh;

        SKBitmap loaded = null;
        try
        {
            loaded = await SkiaImageManager.DownloadToDiskCacheAsync(client, uri, CancellationToken.None);
        }
        catch (Exception) when (saved.Exists)
        {
            // no network: the old tile is better than a hole
        }

        return ToImage(loaded ?? (saved.Exists ? SKBitmap.Decode(path) : null));
    }

    private static SKImage ToImage(SKBitmap bitmap)
    {
        if (bitmap == null)
            return null;

        using (bitmap)
        {
            bitmap.SetImmutable(); // the image shares the pixels instead of copying them
            return SKImage.FromBitmap(bitmap);
        }
    }

    private static HttpClient CreateClient(string userAgent)
    {
        var client = new HttpClient(new RefusedTiles(CreateHandler()))
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
        if (!OperatingSystem.IsBrowser())
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent);

        return client;
    }

    /// <summary>
    /// OpenStreetMap answers a refused request with status 200 and a picture saying "Access blocked". It becomes an
    /// error here, so it is neither shown nor saved. A browser hides the x-blocked header from the page, there the
    /// missing caching tells: real tiles always allow it.
    /// </summary>
    private sealed class RefusedTiles(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var response = await base.SendAsync(request, cancel);
            if (response.IsSuccessStatusCode && (response.Headers.Contains("x-blocked")
                                                 || request.RequestUri?.Host == TileSource.OpenStreetMapHost
                                                 && response.Headers.CacheControl?.NoCache == true))
            {
                response.StatusCode = HttpStatusCode.Forbidden;
                if (!_refusedLogged)
                {
                    _refusedLogged = true;
                    Super.Log("[SkiaMap] the tile server refuses this app. Check the User-Agent of the TileSource and "
                              + "https://operations.osmfoundation.org/policies/tiles/");
                }
            }

            return response;
        }
    }
}
