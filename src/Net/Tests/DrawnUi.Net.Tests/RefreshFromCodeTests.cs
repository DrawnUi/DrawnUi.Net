using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>IsRefreshing = true from code makes room for the indicator on the scroll's own axis only, each time.</summary>
public class RefreshFromCodeTests
{
    [Theory]
    [InlineData(ScrollOrientation.Vertical)]
    [InlineData(ScrollOrientation.Horizontal)]
    public void ARefreshFromCode_MovesTheListOnItsOwnAxisOnly(ScrollOrientation orientation)
    {
        using var host = new HeadlessCanvasHost(300, 400, 1.25f);
        var vertical = orientation == ScrollOrientation.Vertical;
        var scroll = new SkiaScroll
        {
            Orientation = orientation,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            RefreshEnabled = true,
            RefreshIndicator = new RefreshIndicator(),
            Content = new SkiaLayer
            {
                WidthRequest = vertical ? 200 : 1500,
                HeightRequest = vertical ? 1500 : 200,
            },
        };
        host.Canvas.Content = scroll;
        for (var i = 0; i < 10; i++)
            host.RenderFrame(16);

        for (var round = 0; round < 3; round++)
        {
            scroll.IsRefreshing = true;
            for (var i = 0; i < 20; i++)
                host.RenderFrame(16);
            var at = scroll.InternalViewportOffset.Units;
            Assert.Equal(0, vertical ? at.X : at.Y, 0.01);
            Assert.True((vertical ? at.Y : at.X) > 10, $"round {round}: no room for the indicator, {at.X} {at.Y}");

            scroll.IsRefreshing = false;
            for (var i = 0; i < 80; i++)
                host.RenderFrame(16);
            Assert.Equal(0, scroll.InternalViewportOffset.Units.Y, 0.01);
            Assert.Equal(0, scroll.InternalViewportOffset.Units.X, 0.01);
        }
    }
}