using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>A sprite set gets its size inside a layout and as the content of the canvas itself.</summary>
public class SpriteSetAsRootTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HasItsSize_AndFollowsANewOne(bool root)
    {
        using var host = new HeadlessCanvasHost(300, 300, 1);
        var set = new SkiaSpriteSet { WidthRequest = 128, HeightRequest = 100 };
        set.Define(0, "none.png", 8, 1);
        host.Canvas.Content = root ? set : new SkiaLayer { VerticalOptions = LayoutOptions.Fill, Children = { set } };
        for (var i = 0; i < 5; i++)
            host.RenderFrame(16);

        Assert.Equal(128, set.DrawingRect.Width, 1.0);
        Assert.Equal(100, set.DrawingRect.Height, 1.0);
        Assert.Equal(128, set.CurrentSprite.DrawingRect.Width, 1.0);

        set.WidthRequest = 64;
        for (var i = 0; i < 5; i++)
            host.RenderFrame(16);

        Assert.Equal(64, set.DrawingRect.Width, 1.0);
    }
}