using System.Collections.Concurrent;
using SkiaSharp;
using DrawnUi.Draw;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// SkiaImage.RetryLoading: a failed load is tried again after 1 s, 4 s, 15 s..., one timer per source shared by its
/// controls; a source change or a disposed control ends its retries. Same rules as DrawnUI for Rust and React.
/// </summary>
[Collection("ImageRetries")]
public class ImageRetryLoadingTests
{
    /// <summary>Requests per source; a source in <see cref="Working"/> loads, others fail.</summary>
    sealed class Probe
    {
        public readonly ConcurrentDictionary<string, int> Requests = new();
        public readonly ConcurrentDictionary<string, bool> Working = new();
        public int Of(string url) => Requests.TryGetValue(url, out var n) ? n : 0;
        public int DelayMs;
    }

    sealed class ProbeImage : SkiaImage
    {
        readonly Probe _probe;
        public ProbeImage(Probe probe) => _probe = probe;

        protected override Task<SKBitmap> LoadImageManagedAsync(ImageSource source, CancellationTokenSource cancel,
            LoadPriority priority = LoadPriority.Normal)
        {
            var url = ((UriImageSource)source).Uri.ToString();
            _probe.Requests.AddOrUpdate(url, 1, (_, n) => n + 1);
            return Load(url, cancel);
        }

        async Task<SKBitmap> Load(string url, CancellationTokenSource cancel)
        {
            if (_probe.DelayMs > 0)
                await Task.Delay(Random.Shared.Next(_probe.DelayMs));
            if (_probe.Working.ContainsKey(url))
            {
                var bitmap = new SKBitmap(2, 2);
                bitmap.Erase(ColorOf(url));
                return bitmap;
            }
            return null;
        }
    }

    /// <summary>Each source draws its own color, so a cell shows which source its picture came from.</summary>
    static SKColor ColorOf(string url)
    {
        var h = (uint)url.GetHashCode();
        return new SKColor((byte)h, (byte)(h >> 8), (byte)(h >> 16), 255);
    }

    static int _seed;
    static string NewUrl() => $"https://retry.test/{Interlocked.Increment(ref _seed)}-{Guid.NewGuid():N}.png";

    static ProbeImage Show(Probe probe, string url, int retries)
    {
        var image = new ProbeImage(probe) { RetryLoading = retries };
        image.SetImageSource(new UriImageSource { Uri = new Uri(url) });
        return image;
    }

    [Fact]
    public async Task RetryCountsFollowTheSetting()
    {
        var probe = new Probe();
        string none = NewUrl(), one = NewUrl(), two = NewUrl(), forever = NewUrl();
        var a = Show(probe, none, 0);
        var b = Show(probe, one, 1);
        var c = Show(probe, two, 2);
        var d = Show(probe, forever, -1);

        await Task.Delay(700);
        Assert.Equal(1, probe.Of(none));
        Assert.Equal(1, probe.Of(one));
        Assert.True(a.HasError && b.HasError);

        await Task.Delay(800); // 1.5 s: the first retry ran
        Assert.Equal(1, probe.Of(none));
        Assert.Equal(2, probe.Of(one));
        Assert.Equal(2, probe.Of(two));

        await Task.Delay(4300); // 5.8 s: the second retry (1 s + 4 s) ran for 2 and -1, never for 1
        Assert.Equal(1, probe.Of(none));
        Assert.Equal(2, probe.Of(one));
        Assert.Equal(3, probe.Of(two));
        Assert.Equal(3, probe.Of(forever));
        d.SetImageSource(null); // ends the endless one
    }

    [Fact]
    public async Task ARetryThatWorksShowsThePicture()
    {
        var probe = new Probe();
        var url = NewUrl();
        var image = Show(probe, url, 1);
        await Task.Delay(500);
        Assert.True(image.HasError);
        probe.Working[url] = true;
        await Task.Delay(1000);
        Assert.Equal(2, probe.Of(url));
        Assert.False(image.HasError);
    }

    [Fact]
    public async Task ASourceChangeEndsTheRetry()
    {
        var probe = new Probe();
        string old = NewUrl(), next = NewUrl();
        probe.Working[next] = true;
        var image = Show(probe, old, -1);
        await Task.Delay(400);
        image.SetImageSource(new UriImageSource { Uri = new Uri(next) });
        await Task.Delay(1400);
        Assert.Equal(1, probe.Of(old));
        Assert.Equal(1, probe.Of(next));
        Assert.False(image.HasError);
    }

    [Fact]
    public async Task WaitingControlsTakeASourceAnotherControlLoaded()
    {
        var probe = new Probe();
        var url = NewUrl();
        var a = Show(probe, url, -1);
        await Task.Delay(1500); // a retried at 1 s, failed again: now waits for the 4 s retry
        var b = Show(probe, url, -1);
        await Task.Delay(300);
        Assert.True(a.HasError && b.HasError);

        probe.Working[url] = true;
        var c = Show(probe, url, 0); // another control loads the source long before the next retry
        await Task.Delay(800);
        Assert.False(c.HasError);
        Assert.False(a.HasError);
        Assert.False(b.HasError);
    }

