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
    static (HeadlessCanvasHost host, SkiaScroll scroll, List<float> calls) Scene(int rows = 30)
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
                ItemsSource = new ObservableCollection<int>(Enumerable.Range(0, rows)),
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

    // 100 rows x 50 in 400: the end is at -4600, the zone starts at -4300. This fling stops well before the zone.
    static float FlingAndSettle(HeadlessCanvasHost host, SkiaScroll scroll)
    {
        new GestureRobot(host).Pan(new PointF(200, 380), new PointF(200, 40), durationMs: 50, steps: 5);
        for (var i = 0; i < 200; i++)
            host.RenderFrame(16);
        return scroll.ViewportOffsetY;
    }

    [Fact]
    public void FlingWithoutAPageTime_AsksOnlyWhenItsStopIsInTheZone()
    {
        var (host, scroll, calls) = Scene(100);
        using var _ = host;
        var stop = FlingAndSettle(host, scroll);
        Assert.True(stop > -4300 && stop < -1000, $"the fling stopped at {stop}");
        Assert.Empty(calls);
    }

    [Fact]
    public void FlingWithASetPageTime_AsksEarlyEnough()
    {
        var (host, scroll, calls) = Scene(100);
        using var _ = host;
        scroll.LoadMoreLatencyMs = 800;
        var stop = FlingAndSettle(host, scroll);
        Assert.True(stop > -4300, $"the fling stopped at {stop}");
        Assert.Single(calls);
    }

    [Fact]
    public void FlingAfterASlowPage_AsksEarlyEnough_AfterAFastPage_DoesNot()
    {
        foreach (var (pageMs, expected) in new[] { (800, 1), (0, 0) })
        {
            var (host, scroll, calls) = Scene(100);
            using var _ = host;
            var items = (ObservableCollection<int>)((SkiaLayout)scroll.Content).ItemsSource;

            // a first page asked at the end, arriving after pageMs
            scroll.ScrollToBottom(0);
            host.AdvanceFrames(5);
            Assert.Single(calls);
            if (pageMs > 0)
                Thread.Sleep(pageMs);
            for (var i = 0; i < 20; i++)
                items.Add(items.Count);
            host.AdvanceFrames(5);
            scroll.ScrollToTop(0);
            host.AdvanceFrames(10);
            calls.Clear();

            // 120 rows now: end -5600, zone from -5300; the fling starts at the top and stops well before the zone
            var stop = FlingAndSettle(host, scroll);
            Assert.True(stop > -5300, $"the fling stopped at {stop}");
            Assert.Equal(expected, calls.Count);
        }
    }
}
