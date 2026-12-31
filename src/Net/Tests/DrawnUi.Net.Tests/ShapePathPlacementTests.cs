using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A path fills the box of its shape wherever the numbers of its data start, and its bevel runs on its outline.
/// </summary>
public class ShapePathPlacementTests
{
    const float Scale = 1.5f;

    static SKRectI Drawn(string data, BevelType bevel, bool bevelOnly, double stroke = 0)
    {
        using var host = new HeadlessCanvasHost(300, 300, Scale, Colors.White);
        host.Canvas.Content = new SkiaShape
        {
            Type = ShapeType.Path,
            PathData = data,
            BackgroundColor = bevelOnly ? Colors.Transparent : Colors.Red,
            WidthRequest = 90,
            HeightRequest = 90,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            StrokeWidth = stroke,
            StrokeColor = Colors.Black,
            BevelType = bevel,
            Bevel = new SkiaBevel { Depth = 3, Opacity = 1, LightColor = Colors.Blue, ShadowColor = Colors.Green },
        };
        host.AdvanceFrames(3);
        using var image = host.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        int left = bitmap.Width, top = bitmap.Height, right = 0, bottom = 0;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var c = bitmap.GetPixel(x, y);
            if (c.Red > 200 && c.Green > 200 && c.Blue > 200)
                continue;
            left = Math.Min(left, x);
            top = Math.Min(top, y);
            right = Math.Max(right, x + 1);
            bottom = Math.Max(bottom, y + 1);
        }

        return new SKRectI(left, top, right, bottom);
    }

    /// <summary>The stroke stays inside the box and reaches its sides, as a rectangle's does, for any size of numbers.</summary>
    [Theory]
    [InlineData("M 0 0 L 24 0 L 24 24 L 0 24 Z", 8)]
    [InlineData("M 0 0 L 240 0 L 240 240 L 0 240 Z", 8)]
    [InlineData("M 0 0 L 1 0 L 1 1 L 0 1 Z", 2)]
    [InlineData("M 100 200 L 140 200 L 140 240 L 100 240 Z", 1)]
    [InlineData("M 100 200 L 140 200 L 140 240 L 100 240 Z", -3)]
    public void A_stroked_path_fills_its_box(string data, double stroke)
    {
        var rect = Drawn(data, BevelType.None, false, stroke);
        var side = 90 * Scale;
        var start = (300 - side) / 2;
        var text = $"{rect}, box {start}..{start + side}";
        const float slack = 1.6f;
        Assert.True(Math.Abs(rect.Left - start) <= slack && Math.Abs(rect.Top - start) <= slack
            && Math.Abs(rect.Right - start - side) <= slack && Math.Abs(rect.Bottom - start - side) <= slack, text);
    }

    [Theory]
    [InlineData("M 0 0 L 24 0 L 24 24 L 0 24 Z")]
    [InlineData("M 2 3 L 22 3 L 22 21 L 2 21 Z")]
    [InlineData("M 100 200 L 140 200 L 140 240 L 100 240 Z")]
    [InlineData("M -10 -10 L 10 -10 L 10 10 L -10 10 Z")]
    public void A_path_fills_its_box_and_the_bevel_follows_it(string data)
    {
        var plain = Drawn(data, BevelType.None, false);
        var bevel = Drawn(data, BevelType.Bevel, true);
        var side = 90 * Scale;
        var start = (300 - side) / 2;
        var text = $"plain {plain}, bevel {bevel}, box {start}..{start + side}";
        foreach (var (rect, slack) in new[] { (plain, 1.5f), (bevel, 4f) })
        {
            Assert.True(Math.Abs(rect.Left - start) <= slack && Math.Abs(rect.Top - start) <= slack
                && Math.Abs(rect.Right - start - side) <= slack && Math.Abs(rect.Bottom - start - side) <= slack, text);
        }
    }
}
