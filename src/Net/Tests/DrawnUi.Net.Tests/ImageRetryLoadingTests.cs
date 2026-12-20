using System.Collections.Concurrent;
using SkiaSharp;
using DrawnUi.Draw;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// SkiaImage.RetryLoading: a failed load is tried again after 1 s, 4 s, 15 s..., one timer per source shared by its
/// controls; a source change or a disposed control ends its retries. Same rules as DrawnUI for Rust and React.
/// </summary>
public class ImageRetryLoadingTests
{
    /// <summary>Requests per source; a source in <see cref="Working"/> loads, others fail.</summary>
    sealed class Probe
    {
        public readonly ConcurrentDictionary<string, int> Requests = new();
        public readonly ConcurrentDictionary<string, bool> Working = new();
        public int Of(string url) => Requests.TryGetValue(url, out var n) ? n : 0;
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
            if (_probe.Working.ContainsKey(url))
            {
                var bitmap = new SKBitmap(2, 2);
                bitmap.Erase(SKColors.Red);
                return Task.FromResult(bitmap);
            }
            return Task.FromResult<SKBitmap>(null);
        }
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
}
