using DrawnUi.Draw;
using DrawnUi.Testing;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>A shape with a stroke measures its children in the room inside the stroke, where they are drawn.</summary>
public class ShapeStrokeMeasureTests
{
    [Fact]
    public void Text_that_wraps_only_inside_the_stroke_gets_its_height()
    {
        using var host = new HeadlessCanvasHost(400, 400, 1, Colors.White);
        for (var width = 80; width < 200; width++)
        {
            var label = new SkiaLabel("A stroke takes room from the text")
            {
                FontSize = 16,
            };
            var shape = new SkiaShape
            {
                WidthRequest = width,
                StrokeWidth = 4,
                StrokeColor = Colors.Black,
                Children = new List<SkiaControl>
                {
                    new SkiaStack
                    {
                        Children = new List<SkiaControl>
                        {
                            label,
                        },
                    },
                },
            };
            host.Canvas.Content = shape;
            host.AdvanceFrames(3);

            Assert.Equal(width, shape.DrawingRect.Width);
            Assert.True(shape.DrawingRect.Height >= label.MeasuredSize.Pixels.Height + 4,
                $"width {width}: shape {shape.DrawingRect.Height}, text {label.MeasuredSize.Pixels.Height}");
        }
    }
}
