using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A solid-filled shape draws its shadow as a blurred copy of its shape; a gradient fill keeps the drop-shadow image
/// filter. A gradient of one color is the same fill, so both must look the same.
/// </summary>
public class ShapeShadowMaskTests
{
    static SKBitmap Draw(ShapeType type, Color fill, bool gradient, bool clipBackground, params SkiaShadow[] shadows)
    {
        using var host = new HeadlessCanvasHost(260, 220, 1.5f, Colors.White);
        var shape = new SkiaShape
        {
            Type = type, WidthRequest = 110, HeightRequest = 80, CornerRadius = 14,
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
            ClipBackgroundColor = clipBackground,
        };
        if (type == ShapeType.Polygon)
            shape.Points = SkiaShape.CreateStarPoints(5);
        if (gradient)
            shape.FillGradient = new SkiaGradient { Type = GradientType.Linear, EndXRatio = 1, Colors = { fill, fill } };
        else
            shape.BackgroundColor = fill;
        foreach (var shadow in shadows)
            shape.Shadows.Add(shadow);
        host.Canvas.Content = shape;
        host.AdvanceFrames(3);
        using var image = host.Snapshot();
        return SKBitmap.FromImage(image);
    }

    public static TheoryData<ShapeType, string, bool, int> Cases => new()
    {
        { ShapeType.Rectangle, "#FF3366", false, 0 },
        { ShapeType.Rectangle, "#803366FF", false, 0 },
        { ShapeType.Circle, "#FF3366", false, 0 },
        { ShapeType.Ellipse, "#22AA44", false, 1 },
        { ShapeType.Polygon, "#FF3366", false, 0 },
        { ShapeType.Rectangle, "#FF3366", false, 2 },
        { ShapeType.Rectangle, "#FF3366", true, 0 },
        { ShapeType.Rectangle, "#FF3366", false, 3 },
        { ShapeType.Rectangle, "#FF3366", false, 4 },
        { ShapeType.Rectangle, "#FF3366", false, 5 },
        { ShapeType.Rectangle, "#FF3366", false, 6 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_solid_fill_shadow_matches_the_drop_shadow_filter(ShapeType type, string fill, bool clipBackground, int set)
    {
        SkiaShadow[] shadows = set switch
        {
            1 => [new SkiaShadow { X = -4, Y = 6, Blur = 3, Color = Color.FromArgb("#990000FF") }],
            2 => [new SkiaShadow { Blur = 12, Color = Colors.Orange, Opacity = 0.6 }, new SkiaShadow { X = 3, Y = 3, Blur = 2, Color = Colors.Black, Opacity = 0.4 }],
            3 => [new SkiaShadow { X = 6, Y = 6, Blur = 0, Color = Colors.Black, Opacity = 0.5, ShadowOnly = true }],
            4 => [new SkiaShadow { Blur = 12, Color = Colors.Orange, Opacity = 0.6 }],
            5 => [new SkiaShadow { X = 3, Y = 3, Blur = 2, Color = Colors.Black, Opacity = 0.4 }],
            6 => [new SkiaShadow { Blur = 12, Color = Colors.Black, Opacity = 0.6 }],
            _ => [new SkiaShadow { X = 2, Y = 5, Blur = 10, Color = Colors.Black, Opacity = 0.35 }],
        };
        var color = Color.FromArgb(fill);
        using var mask = Draw(type, color, false, clipBackground, shadows);
        using var filter = Draw(type, color, true, clipBackground, shadows);

        // the mask is a true Gaussian, the image filter a box-blur approximation: a small blur's soft edge may differ
        // by a few levels, never more
        int differing = 0, max = 0;
        for (var y = 0; y < mask.Height; y++)
        for (var x = 0; x < mask.Width; x++)
        {
            var a = mask.GetPixel(x, y);
            var b = filter.GetPixel(x, y);
            var d = Math.Max(Math.Abs(a.Red - b.Red), Math.Max(Math.Abs(a.Green - b.Green), Math.Abs(a.Blue - b.Blue)));
            max = Math.Max(max, d);
            if (d > 12) differing++;
        }

        Assert.True(differing == 0, $"{differing} pixels differ by more than 12, max {max}");
    }
}
