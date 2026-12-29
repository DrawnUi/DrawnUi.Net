using System.Collections.ObjectModel;
using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;
using Xunit.Abstractions;

namespace DrawnUi.Net.Tests;

/// <summary>
/// The padding and margin of a list belong to its size with every measuring strategy: the end of the list can be
/// scrolled to, with the space below the last row.
/// </summary>
public class MeasureVisiblePaddingTests
{
    private readonly ITestOutputHelper _out;

    public MeasureVisiblePaddingTests(ITestOutputHelper output)
    {
        _out = output;
    }

    private class Row : SkiaDynamicDrawnCell
    {
        public Row()
        {
            HeightRequest = 30;
            WidthRequest = 80;
        }
    }

    [Theory]
    [InlineData(MeasuringStrategy.MeasureAll, LayoutType.Column)]
    [InlineData(MeasuringStrategy.MeasureFirst, LayoutType.Column)]
    [InlineData(MeasuringStrategy.MeasureVisible, LayoutType.Column)]
    [InlineData(MeasuringStrategy.MeasureVisible, LayoutType.Row)]
    public void PaddingAndMargin_AreInTheContentSize_AndTheEndIsReached(MeasuringStrategy strategy, LayoutType type)
    {
        const int count = 60;
        var column = type == LayoutType.Column;
        using var host = new HeadlessCanvasHost(300, 400, 1);
        SkiaScroll scroll;
        SkiaLayout list;
        host.Canvas.Content = new SkiaScroll
        {
            Orientation = column ? ScrollOrientation.Vertical : ScrollOrientation.Horizontal,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaLayout
            {
                Type = type,
                Spacing = 8,
                Padding = new Thickness(12),
                Margin = new Thickness(5),
                RecyclingTemplate = RecyclingTemplate.Enabled,
                MeasureItemsStrategy = strategy,
                ItemTemplate = new DataTemplate(() => new Row()),
                ItemsSource = new ObservableCollection<int>(Enumerable.Range(0, count)),
            }.Assign(out list),
        }.Assign(out scroll);

        void Frames(int frames)
        {
            for (var i = 0; i < frames; i++)
            {
                host.RenderFrame(16);
                Thread.Sleep(4);
            }
        }

        Frames(60);
        var rows = count * (column ? 30 : 80) + (count - 1) * 8;
        var size = column ? scroll.ContentSize.Units.Height : scroll.ContentSize.Units.Width;
        _out.WriteLine($"content {size}, rows {rows}");
        Assert.Equal(rows + 34, size, 1.5);

        scroll.ScrollToIndex(count - 1, false, RelativePositionType.End);
        Frames(30);
        var offset = column ? scroll.ViewportOffsetY : scroll.ViewportOffsetX;
        _out.WriteLine($"offset {offset}, last row {list.LastVisibleIndex}");
        Assert.Equal(count - 1, list.LastVisibleIndex);
        // the last row ends inside the viewport
        Assert.Equal(column ? 400 : 300, 17 + rows + offset, 1.5);
    }
}