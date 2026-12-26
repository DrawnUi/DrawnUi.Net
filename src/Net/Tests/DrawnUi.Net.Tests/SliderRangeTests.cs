using System.Globalization;
using DrawnUi;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A SkiaSlider's thumb place and its value are each other's inverse, and a drag changes only the value of the
/// thumb it moves, at any width.
/// </summary>
public class SliderRangeTests
{
    private static SkiaSlider Range(double width, double step, bool invert, PrebuiltControlStyle style) => new()
    {
        ControlStyle = style,
        Min = 0,
        Max = 400,
        Step = step,
        EnableRange = true,
        Invert = invert,
        Start = 80,
        End = 240,
        WidthRequest = width,
        HeightRequest = 52,
        HorizontalOptions = LayoutOptions.Center,
        VerticalOptions = LayoutOptions.Center,
    };

    [Theory]
    [InlineData(PrebuiltControlStyle.Unset, 10, false)]
    [InlineData(PrebuiltControlStyle.Unset, 0, false)]
    [InlineData(PrebuiltControlStyle.Unset, 10, true)]
    [InlineData(PrebuiltControlStyle.Cupertino, 10, false)]
    [InlineData(PrebuiltControlStyle.Material, 10, false)]
    [InlineData(PrebuiltControlStyle.Windows, 10, false)]
    public void Drag_MovesOnlyTheThumbUnderTheFinger(PrebuiltControlStyle style, double step, bool invert)
    {
        for (var width = 180; width <= 340; width += 4)
        {
            foreach (var dragEnd in new[] { true, false })
            {
                var slider = Range(width, step, invert, style);
                using var host = new HeadlessCanvasHost(400, 220, scale: 1f, background: Colors.Black);
                host.Canvas.Content = slider;
                host.AdvanceFrames(4);

                var otherChanged = 0;
                if (dragEnd)
                    slider.StartChanged += (_, _) => otherChanged++;
                else
                    slider.EndChanged += (_, _) => otherChanged++;

                var x = slider.DrawingRect.Left + (float)((dragEnd ? slider.EndThumbX : slider.StartThumbX) + slider.SliderHeight / 2);
                var y = slider.DrawingRect.MidY;
                var away = dragEnd != invert ? 40 : -40;
                new GestureRobot(host).Pan(x, y, x + away, y, durationMs: 300, steps: 16);
                host.AdvanceFrames(4);

                var info = string.Create(CultureInfo.InvariantCulture, $"width {width}, dragEnd {dragEnd}: {slider.Start} - {slider.End}");
                Assert.True(otherChanged == 0, info);
                Assert.True(dragEnd ? slider.Start == 80 && slider.End > 240 : slider.End == 240 && slider.Start < 80, info);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Drag_FollowsTheFinger(bool range)
    {
        var slider = Range(236, 0, false, PrebuiltControlStyle.Unset);
        slider.EnableRange = range;
        using var host = new HeadlessCanvasHost(400, 220, scale: 1f, background: Colors.Black);
        host.Canvas.Content = slider;
        host.AdvanceFrames(4);

        var before = slider.EndThumbX;
        var x = slider.DrawingRect.Left + (float)(before + slider.SliderHeight / 2);
        var y = slider.DrawingRect.MidY;
        new GestureRobot(host).Pan(x, y, x + 40, y, durationMs: 300, steps: 16);
        host.AdvanceFrames(4);

        Assert.True(Math.Abs(slider.EndThumbX - before - 40) < 0.6,
            string.Create(CultureInfo.InvariantCulture, $"moved {slider.EndThumbX - before} of 40, height {slider.SliderHeight}"));
    }
}
