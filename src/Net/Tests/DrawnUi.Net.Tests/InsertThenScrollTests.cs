using System.Collections.ObjectModel;
using AppoMobi.Specials;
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

    /// <summary>Rows trimmed above the visible ones: the space they took goes without another reason to draw.</summary>
    [Theory]
    [InlineData(MeasuringStrategy.MeasureVisible)]
    [InlineData(MeasuringStrategy.MeasureFirst)]
    public void Rows_removed_at_the_top_give_their_space_back_on_a_still_list(MeasuringStrategy strategy)
    {
        var host = new HeadlessCanvasHost(300, 400, 1f, Colors.Black);
        var items = new ObservableRangeCollection<int>();
        items.AddRange(Enumerable.Range(0, 200));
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
        for (var i = 0; i < 12 && list.LastMeasuredIndex < 120; i++)
            Settle(host);
        scroll.ScrollToIndex(100, false);
        for (var i = 0; i < 12 && list.FirstVisibleIndex < 95; i++)
            Settle(host);
        Assert.True(list.FirstVisibleIndex >= 95, $"first {list.FirstVisibleIndex}");

        items.RemoveRange(items.Take(50).ToList());
        Settle(host);
        Settle(host);
        Assert.False(list.HeadRemoveInFlight, "the space is not given back");

        scroll.ScrollToIndex(120, false);
        for (var i = 0; i < 12 && list.FirstVisibleIndex < 115; i++)
            Settle(host);
        Assert.True(list.FirstVisibleIndex >= 115, $"jump: first {list.FirstVisibleIndex}");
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
