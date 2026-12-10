using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using DrawnUi.Draw;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A picture nobody waits for any more gives its network slot away at once: when the last request lets a load go
/// (a recycled SkiaImage got another source), the load leaves the line, or its download is aborted, and its late
/// answer is neither shown nor cached. A picture another request still wants, or a preload, keeps loading.
/// </summary>
[Collection("Multithreaded")]
public class ImageLoadCancelTests
{
    [Fact]
    public async Task LoadNobodyWaitsFor_IsAbortedAndFreesItsSlot()
    {
        using var server = new SlowServer(1500);
        var manager = SkiaImageManager.Instance;
        var previous = SkiaImageManager.MaxParallelLoads;
        SkiaImageManager.MaxParallelLoads = 1;
        var id = Guid.NewGuid().ToString("N");
        var flying = $"{server.Root}fly-{id}.png";
        var next = $"{server.Root}next-{id}.png";
        try
        {
            var flyingToken = new CancellationTokenSource();
            var flyingLoad = manager.LoadImageManagedAsync(new UriImageSource { Uri = new Uri(flying) }, flyingToken);
            await server.WaitFor($"fly-{id}");
            var nextLoad = manager.LoadImageManagedAsync(new UriImageSource { Uri = new Uri(next) }, new CancellationTokenSource());

            var clock = Stopwatch.StartNew();
            flyingToken.Cancel();
            await server.WaitFor($"next-{id}");
            Assert.True(clock.ElapsedMilliseconds < 1000, $"the next picture waited {clock.ElapsedMilliseconds} ms for the slot");

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => flyingLoad);
            Assert.NotNull(await nextLoad);
            await Task.Delay(300);
            Assert.Null(manager.GetFromCache(flying)); // the late answer is not cached

            var again = await manager.LoadImageManagedAsync(new UriImageSource { Uri = new Uri(flying) }, new CancellationTokenSource());
            Assert.NotNull(again); // asking again loads it again
        }
        finally
        {
            SkiaImageManager.MaxParallelLoads = previous;
            manager.RemoveFromCache(flying);
            manager.RemoveFromCache(next);
        }
    }

    [Fact]
    public async Task SharedLoad_KeepsLoadingForTheOtherRequest_AndForAPreload()
    {
        using var server = new SlowServer(400);
        var manager = SkiaImageManager.Instance;
        var id = Guid.NewGuid().ToString("N");
        var shared = $"{server.Root}shared-{id}.png";
        var preloaded = $"{server.Root}pre-{id}.png";
        try
        {
            var leaving = new CancellationTokenSource();
            var first = manager.LoadImageManagedAsync(new UriImageSource { Uri = new Uri(shared) }, leaving);
            var second = manager.LoadImageManagedAsync(new UriImageSource { Uri = new Uri(shared) }, new CancellationTokenSource());
            await server.WaitFor($"shared-{id}");
            leaving.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            Assert.NotNull(await second);
            Assert.Equal(1, server.Count($"shared-{id}"));

            var preload = manager.PreloadImage(new UriImageSource { Uri = new Uri(preloaded) });
            var cell = new CancellationTokenSource();
            var cellLoad = manager.LoadImageManagedAsync(new UriImageSource { Uri = new Uri(preloaded) }, cell);
            await server.WaitFor($"pre-{id}");
            cell.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cellLoad);
            await preload;
            Assert.NotNull(manager.GetFromCache(preloaded));
        }
        finally
        {
            manager.RemoveFromCache(shared);
            manager.RemoveFromCache(preloaded);
        }
    }

    internal sealed class SlowServer : IDisposable
    {
        readonly HttpListener _server = new();
        readonly ConcurrentDictionary<string, int> _hits = new();
        public readonly string Root;

        public SlowServer(int delayMs)
        {
            var port = Random.Shared.Next(41000, 49000);
            Root = $"http://localhost:{port}/";
            _server.Prefixes.Add(Root);
            _server.Start();
            var png = Png();
            _ = Task.Run(async () =>
            {
                while (_server.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = await _server.GetContextAsync(); }
                    catch { return; }
                    _hits.AddOrUpdate(ctx.Request.Url!.AbsolutePath.Trim('/').Replace(".png", ""), 1, (_, n) => n + 1);
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await Task.Delay(delayMs);
                            ctx.Response.ContentType = "image/png";
                            await ctx.Response.OutputStream.WriteAsync(png);
                            ctx.Response.Close();
                        }
                        catch { } // the client aborted
                    });
                }
            });
        }

        public int Count(string name) => _hits.TryGetValue(name, out var n) ? n : 0;

        public async Task WaitFor(string name)
        {
            for (var i = 0; i < 400 && Count(name) == 0; i++)
                await Task.Delay(5);
            Assert.True(Count(name) > 0, $"{name} never reached the server");
        }

        public void Dispose() => _server.Stop();

        static byte[] Png()
        {
            using var bitmap = new SKBitmap(4, 4);
            bitmap.Erase(SKColors.Orange);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }
    }
}
