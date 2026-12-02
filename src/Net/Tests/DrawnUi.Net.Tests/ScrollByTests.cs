using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// SkiaScroll.ScrollBy: moves by a delta from where the content is, kept inside it; calls frame after frame count as
/// scrolling (IsScrolling, the content is not cached as a picture meanwhile), a frame without a call ends it.
/// </summary>
public class ScrollByTests
{
    static SkiaScroll Make(HeadlessCanvasHost host)
    {
        var scroll = new SkiaScroll
        {
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                Spacing = 0,
                Children = Enumerable.Range(0, 40).Select(i => (SkiaControl)new SkiaShape
                {
                    HeightRequest = 50,
                    HorizontalOptions = LayoutOptions.Fill,
                    BackgroundColor = i % 2 == 0 ? Colors.Gray : Colors.DarkGray,
                }).ToList(),
            },
        };
        host.Canvas.Content = scroll;
        host.AdvanceFrames(3);
        return scroll;
    }

    [Fact]
    public void CallsEveryFrame_ScrollThenRest()
    {
        using var host = new HeadlessCanvasHost(400, 400);
        var scroll = Make(host);
        Assert.False(scroll.IsScrolling);
        var ended = 0;
        scroll.ScrollingEnded += (s, e) => ended++;

        for (var i = 0; i < 30; i++)
        {
            scroll.ScrollBy(0, 10);
            host.RenderFrame();
            Assert.True(scroll.IsScrolling);
            Assert.NotEqual(SkiaCacheType.Operations, scroll.UseCache); // AutoCache: no picture while moving
        }

        Assert.Equal(-300, scroll.ViewportOffsetY, 1);

        for (var i = 0; i < 5 && scroll.IsScrolling; i++)
            host.RenderFrame();
        Assert.False(scroll.IsScrolling);
        Assert.Equal(1, ended);
    }

    [Fact]
    public void StopsAtTheEnds()
    {
        using var host = new HeadlessCanvasHost(400, 400);
        var scroll = Make(host);

        scroll.ScrollBy(0, -100); // already at the top
        host.RenderFrame();
        Assert.Equal(0, scroll.ViewportOffsetY, 1);

        scroll.ScrollBy(0, 100000); // 40 x 50 content in a 400 viewport
        host.RenderFrame();
        Assert.Equal(-1600, scroll.ViewportOffsetY, 1);
    }
}
