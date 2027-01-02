using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A shape with a solid fill or an opaque gradient draws its shadow as a blurred copy of its shape; a gradient with
/// see-through parts keeps the drop-shadow image filter. Both must look the same. The filter's side of each comparison
/// uses a gradient one step below opaque, which no eye and no tolerance here can tell apart.
/// </summary>
public class ShapeShadowMaskTests
{
    const float AlmostOpaque = 254f / 255f;

    static SKBitmap Draw(ShapeType type, Color fill, bool gradient, bool clipBackground, params SkiaShadow[] shadows) =>
        Draw(type, gradient ? null : fill,
            gradient
                ? new SkiaGradient
                {
                    Type = GradientType.Linear,
                    EndXRatio = 1,
                    Colors = { fill.WithAlpha(Math.Min((float)fill.Alpha, AlmostOpaque)), fill.WithAlpha(Math.Min((float)fill.Alpha, AlmostOpaque)) },
                }
                : null,
            clipBackground, shadows);

    static SKBitmap Draw(ShapeType type, Color? fill, SkiaGradient? gradient, bool clipBackground, params SkiaShadow[] shadows)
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
        if (gradient != null)
            shape.FillGradient = gradient;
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
        var shadows = Shadows(set);
        var color = Color.FromArgb(fill);
        using var mask = Draw(type, color, false, clipBackground, shadows);
        using var filter = Draw(type, color, true, clipBackground, shadows);
        AssertSameLook(mask, filter);
    }

    static SkiaGradient Gradient(GradientType type, float alpha = 1f, SKShaderTileMode tile = SKShaderTileMode.Clamp, float opacity = 1f) => new()
    {
        Type = type,
        EndXRatio = 1,
        TileMode = tile,
        Opacity = opacity,
        Colors = { Color.FromArgb("#FF3366").WithAlpha(alpha), Color.FromArgb("#3366FF") },
    };

    public static TheoryData<ShapeType, GradientType, bool, int> GradientCases => new()
    {
        { ShapeType.Rectangle, GradientType.Linear, false, 0 },
        { ShapeType.Rectangle, GradientType.Linear, false, 2 },
        { ShapeType.Rectangle, GradientType.Linear, false, 3 },
        { ShapeType.Rectangle, GradientType.Linear, true, 0 },
        { ShapeType.Circle, GradientType.Circular, false, 0 },
        { ShapeType.Ellipse, GradientType.Oval, false, 1 },
        { ShapeType.Polygon, GradientType.Sweep, false, 6 },
    };

    [Theory]
    [MemberData(nameof(GradientCases))]
    public void An_opaque_gradient_shadow_matches_the_drop_shadow_filter(ShapeType type, GradientType gradient, bool clipBackground, int set)
    {
        using var mask = Draw(type, null, Gradient(gradient), clipBackground, Shadows(set));
        using var filter = Draw(type, null, Gradient(gradient, AlmostOpaque), clipBackground, Shadows(set));
        AssertSameLook(mask, filter);
    }

    [Theory]
    [InlineData(GradientType.Linear)]
    [InlineData(GradientType.Circular)]
    [InlineData(GradientType.Sweep)]
    public void The_gradient_itself_stays_as_it_is_without_a_shadow(GradientType gradient)
    {
        using var with = Draw(ShapeType.Rectangle, null, Gradient(gradient), false, Shadows(2));
        using var without = Draw(ShapeType.Rectangle, null, Gradient(gradient), false);

        // the shape is 165 x 120 pixels in the middle of 260 x 220: everything inside its rounded corners
        for (var y = 75; y < 145; y++)
        for (var x = 75; x < 185; x++)
            Assert.Equal(without.GetPixel(x, y), with.GetPixel(x, y));
        Assert.NotEqual(without.GetPixel(75, 75), without.GetPixel(180, 140));
    }

    [Fact]
    public void An_opaque_gradient_takes_the_same_shadow_as_a_solid_fill()
    {
        using var gradient = Draw(ShapeType.Rectangle, null, Gradient(GradientType.Linear), false, Shadows(0));
        using var solid = Draw(ShapeType.Rectangle, Colors.Red, false, false, Shadows(0));
        using var filter = Draw(ShapeType.Rectangle, null, Gradient(GradientType.Linear, AlmostOpaque), false, Shadows(0));

        // outside the shape there is only shadow: the blurred copy to the last bit, and not what the filter draws
        var differs = false;
        for (var y = 0; y < gradient.Height; y++)
        for (var x = 0; x < gradient.Width; x++)
        {
            if (x is > 44 and < 216 && y is > 47 and < 173)
                continue;
            Assert.Equal(solid.GetPixel(x, y), gradient.GetPixel(x, y));
            differs |= filter.GetPixel(x, y) != gradient.GetPixel(x, y);
        }

        Assert.True(differs);
    }

    [Fact]
    public void Only_a_gradient_without_see_through_parts_counts_as_opaque()
    {
        static bool IsOpaque(SkiaGradient gradient) => (bool)typeof(SkiaGradient)
            .GetProperty("IsOpaque", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(gradient)!;

        Assert.True(IsOpaque(Gradient(GradientType.Linear)));
        Assert.True(IsOpaque(Gradient(GradientType.Sweep, tile: SKShaderTileMode.Mirror)));
        Assert.False(IsOpaque(Gradient(GradientType.Linear, alpha: AlmostOpaque)));
        Assert.False(IsOpaque(Gradient(GradientType.Linear, opacity: 0.9f)));
        Assert.False(IsOpaque(Gradient(GradientType.Linear, tile: SKShaderTileMode.Decal)));
        Assert.False(IsOpaque(Gradient(GradientType.Conical)));
    }

    static SkiaShadow[] Shadows(int set) => set switch
        {
            1 => [new SkiaShadow { X = -4, Y = 6, Blur = 3, Color = Color.FromArgb("#990000FF") }],
            2 => [new SkiaShadow { Blur = 12, Color = Colors.Orange, Opacity = 0.6 }, new SkiaShadow { X = 3, Y = 3, Blur = 2, Color = Colors.Black, Opacity = 0.4 }],
            3 => [new SkiaShadow { X = 6, Y = 6, Blur = 0, Color = Colors.Black, Opacity = 0.5, ShadowOnly = true }],
            4 => [new SkiaShadow { Blur = 12, Color = Colors.Orange, Opacity = 0.6 }],
            5 => [new SkiaShadow { X = 3, Y = 3, Blur = 2, Color = Colors.Black, Opacity = 0.4 }],
            6 => [new SkiaShadow { Blur = 12, Color = Colors.Black, Opacity = 0.6 }],
            _ => [new SkiaShadow { X = 2, Y = 5, Blur = 10, Color = Colors.Black, Opacity = 0.35 }],
        };

    static void AssertSameLook(SKBitmap mask, SKBitmap filter)
    {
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
