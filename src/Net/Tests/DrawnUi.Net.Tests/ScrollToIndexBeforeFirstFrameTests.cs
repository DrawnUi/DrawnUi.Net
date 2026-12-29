using System.Collections.ObjectModel;
using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// ScrollToIndex called before the first frame lands on the viewport the list ends up with, also when a grid measures
/// the scroll at the full height first and gives a part of it to the row below.
/// </summary>
public class ScrollToIndexBeforeFirstFrameTests
{
    private class Row : SkiaDynamicDrawnCell
    {
        public Row()
        {
            HeightRequest = 30;
            HorizontalOptions = LayoutOptions.Fill;
        }
    }

    [Theory]
    [InlineData(MeasuringStrategy.MeasureAll)]
    [InlineData(MeasuringStrategy.MeasureFirst)]
    [InlineData(MeasuringStrategy.MeasureVisible)]
    public void TheLastRow_EndsAtTheViewportsEnd(MeasuringStrategy strategy)
    {
        const int count = 60;
        using var host = new HeadlessCanvasHost(300, 400, 1);
        SkiaScroll scroll;
        SkiaLayout list;
        SkiaControl below;
        host.Canvas.Content = new SkiaGrid
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            RowSpacing = 0,
            Children =
            {
                new SkiaScroll
                {
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill,
                    Content = new SkiaStack
                    {
                        Spacing = 0,
                        RecyclingTemplate = RecyclingTemplate.Enabled,
                        MeasureItemsStrategy = strategy,
                        ItemTemplate = new DataTemplate(() => new Row()),
                        ItemsSource = new ObservableCollection<int>(Enumerable.Range(0, count)),
                    }.Assign(out list),
                }.Assign(out scroll),
                new SkiaControl
                {
                    HeightRequest = 40,
                    HorizontalOptions = LayoutOptions.Fill,
                }.Assign(out below).WithRow(1),
            },
        }.WithColumnDefinitions("*").WithRowDefinitions("*,Auto");

        scroll.ScrollToIndex(count - 1, false, RelativePositionType.End);
        for (var i = 0; i < 40; i++)
        {
            if (i == 1)
                below.MinimumWidthRequest = 10; // the page is measured again right after its first frame

            host.RenderFrame(16);
            Thread.Sleep(4);
        }

        Assert.Equal(360, scroll.Viewport.Units.Height, 0.5);
        Assert.Equal(-(count * 30 - 360), scroll.ViewportOffsetY, 1.0);
        Assert.Equal(count - 1, list.LastVisibleIndex);
    }
}