using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// ImageComposite after its place on the canvas changed (page scrolled, content above it resized): the kept pictures of
/// the composite and of its cached cells are only drawn elsewhere, nothing inside is drawn again. A shape changed after
/// that is still redrawn where it is, and the pixels equal a full render of the same state.
/// </summary>
public class CompositeMovedTests
{
    sealed record Scene(HeadlessCanvasHost Host, SkiaControl Above, SkiaScroll Scroll, SkiaLayout Grid, List<SkiaShape> Values) : IDisposable
    {
        public void Dispose() => Host.Dispose();
    }

    static Scene Build(SkiaCacheType cache, SkiaCacheType cell, bool ignore, double above)
    {
        var host = new HeadlessCanvasHost(300, 400, scale: 1f, background: Colors.Black);
        var values = new List<SkiaShape>();
        SkiaControl spacer = null;
        SkiaLayout grid = null;
        SkiaScroll scroll = null;
        host.Canvas.Content = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                Spacing = 0,
                Children = new List<SkiaControl>
                {
                    new SkiaControl { HeightRequest = above, HorizontalOptions = LayoutOptions.Fill }.Assign(out spacer),
                    new SkiaDecoratedGrid
                    {
                        UseCache = cache,
                        IgnoreChildrenInvalidations = ignore,
                        ColumnSpacing = 1,
                        RowSpacing = 1,
                        DefaultRowDefinition = new RowDefinition(new GridLength(68)),
                        Children = Enumerable.Range(0, 6).Select(i => (SkiaControl)new SkiaLayout
                        {
                            HorizontalOptions = LayoutOptions.Fill,
                            VerticalOptions = LayoutOptions.Fill,
                            UseCache = cell,
                            Children = new List<SkiaControl>
                            {
                                new SkiaShape
                                {
                                    WidthRequest = 40,
                                    HeightRequest = 20,
                                    BackgroundColor = Colors.White,
                                    HorizontalOptions = LayoutOptions.Center,
                                    VerticalOptions = LayoutOptions.Center,
                                }.Adapt(me => values.Add(me)),
                            },
                        }.SetGrid(i % 2, i / 2)).ToList(),
                    }.WithColumnDefinitions("*,*").Adapt(me => grid = me),
                    new SkiaControl { HeightRequest = 600, HorizontalOptions = LayoutOptions.Fill },
                },
            },
        }.Assign(out scroll);
        host.AdvanceFrames(6);
        return new(host, spacer, scroll, grid, values);
    }

    static SKBitmap Pixels(HeadlessCanvasHost host)
    {
        using var image = host.Snapshot();
        return SKBitmap.FromImage(image);
    }

    static int Different(HeadlessCanvasHost one, HeadlessCanvasHost two)
    {
        using var a = Pixels(one);
        using var b = Pixels(two);
        var different = 0;
        for (var y = 0; y < a.Height; y++)
        for (var x = 0; x < a.Width; x++)
        {
            var p = a.GetPixel(x, y);
            var q = b.GetPixel(x, y);
            if (Math.Abs(p.Red - q.Red) > 2 || Math.Abs(p.Green - q.Green) > 2 || Math.Abs(p.Blue - q.Blue) > 2)
                different++;
        }

        return different;
    }

    public static IEnumerable<object[]> Cases =>
        from move in new[] { "none", "above", "scroll" }
        from cell in new[] { SkiaCacheType.Operations, SkiaCacheType.Image, SkiaCacheType.None }
        from ignore in new[] { true, false }
        select new object[] { move, cell, ignore };

    [Theory]
    [MemberData(nameof(Cases))]
    public void ShapesChangedAfterAMove_AreRedrawnWhereTheyAre(string move, SkiaCacheType cell, bool ignore)
    {
        var scene = Build(SkiaCacheType.ImageComposite, cell, ignore, 100);
        using var host = scene.Host;
        if (move == "above")
            scene.Above.HeightRequest = 20;
        if (move == "scroll")
            scene.Scroll.ViewportOffsetY = -80;
        host.AdvanceFrames(6);

        // one shape after another: the first redraw moves the kept picture, the other shapes keep their old places
        var colors = Enumerable.Repeat(Colors.White, scene.Values.Count).ToArray();
        foreach (var color in new[] { Colors.Red, Colors.Lime })
        {
            for (var i = 0; i < colors.Length; i++)
            {
                colors[i] = scene.Values[i].BackgroundColor = color;
                host.AdvanceFrames(3);
                Assert.True(scene.Grid.LastCompositeRecord.Partial);

                using var reference = Build(SkiaCacheType.None, SkiaCacheType.None, ignore, move == "none" ? 100 : 20);
                for (var n = 0; n < colors.Length; n++)
                    reference.Values[n].BackgroundColor = colors[n];
                reference.Host.AdvanceFrames(3);
                Assert.True(reference.Host.NonBackgroundFraction(Colors.Black) > 0.005);
                var different = Different(host, reference.Host);
                Assert.True(different == 0, $"shape {i}: {different} pixels differ");
            }
        }
    }
}
