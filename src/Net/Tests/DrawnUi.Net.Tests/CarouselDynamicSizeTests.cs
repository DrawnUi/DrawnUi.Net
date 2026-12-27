using System.Collections.ObjectModel;
using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>SkiaCarousel DynamicSize: as tall as the selected slide, only that slide on screen, in a plain layer and in a card of a page.</summary>
public class CarouselDynamicSizeTests
{
    private record Slide(double Height, string Color);

    private class SlideCell : SkiaDynamicDrawnCell
    {
        private readonly SkiaShape _shape;

        public SlideCell()
        {
            _shape = new SkiaShape
            {
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Fill,
            };
            Children = new List<SkiaControl> { _shape };
        }

        protected override void SetContent(object ctx)
        {
            base.SetContent(ctx);
            if (ctx is Slide slide)
            {
                _shape.BackgroundColor = Color.Parse(slide.Color);
                HeightRequest = slide.Height;
            }
        }
    }

    private static readonly SKColor[] Expected = { SKColors.Blue, SKColors.Magenta, SKColors.Lime };

    private static (HeadlessCanvasHost Host, SkiaCarousel Carousel, SkiaLabel Below) Create(bool card, float scale, int selected = 0)
    {
        var host = new HeadlessCanvasHost(400, 500, scale: scale, background: Colors.Black);
        var carousel = new SkiaCarousel
        {
            DynamicSize = true,
            VerticalOptions = LayoutOptions.Start,
            ItemsSource = new ObservableCollection<Slide> { new(80, "#0000FF"), new(160, "#FF00FF"), new(110, "#00FF00") },
            ItemTemplate = new DataTemplate(() => new SlideCell()),
            SelectedIndex = selected,
        };
        var below = new SkiaLabel("text under the carousel, long enough to wrap in a card") { TextColor = Colors.White };
        SkiaControl content = new SkiaStack { Children = { carousel, below } };
        if (card)
        {
            content = new SkiaScroll
            {
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Fill,
                Content = new SkiaStack
                {
                    Padding = new Thickness(16),
                    HorizontalOptions = LayoutOptions.Center,
                    MaximumWidthRequest = 720,
                    Children =
                    {
                        new SkiaShape
                        {
                            HorizontalOptions = LayoutOptions.Fill,
                            Children = { new SkiaStack { Padding = new Thickness(12), Children = { new SkiaLabel("title"), carousel, below } } },
                        }
                    }
                }
            };
        }

        host.Canvas.Content = content;
        host.AdvanceFrames(10);
        return (host, carousel, below);
    }

    private static void ShowsOnly(HeadlessCanvasHost host, SkiaCarousel carousel, SkiaLabel below, int index)
    {
        var height = new[] { 80, 160, 110 }[index];
        Assert.Equal(height, carousel.Height, 0.6);
        Assert.True(carousel.Width > 200, $"width {carousel.Width}");
        Assert.True(below.DrawingRect.Top >= carousel.DrawingRect.Bottom - 1, $"text at {below.DrawingRect}, carousel {carousel.DrawingRect}");
        using var bitmap = SKBitmap.FromImage(host.Snapshot());
        var full = carousel.DrawingRect.Width * carousel.DrawingRect.Height;
        for (var i = 0; i < 3; i++)
        {
            var share = bitmap.Pixels.Count(p => p == Expected[i]) / full;
            Assert.True(i == index ? share > 0.95 : share < 0.02, $"slide {index} selected, slide {i} covers {share:P0} of the carousel");
        }
    }

    [Theory]
    [InlineData(false, 1f)]
    [InlineData(true, 1f)]
    [InlineData(true, 1.25f)]
    public void Shows_the_selected_slide_at_its_height(bool card, float scale)
    {
        var (host, carousel, below) = Create(card, scale);
        ShowsOnly(host, carousel, below, 0);
        foreach (var index in new[] { 1, 0, 2, 1, 2, 0 })
        {
            carousel.SelectedIndex = index;
            host.AdvanceFrames(90);
            ShowsOnly(host, carousel, below, index);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScrollTo_while_another_change_still_runs_wins(bool card)
    {
        var (host, carousel, below) = Create(card, 1f, 2);
        ShowsOnly(host, carousel, below, 2);
        carousel.SelectedIndex = 1;
        host.AdvanceFrames(4);
        carousel.ScrollTo(0);
        host.AdvanceFrames(120);
        ShowsOnly(host, carousel, below, 0);
    }

    [Fact]
    public void The_slides_still_glide_while_the_height_changes()
    {
        var (host, carousel, _) = Create(true, 1f);
        carousel.SelectedIndex = 1;
        var seen = new List<float>();
        for (var i = 0; i < 90; i++)
        {
            host.AdvanceFrames(1);
            seen.Add(carousel.CurrentPosition.X);
        }

        Assert.True(seen.Distinct().Count() > 5, "positions: " + string.Join(" ", seen.Distinct()));
    }
}
