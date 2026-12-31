using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>A list pulled past its edge comes back also when it is measured again on the way (a text beside it changes).</summary>
public class ScrollBounceRemeasureTests
{
    static (HeadlessCanvasHost Host, SkiaScroll Scroll, SkiaStack Rows) Scene()
    {
        SkiaScroll scroll = null;
        SkiaStack rows = null;
        SkiaLabel status = null;
        var host = new HeadlessCanvasHost(390, 700, 1f, Colors.Black);
        host.Canvas.Content = new SkiaGrid
        {
            RowSpacing = 0,
            VerticalOptions = LayoutOptions.Fill,
            Children = new List<SkiaControl>
            {
                new SkiaLabel("status")
                {
                    FontSize = 12,
                    MaxLines = 1,
                    HorizontalOptions = LayoutOptions.Fill,
                }.Assign(out status),
                new SkiaScroll
                {
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill,
                    Content = new SkiaStack
                    {
                        Spacing = 6,
                        Children = Enumerable.Range(0, 40).Select(_ => Row()).ToList(),
                    }.Assign(out rows),
                }.Assign(out scroll).WithRow(1),
            },
        }.WithRowDefinitions("Auto,*");
        scroll.Scrolled += (_, _) => status.Text = $"offset {scroll.ViewportOffsetY:0.0}";
        host.AdvanceFrames(30);
        return (host, scroll, rows);
    }

    static SkiaControl Row() => new SkiaLayer
    {
        HeightRequest = 44,
        BackgroundColor = Colors.Blue,
    };

    [Fact]
    public void Pulled_past_the_top_it_comes_back()
    {
        var (host, scroll, _) = Scene();
        using var _h = host;
        new GestureRobot(host).Pan(new PointF(200, 200), new PointF(200, 420), 300, 18);
        Assert.True(scroll.ViewportOffsetY > 20, $"pulled to {scroll.ViewportOffsetY}");
        host.AdvanceFrames(200);
        Assert.InRange(scroll.ViewportOffsetY, -0.5, 0.5);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(10)]
    public void Pulled_past_the_bottom_it_ends_inside_the_content(int rowsChange)
    {
        var (host, scroll, rows) = Scene();
        using var _h = host;
        scroll.ScrollToBottom(0);
        host.AdvanceFrames(10);
        var end = scroll.ViewportOffsetY;
        new GestureRobot(host).Pan(new PointF(200, 420), new PointF(200, 200), 300, 18);
        Assert.True(scroll.ViewportOffsetY < end - 20, $"pulled to {scroll.ViewportOffsetY}, end {end}");
        host.AdvanceFrames(3);
        for (var i = 0; i < rowsChange; i++)
            rows.AddSubView(Row());
        for (var i = 0; i > rowsChange; i--)
            rows.RemoveSubView(rows.Views[^1]);
        host.AdvanceFrames(200);

        var newEnd = end - rowsChange * 50;
        if (rowsChange <= 0)
            Assert.InRange(scroll.ViewportOffsetY, newEnd - 1, newEnd + 1);
        else
            Assert.InRange(scroll.ViewportOffsetY, newEnd, end + 1);
    }
}
