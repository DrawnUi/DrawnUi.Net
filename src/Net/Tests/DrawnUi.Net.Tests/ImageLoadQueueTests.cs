using System.Net;
using DrawnUi.Draw;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// The image load queue: at most MaxParallelLoads network loads at once, the rest wait by priority.
/// SkiaImageManager exposes RunningCount / QueuedCount; a query on a local file name is ignored for the disk read.
/// </summary>
// the image manager is process-wide: its queue, and its loading lock that any fast fling in another class takes
[Collection("Multithreaded")]
public class ImageLoadQueueTests
{
    [Fact]
    public async Task Queue_HandsSlotsByPriority_AndDropsCancelled()
    {
        var queue = new ImageLoadQueue(() => 2);
        await queue.WaitAsync(LoadPriority.Normal);
        await queue.WaitAsync(LoadPriority.Normal);

        var order = new List<string>();
        var cancelled = new CancellationTokenSource();
        var low = queue.WaitAsync(LoadPriority.Low).ContinueWith(_ => order.Add("low"));
        var normal = queue.WaitAsync(LoadPriority.Normal).ContinueWith(_ => order.Add("normal"));
        var gone = queue.WaitAsync(LoadPriority.High, cancelled.Token);
        var high = queue.WaitAsync(LoadPriority.High).ContinueWith(_ => order.Add("high"));

        Assert.Equal(2, queue.RunningCount);
        Assert.Equal(4, queue.QueuedCount);

        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gone);
        Assert.Equal(3, queue.QueuedCount);

        queue.Release();
        await high;
        queue.Release();
        await normal;
        queue.Release();
        await low;

