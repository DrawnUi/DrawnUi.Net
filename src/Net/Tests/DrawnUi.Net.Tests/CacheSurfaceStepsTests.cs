using DrawnUi.Draw;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// Image caches are drawn into surfaces rounded up to a size step (rows of nearby sizes reuse textures); the cache still
/// draws exactly its own pixels, straight and turned, and hands out an exact-size Image.
/// </summary>
public class CacheSurfaceStepsTests
{
    [Theory]
    [InlineData(37, 64)]
    [InlineData(256, 256)]
    [InlineData(257, 320)]
    [InlineData(1025, 1152)]
    public void SurfaceSize_RoundsUpToStep(int pixels, int expected)
        => Assert.Equal(expected, SkiaControl.CacheSurfaceSize(pixels));

    static SKSurface Content(int surfaceW, int surfaceH, int w, int h)
    {
        var surface = SKSurface.Create(new SKImageInfo(surfaceW, surfaceH, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { IsAntialias = true };
        paint.Color = SKColors.OrangeRed;
        surface.Canvas.DrawRect(SKRect.Create(w, h), paint);
        paint.Color = SKColors.Navy;
        surface.Canvas.DrawCircle(w * 0.4f, h * 0.5f, h * 0.35f, paint);
        return surface;
    }

    static byte[] Render(CachedObject cache, float degrees, float x, float y)
    {
        using var target = SKSurface.Create(new SKImageInfo(200, 200, SKColorType.Rgba8888, SKAlphaType.Premul));
        target.Canvas.Clear(SKColors.White);
        target.Canvas.Translate(100, 100);
        target.Canvas.RotateDegrees(degrees);
        using var paint = new SKPaint { IsAntialias = true };
        cache.Draw(target.Canvas, x, y, paint, degrees == 0 && x == MathF.Round(x) ? SkiaSamplingOptions.NearestNoMip : SkiaSamplingOptions.LinearLinear);
        using var image = target.Snapshot();
        using var pixels = image.PeekPixels();
        return pixels.GetPixelSpan().ToArray();
    }

    [Theory]
    [InlineData(0f, -50f, -20f)]
    [InlineData(0f, -50.5f, -20.25f)]
    [InlineData(12f, -50.5f, -20.25f)]
    public void SteppedSurface_DrawsSamePixelsAsExact(float degrees, float x, float y)
    {
        const int w = 101, h = 37;
        var area = SKRect.Create(w, h);
        using var exact = new CachedObject(SkiaCacheType.Image, Content(w, h, w, h), area, area);
        using var stepped = new CachedObject(SkiaCacheType.Image,
            Content(SkiaControl.CacheSurfaceSize(w), SkiaControl.CacheSurfaceSize(h), w, h), area, area, new SKSizeI(w, h));

        Assert.True(stepped.HasImage);
        var a = Render(exact, degrees, x, y); var b = Render(stepped, degrees, x, y);
        var diffs = Enumerable.Range(0, a.Length / 4).Where(i => !a.AsSpan(i * 4, 4).SequenceEqual(b.AsSpan(i * 4, 4)))
            .Select(i => $"({i % 200},{i / 200}) {a[i*4]},{a[i*4+1]},{a[i*4+2]},{a[i*4+3]} vs {b[i*4]},{b[i*4+1]},{b[i*4+2]},{b[i*4+3]}").ToList();
        Assert.True(diffs.Count == 0, $"{diffs.Count} px: " + string.Join("; ", diffs.Take(8)));

        Assert.Equal(w, stepped.Image.Width);
        Assert.Equal(h, stepped.Image.Height);
    }
}
