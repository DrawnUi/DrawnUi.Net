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
/// looped or not. And a flick against the finger's own drag goes back to the slide the drag started on.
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_flick_back_after_a_drag_past_the_middle_returns_to_the_start(bool looped)
    {
        var (host, carousel, robot, _) = Create(looped, false);
        using var __ = host;
        carousel.SelectedIndex = 1;
        host.AdvanceFrames(80);

        robot.PointerDown(330, 150);
        for (var x = 318f; x >= 138; x -= 12)
            robot.PointerMoveTo(x, 150);
        for (var x = 150f; x <= 174; x += 12)
            robot.PointerMoveTo(x, 150, 8);
        robot.PointerUp(8);
        host.AdvanceFrames(120);
        Assert.Equal(1, carousel.SelectedIndex);
        Near(Expected[1], Middle(host));
    }
}
