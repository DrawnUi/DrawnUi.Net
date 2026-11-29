using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>A layout with children (no ItemsSource) lays them out in the new number of columns when Split changes.</summary>
public class SplitChangeRelayoutTests
{
    /// <summary>Split 0: as many columns as fit the cells' MinimumWidthRequest; Split set: those columns.</summary>
    [Theory]
    [InlineData(1000, 0, 3)]
    [InlineData(700, 0, 2)]
    [InlineData(500, 0, 1)]
    [InlineData(1000, 2, 2)]
    public void A_masonry_with_split_0_fits_as_many_columns_as_its_cells_minimum_width_allows(int width, int split, int columns)
    {
        using var host = new HeadlessCanvasHost(width, 900);
        SkiaLayout layout = null;
        host.Canvas.Content = new SkiaLayout
        {
            Type = LayoutType.Masonry,
            Split = split,
            Spacing = 16,
            HorizontalOptions = LayoutOptions.Fill,
            Children = Enumerable.Range(0, 6).Select(i => (SkiaControl)new SkiaShape
            {
                HorizontalOptions = LayoutOptions.Fill,
                MinimumWidthRequest = 300,
                HeightRequest = 60 + i * 10,
                BackgroundColor = Colors.Gray,
            }).ToList(),
        }.Assign(out layout);
        host.AdvanceFrames(5);

        var lefts = layout.Views.Select(v => (int)Math.Round(v.DrawingRect.Left)).Distinct().Count();
        Assert.Equal(columns, lefts);
        var expected = (width - (columns - 1) * 16f) / columns;
        Assert.Equal(expected, layout.Views[0].DrawingRect.Width, 1.5);
    }

    [Theory]
    [InlineData(LayoutType.Masonry)]
    [InlineData(LayoutType.Wrap)]
    public void Children_follow_a_split_change(LayoutType type)
    {
        using var host = new HeadlessCanvasHost(600, 800);
        SkiaLayout layout = null;
        host.Canvas.Content = new SkiaLayout
        {
            Type = type,
            Split = 2,
            Spacing = 10,
            HorizontalOptions = LayoutOptions.Fill,
            Children = Enumerable.Range(0, 4).Select(i => (SkiaControl)new SkiaShape
            {
                HorizontalOptions = LayoutOptions.Fill,
                HeightRequest = 50 + i * 10,
                BackgroundColor = Colors.Gray,
            }).ToList(),
        }.Assign(out layout);
        host.AdvanceFrames(5);
        var first = layout.Views[0];
        Assert.True(first.DrawingRect.Width < 400, $"two columns first: {first.DrawingRect.Width}");

        layout.Split = 1;
        host.AdvanceFrames(5);
        Assert.True(first.DrawingRect.Width > 550, $"one column after Split = 1: {first.DrawingRect.Width}");

        layout.Split = 2;
        host.AdvanceFrames(5);
        Assert.True(first.DrawingRect.Width < 400, $"two columns again: {first.DrawingRect.Width}");
    }
}
