using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// Lists that snap to the side of an item, the brightness effect and SkiaViewSwitcher.BringPageToFront.
/// </summary>
public class SnapBrightnessBringToFrontTests
{
    [Theory]
    [InlineData(false, RelativePositionType.Start, 0, 1f)]
    [InlineData(false, RelativePositionType.Start, 0, 2f)]
    [InlineData(false, RelativePositionType.Start, 6, 1f)]
    [InlineData(false, RelativePositionType.End, 0, 1f)]
    [InlineData(false, RelativePositionType.End, 6, 1f)]
    [InlineData(true, RelativePositionType.Start, 0, 1f)]
    [InlineData(true, RelativePositionType.End, 0, 1f)]
    [InlineData(true, RelativePositionType.End, 6, 1f)]
    [InlineData(true, RelativePositionType.Center, 0, 1f)]
    [InlineData(true, RelativePositionType.Center, 12, 2f)]
    [InlineData(false, RelativePositionType.Center, 0, 1f)]
    public void Snap_StopsOnAnItem(bool horizontal, RelativePositionType track, int spacing, float scale)
    {
        using var host = new HeadlessCanvasHost((int)(300 * scale), (int)(300 * scale), scale: scale);
        SkiaLayout stack = horizontal ? new SkiaRow() : new SkiaStack();
        stack.Spacing = spacing;
        stack.Children = Enumerable.Range(0, 60).Select(i => (SkiaControl)new SkiaShape
        {
            WidthRequest = horizontal ? 100 : 300,
            HeightRequest = horizontal ? 300 : 100,
            BackgroundColor = Colors.Blue,
        }).ToList();
        var scroll = new SkiaScroll
        {
            Orientation = horizontal ? ScrollOrientation.Horizontal : ScrollOrientation.Vertical,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            SnapToChildren = track == RelativePositionType.Center ? SnapToChildrenType.Center : SnapToChildrenType.Side,
            TrackIndexPosition = track,
            TrackIndexPositionOffset = 0,
            Content = stack,
        };
        host.Canvas.Content = scroll;
        host.AdvanceFrames(20);

        double At() => -(horizontal ? scroll.ViewportOffsetX : scroll.ViewportOffsetY);

        // the wheel, twice, then a slow drag back by a little: each stops on an item, near where it was let go
        for (var step = 0; step < 3; step++)
        {
            var from = At();
            if (step < 2)
            {
                host.Canvas.HandleDesktopWheel(150 * scale, 150 * scale, -120, 300 * scale, 300 * scale);
            }
            else
            {
                var robot = new GestureRobot(host);
                var end = 150 + 25;
                robot.Pan(150 * scale, 150 * scale, (horizontal ? end : 150) * scale, (horizontal ? 150 : end) * scale, durationMs: 900, steps: 40);
            }
            host.AdvanceFrames(250);

            var size = 100 + spacing;
            var edge = track switch
            {
                RelativePositionType.Start => At(),
                RelativePositionType.End => At() + 300 + spacing,
                _ => At() + 150 - 50, // the middle of the view on the middle of an item
            };
            var off = Math.Abs(edge - Math.Round(edge / size) * size);
            Assert.True(off < 2.1, $"step {step}: from {from} stopped at {At()}, {off} from an item");
            Assert.InRange(Math.Abs(At() - from), 0, 260);
            if (step < 2)
                Assert.True(At() - from > 40, $"step {step}: from {from} to {At()}");
        }
    }

