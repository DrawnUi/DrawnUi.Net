using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// Desktop heads (WPF, OpenTK): a click whose mouse moves a pixel or two between press and release is a click on the
/// row under it inside a scroll, as on Windows (drag threshold 4 px) and on the touch heads; a real drag scrolls.
/// </summary>
public class DesktopClickMoveTests
{
    [Theory]
    [InlineData(1f, true)]
    [InlineData(2f, true)]
    [InlineData(3f, true)]
    [InlineData(30f, false)]
    public void A_click_that_moves_a_little_taps_a_drag_scrolls(float dy, bool tap)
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
            path.Add((16 * i, 100, 150 - dy * i / steps));
        new GestureRobot(host).DesktopDrag(path, releaseAfterMs: 30);
        host.AdvanceFrames(20);

        Assert.Equal(tap ? 1 : 0, taps);
        if (!tap)
            Assert.True(scroll.ViewportOffsetY < -20, $"the drag scrolls: {scroll.ViewportOffsetY}");
    }
}
