using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Views;
using DrawnUi.Testing;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// Opacity folded into the draws instead of a layer where they cannot overlap: each case is drawn folded and through
/// the layer (a no-op CustomizeLayerPaint keeps the layer) and the pixels are compared. Same rule and tolerance as
/// DrawnUI for Rust (tests/opacity_fold.rs).
/// </summary>
public class OpacityFoldTests
{
    sealed class ProbeLabel : SkiaLabel { public float Alpha => DrawingAlpha; }
    sealed class ProbeShape : SkiaShape { public float Alpha => DrawingAlpha; }
    sealed class ProbeStack : SkiaStack { public float Alpha => DrawingAlpha; }
    sealed class CustomShape : SkiaShape
    {
        public float Alpha => DrawingAlpha;
        protected override void Paint(DrawingContext ctx) => base.Paint(ctx);
    }

    static SKBitmap Draw(SkiaControl content, int w = 240, int h = 120)
    {
        using var host = new HeadlessCanvasHost(w, h, 1f, Colors.White);
        host.Canvas.Content = content;
        host.AdvanceFrames(4);
        using var image = host.Snapshot();
        return SKBitmap.FromImage(image);
    }

    // largest channel difference, and how many pixels differ by more than 2
    static (int max, int over2) Compare(SKBitmap a, SKBitmap b)
    {
        int max = 0, over = 0;
        for (var y = 0; y < a.Height; y++)
        for (var x = 0; x < a.Width; x++)
        {
            var p = a.GetPixel(x, y);
            var q = b.GetPixel(x, y);
            var d = Math.Max(Math.Max(Math.Abs(p.Red - q.Red), Math.Abs(p.Green - q.Green)),
                Math.Max(Math.Abs(p.Blue - q.Blue), Math.Abs(p.Alpha - q.Alpha)));
            max = Math.Max(max, d);
            if (d > 2) over++;
        }
        return (max, over);
    }

    static void AssertSame(SKBitmap folded, SKBitmap layer, int tolerance = 2)
    {
        var (max, over) = Compare(folded, layer);
        Assert.True(max <= tolerance, $"max difference {max}, {over} pixels over 2");
    }

    static readonly Action<SKPaint, SKRect> KeepLayer = (_, _) => { };

    static ProbeLabel Label(SkiaCacheType cache, bool layer) => new()
    {
        Text = "Folded opacity Ag 123",
        FontSize = 22,
        TextColor = Colors.DarkBlue,
        Opacity = 0.6,
        UseCache = cache,
        Margin = 8,
        CustomizeLayerPaint = layer ? KeepLayer : null,
    };

    [Theory]
    [InlineData(SkiaCacheType.None)]
    [InlineData(SkiaCacheType.Operations)]
    public void TextAlone_FoldsAndMatchesTheLayer(SkiaCacheType cache)
    {
        var folded = Label(cache, false);
        using var a = Draw(folded);
        Assert.Equal(0.6f, folded.Alpha, 2);

        var layered = Label(cache, true);
        using var b = Draw(layered);
        Assert.Equal(1f, layered.Alpha);

        // glyph edges of one label that touch count twice folded (Flutter's tolerance), everything else within 2
        var (max, over) = Compare(a, b);
        Assert.True(max <= 8, $"max difference {max}");
        Assert.True(over <= a.Width * a.Height / 100, $"{over} pixels over 2");
    }

    [Fact]
    public void FillAlone_FoldsAndMatchesTheLayer()
    {
        ProbeShape Shape(bool layer) => new()
        {
            WidthRequest = 200, HeightRequest = 80, CornerRadius = 16, Margin = 10,
            BackgroundColor = Colors.OrangeRed, Opacity = 0.5,
            CustomizeLayerPaint = layer ? KeepLayer : null,
        };

        var folded = Shape(false);
        using var a = Draw(folded);
        Assert.Equal(0.5f, folded.Alpha, 2);
        using var b = Draw(Shape(true));
        AssertSame(a, b);
    }

