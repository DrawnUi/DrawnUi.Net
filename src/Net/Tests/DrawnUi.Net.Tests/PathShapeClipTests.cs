using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>A path shape clips its children to the outline it draws, wherever it sits on the canvas.</summary>
public class PathShapeClipTests
{
    const string Badge = "M95 0 L186 35 L186 130 Q186 182 95 224 Q4 182 4 130 L4 35 Z";

    static SKBitmap Draw(bool clippedChild, float scale, double stroke, SkiaCacheType cache, bool translated)
    {
        var shape = new SkiaShape
        {
            Type = ShapeType.Path,
            PathData = Badge,
            WidthRequest = 95,
            HeightRequest = 112,
            UseCache = cache,
            IsClippedToBounds = true,
            StrokeWidth = stroke,
            StrokeColor = Colors.Yellow,
        };

        if (translated)
        {
            shape.TranslationX = 50;
            shape.TranslationY = 30;
        }
        else
        {
            shape.HorizontalOptions = LayoutOptions.Center;
            shape.VerticalOptions = LayoutOptions.Center;
        }

        if (clippedChild)
        {
            shape.Children.Add(new SkiaLayer
            {
                BackgroundColor = Colors.Red,
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Fill,
            });
        }
        else
        {
            shape.BackgroundColor = Colors.Red; // the shape's own fill: the outline the child must keep to
        }

        using var host = new HeadlessCanvasHost((int)(220 * scale), (int)(180 * scale), scale, Colors.Black);
        host.Canvas.Content = new SkiaLayer { VerticalOptions = LayoutOptions.Fill, Children = { shape } };
        host.AdvanceFrames(5);
        if (cache == SkiaCacheType.ImageDoubleBuffered)
        {
            // baked on a worker thread (late while all tests run), a gray placeholder stands in until then
            for (var waited = System.Diagnostics.Stopwatch.StartNew(); waited.Elapsed.TotalSeconds < 30 && !IsRed(host);)
            {
                Thread.Sleep(20);
                host.AdvanceFrames(3);
            }
        }

        using var image = host.Snapshot();
        return SKBitmap.FromImage(image);
    }

    static bool IsRed(HeadlessCanvasHost host)
    {
        using var image = host.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        var middle = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
        return middle.Red > 200 && middle.Green < 50;
    }

    [Theory]
    [InlineData(1f, 0, SkiaCacheType.None, false)]
    [InlineData(1f, 5, SkiaCacheType.None, false)]
    [InlineData(1f, 5, SkiaCacheType.None, true)]
    [InlineData(2f, 0, SkiaCacheType.None, false)]
    [InlineData(2f, 5, SkiaCacheType.None, false)]
    [InlineData(1f, 5, SkiaCacheType.Operations, false)]
    [InlineData(1f, 5, SkiaCacheType.Image, false)]
    [InlineData(2f, 5, SkiaCacheType.Image, true)]
    [InlineData(1f, 5, SkiaCacheType.ImageDoubleBuffered, false)]
    public void The_child_fills_the_drawn_outline(float scale, double stroke, SkiaCacheType cache, bool translated)
    {
        using var expected = Draw(false, scale, stroke, SkiaCacheType.None, translated);
        using var actual = Draw(true, scale, stroke, cache, translated);

        int filled = 0, different = 0;
        for (var y = 0; y < expected.Height; y++)
        {
            for (var x = 0; x < expected.Width; x++)
            {
                var e = expected.GetPixel(x, y);
                var a = actual.GetPixel(x, y);
                if (e.Red > 128)
                    filled++;
                if (Math.Abs(e.Red - a.Red) > 128 || Math.Abs(e.Green - a.Green) > 128)
                    different++;
            }
        }

        Assert.True(filled > 5000 * scale * scale, $"the outline is not drawn: {filled}");
        Assert.True(different < filled / 50, $"{different} of {filled} pixels differ");
    }

    [Fact]
    public void A_clip_without_position_starts_at_zero()
    {
        var shape = new SkiaShape
        {
            Type = ShapeType.Path,
            PathData = Badge,
            WidthRequest = 95,
            HeightRequest = 112,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        using var host = new HeadlessCanvasHost(220, 180, 1f, Colors.Black);
        host.Canvas.Content = new SkiaLayer { VerticalOptions = LayoutOptions.Fill, Children = { shape } };
        host.AdvanceFrames(3);

        using var local = shape.CreateClip(null, false);
        using var placed = shape.CreateClip(null, true);
        Assert.InRange(local.Bounds.Left, 0, 5);
        Assert.InRange(local.Bounds.Top, 0, 5);
        Assert.Equal(shape.DrawingRect.Left, placed.Bounds.Left - local.Bounds.Left, 1f);
        Assert.Equal(shape.DrawingRect.Top, placed.Bounds.Top - local.Bounds.Top, 1f);
    }
}
