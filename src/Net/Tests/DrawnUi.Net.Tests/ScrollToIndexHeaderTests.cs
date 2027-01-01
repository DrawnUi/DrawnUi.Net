using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;
using Xunit.Abstractions;

namespace DrawnUi.Net.Tests;

/// <summary>
/// ScrollToIndex in a scroll with a Header and a Footer: Center puts the row in the middle of the viewport, End puts it
/// at the viewport's end.
/// </summary>
public class ScrollToIndexHeaderTests(ITestOutputHelper output)
{
    const double Viewport = 393, HeaderSize = 136, FooterSize = 28, Cell = 62, Gap = 8;

    (double start, double size) Place(bool vertical, string header, int index, RelativePositionType option)
    {
        var cells = Enumerable.Range(0, 30).Select(i => (SkiaControl)new SkiaShape
        {
            WidthRequest = Cell,
            HeightRequest = Cell,
            BackgroundColor = Colors.White,
        }).ToList();

        var scroll = new SkiaScroll
        {
            Orientation = vertical ? ScrollOrientation.Vertical : ScrollOrientation.Horizontal,
            WidthRequest = vertical ? 92 : Viewport,
            HeightRequest = vertical ? Viewport : 92,
            HeaderSticky = header == "sticky",
            HeaderBehind = header == "behind",
            Content = vertical
                ? new SkiaStack { Spacing = Gap, Children = cells }
                : new SkiaRow { Spacing = Gap, Children = cells },
        };
        if (header != "none")
        {
            scroll.Header = new SkiaLayout
            {
                WidthRequest = vertical ? 92 : HeaderSize,
                HeightRequest = vertical ? HeaderSize : 92,
                BackgroundColor = Colors.Red,
            };
            scroll.Footer = new SkiaLayout
            {
                WidthRequest = vertical ? 92 : FooterSize,
                HeightRequest = vertical ? FooterSize : 92,
                BackgroundColor = Colors.Blue,
            };
        }

        using var host = new HeadlessCanvasHost(393, 600, 1f, Colors.Black);
        host.Canvas.Content = new SkiaLayer
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Children = { scroll }
        };
        host.AdvanceFrames(20);
        scroll.ScrollToIndex(index, false, option);
        host.AdvanceFrames(40, 33);

        var at = cells[index].GetPositionOnCanvasInPoints();
        var start = vertical ? at.Y : at.X;
        output.WriteLine($"{(vertical ? "vertical" : "horizontal")} header {header} cell {index} {option}: at {start:0.0}, middle {start + Cell / 2 - Viewport / 2:+0.0;-0.0;0} from the center");
        return (start, Cell);
    }

    [Theory]
    [InlineData(false, "none")]
    [InlineData(false, "normal")]
    [InlineData(false, "sticky")]
    [InlineData(false, "behind")]
    [InlineData(true, "none")]
    [InlineData(true, "normal")]
    [InlineData(true, "sticky")]
    [InlineData(true, "behind")]
    public void Center_and_End_count_the_header(bool vertical, string header)
    {
        var center = Place(vertical, header, 12, RelativePositionType.Center);
        var end = Place(vertical, header, 12, RelativePositionType.End);
        Place(vertical, header, 12, RelativePositionType.Start);

        Assert.InRange(center.start + center.size / 2, Viewport / 2 - 1, Viewport / 2 + 1);
        Assert.InRange(end.start + end.size, Viewport - 1, Viewport + 1);
    }
}