    [Fact]
    public void StrokedShape_KeepsTheLayer()
    {
        var shape = new ProbeShape
        {
            WidthRequest = 200, HeightRequest = 80, Margin = 10, BackgroundColor = Colors.OrangeRed,
            StrokeColor = Colors.Black, StrokeWidth = 6, Opacity = 0.5,
        };
        using var _ = Draw(shape);
        Assert.Equal(1f, shape.Alpha);
    }

    [Fact]
    public void SubclassDrawingItsOwnContent_KeepsTheLayer()
    {
        var shape = new CustomShape { WidthRequest = 200, HeightRequest = 80, BackgroundColor = Colors.OrangeRed, Opacity = 0.5 };
        using var _ = Draw(shape);
        Assert.Equal(1f, shape.Alpha);
    }

    [Fact]
    public void ImageCachedRowWithChildren_FoldsAtItsBlit()
    {
        ProbeStack Row(bool layer) => new()
        {
            UseCache = SkiaCacheType.Image, Opacity = 0.7, Spacing = 4, Padding = 6,
            BackgroundColor = Colors.LightGray,
            CustomizeLayerPaint = layer ? KeepLayer : null,
            Children = new List<SkiaControl>
            {
                new SkiaShape { WidthRequest = 60, HeightRequest = 30, BackgroundColor = Colors.Teal, StrokeColor = Colors.Black, StrokeWidth = 2 },
                new SkiaLabel { Text = "Overlapping row", FontSize = 18, TextColor = Colors.Black },
                new SkiaShape { WidthRequest = 40, HeightRequest = 20, BackgroundColor = Colors.Red, Margin = new Thickness(0, -10, 0, 0) },
            },
        };

        var folded = Row(false);
        using var a = Draw(folded);
        Assert.Equal(0.7f, folded.Alpha, 2);
        using var b = Draw(Row(true));
        AssertSame(a, b);
    }

    [Fact]
    public void Nested_LayerParentWithAFoldedChild_MatchesLayersAll()
    {
        SkiaStack Parent(bool layer) => new()
        {
            Opacity = 0.8, Padding = 6,
            CustomizeLayerPaint = layer ? KeepLayer : null, // a parent with children keeps its layer anyway
            Children = new List<SkiaControl>
            {
                new SkiaShape { WidthRequest = 180, HeightRequest = 40, BackgroundColor = Colors.Green, Opacity = 0.5,
                    CustomizeLayerPaint = layer ? KeepLayer : null },
                new SkiaLabel { Text = "Nested", FontSize = 20, TextColor = Colors.Black, Opacity = 0.5,
                    CustomizeLayerPaint = layer ? KeepLayer : null },
            },
        };

        using var a = Draw(Parent(false));
        using var b = Draw(Parent(true));
        var (max, over) = Compare(a, b);
        Assert.True(max <= 8 && over <= a.Width * a.Height / 100, $"max {max}, {over} over 2");
    }

    [Fact]
    public void Fade_RecordsThePictureAgainWithEachOpacity()
    {
        using var host = new HeadlessCanvasHost(240, 120, 1f, Colors.White);
        var label = Label(SkiaCacheType.Operations, false);
        host.Canvas.Content = label;
        host.AdvanceFrames(4);

        foreach (var opacity in new[] { 0.6, 0.3, 0.9 })
        {
            label.Opacity = opacity;
            host.AdvanceFrames(3);
            using var image = host.Snapshot();
            using var folded = SKBitmap.FromImage(image);
            Assert.Equal((float)opacity, label.Alpha, 2);

            var reference = Label(SkiaCacheType.Operations, true);
            reference.Opacity = opacity;
            using var layer = Draw(reference);
            var (max, over) = Compare(folded, layer);
            Assert.True(max <= 8 && over <= folded.Width * folded.Height / 100, $"opacity {opacity}: max {max}, {over} over 2");
        }
    }
}
