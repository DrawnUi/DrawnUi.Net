using DrawnUi;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>ScrollToTop and ScrollToBottom reach the ends of a list, also of a big one that keeps only a slice of its items resident.</summary>
public class ScrollToEdgesTests
{
    [Theory]
    [InlineData(MeasuringStrategy.MeasureFirst, 100_000, 1f)]
    [InlineData(MeasuringStrategy.MeasureFirst, 100_000, 0f)]
    [InlineData(MeasuringStrategy.MeasureFirst, 1_000, 1f)]
    [InlineData(MeasuringStrategy.MeasureFirst, 100, 1f)]
    [InlineData(MeasuringStrategy.MeasureVisible, 200, 1f)]
    [InlineData(MeasuringStrategy.MeasureVisible, 200, 0f)]
    [InlineData(MeasuringStrategy.MeasureVisible, 1_000, 1f)]
    [InlineData(MeasuringStrategy.MeasureVisible, 1_000, 0f)]
    public void Scrolls_to_the_last_item_and_back_to_the_first(MeasuringStrategy strategy, int count, float seconds)
    {
        using var host = new HeadlessCanvasHost(400, 700, 1f, Colors.Black);
        SkiaLayout list;
        SkiaScroll scroll;
        host.Canvas.Content = new SkiaScroll
        {
            Orientation = ScrollOrientation.Vertical,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                ItemsSource = Enumerable.Range(1, count).ToList(),
                ItemTemplate = new DataTemplate(() => new Cell(strategy == MeasuringStrategy.MeasureVisible)),
                RecyclingTemplate = RecyclingTemplate.Enabled,
                MeasureItemsStrategy = strategy,
                Spacing = 8,
                Padding = new Thickness(16, 8),
            }.Assign(out list),
        }.Assign(out scroll);
        host.AdvanceFrames(30);

        scroll.ScrollToBottom(seconds);
        Settle(host);
        var end = scroll.ViewportOffsetY;
        Assert.True(list.LastVisibleIndex == count - 1, $"the bottom stopped at item {list.LastVisibleIndex} of {count}, {end}");

        // from the last items the content ends here: the bottom padding is part of it
        scroll.ScrollToBottom(0);
        Settle(host);
        Assert.Equal(end, scroll.ViewportOffsetY, 1.0);

        scroll.ScrollToTop(seconds);
        Settle(host);
        Assert.True(Math.Abs(scroll.ViewportOffsetY) < 1 && list.FirstVisibleIndex == 0,
            $"the top stopped at item {list.FirstVisibleIndex}, {scroll.ViewportOffsetY}");
    }
    static void Settle(HeadlessCanvasHost host)
    {
        for (var i = 0; i < 400; i++)
        {
            host.RenderFrame(16);
            if (i % 20 == 0)
                Thread.Sleep(5); // background measuring runs on real threads
        }
    }

    class Cell(bool uneven) : SkiaLayer
    {
        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            HeightRequest = uneven && BindingContext is int n ? 60 + n % 7 * 25 : 72;
        }
    }
}
