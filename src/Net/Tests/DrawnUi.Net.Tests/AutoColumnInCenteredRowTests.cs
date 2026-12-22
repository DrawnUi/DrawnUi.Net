using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Views;
using DrawnUi.Testing;
using Xunit;
using Xunit.Abstractions;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A Fill column inside a centered row takes the rest of the row's available width, and its centered children are laid
/// out and centered inside that column (reference for the DrawnUI for Rust fix c20937b, which placed them at x = infinity).
/// </summary>
public class AutoColumnInCenteredRowTests
{
    private readonly ITestOutputHelper _out;
    public AutoColumnInCenteredRowTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void CenteredChildren_OfAFillColumnInACenteredRow_AreDrawnInsideTheColumn()
    {
        using var host = new HeadlessCanvasHost(800, 400);
        SkiaControl box = null, label = null, column = null;
        host.Canvas.Content = new SkiaRow
        {
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                new SkiaShape { WidthRequest = 100, HeightRequest = 100, BackgroundColor = Colors.Red },
                new SkiaStack
                {
                    Children =
                    {
                        new SkiaShape { WidthRequest = 378, HeightRequest = 50, HorizontalOptions = LayoutOptions.Center, BackgroundColor = Colors.Blue }.Assign(out box),
                        new SkiaLabel { Text = "Caption", HorizontalOptions = LayoutOptions.Center, TextColor = Colors.White }.Assign(out label),
                    }
                }.Assign(out column),
            }
        };
        host.AdvanceFrames(4);

        _out.WriteLine($"column {column.DrawingRect} box {box.DrawingRect} label {label.DrawingRect}");
        Assert.Equal(host.Canvas.DrawingRect.Right, column.DrawingRect.Right, 1); // the rest of the row's width
        foreach (var c in new[] { box, label })
        {
            Assert.True(float.IsFinite(c.DrawingRect.Left) && float.IsFinite(c.DrawingRect.Right));
            Assert.True(c.DrawingRect.Left >= column.DrawingRect.Left - 0.5f && c.DrawingRect.Right <= column.DrawingRect.Right + 0.5f);
        }
        Assert.InRange(label.DrawingRect.MidX - column.DrawingRect.MidX, -1f, 1f); // centered, pixel snapping aside
    }
}
