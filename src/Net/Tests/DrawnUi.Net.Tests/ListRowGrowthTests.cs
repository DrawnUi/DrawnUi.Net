using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>A row on screen that takes a new size (its picture loaded, its text opened) makes the list longer or shorter by as much, and its end stays in reach.</summary>
public class ListRowGrowthTests
{
    class Row : SkiaLayer
    {
        public static double Extra;

        public void Apply() => HeightRequest = BindingContext is int n ? 60 + n % 7 * 25 + (n == 3 ? Extra : 0) : 72;

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            Apply();
        }
    }

    [Theory]
    [InlineData(MeasuringStrategy.MeasureVisible, RecyclingTemplate.Enabled, 300)]
    [InlineData(MeasuringStrategy.MeasureVisible, RecyclingTemplate.Enabled, -40)]
    [InlineData(MeasuringStrategy.MeasureVisible, RecyclingTemplate.Disabled, 300)]
    [InlineData(MeasuringStrategy.MeasureAll, RecyclingTemplate.Enabled, 300)]
    public void The_list_follows_its_row(MeasuringStrategy strategy, RecyclingTemplate recycling, double extra)
    {
        Row.Extra = 0;
        var rows = new List<Row>();
        SkiaLayout list = null;
        SkiaScroll scroll = null;
        using var host = new HeadlessCanvasHost(400, 700, scale: 1f, background: Colors.Black);
        host.Canvas.Content = new SkiaScroll
        {
            Orientation = ScrollOrientation.Vertical,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                Spacing = 0,
                MeasureItemsStrategy = strategy,
                RecyclingTemplate = recycling,
                ItemsSource = Enumerable.Range(1, 40).ToList(),
                ItemTemplate = new DataTemplate(() =>
                {
                    var row = new Row();
                    lock (rows)
                        rows.Add(row);
                    return row;
                }),
            }.Assign(out list),
        }.Assign(out scroll);
        Settle(host, () => list.LastMeasuredIndex == 39);
        var before = scroll.ContentSize.Units.Height;

        Row.Extra = extra;
        lock (rows)
            foreach (var row in rows.Where(row => row.BindingContext is 3))
                row.Apply();
        Settle(host, () => Math.Abs(scroll.ContentSize.Units.Height - before - extra) < 1);

        Assert.Equal(before + extra, scroll.ContentSize.Units.Height, 1.0);
        scroll.ScrollToBottom(0);
        Settle(host, () => list.LastVisibleIndex == 39);
        Assert.Equal(39, list.LastVisibleIndex);
        Assert.Equal(700 - before - extra, scroll.ViewportOffsetY, 1.0);
    }

    static void Settle(HeadlessCanvasHost host, Func<bool> done)
    {
        for (var i = 0; i < 400 && !done(); i++)
        {
            host.RenderFrame(16);
            if (i % 10 == 0)
                Thread.Sleep(5);
        }

        host.AdvanceFrames(5);
    }
}