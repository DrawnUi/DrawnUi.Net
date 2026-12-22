using DrawnUi.Draw;
using DrawnUi.Testing;
using SkiaSharp;
using Xunit;
namespace DrawnUi.Net.Tests;
/// <summary>A new Background brush redraws the control, its cache included.</summary>
public class BackgroundBrushChangeTests
{
    static SKColor Pixel(HeadlessCanvasHost host)
    {
        host.AdvanceFrames(3);
        using var image = host.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        return bitmap.GetPixel(50, 50);
    }
    [Theory]
    [InlineData(SkiaCacheType.None)]
    [InlineData(SkiaCacheType.Image)]
    [InlineData(SkiaCacheType.Operations)]
    public void ShapeBrushChange(SkiaCacheType cache)
    {
        using var host = new HeadlessCanvasHost(100, 100, scale: 1f, background: Colors.Black);
        var shape = new SkiaShape { WidthRequest = 100, HeightRequest = 100, UseCache = cache, Background = new SolidColorBrush(Colors.Red) };
        host.Canvas.Content = shape;
        Assert.Equal(SKColors.Red, Pixel(host));
        shape.Background = new SolidColorBrush(Colors.Blue);
        Assert.Equal(SKColors.Blue, Pixel(host));
        shape.Background = new SolidColorBrush(Colors.Transparent);
        Assert.Equal(SKColors.Black, Pixel(host));
    }
    [Fact]
    public void ButtonFrameBrushChange()
    {
        using var host = new HeadlessCanvasHost(200, 100, scale: 1f, background: Colors.Black);
        var button = new SkiaButton("Hi") { Background = new SolidColorBrush(Colors.Transparent), FontSize = 16 };
        host.Canvas.Content = button;
        host.AdvanceFrames(3);
        var r = button.MainFrame.DrawingRect;
        SKColor At() { host.AdvanceFrames(3); using var i = host.Snapshot(); using var b = SKBitmap.FromImage(i); return b.GetPixel((int)r.Left + 3, (int)r.MidY); }
        var before = At();
        button.MainFrame.Background = new SolidColorBrush(Colors.Red);
        Assert.Equal(SKColors.Red, At());
        button.MainFrame.Background = new SolidColorBrush(Colors.Transparent);
        Assert.Equal(before, At());
    }
}
