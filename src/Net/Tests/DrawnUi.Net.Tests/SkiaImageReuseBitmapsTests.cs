using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// With <see cref="SkiaImageManager.ReuseBitmaps"/> on, every image showing the same source draws the one decoded
/// bitmap the cache holds: an image that finds the source already cached does not get its own copy of the pixels.
/// </summary>
[Collection("Multithreaded")] // process-wide switches and cache limit: never next to other image tests
public class SkiaImageReuseBitmapsTests
{
    [Fact]
    public void SameSource_SharesTheCachedPixels()
    {
        var file = Path.Combine(Path.GetTempPath(), $"reuse-{Guid.NewGuid():N}.png");
        using (var bitmap = new SKBitmap(64, 64))
        {
            bitmap.Erase(SKColors.Green);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(file, data.ToArray());
        }

        var reuse = SkiaImageManager.ReuseBitmaps;
        SkiaImageManager.ReuseBitmaps = true;
        try
        {
            using var host = new HeadlessCanvasHost(300, 100, 1f, Colors.Black);
            var row = new SkiaRow();
            host.Canvas.Content = row;

            // the first image decodes the file and fills the cache
            var first = new SkiaImage { WidthRequest = 20, HeightRequest = 20, Source = file };
            row.AddSubView(first);
            for (var i = 0; i < 100 && first.LoadedSource == null; i++)
            {
                host.RenderFrame();
                Thread.Sleep(20);
            }

            var cached = SkiaImageManager.Instance.GetFromCacheInternal(file);
            Assert.NotNull(cached);

            // the next ones find it cached
            var next = Enumerable.Range(0, 3)
                .Select(_ => new SkiaImage { WidthRequest = 20, HeightRequest = 20, Source = file })
                .ToList();
            foreach (var image in next)
                row.AddSubView(image);
            for (var i = 0; i < 100 && next.Any(x => x.LoadedSource == null); i++)
            {
                host.RenderFrame();
                Thread.Sleep(20);
            }

            foreach (var image in next)
            {
                var loaded = image.LoadedSource;
                Assert.NotNull(loaded);
                var pixels = loaded.Image != null ? loaded.Image.PeekPixels()?.GetPixels() : loaded.Bitmap?.GetPixels();
                Assert.Equal(cached.GetPixels(), pixels);
            }
        }
        finally
        {
            SkiaImageManager.ReuseBitmaps = reuse;
            SkiaImageManager.Instance.RemoveFromCache(file);
            File.Delete(file);
        }
    }

    /// <summary>
    /// The cache limit took the picture out while an image still shows it: the next image on that source shares the
    /// pixels already in memory, the file is not decoded again.
    /// </summary>
    [Fact]
    public void DroppedByTheCacheLimit_StillShared_WhileShown()
    {
        var file = Path.Combine(Path.GetTempPath(), $"reuse-{Guid.NewGuid():N}.png");
        using (var bitmap = new SKBitmap(64, 64))
        {
            bitmap.Erase(SKColors.Green);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(file, data.ToArray());
        }

        var manager = SkiaImageManager.Instance;
        var reuse = SkiaImageManager.ReuseBitmaps;
        var budget = SkiaImageManager.CacheBudgetMb;
        var other = $"reuse-other-{Guid.NewGuid():N}.png";
        SkiaImageManager.ReuseBitmaps = true;
        try
        {
            using var host = new HeadlessCanvasHost(300, 100, 1f, Colors.Black);
            var row = new SkiaRow();
            host.Canvas.Content = row;

            Preload(manager, file);
            var first = Show(host, row, file); // finds it cached

            SkiaImageManager.CacheBudgetMb = 1;
            manager.AddToCache(other, new SKBitmap(600, 600), 1800); // 1.4 MB: everything older leaves
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            var second = Show(host, row, file);
            Assert.Equal(Pixels(first), Pixels(second));
        }
        finally
        {
            SkiaImageManager.CacheBudgetMb = budget;
            SkiaImageManager.ReuseBitmaps = reuse;
            manager.RemoveFromCache(file);
            manager.RemoveFromCache(other);
            File.Delete(file);
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static SkiaImage Show(HeadlessCanvasHost host, SkiaRow row, string file)
    {
        var image = new SkiaImage { WidthRequest = 20, HeightRequest = 20, Source = file };
        row.AddSubView(image);
        for (var i = 0; i < 100 && image.LoadedSource == null; i++)
        {
            host.RenderFrame();
            Thread.Sleep(20);
        }

        Assert.NotNull(image.LoadedSource);
        return image;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void Preload(SkiaImageManager manager, string file) => manager.AddToCache(file, SKBitmap.Decode(file), 1800);

    private static IntPtr Pixels(SkiaImage image) =>
        image.LoadedSource.Image?.PeekPixels()?.GetPixels() ?? image.LoadedSource.Bitmap.GetPixels();
}
