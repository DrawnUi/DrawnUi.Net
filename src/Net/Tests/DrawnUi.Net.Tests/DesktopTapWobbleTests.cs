using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// Desktop heads (WPF, OpenTK, MAUI Windows with a mouse): a press that wobbles a pixel or two and is let go slowly is a
/// tap on the row under it, also when the scroll panned for it; drags still start at the first pixel; a real drag
/// scrolls and is no tap.
/// </summary>
public class DesktopTapWobbleTests
{
    [Theory]
    [InlineData(1f, 30, true)]
    [InlineData(2f, 30, true)]
    [InlineData(30f, 16, false)]
    public void A_slow_wobble_is_a_tap_a_drag_scrolls(float dy, int stepMs, bool tap)
    {
        using var host = new HeadlessCanvasHost(400, 400);
        int taps = 0;
        SkiaScroll scroll = null;
        host.Canvas.Content = new SkiaScroll
        {
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                Children =
                {
                    new SkiaShape { WidthRequest = 200, HeightRequest = 200, BackgroundColor = Colors.Red }.OnTapped(me => taps++),
                    new SkiaShape { HeightRequest = 1200 },
                },
            },
        }.Assign(out scroll);
        host.AdvanceFrames(5);

        var steps = (int)Math.Max(1, dy);
        var path = new List<(double, double, double)> { (0, 100, 150) };
        for (var i = 1; i <= steps; i++)
            path.Add((stepMs * i, 100, 150 - dy * i / steps));
        new GestureRobot(host).DesktopDrag(path, releaseAfterMs: tap ? 60 : 0);
        var atUp = scroll.ViewportOffsetY;
        host.AdvanceFrames(20);

        Assert.Equal(tap ? 1 : 0, taps);
        if (tap)
            Assert.Equal(atUp, scroll.ViewportOffsetY, 0.5); // no fling after a tap
        else
            Assert.True(scroll.ViewportOffsetY < -20, $"the drag scrolls: {scroll.ViewportOffsetY}");
        if (tap)
            Assert.True(atUp <= 0 && atUp > -dy - 1, $"the drag started at once: {atUp}");
    }
}
