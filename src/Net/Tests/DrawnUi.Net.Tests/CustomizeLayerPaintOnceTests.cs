using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A control's layer (Opacity, what CustomizeLayerPaint sets) applies once, on every frame, whatever its cache: the
/// cache is drawn inside that layer with a paint of its own, and so is a double-buffered control's placeholder.
/// </summary>
public class CustomizeLayerPaintOnceTests
{
    static List<byte> Reds(SkiaCacheType cache, bool opacity)
    {
        using var host = new HeadlessCanvasHost(100, 100, 1f, Colors.Black);
        var shape = new SkiaShape
        {
            WidthRequest = 60, HeightRequest = 60, BackgroundColor = Colors.White, UseCache = cache,
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
        };
        if (opacity)
            shape.Opacity = 0.5;
        else // halves red, green and blue
            shape.CustomizeLayerPaint = (paint, _) => paint.ColorFilter = SKColorFilter.CreateColorMatrix(
            [
                0.5f, 0, 0, 0, 0,
                0, 0.5f, 0, 0, 0,
                0, 0, 0.5f, 0, 0,
                0, 0, 0, 1, 0,
            ]);
        host.Canvas.Content = shape;

        var reds = new List<byte>();
        for (var i = 0; i < 20; i++)
        {
            host.RenderFrame(16);
            using var image = host.Snapshot();
            using var pixels = image.PeekPixels();
            reds.Add(pixels.GetPixelColor(50, 50).Red);
            Thread.Sleep(10); // a double-buffered bake lands on a worker
        }

        return reds;
    }

    [Theory]
    [InlineData(SkiaCacheType.None, false)]
    [InlineData(SkiaCacheType.Operations, false)]
    [InlineData(SkiaCacheType.Image, false)]
    [InlineData(SkiaCacheType.ImageDoubleBuffered, false)]
    [InlineData(SkiaCacheType.None, true)]
    [InlineData(SkiaCacheType.Operations, true)]
    [InlineData(SkiaCacheType.Image, true)]
    [InlineData(SkiaCacheType.ImageDoubleBuffered, true)]
    public void The_layer_applies_once_on_every_frame(SkiaCacheType cache, bool opacity)
    {
        var reds = Reds(cache, opacity);
        Assert.All(reds, red => Assert.InRange(red, 126, 129));
    }
}
