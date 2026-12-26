using System.Collections.ObjectModel;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>A row inserted above the first one, then a jump to the last row.</summary>
public class InsertThenScrollTests
{
    [Theory]
    [InlineData(MeasuringStrategy.MeasureAll, true)]
    [InlineData(MeasuringStrategy.MeasureVisible, true)]
    [InlineData(MeasuringStrategy.MeasureFirst, true)]
    [InlineData(MeasuringStrategy.MeasureVisible, false)]
    [InlineData(MeasuringStrategy.MeasureFirst, false)]
    public void Jump_to_the_end_arrives_after_an_insert_at_the_top(MeasuringStrategy strategy, bool append)
    {
        var host = new HeadlessCanvasHost(300, 400, 1f, Colors.Black);
        var items = new ObservableCollection<int>(Enumerable.Range(0, 200));
        SkiaLayout list = null;
        SkiaScroll scroll = null;
        host.Canvas.Content = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                MeasureItemsStrategy = strategy,
                Spacing = 2,
                ItemTemplate = new DataTemplate(() => new SkiaLayer { HeightRequest = 40, }),
                ItemsSource = items,
            }.Assign(out list),
        }.Assign(out scroll);
        Settle(host);

        items.Insert(0, 500);
        if (append)
            items.Add(501);
        Settle(host);

        scroll.ScrollToIndex(items.Count - 1, false);
        for (var i = 0; i < 12 && list.LastVisibleIndex < items.Count - 1; i++)
            Settle(host);

        Assert.True(list.LastVisibleIndex == items.Count - 1, $"{list.FirstVisibleIndex}..{list.LastVisibleIndex} offset {scroll.ViewportOffsetY}");
    }

    /// <summary>Frames as an app draws them: only when asked for.</summary>
    static void Settle(HeadlessCanvasHost host)
    {
        for (var i = 0; i < 20; i++)
        {
            if (host.NeedsFrame)
                host.RenderFrame(16);
            Thread.Sleep(2);
        }
    }
}
