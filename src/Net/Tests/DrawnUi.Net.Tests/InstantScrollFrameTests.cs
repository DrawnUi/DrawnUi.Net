using System.Collections.Concurrent;
using DrawnUi;
using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// An instant ScrollTo asks for its frame, also when the last frame changed something while it was drawn. Frames are
/// rendered only when the canvas asks for them, as WPF and OpenTK do.
/// </summary>
public class InstantScrollFrameTests
{
    private sealed class Row : SkiaDynamicDrawnCell
    {
        public SkiaShape Badge { get; } = new() { WidthRequest = 112, HeightRequest = 44, BackgroundColor = Colors.Yellow, IsVisible = false };

        public SkiaLabel Title { get; } = new() { Margin = new Thickness(16, 175, 0, 0), TextColor = Colors.White };

        public Row()
        {
            HeightRequest = 216;
            HorizontalOptions = LayoutOptions.Fill;
            BackgroundColor = Colors.DarkBlue;
            Children = new List<SkiaControl>
            {
                new SkiaLayer { HeightRequest = 160, HorizontalOptions = LayoutOptions.Fill, Children = { Badge } },
                Title,
            };
        }

        protected override void SetContent(object ctx)
        {
            base.SetContent(ctx);
            Title.Text = $"Row {ctx}";
            Badge.IsVisible = false;
        }
    }

    private static int Settle(HeadlessCanvasHost host)
    {
        var frames = 0;
        while (host.NeedsFrame && frames < 200)
        {
            host.RenderFrame(16);
            frames++;
        }

        return frames;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Instant_ScrollTo_draws_after_a_row_showed_something(bool showed)
    {
        var rows = new ConcurrentQueue<Row>(); // cells are also prepared on a background thread
        var scroll = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                Spacing = 12,
                RecyclingTemplate = RecyclingTemplate.Enabled,
                MeasureItemsStrategy = MeasuringStrategy.MeasureFirst,
                ItemsSource = Enumerable.Range(0, 100).ToArray(),
                ItemTemplate = new DataTemplate(() =>
                {
                    var row = new Row();
                    rows.Enqueue(row);
                    return row;
                }),
            },
        };
        using var host = new HeadlessCanvasHost(420, 740, scale: 1f, background: Colors.Black);
        host.Canvas.Content = scroll;
        host.RenderFrame(16);
        Settle(host);

        if (showed)
        {
            rows.First(r => Equals(r.BindingContext, 1)).Badge.IsVisible = true;
            Assert.True(Settle(host) > 0);
        }

        for (var i = 1; i <= 15; i++)
        {
            scroll.ScrollTo(0, -228 * i, 0, false);
            Assert.True(host.NeedsFrame, $"jump {i}: scroll NeedUpdate={scroll.NeedUpdate}, content NeedUpdate={scroll.Content.NeedUpdate}");
            Settle(host);
        }

        Assert.Contains(rows, r => Equals(r.BindingContext, 15) && r.WasInLastFrame());
    }

    [Fact]
    public void A_change_after_an_update_raised_inside_the_draw_gets_its_frame()
    {
        var box = new SkiaShape { HeightRequest = 2000, HorizontalOptions = LayoutOptions.Fill };
        var scroll = new SkiaScroll { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill, Content = box };
        using var host = new HeadlessCanvasHost(420, 740, scale: 1f, background: Colors.Black);
        host.Canvas.Content = scroll;
        host.RenderFrame(16);
        Settle(host);

        host.Canvas.PostponeExecutionAfterDraw(() => box.BackgroundColor = Colors.Red);
        host.RenderFrame(16);
        Settle(host);
        scroll.ScrollTo(0, -100, 0, false);

        Assert.True(host.NeedsFrame);
        Settle(host);
        Assert.False(host.NeedsFrame);
    }
}
