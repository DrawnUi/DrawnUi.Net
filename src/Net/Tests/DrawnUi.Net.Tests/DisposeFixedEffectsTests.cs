using DrawnUi.Draw;
using DrawnUi.Testing;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A control whose effects are an array (a list that cannot be cleared) is cleaned up to the end when disposed.
/// </summary>
public class DisposeFixedEffectsTests
{
    [Fact]
    public void AnArrayOfEffects_DoesNotStopTheCleanup()
    {
        using var host = new HeadlessCanvasHost(100, 100, 1);
        var effect = new DropShadowEffect { Blur = 2, X = 1, Y = 1, Color = Colors.Black };
        var shape = new SkiaShape
        {
            WidthRequest = 20,
            HeightRequest = 20,
            BackgroundColor = Colors.Red,
            VisualEffects = new SkiaEffect[] { effect },
        };
        var layer = new SkiaLayer { Children = { shape } };
        host.Canvas.Content = layer;
        host.RenderFrame(16);
        Assert.NotNull(shape.Superview);

        layer.RemoveSubView(shape);
        shape.Dispose();
        for (var i = 0; i < 10; i++)
            host.RenderFrame(16);

        // cleared after the effects
        Assert.Null(shape.Superview);
        Assert.Same(effect, shape.VisualEffects[0]);
    }
}