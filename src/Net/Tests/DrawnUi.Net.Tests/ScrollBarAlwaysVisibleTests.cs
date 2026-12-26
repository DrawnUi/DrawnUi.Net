using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A scroll bar with AutoHide = false shows from the first frames, before anything scrolled, and its first drag works.
/// </summary>
public class ScrollBarAlwaysVisibleTests
{
    static (HeadlessCanvasHost Host, SkiaScroll Scroll, SkiaScrollBar Bar) Create(bool templated, bool autoHide = false)
    {
        var host = new HeadlessCanvasHost(284, 212, 1f, Colors.Black);
        var bar = new SkiaScrollBar
        {
            Thickness = 8,
            GrabPadding = 12,
            AutoHide = autoHide,
            IsDraggable = true,
            ThumbColor = Colors.Red,
        };
        var scroll = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            ScrollBar = bar,
            Content = templated
                ? new SkiaStack
                {
                    Spacing = 0,
                    RecyclingTemplate = RecyclingTemplate.Enabled,
                    MeasureItemsStrategy = MeasuringStrategy.MeasureFirst,
                    ItemTemplate = new DataTemplate(() => new SkiaShape { HeightRequest = 78, HorizontalOptions = LayoutOptions.Fill }),
                    ItemsSource = Enumerable.Range(1, 6).ToArray(),
                }
                : new SkiaStack
                {
                    Spacing = 0,
                    Children = Enumerable.Range(1, 6).Select(_ => (SkiaControl)new SkiaShape
                    {
                        HeightRequest = 78,
                        HorizontalOptions = LayoutOptions.Fill,
                    }).ToList(),
                },
        };
        host.Canvas.Content = scroll;
        Frames(host);
        return (host, scroll, bar);
    }

    /// <summary>Frames as an app draws them: only while one is asked for.</summary>
    static void Frames(HeadlessCanvasHost host)
    {
        host.RenderFrame(16);
        for (var i = 0; i < 200 && host.NeedsFrame; i++)
            host.RenderFrame(16);
    }

    static bool ThumbShows(HeadlessCanvasHost host)
    {
        using var image = host.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        return bitmap.GetPixel(278, 20).Red > 200;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_bar_shows_before_any_scroll_and_its_first_drag_works(bool templated)
    {
        var (host, scroll, bar) = Create(templated);
        using var _ = host;
        Assert.True(ThumbShows(host), $"opacity {bar.Opacity}");

        var robot = new GestureRobot(host);
        robot.PointerDown(278, 20);
        for (var y = 30f; y <= 120; y += 10)
            robot.PointerMoveTo(278, y);
        robot.PointerUp();
        Frames(host);
        Assert.True(scroll.ViewportOffsetY < -150, $"offset {scroll.ViewportOffsetY}");
    }

    [Fact]
    public void AutoHide_turned_off_later_brings_the_bar_back()
    {
        var (host, _, bar) = Create(false, autoHide: true);
        using var __ = host;
        bar.Opacity = 0;
        bar.AutoHide = false;
        Frames(host);
        Assert.True(ThumbShows(host));
    }

    [Fact]
    public void The_scroll_colors_a_bar_only_with_what_was_set_on_it()
    {
        var own = new SkiaScrollBar { ThumbColor = Colors.Red, TrackColor = Colors.Blue };
        var scroll = new SkiaScroll { ScrollBar = own };
        Assert.Equal(Colors.Red, own.ThumbColor);
        Assert.Equal(Colors.Blue, own.TrackColor);
        scroll.ScrollBarThumbColor = Colors.Lime;
        Assert.Equal(Colors.Lime, own.ThumbColor);
        Assert.Equal(Colors.Blue, own.TrackColor);
    }

    [Fact]
    public void An_auto_hiding_bar_waits_for_the_first_scroll()
    {
        var (host, _, _) = Create(false, autoHide: true);
        using var __ = host;
        Assert.False(ThumbShows(host));
    }
}
