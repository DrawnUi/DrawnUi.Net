using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// Swipes that arrive while a carousel still animates: each moves one slide, counted from the slide the running
/// animation goes to. A flick against the finger's own drag goes back to the slide the drag started on.
/// </summary>
public class CarouselSwipeDuringSnapTests
{
    const float Y = 125;

    static (HeadlessCanvasHost Host, SkiaCarousel Carousel, GestureRobot Robot) Create(bool looped)
    {
        var host = new HeadlessCanvasHost(400, 300, 1f, Colors.Black);
        var carousel = new SkiaCarousel
        {
            HeightRequest = 250,
            HorizontalOptions = LayoutOptions.Fill,
            Bounces = false,
            IsLooped = looped,
            LinearSpeedMs = 420,
            Children = Enumerable.Range(0, 6).Select(_ => (SkiaControl)new SkiaShape
            {
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Fill,
            }).ToList(),
        };
        host.Canvas.Content = carousel;
        host.AdvanceFrames(10);
        return (host, carousel, new GestureRobot(host));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(false, 6)]
    [InlineData(false, 12)]
    [InlineData(true, 2)]
    [InlineData(true, 6)]
    [InlineData(true, 12)]
    public void Every_swipe_moves_one_slide(bool looped, int framesBetween)
    {
        var (host, carousel, robot) = Create(looped);
        using var _ = host;
        for (var i = 0; i < 3; i++)
        {
            robot.Pan(360, Y, 285, Y, 32, 3);
            host.AdvanceFrames(framesBetween);
        }

        host.AdvanceFrames(80);
        Assert.Equal(3, carousel.SelectedIndex);

        for (var i = 0; i < 2; i++)
        {
            robot.Pan(40, Y, 115, Y, 32, 3); // and back
            host.AdvanceFrames(framesBetween);
        }

        host.AdvanceFrames(80);
        Assert.Equal(1, carousel.SelectedIndex);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_swipe_right_after_a_code_move_counts_from_its_target(bool looped)
    {
        var (host, carousel, robot) = Create(looped);
        using var _ = host;
        carousel.GoNext();
        host.AdvanceFrames(2);
        robot.Pan(360, Y, 285, Y, 32, 3);
        host.AdvanceFrames(80);
        Assert.Equal(2, carousel.SelectedIndex);
    }

    [Fact]
    public void Swipes_stop_at_the_ends_without_a_loop()
    {
        var (host, carousel, robot) = Create(false);
        using var _ = host;
        carousel.SelectedIndex = 4;
        host.AdvanceFrames(80);
        for (var i = 0; i < 3; i++)
        {
            robot.Pan(360, Y, 285, Y, 32, 3);
            host.AdvanceFrames(4);
        }

        host.AdvanceFrames(80);
        Assert.Equal(5, carousel.SelectedIndex);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_flick_back_after_a_drag_past_the_middle_returns_to_the_start(bool looped)
    {
        var (host, carousel, robot) = Create(looped);
        using var _ = host;
        carousel.SelectedIndex = 2;
        host.AdvanceFrames(80);

        // slowly past the middle toward the next slide, then without lifting a fast flick the other way
        robot.PointerDown(380, Y);
        for (var x = 368f; x >= 128; x -= 12)
            robot.PointerMoveTo(x, Y);
        for (var x = 140f; x <= 164; x += 12)
            robot.PointerMoveTo(x, Y, 8);
        robot.PointerUp(8);
        host.AdvanceFrames(80);
        Assert.Equal(2, carousel.SelectedIndex);
    }
}
