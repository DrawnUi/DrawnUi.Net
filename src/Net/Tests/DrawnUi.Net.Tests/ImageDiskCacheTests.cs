using System.Net;
using DrawnUi.Draw;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// ImageDiskCache: a downloaded image is saved and loaded back from disk without the network, a response that is not
/// an image is not cached, and the folder is trimmed to the size limit by least recent use.
/// </summary>
[Collection("ImageDiskCache")]
public class ImageDiskCacheTests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), "drawnui-disk-cache-test-" + Guid.NewGuid().ToString("N"));
    readonly long _maxBytes = ImageDiskCache.MaxBytes;

    public ImageDiskCacheTests() => ImageDiskCache.Folder = _folder;

    public void Dispose()
    {
        ImageDiskCache.Clear();
        ImageDiskCache.MaxBytes = _maxBytes;
    }

    sealed class Server : HttpMessageHandler
    {
        public int Requests;
        public byte[] Body;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Interlocked.Increment(ref Requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Body) });
        }
    }

    static byte[] Png(int size)
    {
        using var bitmap = new SKBitmap(size, size);
        bitmap.Erase(SKColors.Coral);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Fact]
    public async Task SavesThenLoadsFromDisk()
    {
        var server = new Server { Body = Png(32) };
        using var client = new HttpClient(server);
        var uri = new Uri("https://example.test/a.png");

        Assert.Null(ImageDiskCache.TryLoad(uri));
        using (var downloaded = await ImageDiskCache.DownloadAsync(client, uri, CancellationToken.None))
            Assert.Equal(32, downloaded.Width);

        using var cached = ImageDiskCache.TryLoad(uri);
        Assert.NotNull(cached);
        Assert.Equal(32, cached.Height);
        Assert.Equal(1, server.Requests);
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
    }

    [Fact]
    public async Task NotAnImage_NotCached()
    {
        var server = new Server { Body = "<html>not found</html>"u8.ToArray() };
        using var client = new HttpClient(server);
        var uri = new Uri("https://example.test/missing.png");

        Assert.Null(await ImageDiskCache.DownloadAsync(client, uri, CancellationToken.None));
        Assert.Null(ImageDiskCache.TryLoad(uri));
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task TrimsLeastRecentlyUsed()
    {
        var body = Png(64);
        var server = new Server { Body = body };
        using var client = new HttpClient(server);
        ImageDiskCache.MaxBytes = body.Length * 3 + 1; // room for 3

        var uris = Enumerable.Range(0, 5).Select(i => new Uri($"https://example.test/{i}.png")).ToArray();
        for (var i = 0; i < uris.Length; i++)
        {
            (await ImageDiskCache.DownloadAsync(client, uris[i], CancellationToken.None))?.Dispose();
            File.SetLastWriteTimeUtc(ImageDiskCache.GetPath(uris[i]), DateTime.UtcNow.AddMinutes(i - 10));
            await WaitForTrimAsync();
        }

        var kept = uris.Where(u => File.Exists(ImageDiskCache.GetPath(u))).ToArray();
        Assert.True(kept.Length <= 3, $"{kept.Length} files kept");
        Assert.Contains(uris[4], kept); // the newest stays
        Assert.DoesNotContain(uris[0], kept); // the oldest goes
    }

    static async Task WaitForTrimAsync()
    {
        for (var i = 0; i < 50; i++)
            await Task.Delay(10);
    }
}
