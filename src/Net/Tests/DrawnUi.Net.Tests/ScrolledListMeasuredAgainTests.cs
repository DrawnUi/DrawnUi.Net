using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A scrolled MeasureVisible list measured again (a heading above it changed) keeps its place: the offset cut to the
/// rows measured so far is for those frames only.
/// </summary>
public class ScrolledListMeasuredAgainTests
{
    private sealed class Row : SkiaDynamicDrawnCell
    {
        protected override void SetContent(object ctx)
        {
            base.SetContent(ctx);
            if (ctx is int i)
                HeightRequest = i % 2 == 0 ? 52 : 72;
        }
    }

    private static void Wait(HeadlessCanvasHost host, Func<bool> until)
    {
        for (var i = 0; i < 400 && !until(); i++)
        {
            Thread.Sleep(5); // rows are measured on a worker thread
            host.AdvanceFrames(1);
        }
        host.AdvanceFrames(5);
    }

    private static (HeadlessCanvasHost Host, SkiaLabel Heading, SkiaScroll Scroll, SkiaStack List) Scene()
    {
        var host = new HeadlessCanvasHost(360, 476);
        var list = new SkiaStack
        {
            Spacing = 4,
            RecyclingTemplate = RecyclingTemplate.Enabled,
            MeasureItemsStrategy = MeasuringStrategy.MeasureVisible,
            ItemsSource = Enumerable.Range(0, 100).ToList(),
            ItemTemplate = new DataTemplate(() => new Row { HorizontalOptions = LayoutOptions.Fill, BackgroundColor = Colors.DarkBlue }),
        };
        var scroll = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = list,
        };
        var heading = new SkiaLabel("Choose") { FontSize = 20 };
        host.Canvas.Content = new SkiaGrid
        {
            VerticalOptions = LayoutOptions.Fill,
            Children = { heading, scroll.WithRow(1) },
        }.WithRowDefinitions("Auto,*");
        Wait(host, () => list.LastMeasuredIndex == 99);
        scroll.ScrollToIndex(60, false);
        Wait(host, () => list.FirstVisibleIndex == 60);
        Assert.Equal(60, list.FirstVisibleIndex);
        return (host, heading, scroll, list);
    }

    [Fact]
    public void It_stays_at_its_row()
    {
        var (host, heading, scroll, list) = Scene();
        using var _ = host;
        var offset = scroll.ViewportOffsetY;

        heading.Text = "Selected";
        host.AdvanceFrames(1);
        Wait(host, () => list.LastMeasuredIndex == 99);

        Assert.Equal(offset, scroll.ViewportOffsetY);
        Assert.Equal(60, list.FirstVisibleIndex);
    }

    [Fact]
    public void A_list_that_lost_its_rows_ends_at_its_last_ones()
    {
        var (host, _, scroll, list) = Scene();
        using var __ = host;

        list.ItemsSource = Enumerable.Range(0, 20).ToList();
        host.AdvanceFrames(1);
        Wait(host, () => list.LastMeasuredIndex == 19);

        Assert.Equal(19, list.LastVisibleIndex);
        Assert.InRange(host.NonBackgroundFraction(Colors.Black), 0.5, 1);
    }
}