    /// <summary>
    /// A list with a wide spacing stops on an item after a slow drag of any length, also when its snap point is let go
    /// between two items; a list that just opened stays at its start.
    /// </summary>
    [Theory]
    [InlineData(false, RelativePositionType.Start)]
    [InlineData(false, RelativePositionType.End)]
    [InlineData(false, RelativePositionType.Center)]
    [InlineData(true, RelativePositionType.Start)]
    [InlineData(true, RelativePositionType.End)]
    [InlineData(true, RelativePositionType.Center)]
    public void Snap_FromBetweenTwoItems(bool horizontal, RelativePositionType track)
    {
        for (var drag = 0; drag <= 140; drag += 10)
        {
            using var host = new HeadlessCanvasHost(300, 300);
            SkiaLayout stack = horizontal ? new SkiaRow() : new SkiaStack();
            stack.Spacing = 40;
            stack.Children = Enumerable.Range(0, 30).Select(i => (SkiaControl)new SkiaShape
            {
                WidthRequest = horizontal ? 100 : 300,
                HeightRequest = horizontal ? 300 : 100,
                BackgroundColor = Colors.Blue,
            }).ToList();
            var scroll = new SkiaScroll
            {
                Orientation = horizontal ? ScrollOrientation.Horizontal : ScrollOrientation.Vertical,
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Fill,
                SnapToChildren = track == RelativePositionType.Center ? SnapToChildrenType.Center : SnapToChildrenType.Side,
                TrackIndexPosition = track,
                TrackIndexPositionOffset = 0,
                Content = stack,
            };
            host.Canvas.Content = scroll;
            host.AdvanceFrames(20);
            if (drag > 0)
            {
                new GestureRobot(host).Pan(280, 280, horizontal ? 280 - drag : 280, horizontal ? 280 : 280 - drag, durationMs: 1500, steps: 60);
            }

            host.AdvanceFrames(200);
            var at = -(horizontal ? scroll.ViewportOffsetX : scroll.ViewportOffsetY);
            if (drag == 0)
                Assert.Equal(0, at, 1);

            var frames = 0;
            while (host.NeedsFrame && frames++ < 60)
                host.RenderFrame(16);
            Assert.True(frames < 60, $"drag {drag}: the list keeps asking for frames at rest");

            if (at < 1)
                continue; // the start of the list, it cannot go back any further

            var edge = track switch
            {
                RelativePositionType.Start => at,
                RelativePositionType.End => at + 300 + 40,
                _ => at + 150 - 50,
            };
            var off = Math.Abs(edge - Math.Round(edge / 140) * 140);
            Assert.True(off < 2.1, $"drag {drag} stopped at {at}, {off} from an item");
        }
    }

    [Theory]
    [InlineData(0.1f, 125, 126)]
    [InlineData(-0.1f, 74, 75)]
    [InlineData(1f, 255, 255)]
    [InlineData(-1f, 0, 0)]
    public void Brightness_MovesTheColorByItsShare(float brightness, int from, int to)
    {
        var layer = new SkiaLayer();
        var effect = new AdjustBrightnessEffect { Brightness = brightness };
        layer.VisualEffects.Add(effect);
        effect.Attach(layer);

        using var surface = SKSurface.Create(new SKImageInfo(10, 10));
        using var paint = new SKPaint
        {
            Color = new SKColor(100, 100, 100),
            ColorFilter = effect.CreateFilter(new SKRect(0, 0, 10, 10)),
        };
        Assert.NotNull(paint.ColorFilter);
        surface.Canvas.DrawRect(0, 0, 10, 10, paint);
        using var bitmap = SKBitmap.FromImage(surface.Snapshot());

        Assert.InRange((int)bitmap.GetPixel(5, 5).Red, from, to);
    }

    private class PageA : SkiaLayer { }

    private class PageB : SkiaLayer { }

    private class PageC : SkiaLayer { }

    [Fact]
    public void BringPageToFront_FindsThePageAndShowsIt()
    {
        using var host = new HeadlessCanvasHost(200, 200);
        var switcher = new SkiaViewSwitcher
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            AnimatePages = false,
            AnimateTabs = false,
            Children = new List<SkiaControl> { new PageA { VerticalOptions = LayoutOptions.Fill } },
        };
        host.Canvas.Content = switcher;
        switcher.SelectedIndex = 0;
        host.AdvanceFrames(20);
        var b = new PageB { VerticalOptions = LayoutOptions.Fill };
        var c = new PageC { VerticalOptions = LayoutOptions.Fill };

        // pages change on a worker
        bool Shown(SkiaControl page)
        {
            for (var i = 0; i < 200 && !(switcher.TopView == page && page.IsVisible); i++)
            {
                host.AdvanceFrames(1);
                Thread.Sleep(5);
            }

            return switcher.TopView == page && page.IsVisible;
        }

        switcher.PushView(b, false);
        Assert.True(Shown(b));
        switcher.PushView(c, false);
        Assert.True(Shown(c));

        Assert.True(switcher.BringPageToFront(typeof(PageB)));
        Assert.True(Shown(b));
        Assert.False(c.IsVisible);
        Assert.False(switcher.BringPageToFront(typeof(SkiaLabel)));
    }
}
