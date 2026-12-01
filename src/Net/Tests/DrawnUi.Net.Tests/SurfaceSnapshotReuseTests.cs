using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A raster surface written while a snapshot of it lives copies its pixels and keeps both copies until the surface is
/// disposed. So a bitmap cache gives its surface back to the pool only when it is disposed itself, its snapshot first,
/// and a replaced cache never hands its surface to the next recording while its snapshot lives.
/// </summary>
public class SurfaceSnapshotReuseTests
{
    private static (HeadlessCanvasHost Host, SkiaShape Box) Scene(SkiaCacheType cache)
    {
        var host = new HeadlessCanvasHost(300, 300, 2f, Colors.Black);
        var box = new SkiaShape
        {
            WidthRequest = 120, HeightRequest = 60, BackgroundColor = Colors.Red, UseCache = cache,
        };
        host.Canvas.Content = new SkiaLayer { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill, Children = new List<SkiaControl> { box } };
        host.AdvanceFrames(3);
        return (host, box);
    }

    [Theory]
    [InlineData(SkiaCacheType.Image)]
    [InlineData(SkiaCacheType.ImageDoubleBuffered)]
    public void AReplacedCacheReturnsItsSurfaceOnlyAfterItsSnapshot(SkiaCacheType cache)
    {
        var (host, box) = Scene(cache);
        using var _ = host;
        var replaced = new List<CachedObject>();
        var returnedWithLiveSnapshot = 0;
        var returned = 0;

        for (var i = 0; i < 6; i++)
        {
            var old = box.RenderObject;
            box.BackgroundColor = i % 2 == 0 ? Colors.Blue : Colors.Green;
            for (var f = 0; f < 10 && ReferenceEquals(box.RenderObject, old); f++)
            {
                host.AdvanceFrames(1);
                Thread.Sleep(5);
            }
            if (old != null && !ReferenceEquals(box.RenderObject, old) && !replaced.Contains(old))
                replaced.Add(old);
        }

        Assert.NotEmpty(replaced);
        foreach (var old in replaced)
        {
            // the next recording never drew on a surface whose snapshot still lived
            Assert.False(box.RenderObject != null && old.Surface != null && !old.IsDisposed
                         && ReferenceEquals(old.Surface, box.RenderObject.Surface) && old.Image != null,
                "the new cache draws on the surface of a cache whose snapshot still lives");

            if (old.IsDisposed || old.ReturnSurfaceTo == null)
                continue;
            var image = old.Image;
            var back = old.ReturnSurfaceTo;
            old.ReturnSurfaceTo = s =>
            {
                returned++;
                if (image != null && image.Handle != IntPtr.Zero)
                    returnedWithLiveSnapshot++;
                back(s);
            };
        }

        host.AdvanceFrames(30); // the dispose queue runs
        foreach (var old in replaced)
            old.Dispose();

        Assert.Equal(0, returnedWithLiveSnapshot);
    }

    [Fact]
    public void ACompositeCacheRedrawsOnItsSurfaceWithoutCopyingItsPixels()
    {
        var host = new HeadlessCanvasHost(300, 300, 2f, Colors.Black);
        using var _ = host;
        SkiaShape dot = null;
        var layer = new SkiaLayout
        {
            WidthRequest = 200, HeightRequest = 120, UseCache = SkiaCacheType.ImageComposite,
            Children = new List<SkiaControl>
            {
                new SkiaShape { WidthRequest = 60, HeightRequest = 60, BackgroundColor = Colors.Gray },
                new SkiaShape { WidthRequest = 40, HeightRequest = 40, Left = 120, BackgroundColor = Colors.Red }.Assign(out dot),
            },
        };
        host.Canvas.Content = new SkiaLayer { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill, Children = new List<SkiaControl> { layer } };
        host.AdvanceFrames(4);

        // pixel memory of each surface the composite draws on, record after record: a copy-on-write would move it
        var addresses = new Dictionary<SKSurface, IntPtr>();
        var moved = 0;
        for (var i = 0; i < 8; i++)
        {
            dot.BackgroundColor = i % 2 == 0 ? Colors.Blue : Colors.Green;
            host.AdvanceFrames(2);
            var surface = layer.RenderObject?.Surface;
            if (surface == null)
                continue;
            using var pixmap = surface.PeekPixels();
            var at = pixmap.GetPixels();
            if (addresses.TryGetValue(surface, out var was) && was != at)
                moved++;
            addresses[surface] = at;
        }

        Assert.NotEmpty(addresses);
        Assert.True(addresses.Count < 8, "the composite cache never reused a surface");
        Assert.Equal(0, moved);
    }

    [Fact]
    public void ARasterSurfaceWrittenWithItsSnapshotAliveIsWhatThePoolAvoids()
    {
        // the Skia behaviour the cache code works around, kept as a check: drawing on a surface whose snapshot is alive
        // gives the surface new pixels and leaves the snapshot the old ones
        using var surface = SKSurface.Create(new SKImageInfo(64, 32));
        surface.Canvas.Clear(SKColors.Red);
        using var snapshot = surface.Snapshot();
        surface.Canvas.Clear(SKColors.Blue);
        using var after = surface.Snapshot();
        using var pixels = new SKBitmap(64, 32);
        snapshot.ReadPixels(pixels.Info, pixels.GetPixels(), pixels.RowBytes, 0, 0);
        Assert.Equal(SKColors.Red, pixels.GetPixel(1, 1));
        after.ReadPixels(pixels.Info, pixels.GetPixels(), pixels.RowBytes, 0, 0);
        Assert.Equal(SKColors.Blue, pixels.GetPixel(1, 1));
    }
}
