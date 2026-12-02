using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// What CustomizeLayerPaint sets on the layer paint applies once, whatever the control's cache: the cache is drawn
/// inside that layer with a paint of its own.
/// </summary>
public class CustomizeLayerPaintOnceTests
{
    static byte Red(SkiaCacheType cache)
    {
        using var host = new HeadlessCanvasHost(100, 100, 1f, Colors.Black);
        host.Canvas.Content = new SkiaShape
        {
            WidthRequest = 60, HeightRequest = 60, BackgroundColor = Colors.White, UseCache = cache,
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
            // halves red, green and blue
            CustomizeLayerPaint = (paint, _) => paint.ColorFilter = SKColorFilter.CreateColorMatrix(
            [
                0.5f, 0, 0, 0, 0,
                0, 0.5f, 0, 0, 0,
                0, 0, 0.5f, 0, 0,
                0, 0, 0, 1, 0,
            ]),
        };
        for (var i = 0; i < 40; i++)
        {
            host.AdvanceFrames(3);
            using var probe = host.Snapshot();
            using var pixels = probe.PeekPixels();
            if (pixels.GetPixelColor(50, 50).Red > 0)
                break;
            Thread.Sleep(20);
        }

        using var image = host.Snapshot();
        using var pixmap = image.PeekPixels();
        return pixmap.GetPixelColor(50, 50).Red;
    }

    [Theory]
    [InlineData(SkiaCacheType.None)]
    [InlineData(SkiaCacheType.Operations)]
    [InlineData(SkiaCacheType.Image)]
    [InlineData(SkiaCacheType.ImageDoubleBuffered)]
    public void The_layer_paint_applies_once(SkiaCacheType cache)
    {
        Assert.InRange(Red(cache), 126, 129);
    }
}
