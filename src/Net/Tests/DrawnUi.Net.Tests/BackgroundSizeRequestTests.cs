using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// List rows are bound and measured in the background. A size, margin or padding the binding sets counts in the measure
/// that follows on the same thread, not only from the next frame on: a row measured with the size of its previous item
/// moved every row after it, and the end of the list went out of reach.
/// </summary>
public class BackgroundSizeRequestTests
{
    static float MeasuredAfter(Action<SkiaLayer> change)
    {
        SkiaLayer control = null;
        using var host = new HeadlessCanvasHost(400, 700, scale: 1f, background: Colors.Black);
        host.Canvas.Content = new SkiaLayer
        {
            VerticalOptions = LayoutOptions.Fill,
            Children =
            {
                new SkiaLayer
                {
                    VerticalOptions = LayoutOptions.Start,
                    Children = { new SkiaShape { HeightRequest = 50, WidthRequest = 50 } },
                }.Assign(out control),
            }
        };
        host.AdvanceFrames(4);

        var height = 0f;
        var thread = new Thread(() =>
        {
            change(control);
            height = control.Measure(400, float.PositiveInfinity, 1f).Pixels.Height;
        });
        thread.Start();
        thread.Join();
        host.AdvanceFrames(4);
        Assert.Equal(height, control.MeasuredSize.Pixels.Height);
        return height;
    }

    [Fact]
    public void Nothing_changed() => Assert.Equal(50, MeasuredAfter(_ => { }));

    [Fact]
    public void Height_request() => Assert.Equal(160, MeasuredAfter(me => me.HeightRequest = 160));

    [Fact]
    public void Margin() => Assert.Equal(70, MeasuredAfter(me => me.Margin = new Thickness(0, 10)));

    [Fact]
    public void Padding() => Assert.Equal(80, MeasuredAfter(me => me.Padding = new Thickness(0, 15)));

    [Fact]
    public void Minimum_height() => Assert.Equal(90, MeasuredAfter(me => me.MinimumHeightRequest = 90));
}