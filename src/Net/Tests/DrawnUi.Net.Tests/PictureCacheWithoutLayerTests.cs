using DrawnUi.Draw;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A picture cache drawn without its opaque paint (no layer) gives the pixels the layered draw gave.
/// </summary>
public class PictureCacheWithoutLayerTests
{
    [Theory]
    [InlineData(10f, 20f, 1f)]
    [InlineData(10.4f, 20.6f, 1f)]
    [InlineData(7f, 3f, 1.5f)]
    public void APictureCacheDrawsTheSamePixelsWithoutALayer(float x, float y, float scale)
    {
        var cull = new SKRect(0, 0, 120, 60);
        using var recorder = new SKPictureRecorder();
        var rec = recorder.BeginRecording(cull);
        using (var paint = new SKPaint { IsAntialias = true, Color = new SKColor(200, 60, 60, 180) })
        {
            rec.DrawCircle(30, 30, 22, paint);
            paint.Color = SKColors.LightGreen;
            rec.DrawRect(80, 4, 36, 40, paint);
        }
        using (var font = new SKFont(SKTypeface.Default, 18))
        using (var paint = new SKPaint { IsAntialias = true, Color = SKColors.White })
            rec.DrawText("Label", 8, 50, font, paint);
        using var picture = recorder.EndRecording();
        using var cache = new CachedObject(SkiaCacheType.Operations, picture, cull, cull);

        using var layered = Draw(scale, c =>
        {
            using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
            cache.Draw(c, new SKRect(x, y, x + cull.Width, y + cull.Height), paint, SkiaSamplingOptions.NearestNoMip);
        });
        using var clipped = Draw(scale, c => cache.DrawPictureWithoutLayer(c, new SKRect(x, y, x + cull.Width, y + cull.Height)));

        var differing = 0;
        for (var py = 0; py < layered.Height; py++)
        for (var px = 0; px < layered.Width; px++)
        {
            var a = layered.GetPixel(px, py);
            var b = clipped.GetPixel(px, py);
            if (Math.Abs(a.Red - b.Red) > 1 || Math.Abs(a.Green - b.Green) > 1 || Math.Abs(a.Blue - b.Blue) > 1 || Math.Abs(a.Alpha - b.Alpha) > 1)
                differing++;
        }

        Assert.Equal(0, differing);
    }

    static SKBitmap Draw(float scale, Action<SKCanvas> draw)
    {
        var bitmap = new SKBitmap(300, 200);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(30, 30, 40));
        canvas.Scale(scale);
        draw(canvas);
        canvas.Flush();
        return bitmap;
    }
}
