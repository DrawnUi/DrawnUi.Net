using System.Collections.ObjectModel;
using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// Recycled rows with a GPU cache in a MeasureFirst list are bound and measured by the preparation worker ahead of the
/// viewport, as Image and ImageDoubleBuffered rows are; only their cache is recorded at their first draw.
/// </summary>
public class GpuRowsPreparedAheadTests
{
    private sealed class Row : SkiaDynamicDrawnCell
    {
        public static int RenderThread = -1, BoundOnRenderThread, BoundElsewhere;
        public static readonly System.Collections.Concurrent.ConcurrentBag<Row> Created = new();
        private readonly SkiaLabel _t = new() { FontSize = 15 };

        public Row()
        {
            HorizontalOptions = LayoutOptions.Fill;
            UseCache = SkiaCacheType.GPU;
            HeightRequest = 80;
            Children = new List<SkiaControl> { _t };
            Created.Add(this);
        }

        public override void Render(DrawingContext context)
        {
            RenderThread = Environment.CurrentManagedThreadId;
            base.Render(context);
        }

        protected override void SetContent(object ctx)
        {
            base.SetContent(ctx);
            if (Environment.CurrentManagedThreadId == RenderThread)
                Interlocked.Increment(ref BoundOnRenderThread);
            else
                Interlocked.Increment(ref BoundElsewhere);
            _t.Text = $"Row {ctx}";
        }
    }

    [Fact]
    public void GpuRowsAreBoundAheadOffTheRenderThread()
    {
        var host = new HeadlessCanvasHost(411, 800, 2.625f, Colors.Black);
        var list = new SkiaStack
        {
            Spacing = 0,
            RecyclingTemplate = RecyclingTemplate.Enabled,
            MeasureItemsStrategy = MeasuringStrategy.MeasureFirst,
            ItemTemplate = new DataTemplate(() => new Row()),
        };
        var scroll = new SkiaScroll { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill, Content = list };
        host.Canvas.Content = scroll;
        list.ItemsSource = new ObservableCollection<int>(Enumerable.Range(0, 10000));
        for (var i = 0; i < 20; i++)
        {
            host.RenderFrame(16);
            Thread.Sleep(10);
        }

        Row.BoundOnRenderThread = 0;
        Row.BoundElsewhere = 0;
        for (var f = 0; f < 260; f++)
        {
            scroll.ViewportOffsetY -= 30f;
            host.RenderFrame(11);
            Thread.Sleep(11);
        }

        var total = Row.BoundOnRenderThread + Row.BoundElsewhere;
        Assert.True(total > 50, $"rows bound while scrolling: {total}");
        Assert.True(Row.BoundOnRenderThread * 100 <= total * 10,
            $"rows bound on the render thread: {Row.BoundOnRenderThread} of {total}");
    }

    [Fact]
    public void GpuRowsAreDrawnFromTheirPictureRecordedAheadWithTheSamePixels()
    {
        var host = new HeadlessCanvasHost(411, 800, 2.625f, Colors.Black);
        var list = new SkiaStack
        {
            Spacing = 0,
            RecyclingTemplate = RecyclingTemplate.Enabled,
            MeasureItemsStrategy = MeasuringStrategy.MeasureFirst,
            ItemTemplate = new DataTemplate(() => new Row()),
        };
        var scroll = new SkiaScroll { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill, Content = list };
        host.Canvas.Content = scroll;
        list.ItemsSource = new ObservableCollection<int>(Enumerable.Range(0, 10000));
        for (var i = 0; i < 20; i++)
        {
            host.RenderFrame(16);
            Thread.Sleep(10);
        }

        var fromPictures = SkiaControl.CountGpuCachesFromPreparedPicture;
        for (var f = 0; f < 200; f++)
        {
            scroll.ViewportOffsetY -= 30f;
            host.RenderFrame(11);
            Thread.Sleep(11);
        }

        host.AdvanceFrames(6);
        fromPictures = SkiaControl.CountGpuCachesFromPreparedPicture - fromPictures;
        Assert.True(fromPictures > 50, $"GPU caches made from a picture recorded ahead: {fromPictures}");

        // the same rows painted directly in the frame give the same pixels
        using var played = host.Snapshot();
        foreach (var row in Row.Created.Where(r => r.Parent == list))
            row.InvalidateCache();
        host.AdvanceFrames(4);
        using var painted = host.Snapshot();
        using var a = played.PeekPixels();
        using var b = painted.PeekPixels();
        var differ = 0;
        for (var y = 0; y < a.Height; y++)
        for (var x = 0; x < a.Width; x++)
            if (a.GetPixelColor(x, y) != b.GetPixelColor(x, y))
                differ++;
        Assert.Equal(0, differ);
    }
}
