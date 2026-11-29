using System.Diagnostics;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;
using Xunit.Abstractions;

namespace DrawnUi.Net.Tests;

/// <summary>
/// Every SkiaSvg showing the same SVG text shares one parse (as DrawnUI for Rust shares its parsed Dom); each draws it
/// with its own tint and size; the last one to let go disposes it.
/// </summary>
public class SvgSharedParseTests
{
    private readonly ITestOutputHelper _output;

    public SvgSharedParseTests(ITestOutputHelper output) => _output = output;

    // unique per test run so no other test shares the parse
    static string Icon(string color) =>
        $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24'><!-- {Guid.NewGuid()} --><path fill='{color}' d='M2 2h20v20H2z'/></svg>";

    [Fact]
    public void Controls_showing_the_same_svg_share_one_parse_and_the_last_one_disposes_it()
    {
        var text = Icon("#ff0000");
        using var host = new HeadlessCanvasHost(300, 120, scale: 1f, background: Colors.Black);
        SkiaSvg a = null, b = null;
        host.Canvas.Content = new SkiaRow
        {
            Children =
            {
                new SkiaSvg { SvgString = text, WidthRequest = 100, HeightRequest = 100 }.Assign(out a),
                new SkiaSvg { SvgString = text, WidthRequest = 60, HeightRequest = 60, TintColor = Colors.Blue }.Assign(out b),
            },
        };
        host.AdvanceFrames(3);

        Assert.NotNull(a.Svg);
        Assert.Same(a.Svg, b.Svg); // one parse

        // each keeps its own tint and size
        using (var image = host.Snapshot())
        using (var pixmap = image.PeekPixels())
        {
            var red = pixmap.GetPixelColor(50, 50);
            var blue = pixmap.GetPixelColor(130, 30);
            Assert.True(red.Red > 200 && red.Blue < 50, $"a {red}");
            Assert.True(blue.Blue > 200 && blue.Red < 50, $"b {blue}");
        }

        var shared = a.Svg;
        a.Dispose();
        host.AdvanceFrames(2);
        Assert.NotNull(shared.Picture); // b still shows it
        Assert.Same(shared, b.Svg);

        b.Dispose();
        for (int i = 0; i < 30 && b.Svg != null; i++) // a disposed control lets go after a few frames
            host.AdvanceFrames(1);
        Assert.Null(b.Svg);
        var c = new SkiaSvg { SvgString = text, WidthRequest = 50, HeightRequest = 50 };
        host.Canvas.Content = c;
        host.AdvanceFrames(3);
        Assert.NotNull(c.Svg);
        Assert.NotSame(shared, c.Svg); // the last one let go: parsed again
    }

    [Fact]
    public void Many_icons_of_one_svg_parse_it_once()
    {
        var text = Icon("#00ff00");
        var sw = Stopwatch.StartNew();
        var icons = Enumerable.Range(0, 200).Select(_ => new SkiaSvg { SvgString = text, WidthRequest = 24, HeightRequest = 24 }).ToList();
        var ms = sw.Elapsed.TotalMilliseconds;
        _output.WriteLine($"200 icons of one svg: {ms:0.0} ms");
        Assert.All(icons, icon => Assert.Same(icons[0].Svg, icon.Svg));
        foreach (var icon in icons)
            icon.Dispose();
    }
}
