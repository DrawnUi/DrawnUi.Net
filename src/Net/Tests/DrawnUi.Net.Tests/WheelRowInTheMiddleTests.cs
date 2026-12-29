using System.Reflection;
using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>The chosen row of a wheel rests in the middle, whatever the wheel's height, row count and row template.</summary>
public class WheelRowInTheMiddleTests
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    static float RowOffset(SkiaWheelScroll wheel, int index) =>
        -(float)typeof(SkiaWheelScroll).GetMethod("GetScrollOffsetForIndex", Any)!.Invoke(wheel, [index])! / (float)wheel.RenderingScale;

    static (HeadlessCanvasHost Host, SkiaWheelPicker Picker, SkiaWheelScroll Wheel) Show(double height, int visible, int selected, bool lowRows, float scale = 1.25f)
    {
        var host = new HeadlessCanvasHost((int)(250 * scale), (int)(400 * scale), scale);
        var picker = new SkiaWheelPicker
        {
            HeightRequest = height,
            VisibleItems = visible,
            ItemsSource = new List<string> { "Lisbon", "Porto", "Vigo" },
            SelectedIndex = selected,
        };
        if (lowRows)
            picker.ItemTemplate = new DataTemplate(() => new SkiaLayer { HeightRequest = 20 });
        host.Canvas.Content = new SkiaLayer { VerticalOptions = LayoutOptions.Fill, Children = { picker } };
        Frames(host);
        picker.HeightRequest = height + 1; // measured again after it was shown, as a window does
        Frames(host, 3);
        picker.HeightRequest = height;
        Frames(host);
        var wheel = (SkiaWheelScroll)typeof(SkiaWheelPicker).GetProperty("Scroller", Any)!.GetValue(picker)!;
        return (host, picker, wheel);
    }

    static void Frames(HeadlessCanvasHost host, int count = 40)
    {
        for (var i = 0; i < count; i++)
            host.RenderFrame(16);
    }

    [Theory]
    [InlineData(160, 3, 1, false)]
    [InlineData(180, 3, 0, false)]
    [InlineData(180, 3, 1, false)]
    [InlineData(180, 3, 2, false)]
    [InlineData(200, 3, 1, false)]
    [InlineData(300, 3, 2, false)]
    [InlineData(180, 5, 2, false)]
    [InlineData(180, 5, 2, true)]
    public void TheChosenRow_RestsInTheMiddle(double height, int visible, int selected, bool lowRows)
    {
        var (host, picker, wheel) = Show(height, visible, selected, lowRows);
        using var _ = host;
        Assert.Equal(RowOffset(wheel, selected), wheel.ViewportOffsetY, 1.0);

        // from code, animated, to the other end
        var other = selected == 0 ? 2 : 0;
        wheel.ScrollToIndex(other);
        Frames(host, 80);
        Assert.Equal(RowOffset(wheel, other), wheel.ViewportOffsetY, 1.0);
        Assert.Equal(other, picker.SelectedIndex);
    }

    [Theory]
    [InlineData(180, 3)]
    [InlineData(180, 5)]
    [InlineData(180, 5, true)]
    public void ADrag_ReachesTheLastRowAndStaysOnIt(double height, int visible, bool lowRows = false)
    {
        var (host, picker, wheel) = Show(height, visible, 0, lowRows, 1);
        using var _ = host;
        var robot = new GestureRobot(host);
        for (var i = 0; i < 4; i++)
        {
            robot.Pan(125, 150, 125, 20, 200, 10);
            Frames(host, 120);
        }

        Assert.Equal(2, picker.SelectedIndex);
        Assert.Equal(RowOffset(wheel, 2), wheel.ViewportOffsetY, 1.0);
    }

    [Theory]
    [InlineData(180, 3)]
    [InlineData(180, 5)]
    public void ADragPastTheFirstRow_ComesBackToIt(double height, int visible)
    {
        var (host, picker, wheel) = Show(height, visible, 0, false, 1);
        using var _ = host;
        new GestureRobot(host).Pan(125, 30, 125, 170, 200, 10);
        Frames(host, 160);
        Assert.Equal(0, picker.SelectedIndex);
        Assert.Equal(RowOffset(wheel, 0), wheel.ViewportOffsetY, 1.0);
    }

    [Fact]
    public void FewerItems_TheLastOneIsShown()
    {
        var (host, picker, wheel) = Show(180, 3, 2, false);
        using var _ = host;
        picker.ItemsSource = new List<string> { "Lisbon", "Porto" };
        picker.SelectedIndex = 1;
        Frames(host, 80);
        Assert.Equal(RowOffset(wheel, 1), wheel.ViewportOffsetY, 1.0);
    }
}