    [Fact]
    public async Task ARemovedControlStopsRetryingAndTriesAgainWhenPutBack()
    {
        var probe = new Probe();
        var url = NewUrl();
        var parent = new SkiaLayout();
        var image = Show(probe, url, -1);
        parent.AddSubView(image);
        await Task.Delay(400);
        parent.RemoveSubView(image);
        await Task.Delay(1400); // past the first retry
        Assert.Equal(1, probe.Of(url));

        probe.Working[url] = true;
        parent.AddSubView(image);
        await Task.Delay(500);
        Assert.Equal(2, probe.Of(url));
        Assert.False(image.HasError);
    }

    [Fact]
    public async Task ADisposedControlEndsTheRetry()
    {
        var probe = new Probe();
        var url = NewUrl();
        var image = Show(probe, url, -1);
        await Task.Delay(400);
        image.Dispose();
        await Task.Delay(1400);
        Assert.Equal(1, probe.Of(url));
    }

    [Fact]
    public async Task ControlsOnOneSourceShareOneTimer()
    {
        var probe = new Probe();
        var url = NewUrl();
        var images = Enumerable.Range(0, 10).Select(_ => Show(probe, url, 1)).ToList();
        await Task.Delay(500);
        Assert.Equal(10, probe.Of(url));
        probe.Working[url] = true;
        await Task.Delay(1000);
        // one shared due time: every control tried again once, together
        Assert.Equal(20, probe.Of(url));
        Assert.All(images, i => Assert.False(i.HasError));
    }

    [Fact]
    public async Task RecycledCellsLeaveNoRetriesBehind()
    {
        var probe = new Probe();
        var sources = Enumerable.Range(0, 6).Select(_ => NewUrl()).ToArray();
        var cells = Enumerable.Range(0, 5).Select(_ => new ProbeImage(probe) { RetryLoading = -1 }).ToList();
        for (var round = 0; round < 200; round++)
        {
            for (var c = 0; c < cells.Count; c++)
                cells[c].SetImageSource(new UriImageSource { Uri = new Uri(sources[(round + c) % sources.Length]) });
            if (round % 20 == 0)
                await Task.Delay(20);
        }
        await Task.Delay(300);
        foreach (var cell in cells)
            cell.SetImageSource(null);
        var before = probe.Requests.Values.Sum();
        await Task.Delay(1500);
        // no source is asked again once no cell shows it
        Assert.Equal(before, probe.Requests.Values.Sum());
    }

    [Fact]
    public async Task ALoadEndingWhileTheSourceChangesNeverThrows()
    {
        // a loader thread reports the end of a load while the app sets another source
        var url = NewUrl();
        var image = new ProbeImage(new Probe()) { RetryLoading = -1 };
        var stop = DateTime.UtcNow.AddSeconds(2);
        await Task.WhenAll(
            Task.Run(() =>
            {
                while (DateTime.UtcNow < stop)
                {
                    image.OnError(url);
                    image.OnSuccess(url);
                }
            }),
            Task.Run(() =>
            {
                while (DateTime.UtcNow < stop)
                    image.SetImageSource(null);
            }));
        image.SetImageSource(null);
    }

    [Fact]
    public async Task ARetryNeverLandsInACellThatChangedSource()
    {
        // cells rebind on many threads while failing sources come back mid-retry and loads finish late
        var probe = new Probe { DelayMs = 30 };
        var sources = Enumerable.Range(0, 12).Select(_ => NewUrl()).ToArray();
        var cells = Enumerable.Range(0, 16).Select(_ => new ProbeImage(probe) { RetryLoading = -1 }).ToArray();
        var current = new string[cells.Length];
        var stop = DateTime.UtcNow.AddSeconds(6);
        var flipper = Task.Run(async () =>
        {
            var i = 0;
            while (DateTime.UtcNow < stop)
            {
                var url = sources[i++ % sources.Length];
                if (!probe.Working.TryRemove(url, out _))
                    probe.Working[url] = true;
                await Task.Delay(40);
            }
        });
        await Task.WhenAll(Enumerable.Range(0, cells.Length).Select(c => Task.Run(async () =>
        {
            var rnd = new Random(c);
            while (DateTime.UtcNow < stop)
            {
                var url = sources[rnd.Next(sources.Length)];
                lock (cells[c]) current[c] = url;
                cells[c].SetImageSource(new UriImageSource { Uri = new Uri(url) });
                await Task.Delay(rnd.Next(5, 120));
            }
        })));
        await flipper;

        // every source works now: let pending retries and late loads land
        foreach (var url in sources)
            probe.Working[url] = true;
        await Task.Delay(16500);

        for (var c = 0; c < cells.Length; c++)
        {
            var bitmap = cells[c].ImageBitmap?.Bitmap;
            if (bitmap == null)
                continue; // still empty is allowed, a wrong picture is not
            Assert.Equal(ColorOf(current[c]), bitmap.GetPixel(0, 0));
        }
        Assert.True(cells.Count(c => c.ImageBitmap?.Bitmap != null) >= cells.Length - 2,
            "retries brought the pictures back");
    }
}

[CollectionDefinition("ImageRetries", DisableParallelization = true)]
public class ImageRetriesCollection { }
