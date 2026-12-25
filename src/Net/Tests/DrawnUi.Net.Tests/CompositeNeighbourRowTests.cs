using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// Settings rows without spacing in an ImageComposite column, each a bitmap with a line at its bottom edge and an effect
/// that reaches a little over the rows beside it. Redrawing one row erases what it can paint, so the rows it reaches are
/// drawn again there: the picture equals a full render, and the rows further away are not touched.
/// </summary>
public class CompositeNeighbourRowTests
{
    static (SkiaStack Stack, List<SkiaLayout> Rows) Build(SkiaCacheType rowCache)
    {
        var rows = new List<SkiaLayout>();
        var stack = new SkiaStack
        {
            Padding = new Thickness(2),
            Spacing = 0,
            UseCache = SkiaCacheType.ImageComposite,
            Children = Enumerable.Range(0, 8).Select(i => (SkiaControl)new SkiaLayout
            {
                HeightRequest = 50,
                HorizontalOptions = LayoutOptions.Fill,
                IsClippedToBounds = true,
                ExpandDirtyRegion = new Thickness(0, 4, 1, 1),
                UseCache = rowCache,
                Children = new List<SkiaControl>
                {
                    new SkiaShape
                    {
                        WidthRequest = 20,
                        HeightRequest = 20,
                        VerticalOptions = LayoutOptions.Center,
                        BackgroundColor = Colors.Red,
                    },
                    new SkiaShape
                    {
                        HeightRequest = 1,
                        HorizontalOptions = LayoutOptions.Fill,
                        VerticalOptions = LayoutOptions.End,
                        BackgroundColor = Colors.White,
                    },
                },
            }.Adapt(rows.Add)).ToList(),
        };
        return (stack, rows);
    }

    static SKBitmap Pixels(HeadlessCanvasHost host)
    {
        using var image = host.Snapshot();
        return SKBitmap.FromImage(image);
    }

    [Theory]
    [InlineData(SkiaCacheType.Image, 1f)]
    [InlineData(SkiaCacheType.Image, 1.25f)]
    [InlineData(SkiaCacheType.Image, 2.625f)]
    [InlineData(SkiaCacheType.Operations, 1f)]
    [InlineData(SkiaCacheType.None, 1.25f)]
    public void RedrawnRow_LeavesTheRowsBesideItWhole(SkiaCacheType rowCache, float scale)
    {
        using var host = new HeadlessCanvasHost(400, 1200, scale: scale, background: Colors.Black);
        var (stack, rows) = Build(rowCache);
        host.Canvas.Content = stack;
        host.AdvanceFrames(4);

        rows[4].BackgroundColor = Colors.Blue;
        host.AdvanceFrames(4);
        Assert.True(stack.LastCompositeRecord.Partial);
        if (rowCache == SkiaCacheType.Image)
            Assert.Equal([3, 4, 5], stack.LastCompositeRecord.Redrawn.Select(r => rows.IndexOf((SkiaLayout)r)).Order());

        using var reference = new HeadlessCanvasHost(400, 1200, scale: scale, background: Colors.Black);
        var full = Build(rowCache);
        full.Rows[4].BackgroundColor = Colors.Blue;
        reference.Canvas.Content = full.Stack;
        reference.AdvanceFrames(4);

        using var a = Pixels(host);
        using var b = Pixels(reference);
        var different = Enumerable.Range(0, a.Height).Where(y => Enumerable.Range(0, a.Width).Any(x => a.GetPixel(x, y) != b.GetPixel(x, y)));
        Assert.Empty(different);
    }
}