        Assert.Equal(new[] { "high", "normal", "low" }, order);
        Assert.Equal(2, queue.RunningCount);
        Assert.Equal(0, queue.QueuedCount);
    }

    /// <summary>
    /// A visible picture whose url is already being preloaded at Low priority waits for the next free slot, not for
    /// every Low preload queued before it.
    /// </summary>
    [Fact]
    public async Task VisibleRequest_JoiningAPreload_GetsTheNextSlot()
    {
        var port = Random.Shared.Next(41000, 49000);
        using var server = new HttpListener();
        server.Prefixes.Add($"http://localhost:{port}/");
        server.Start();
        var png = SkiaPng();
        _ = Task.Run(async () =>
        {
            while (server.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await server.GetContextAsync(); }
                catch { return; }
                _ = Task.Run(async () =>
                {
                    await Task.Delay(200);
                    ctx.Response.ContentType = "image/png";
                    await ctx.Response.OutputStream.WriteAsync(png);
                    ctx.Response.Close();
                });
            }
        });

        var manager = SkiaImageManager.Instance;
        var previous = SkiaImageManager.MaxParallelLoads;
        SkiaImageManager.MaxParallelLoads = 1;
        var id = Guid.NewGuid().ToString("N");
        var urls = Enumerable.Range(0, 6).Select(i => $"http://localhost:{port}/raise-{id}.png?n={i}").ToList();
        try
        {
            var done = new List<string>();
            var preload = manager.PreloadImages(urls, LoadPriority.Low);
            for (var wait = 0; wait < 200 && manager.RunningCount + manager.QueuedCount < urls.Count; wait++)
                await Task.Delay(5);

            var visible = manager.LoadImageManagedAsync(new UriImageSource { Uri = new Uri(urls[^1]) }, new CancellationTokenSource());
            var others = urls.Take(urls.Count - 1).Select(url => Task.Run(async () =>
            {
                while (manager.GetFromCache(url) == null)
                    await Task.Delay(5);
                lock (done)
                    done.Add(url);
            })).ToList();

            Assert.NotNull(await visible);
            int loadedBefore;
            lock (done)
                loadedBefore = done.Count;
            // only the preload that already held the slot may finish first
            Assert.True(loadedBefore <= 1, $"{loadedBefore} preloads finished before the visible picture");

            await preload;
            await Task.WhenAll(others);
        }
        finally
        {
            SkiaImageManager.MaxParallelLoads = previous;
            foreach (var url in urls)
                manager.RemoveFromCache(url);
            server.Stop();
        }
    }

    /// <summary>
    /// CancelAll cancels the network loads still waiting for a slot, as on MAUI: their callers see a cancel (their
    /// token source is cancelled, so SkiaImage raises no Error); a load already running finishes.
    /// </summary>
    [Fact]
    public async Task CancelAll_CancelsWaitingLoads_RunningOneFinishes()
    {
        var port = Random.Shared.Next(41000, 49000);
        using var server = new HttpListener();
        server.Prefixes.Add($"http://localhost:{port}/");
        server.Start();
        var png = SkiaPng();
        _ = Task.Run(async () =>
        {
            while (server.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await server.GetContextAsync(); }
                catch { return; }
                _ = Task.Run(async () =>
                {
                    await Task.Delay(300);
                    ctx.Response.ContentType = "image/png";
                    await ctx.Response.OutputStream.WriteAsync(png);
                    ctx.Response.Close();
                });
            }
        });

        var manager = SkiaImageManager.Instance;
        var previous = SkiaImageManager.MaxParallelLoads;
        SkiaImageManager.MaxParallelLoads = 1;
        var id = Guid.NewGuid().ToString("N");
        var urls = Enumerable.Range(0, 3).Select(i => $"http://localhost:{port}/cancel-{id}.png?n={i}").ToList();
        try
        {
            var tokens = urls.Select(_ => new CancellationTokenSource()).ToList();
            var loads = new List<Task<SKBitmap>>();
            for (var i = 0; i < urls.Count; i++)
            {
                loads.Add(manager.LoadImageManagedAsync(new UriImageSource { Uri = new Uri(urls[i]) }, tokens[i]));
                for (var wait = 0; wait < 100 && manager.RunningCount + manager.QueuedCount <= i; wait++)
                    await Task.Delay(5);
            }

            manager.CancelAll();

            var running = await loads[0];
            Assert.NotNull(running);
            Assert.False(tokens[0].IsCancellationRequested);
            for (var i = 1; i < loads.Count; i++)
            {
                SKBitmap waiting = null;
                try { waiting = await loads[i]; }
                catch (OperationCanceledException) { }
                Assert.Null(waiting);
                Assert.True(tokens[i].IsCancellationRequested, $"load {i} was not cancelled");
            }
        }
        finally
        {
            SkiaImageManager.MaxParallelLoads = previous;
            foreach (var url in urls)
                manager.RemoveFromCache(url);
            server.Stop();
        }
    }

    [Fact]
    public async Task PreloadImages_NetworkLoadsRunMaxParallelAtOnce()
    {
        var port = Random.Shared.Next(41000, 49000);
        using var server = new HttpListener();
        server.Prefixes.Add($"http://localhost:{port}/");
        server.Start();
        var png = SkiaPng();
        _ = Task.Run(async () =>
        {
            while (server.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await server.GetContextAsync(); }
                catch { return; }
                _ = Task.Run(async () =>
                {
                    await Task.Delay(150);
                    ctx.Response.ContentType = "image/png";
                    await ctx.Response.OutputStream.WriteAsync(png);
                    ctx.Response.Close();
                });
            }
        });

        var manager = SkiaImageManager.Instance;
        var previous = SkiaImageManager.MaxParallelLoads;
        SkiaImageManager.MaxParallelLoads = 3;
        try
        {
            var urls = Enumerable.Range(0, 8).Select(i => $"http://localhost:{port}/glass.png?queue={i}").ToList();
            var peakRunning = 0;
            var peakQueued = 0;
            var preload = manager.PreloadImages(urls, LoadPriority.Low);
            while (!preload.IsCompleted)
            {
                peakRunning = Math.Max(peakRunning, manager.RunningCount);
                peakQueued = Math.Max(peakQueued, manager.QueuedCount);
                await Task.Delay(2);
            }

            await preload;
            Assert.Equal(3, peakRunning);
            Assert.True(peakQueued >= 4, $"queued peak {peakQueued}"); // other tests share the static queue, so no upper bound
            Assert.All(urls, url => Assert.NotNull(manager.GetFromCache(url)));
            Assert.True(manager.RemoveFromCache(urls[0]));
            Assert.Null(manager.GetFromCache(urls[0]));
        }
        finally
        {
            SkiaImageManager.MaxParallelLoads = previous;
            server.Stop();
        }
    }

    [Fact]
    public async Task LocalFileWithQuery_LoadsFromDisk()
    {
        var file = Path.Combine(Path.GetTempPath(), $"drawnui-queue-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(file, SkiaPng());
        try
        {
            var urls = Enumerable.Range(0, 3).Select(i => $"{file}?queue={i}").ToList();
            await SkiaImageManager.Instance.PreloadImages(urls, LoadPriority.Low);

            Assert.All(urls, url => Assert.NotNull(SkiaImageManager.Instance.GetFromCache(url)));
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>
    /// A fast fling locks image loading for the whole app while it runs. A page closed mid-fling must leave it unlocked:
    /// the canvas drops a disposed control's animators without their stop, and every later load used to wait forever.
    /// </summary>
    [Fact]
    public void ScrollDisposedMidFling_UnlocksImageLoading()
    {
        var host = new DrawnUi.Testing.HeadlessCanvasHost(300, 600, scale: 1f, background: Colors.Black);
        host.Canvas.Content = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                Children = Enumerable.Range(0, 200).Select(i => (SkiaControl)new SkiaShape
                {
                    HeightRequest = 80,
                    BackgroundColor = Colors.DarkSlateBlue,
                    HorizontalOptions = LayoutOptions.Fill,
                }).ToList()
            }
        };
        host.AdvanceFrames(4);

        new DrawnUi.Testing.GestureRobot(host).Pan(150, 560, 150, 60, durationMs: 60, steps: 6); // ~8000 pt/s
        host.AdvanceFrames(2);
        Assert.True(SkiaImageManager.Instance.IsLoadingLocked, "the fling did not lock image loading");

        host.Dispose();

        Assert.False(SkiaImageManager.Instance.IsLoadingLocked, "image loading stayed locked after the scroll was disposed");
    }

    /// <summary>
    /// A wheel spinning the content faster than VelocityImageLoaderLock holds new picture loads like a fast fling: one
    /// notch alone holds nothing, a fast spin holds, and the hold ends shortly after the wheel stops.
    /// </summary>
    [Fact]
    public void FastWheel_HoldsImageLoading_UntilItStops()
    {
        using var host = new DrawnUi.Testing.HeadlessCanvasHost(300, 600, scale: 1f, background: Colors.Black);
        host.Canvas.Content = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            ZoomLocked = true,
            Content = new SkiaStack
            {
                Children = Enumerable.Range(0, 400).Select(i => (SkiaControl)new SkiaShape
                {
                    HeightRequest = 80,
                    BackgroundColor = Colors.DarkSlateBlue,
                    HorizontalOptions = LayoutOptions.Fill,
                }).ToList()
            }
        };
        host.AdvanceFrames(4);
        var robot = new DrawnUi.Testing.GestureRobot(host);

        robot.WheelScroll(150, 300, -120); // one notch: 150 pt
        Assert.False(SkiaImageManager.Instance.IsLoadingLocked, "a single notch held image loading");
        Thread.Sleep(400);

        for (var i = 0; i < 6; i++) // notches 30 ms apart: 5000 pt/s
        {
            robot.WheelScroll(150, 300, -120);
            Thread.Sleep(30);
        }
        Assert.True(SkiaImageManager.Instance.IsLoadingLocked, "a fast wheel did not hold image loading");

        var released = false;
        for (var i = 0; i < 100 && !released; i++)
        {
            Thread.Sleep(10);
            released = !SkiaImageManager.Instance.IsLoadingLocked;
        }
        Assert.True(released, "image loading stayed held after the wheel stopped");
    }

    /// <summary>
    /// During a fling only network downloads wait: a local file still loads, a picture already in memory comes back at
    /// once, and a web address that is not on disk waits until the fling ends.
    /// </summary>
    [Fact]
    public async Task Fling_HoldsOnlyNetworkLoads()
    {
        var manager = SkiaImageManager.Instance;
        var file = Path.Combine(Path.GetTempPath(), $"dui-fling-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(file, SkiaPng());
        var web = new Uri($"http://127.0.0.1:9/dui-fling-{Guid.NewGuid():N}.png"); // never cached, never answers
        var waiting = new CancellationTokenSource();
        try
        {
            manager.IsLoadingLocked = true;

            var local = manager.LoadImageManagedAsync(ImageSource.FromFile(file), new CancellationTokenSource());
            Assert.True(await Task.WhenAny(local, Task.Delay(5000)) == local, "a local file waited for the fling");
            Assert.NotNull(await local);

            var again = manager.LoadImageManagedAsync(ImageSource.FromFile(file), new CancellationTokenSource());
            Assert.True(again.IsCompleted, "a picture in memory waited for the fling");

            Assert.True(SkiaImageManager.NeedsNetwork(web));
            var download = manager.LoadImageManagedAsync(ImageSource.FromUri(web), waiting);
            await Task.Delay(300);
            Assert.False(download.IsCompleted, "a network download started during the fling");
        }
        finally
        {
            manager.IsLoadingLocked = false;
            waiting.Cancel();
            File.Delete(file);
        }
    }

    private static byte[] SkiaPng()
    {
        using var bitmap = new SKBitmap(4, 4);
        bitmap.Erase(SKColors.Orange);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
