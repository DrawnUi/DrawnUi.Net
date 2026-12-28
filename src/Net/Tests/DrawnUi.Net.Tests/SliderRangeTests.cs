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
    [InlineData(200, 200, 40, false)] // same place: the drag's way picks the thumb
    [InlineData(200, 200, -40, false)]
    [InlineData(400, 400, -40, false)]
    [InlineData(0, 0, 40, false)]
    [InlineData(200, 200, 40, true)]
    [InlineData(200, 200, -40, true)]
    public void Thumbs_at_the_same_place_part_both_ways(double start, double end, int drag, bool invert)
    {
        var slider = Range(300, 10, invert, PrebuiltControlStyle.Unset);
        slider.End = end;
        slider.Start = start;
        using var host = new HeadlessCanvasHost(400, 220, scale: 1f, background: Colors.Black);
        host.Canvas.Content = slider;
        host.AdvanceFrames(4);

        var x = slider.DrawingRect.Left + (float)(slider.StartThumbX + slider.SliderHeight / 2);
        new GestureRobot(host).Pan(x, slider.DrawingRect.MidY, x + drag, slider.DrawingRect.MidY, durationMs: 300, steps: 16);
        host.AdvanceFrames(4);

        if (drag > 0 != invert)
            Assert.True(slider.Start == start && slider.End > end, $"{slider.Start} - {slider.End}");
        else
            Assert.True(slider.End == end && slider.Start < start, $"{slider.Start} - {slider.End}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Overlapping_thumbs_the_nearer_one_is_dragged(bool dragEnd)
    {
        var slider = Range(300, 0, false, PrebuiltControlStyle.Unset);
        slider.End = 216;
        slider.Start = 200;
        using var host = new HeadlessCanvasHost(400, 220, scale: 1f, background: Colors.Black);
        host.Canvas.Content = slider;
        host.AdvanceFrames(4);
        Assert.True(slider.EndThumbX - slider.StartThumbX < slider.SliderHeight);

        // pressed on its outer half, dragged away from the other one
        var x = slider.DrawingRect.Left + (float)((dragEnd ? slider.EndThumbX : slider.StartThumbX) + slider.SliderHeight / 2) + (dragEnd ? 6 : -6);
        new GestureRobot(host).Pan(x, slider.DrawingRect.MidY, x + (dragEnd ? 40 : -40), slider.DrawingRect.MidY, durationMs: 300, steps: 16);
        host.AdvanceFrames(4);

        Assert.True(dragEnd ? slider.Start == 200 && slider.End > 216 : slider.End == 216 && slider.Start < 200, $"{slider.Start} - {slider.End}");
    }

    [Fact]
    public void Keys_and_screen_readers_keep_RangeMin()
    {
        var slider = Range(300, 10, false, PrebuiltControlStyle.Unset);
        slider.RangeMin = 50;
        using var host = new HeadlessCanvasHost(400, 220, scale: 1f, background: Colors.Black);
        host.Canvas.Content = slider;
        host.AdvanceFrames(4);

        for (var i = 0; i < 30; i++)
            slider.OnAccessibilityKey(InputKey.ArrowLeft);
        Assert.Equal((80, 130), (slider.Start, slider.End));

        slider.OnAccessibilitySetValue(0);
        Assert.Equal((80, 130), (slider.Start, slider.End));

        slider.Start = 380; // less than RangeMin is left up to Max
        slider.OnAccessibilityKey(InputKey.Home);
        Assert.Equal(400, slider.End);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cupertino_range_thumbs_are_the_same_size(bool changedLater)
    {
        var slider = Range(300, 10, false, PrebuiltControlStyle.Cupertino);
        using var host = new HeadlessCanvasHost(400, 220, scale: 1f, background: Colors.Black);
        host.Canvas.Content = slider;
        host.AdvanceFrames(4);
        if (changedLater)
        {
            slider.ThumbColor = Colors.Yellow;
            host.AdvanceFrames(4);
        }

        double Circle(string thumb) => slider.FindView<SliderThumb>(thumb).Views[0].DrawingRect.Width;

        for (var i = 0; i < 100 && Circle("EndThumb") == 0; i++) // ImageDoubleBuffered: a worker thread draws it
        {
            Thread.Sleep(10);
            host.AdvanceFrames(1);
        }

        Assert.Equal((slider.CupertinoThumbDiameter, slider.CupertinoThumbDiameter), (Circle("StartThumb"), Circle("EndThumb")));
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
