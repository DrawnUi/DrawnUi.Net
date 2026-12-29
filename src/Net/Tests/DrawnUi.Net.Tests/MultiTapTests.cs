using AppoMobi.Gestures;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>OnTapped(numberOfTaps, ...) runs on the last of several quick taps that land close together.</summary>
public class MultiTapTests
{
    private static (HeadlessCanvasHost Host, GestureRobot Robot, SkiaLayer Box) Create()
    {
        var host = new HeadlessCanvasHost(300, 300, 1.5f);
        var box = new SkiaLayer
        {
            WidthRequest = 200,
            HeightRequest = 200,
        };
        host.Canvas.Content = box;
        host.AdvanceFrames(3, 16);
        return (host, new GestureRobot(host), box);
    }

    [Theory]
    [InlineData(2, 1, 0)]
    [InlineData(2, 2, 1)]
    [InlineData(2, 3, 1)]
    [InlineData(2, 4, 2)]
    [InlineData(5, 4, 0)]
    [InlineData(5, 5, 1)]
    public void QuickTaps_RunOncePerFullSeries(int numberOfTaps, int taps, int expected)
    {
        var (host, robot, box) = Create();
        using var _ = host;
        int multi = 0, single = 0;
        box.OnTapped(numberOfTaps, me => multi++).OnTapped(me => single++);

        for (var i = 0; i < taps; i++)
            robot.Tap(100, 100);

        Assert.Equal(expected, multi);
        Assert.Equal(taps, single);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(1000, 1)]
    public void SlowTaps_CountOnlyWithALongerGap(int maxGapMs, int expected)
    {
        var (host, robot, box) = Create();
        using var _ = host;
        var multi = 0;
        box.OnTapped(2, me => multi++, maxGapMs);

        robot.Tap(100, 100, 500); // the next tap comes half a second later
        robot.Tap(100, 100, 500);

        Assert.Equal(expected, multi);
    }

    [Theory]
    [InlineData(130, 1)]
    [InlineData(150, 0)]
    public void TapsFarApart_DoNotCount(double secondX, int expected)
    {
        var (host, robot, box) = Create();
        using var _ = host;
        var multi = 0;
        box.OnTapped(2, me => multi++);

        robot.Tap(100, 100);
        robot.Tap(secondX, 100);

        Assert.Equal(expected, multi);
    }

    [Fact]
    public void AnotherItemInTheCell_StartsANewSeries()
    {
        var (host, robot, box) = Create();
        using var _ = host;
        object[] items = [new(), new()];
        var multi = 0;
        box.OnTapped(2, me => multi++);

        box.BindingContext = items[0];
        robot.Tap(100, 100);
        box.BindingContext = items[1];
        robot.Tap(100, 100);
        Assert.Equal(0, multi);

        robot.Tap(100, 100);
        Assert.Equal(1, multi);
    }

    [Fact]
    public void ZeroTaps_AreRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SkiaLayer().OnTapped(0, me => { }));
    }

    [Fact]
    public void QuickEnterPresses_CountAsTaps()
    {
        var (host, _, box) = Create();
        using var _1 = host;
        var multi = 0;
        box.OnTapped(2, me => multi++);
        host.AdvanceFrames(2, 16);

        Assert.True(SkiaAccessibilityManager.Activate(box));
        Assert.Equal(0, multi);
        Assert.True(SkiaAccessibilityManager.Activate(box));
        Assert.Equal(1, multi);
    }
}
