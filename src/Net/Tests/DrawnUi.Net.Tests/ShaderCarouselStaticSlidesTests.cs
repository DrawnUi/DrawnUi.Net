using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;

namespace DrawnUi.Net.Tests;

/// <summary>
/// SkiaShaderCarousel with slides given directly in Children: the transition blends the pictures of the two slides,
/// looped or not.
/// </summary>
public class ShaderCarouselStaticSlidesTests
{
    const string Fade = """
    vec4 transition(vec2 uv) {
        return mix(getFromColor(uv), getToColor(uv), progress);
    }

    half4 main(float2 coord) {
        float2 uv = (coord - iOffset) / iResolution;
        return transition(float2(uv.x, 1.0 - uv.y));
    }
    """;

    static readonly SKColor[] Expected = { new(255, 0, 0), new(0, 255, 0), new(0, 0, 255) };

    readonly ITestOutputHelper _output;

    public ShaderCarouselStaticSlidesTests(ITestOutputHelper output)
    {
        _output = output;
    }

    static (HeadlessCanvasHost Host, SkiaShaderCarousel Carousel, GestureRobot Robot, List<string> Errors) Create(bool looped, bool pictures)
    {
        var errors = new List<string>();
        var host = new HeadlessCanvasHost(400, 300, 1f, Colors.Black);
        var carousel = new SkiaShaderCarousel
        {
            WidthRequest = 284,
            HeightRequest = 206,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            IsLooped = looped,
            LinearSpeedMs = 420,
            TransitionShaderCode = Fade,
            Children = Expected.Select(color => pictures
                ? (SkiaControl)new SkiaImage
                {
                    ImageBitmap = Picture(color),
                    Aspect = TransformAspect.AspectCover,
                    UseCache = SkiaCacheType.Image,
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill,
                }
                : new SkiaShape
                {
                    BackgroundColor = Color.FromRgb(color.Red, color.Green, color.Blue),
                    UseCache = SkiaCacheType.Image,
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill,
                }).ToList(),
        };
        carousel.TransitionEffect.OnCompilationError += (_, error) => errors.Add(error);
        host.Canvas.Content = new SkiaLayer { VerticalOptions = LayoutOptions.Fill, Children = { carousel } };
        host.AdvanceFrames(20);
        return (host, carousel, new GestureRobot(host), errors);
    }

    static LoadedImageSource Picture(SKColor color)
    {
        var bitmap = new SKBitmap(300, 200);
        bitmap.Erase(color);
        return new LoadedImageSource(bitmap);
    }

    // A shader that paints blue wherever its coordinates leave the slide, as the cube transition paints its background.
    const string Bounded = """
    half4 main(float2 coord) {
        float2 uv = (coord - iOffset) / iResolution;
        if (uv.x < 0.0 || uv.y < 0.0 || uv.x > 1.0 || uv.y > 1.0)
            return half4(0.0, 0.0, 1.0, 1.0);
        float2 up = float2(uv.x, 1.0 - uv.y);
        return progress > 0.0 ? getToColor(up) : getFromColor(up);
    }
    """;

    [Theory]
    [InlineData(0)]
    [InlineData(0.4)] // off the pixel grid
    [InlineData(0.6)]
    public void A_slide_whose_cache_holds_a_shadow_fills_the_carousel_to_its_edges(double shift)
    {
        using var host = new HeadlessCanvasHost(400, 300, 1f, Colors.Black);
        var carousel = new SkiaShaderCarousel
        {
            WidthRequest = 200,
            HeightRequest = 100,
            Margin = new Thickness(shift * 2, shift * 2, 0, 0),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            TransitionShaderCode = Bounded,
            Children = Enumerable.Range(0, 2).Select(_ => (SkiaControl)new SkiaLayer
            {
                VerticalOptions = LayoutOptions.Fill,
                UseCache = SkiaCacheType.Image,
                BackgroundColor = Colors.Red,
                Children =
                {
                    // a 10 px green mark in the slide's top-left corner
                    new SkiaShape { WidthRequest = 10, HeightRequest = 10, BackgroundColor = Colors.Lime },
                    new SkiaLabel("Slide") { DropShadowColor = Colors.Black, DropShadowSize = 8, HorizontalOptions = LayoutOptions.Center },
                },
            }).ToList(),
        };
        host.Canvas.Content = new SkiaLayer { VerticalOptions = LayoutOptions.Fill, Children = { carousel } };
        host.AdvanceFrames(20);

        var slide = carousel.TransitionEffect.ControlFrom;
        Assert.True(slide.RenderObject.Bounds.Width > slide.DrawingRect.Width, "the case needs a cache larger than the slide");

        foreach (var progress in new[] { 0.0, 1.0 }) // the slide shown, then the slide it goes to
        {
            carousel.TransitionEffect.Progress = progress;
            carousel.TransitionEffect.Update();
            host.AdvanceFrames(1);
            using var image = host.Snapshot();
            using var bitmap = SKBitmap.FromImage(image);
            Near(new SKColor(0, 255, 0), bitmap.GetPixel(102, 102));
            Near(new SKColor(0, 255, 0), bitmap.GetPixel(107, 107));
            Near(new SKColor(255, 0, 0), bitmap.GetPixel(113, 113));
            Near(new SKColor(255, 0, 0), bitmap.GetPixel(298, 150));
            Near(new SKColor(255, 0, 0), bitmap.GetPixel(120, 198));
            Near(new SKColor(255, 0, 0), bitmap.GetPixel(299, 150));
            Near(new SKColor(255, 0, 0), bitmap.GetPixel(299, 199));
            Near(new SKColor(255, 0, 0), bitmap.GetPixel(150, 199));
        }
    }

    static SKColor Middle(HeadlessCanvasHost host)
    {
        using var image = host.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        return bitmap.GetPixel(200, 150);
    }

    static void Near(SKColor expected, SKColor actual) =>
        Assert.True(Math.Abs(expected.Red - actual.Red) < 12 && Math.Abs(expected.Green - actual.Green) < 12
                    && Math.Abs(expected.Blue - actual.Blue) < 12, $"expected {expected}, got {actual}");

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Slides_in_Children_blend_halfway_through_a_swipe(bool looped, bool pictures)
    {
        var (host, carousel, robot, errors) = Create(looped, pictures);
        using var _ = host;
        Near(Expected[0], Middle(host));

        for (var slide = 0; slide < (looped ? 3 : 2); slide++)
        {
            robot.PointerDown(300, 150);
            for (var x = 290f; x >= 158; x -= 12)
                robot.PointerMoveTo(x, 150);
            host.AdvanceFrames(1);
            var middle = Middle(host);
            var from = Expected[slide];
            var to = Expected[(slide + 1) % 3];
            var p = (float)carousel.TransitionEffect.Progress;
            _output.WriteLine($"{slide}: progress {p:0.00}, {middle}");
            Assert.InRange(p, 0.3, 0.7);
            Near(new SKColor((byte)(from.Red + (to.Red - from.Red) * p), (byte)(from.Green + (to.Green - from.Green) * p),
                (byte)(from.Blue + (to.Blue - from.Blue) * p)), middle);

            robot.PointerMoveTo(140, 150, 8);
            robot.PointerUp(8);
            host.AdvanceFrames(80);
            Assert.Equal((slide + 1) % 3, carousel.SelectedIndex);
            Near(to, Middle(host));
        }

        Assert.Empty(errors);
    }
}
