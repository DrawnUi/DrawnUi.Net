using DrawnUi.Views;
using DrawnUi.Draw;
using DrawnUi.Testing;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// An image with a HeightRequest keeps that height where the parent leaves the height open, also when the
/// picture's proportions would make it lower in that width.
/// </summary>
public class ImageRequestedHeightTests
{
    private static SkiaImage Image(double height, Thickness margin = default) => new()
    {
        ImageBitmap = new LoadedImageSource(new SKBitmap(200, 300)), HeightRequest = height, Margin = margin,
        HorizontalOptions = LayoutOptions.Fill, Aspect = TransformAspect.AspectCover,
    };

    private static void Check(SkiaLayout parent, SkiaImage image, double width, double height)
    {
        parent.Children = new List<SkiaControl> { image };
        using var host = new HeadlessCanvasHost(300, 900, 1f, Colors.Black);
        host.Canvas.Content = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill, Content = parent
        };
        host.AdvanceFrames(5, 16);
        Assert.Equal(width, image.DrawingRect.Width, 1.0);
        Assert.Equal(height, image.DrawingRect.Height, 1.0);
    }

    [Theory]
    [InlineData(240, 240)] // more than the 219 the proportions give
    [InlineData(100, 100)] // less
    [InlineData(-1, 219)] // not set: the proportions
    public void In_a_masonry(double request, double height) =>
        Check(new SkiaMasonry { Spacing = 8 }, Image(request), 146, height);

    [Theory]
    [InlineData(600, 600)]
    [InlineData(240, 240)]
    [InlineData(-1, 450)]
    public void In_a_stack(double request, double height) => Check(new SkiaStack(), Image(request), 300, height);

    [Fact]
    public void Margins_come_on_top() =>
        Check(new SkiaMasonry { Spacing = 8 }, Image(240, new Thickness(0, 10, 0, 20)), 146, 240);
}

/// <summary>
/// Color's 0-255 int channels, as on MAUI's Color.
/// </summary>
public class ColorIntChannelTests
{
    [Fact]
    public void Int_variables_are_0_to_255()
    {
        int r = 16, g = 24, b = 44, a = 130;
        Assert.Equal(new SKColor(16, 24, 44, 130), Color.FromRgba(r, g, b, a).ToSKColor());
        Assert.Equal(new SKColor(16, 24, 44), Color.FromRgb(r, g, b).ToSKColor());
        Assert.Equal(new SKColor(255, 0, 44), Color.FromRgb(r + 400, g - 100, b).ToSKColor());
        Assert.Equal(0.5f, Color.FromRgba(0.5, 0.5, 0.5, 0.5).Alpha);
    }
}
