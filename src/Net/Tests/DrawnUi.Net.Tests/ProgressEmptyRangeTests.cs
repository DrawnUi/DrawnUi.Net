using DrawnUi;
using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>SkiaProgress whose size is not known yet (Max equal to Min) is empty, as in React and Rust.</summary>
public class ProgressEmptyRangeTests
{
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(5, 0, 0)]
    [InlineData(50, 100, 100)]
    public void No_range_draws_an_empty_bar_until_Max_is_known(double value, double max, double expected)
    {
        var bar = new SkiaProgress { Min = 0, Max = max, Value = value, HorizontalOptions = LayoutOptions.Fill };
        using var host = new HeadlessCanvasHost(200, 40, scale: 1f, background: Colors.Black);
        host.Canvas.Content = bar;
        host.AdvanceFrames(4);

        Assert.Equal(expected, bar.FindView<ProgressTrail>("ProgressTrail").XPosEnd);

        bar.Max = 100;
        host.AdvanceFrames(4);
        Assert.Equal(bar.Value * 2, bar.FindView<ProgressTrail>("ProgressTrail").XPosEnd);
    }
}