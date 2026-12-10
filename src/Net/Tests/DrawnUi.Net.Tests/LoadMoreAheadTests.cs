using System.Collections.ObjectModel;
using System.Drawing;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// LoadMore looks at where a fling will stop: a fling heading into the end zone asks for more as it starts, not when it
/// arrives. Same as DrawnUI for Rust (tests/fling_load_more.rs) and React (check:fling-load-more).
/// </summary>
public class LoadMoreAheadTests
{
    private sealed class Act(Action run) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => run();
    }

    // 30 rows x 50 in 400: the end is at -1100, the LoadMore zone (300) starts at -800
    static (HeadlessCanvasHost host, SkiaScroll scroll, List<float> calls) Scene()
    {
        var host = new HeadlessCanvasHost(400, 400, 1f, Colors.Black);
        var calls = new List<float>();
        SkiaScroll scroll = null;
        scroll = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            LoadMoreOffset = 300,
            Content = new SkiaStack
            {
                Spacing = 0,
                RecyclingTemplate = RecyclingTemplate.Enabled,
                MeasureItemsStrategy = MeasuringStrategy.MeasureFirst,
                ItemTemplate = new DataTemplate(() => new SkiaShape { HeightRequest = 50, HorizontalOptions = LayoutOptions.Fill }),
                ItemsSource = new ObservableCollection<int>(Enumerable.Range(0, 30)),
            },
        };
        scroll.LoadMoreCommand = new Act(() => calls.Add(scroll.ViewportOffsetY));
        host.Canvas.Content = scroll;
        host.AdvanceFrames(5);
        return (host, scroll, calls);
    }

    [Fact]
    public void FlingTowardTheEnd_LoadsMoreAsItStarts()
    {
        var (host, scroll, calls) = Scene();
        using var _ = host;

        new GestureRobot(host).Pan(new PointF(200, 350), new PointF(200, 150), durationMs: 50, steps: 5);
        for (var i = 0; i < 200; i++)
            host.RenderFrame(16);

        Assert.Single(calls);
        Assert.True(calls[0] > -600, $"LoadMore came at {calls[0]}, the zone starts at -800");
        Assert.True(scroll.ViewportOffsetY < -1000, $"the fling stopped at {scroll.ViewportOffsetY}");
    }

    [Fact]
    public void SlowDragShortOfTheZone_LoadsNothing()
    {
        var (host, scroll, calls) = Scene();
        using var _ = host;

        new GestureRobot(host).Pan(new PointF(200, 350), new PointF(200, 80), durationMs: 900, steps: 30, holdMs: 300);
        for (var i = 0; i < 120; i++)
            host.RenderFrame(16);

        Assert.True(scroll.ViewportOffsetY > -400, $"drag ended at {scroll.ViewportOffsetY}");
        Assert.Empty(calls);
    }
}
