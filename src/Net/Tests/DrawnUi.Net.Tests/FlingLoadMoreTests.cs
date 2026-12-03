using System.Collections.ObjectModel;
using System.Drawing;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A fast fling toward the end of a list is planned to stop at the content end. When LoadMore appends rows while
/// it runs, the fling carries on into the new rows instead of stopping at the old end.
/// </summary>
public class FlingLoadMoreTests
{
    private sealed class Act(Action run) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => run();
    }

    [Fact]
    public void FlingContinuesIntoRowsAddedDuringIt()
    {
        using var host = new HeadlessCanvasHost(400, 800, 1f, Colors.Black);
        var items = new ObservableCollection<int>(Enumerable.Range(0, 30)); // 30 x 80 = 2400, end at -1600
        var arriveAt = -1;
        var frame = 0;
        var scroll = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            LoadMoreOffset = 1200,
            Content = new SkiaStack
            {
                Spacing = 0,
                RecyclingTemplate = RecyclingTemplate.Enabled,
                MeasureItemsStrategy = MeasuringStrategy.MeasureFirst,
                ItemTemplate = new DataTemplate(() => new SkiaShape { HeightRequest = 80, HorizontalOptions = LayoutOptions.Fill }),
                ItemsSource = items,
            },
        };
        scroll.LoadMoreCommand = new Act(() =>
        {
            if (arriveAt < 0 && items.Count == 30)
                arriveAt = frame + 3; // the page arrives a few frames later, while the fling runs
        });
        host.Canvas.Content = scroll;
        host.AdvanceFrames(5);

        new GestureRobot(host).Pan(new PointF(200, 700), new PointF(200, 100), durationMs: 60, steps: 6);
        for (frame = 0; frame < 300; frame++)
        {
            if (frame == arriveAt)
                for (var i = 0; i < 50; i++)
                    items.Add(items.Count);
            host.RenderFrame(16);
        }

        Assert.Equal(80, items.Count);
        Assert.True(scroll.ViewportOffsetY < -2000, $"fling stopped at {scroll.ViewportOffsetY}, the old end is -1600");
    }
}
