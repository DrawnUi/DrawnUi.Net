using DrawnUi.Draw;
using DrawnUi.Testing;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>The color effects of a <see cref="SkiaImage"/> work in shares of 1, so a picture keeps its content.</summary>
public class ImageColorEffectsTests
{
    [Theory]
    [InlineData(SkiaImageEffect.InvertColors, 1.0, 55, 155, 205)]
    [InlineData(SkiaImageEffect.Brightness, 1.0, 200, 100, 50)]
    [InlineData(SkiaImageEffect.Brightness, 1.2, 251, 151, 101)]
    [InlineData(SkiaImageEffect.Darken, 1.0, 149, 49, 0)]
    [InlineData(SkiaImageEffect.Lighten, 1.0, 251, 151, 101)]
    public void Effect_draws_the_expected_color(SkiaImageEffect effect, double brightness, int red, int green, int blue)
    {
        var bitmap = new SKBitmap(20, 20);
        bitmap.Erase(new SKColor(200, 100, 50));
        using var host = new HeadlessCanvasHost(40, 40, 1);
        host.Canvas.Content = new SkiaImage
        {
            WidthRequest = 40,
            HeightRequest = 40,
            Aspect = TransformAspect.Fill,
            ImageBitmap = new LoadedImageSource(bitmap),
            AddEffect = effect,
            Brightness = brightness,
        };
        host.AdvanceFrames(5);

        var color = Pixel(host);
        Assert.InRange(color.Red, red - 2, red + 2);
        Assert.InRange(color.Green, green - 2, green + 2);
        Assert.InRange(color.Blue, blue - 2, blue + 2);
    }

    private static SKColor Pixel(HeadlessCanvasHost host)
    {
        using var image = host.Snapshot();
        using var pixels = SKBitmap.FromImage(image);
        return pixels.GetPixel(20, 20);
    }
}
