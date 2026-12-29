using DrawnUi;
using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// Keyboard and screen readers in a SkiaCarousel: Tab visits the current slide only and then leaves the carousel, also a
/// looped one; the arrow keys turn it and focus goes to the slide that comes.
/// </summary>
public class CarouselAccessibilityTests
{
    private static SkiaControl Button(string name, double height = 30) => new SkiaShape
    {
        HeightRequest = height,
        WidthRequest = 60,
        AccessibilityRole = Aria.RoleButton,
        AccessibilityLabel = name,
    }.OnTapped(_ => { });

    private static SkiaControl Slide(int i) => new SkiaStack
    {
        Spacing = 4,
        Children = { Button($"{i}a"), Button($"{i}b") },
    };

    private static (HeadlessCanvasHost Host, SkiaCarousel Carousel) Create(bool looped, bool templated = false, bool vertical = false)
    {
        var host = new HeadlessCanvasHost(400, 400);
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        var carousel = new SkiaCarousel
        {
            HeightRequest = 150,
            HorizontalOptions = LayoutOptions.Fill,
            IsLooped = looped,
            IsVertical = vertical,
            SidesOffset = 60, // neighbours peek in
        };
        if (templated)
        {
            carousel.ItemTemplate = new DataTemplate(() => new Cell());
            carousel.ItemsSource = new[] { 0, 1, 2, 3 };
        }
        else
        {
            carousel.Children = Enumerable.Range(0, 4).Select(Slide).ToList();
        }

        host.Canvas.Content = new SkiaStack { Children = { Button("before"), carousel, Button("after") } };
        host.AdvanceFrames(10);
        return (host, carousel);
    }

    private sealed class Cell : SkiaDynamicDrawnCell
    {
        private readonly SkiaControl _a = Button("a"), _b = Button("b");

        public Cell()
        {
            Children = new List<SkiaControl> { new SkiaStack { Spacing = 4, Children = { _a, _b } } };
        }

        protected override void SetContent(object ctx)
        {
            base.SetContent(ctx);
            _a.AccessibilityLabel = $"{ctx}a";
            _b.AccessibilityLabel = $"{ctx}b";
        }
    }

    private static string? Key(HeadlessCanvasHost host, InputKey key, bool shift = false)
    {
        host.Canvas.HandleKeyboardNavigation(key, shift);
        host.AdvanceFrames(60);
        return host.Canvas.AccessibilityManager.FocusedNode?.AccessibilityLabel;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Tab_visits_the_current_slide_and_leaves(bool looped, bool templated)
    {
        var (host, carousel) = Create(looped, templated);
        using var _ = host;

        Assert.Equal(["before", "0a", "0b", "after"], Enumerable.Range(0, 4).Select(_ => Key(host, InputKey.Tab)));
        Assert.Equal(["0b", "0a", "before"], Enumerable.Range(0, 3).Select(_ => Key(host, InputKey.Tab, true)));
        Assert.Equal(0, carousel.SelectedIndex);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Arrows_turn_it_and_focus_goes_to_the_new_slide(bool looped, bool templated)
    {
        var (host, carousel) = Create(looped, templated);
        using var _ = host;
        Key(host, InputKey.Tab);
        Key(host, InputKey.Tab);
        Assert.Equal("0b", Key(host, InputKey.Tab));

        Assert.Equal("1a", Key(host, InputKey.ArrowRight));
        Assert.Equal("2a", Key(host, InputKey.ArrowRight));
        Assert.Equal("1a", Key(host, InputKey.ArrowLeft));
        Assert.Equal("0a", Key(host, InputKey.ArrowLeft));
        Assert.Equal(0, carousel.SelectedIndex);

        // before the first slide: a looped one goes on with the last, another one stays
        Assert.Equal(looped ? "3a" : "0a", Key(host, InputKey.ArrowLeft));
        Assert.Equal(looped ? "0a" : "1a", Key(host, InputKey.ArrowRight));
    }

    [Fact]
    public void Vertical_turns_with_up_and_down()
    {
        var (host, _) = Create(false, vertical: true);
        using var __ = host;
        Key(host, InputKey.Tab);
        Key(host, InputKey.Tab);

        Assert.Equal("0a", Key(host, InputKey.ArrowRight));
        Assert.Equal("1a", Key(host, InputKey.ArrowDown));
        Assert.Equal("0a", Key(host, InputKey.ArrowUp));
    }

    [Fact]
    public void Turned_off_gestures_keep_it_still()
    {
        var (host, carousel) = Create(false);
        using var _ = host;
        carousel.RespondsToGestures = false;
        Key(host, InputKey.Tab);
        Key(host, InputKey.Tab);

        Assert.Equal("0a", Key(host, InputKey.ArrowRight));
        Assert.Equal(0, carousel.SelectedIndex);
    }

    [Fact]
    public void Screen_reader_pages_it()
    {
        var (host, carousel) = Create(false);
        using var _ = host;
        var node = carousel.Views[0].Views[0];

        Assert.False(SkiaAccessibilityManager.PageNearest(node, false, probe: true));
        Assert.True(SkiaAccessibilityManager.PageNearest(node, true, probe: true));
        Assert.Equal(0, carousel.SelectedIndex);
        Assert.False(SkiaAccessibilityManager.Page(node, vertical: true, forward: true));
        Assert.True(SkiaAccessibilityManager.Page(node, vertical: false, forward: true));
        host.AdvanceFrames(60);

        Assert.Equal(1, carousel.SelectedIndex);
        Assert.Equal(["before", "1a", "1b", "after"], host.Canvas.AccessibilityManager.Snapshot.Select(n => n.Label));
    }
}
