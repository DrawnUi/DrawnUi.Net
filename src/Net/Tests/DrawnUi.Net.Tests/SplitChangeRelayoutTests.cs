using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>A layout with children (no ItemsSource) lays them out in the new number of columns when Split changes.</summary>
public class SplitChangeRelayoutTests
{
    /// <summary>Split 0: as many columns as fit at MinimumColumnWidth, one when the width is narrower than one column
    /// (that column takes the width it has, nothing is cut); Split set: those columns.</summary>
    [Theory]
    [InlineData(1000, 0, 3)]
    [InlineData(700, 0, 2)]
    [InlineData(500, 0, 1)]
    [InlineData(250, 0, 1)]
    [InlineData(1000, 2, 2)]
    public void A_masonry_with_split_0_fits_as_many_columns_as_its_minimum_column_width_allows(int width, int split, int columns)
    {
        using var host = new HeadlessCanvasHost(width, 900);
        SkiaLayout layout = null;
        host.Canvas.Content = new SkiaLayout
        {
            Type = LayoutType.Masonry,
            Split = split,
            MinimumColumnWidth = 300,
            Spacing = 16,
            HorizontalOptions = LayoutOptions.Fill,
            Children = Enumerable.Range(0, 6).Select(i => (SkiaControl)new SkiaShape
            {
                HorizontalOptions = LayoutOptions.Fill,
                HeightRequest = 60 + i * 10,
                BackgroundColor = Colors.Gray,
            }).ToList(),
        }.Assign(out layout);
        host.AdvanceFrames(5);

        var lefts = layout.Views.Select(v => (int)Math.Round(v.DrawingRect.Left)).Distinct().Count();
        Assert.Equal(columns, lefts);
        var expected = (width - (columns - 1) * 16f) / columns;
        Assert.Equal(expected, layout.Views[0].DrawingRect.Width, 1.5);
        Assert.All(layout.Views, v => Assert.True(v.DrawingRect.Right <= width + 0.01, $"past the width: right {v.DrawingRect.Right} of {width}"));
    }

    /// <summary>Split 0 measured with an unbounded width (a pass before the window has a size) takes one column; an
    /// infinite column count cast to int is int.MaxValue on arm64 and threw OutOfMemoryException on Mac Catalyst.</summary>
    [Fact]
    public void A_masonry_with_split_0_measured_with_an_unbounded_width_takes_one_column()
    {
        var layout = new SkiaLayout
        {
            Type = LayoutType.Masonry,
            MinimumColumnWidth = 300,
            Spacing = 16,
            Children = Enumerable.Range(0, 3).Select(i => (SkiaControl)new SkiaShape { WidthRequest = 100, HeightRequest = 60 }).ToList(),
        };
        var columns = (int)typeof(SkiaLayout).GetMethod("GetMasonryColumns", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            .Invoke(layout, new object[] { float.PositiveInfinity, 2f });
        Assert.Equal(1, columns);
        var size = layout.Measure(float.PositiveInfinity, float.PositiveInfinity, 2f);
        Assert.True(size.Pixels.Height > 0);
    }

    /// <summary>A split Column and a split Wrap round their column width down: the last column never ends past the
    /// layout (1000 wide, 3 columns, spacing 16 rounded to nearest ended at 1001).</summary>
    [Theory]
    [InlineData(LayoutType.Column, true)]
    [InlineData(LayoutType.Wrap, true)]
    [InlineData(LayoutType.Wrap, false)]
    public void Split_columns_stay_inside_the_layout(LayoutType type, bool templated)
    {
        using var host = new HeadlessCanvasHost(1000, 900);
        SkiaLayout layout = null;
        var root = new SkiaLayout
        {
            Type = type,
            Split = 3,
            Spacing = 16,
            HorizontalOptions = LayoutOptions.Fill,
        }.Assign(out layout);
        if (templated)
        {
            root.ItemsSource = Enumerable.Range(0, 9).ToList();
            root.ItemTemplate = new DataTemplate(() => new SkiaShape { HorizontalOptions = LayoutOptions.Fill, HeightRequest = 40, BackgroundColor = Colors.Gray });
        }
        else
        {
            root.Children = Enumerable.Range(0, 9).Select(i => (SkiaControl)new SkiaShape { HorizontalOptions = LayoutOptions.Fill, HeightRequest = 40, BackgroundColor = Colors.Gray }).ToList();
        }
        host.Canvas.Content = root;
        host.AdvanceFrames(8);

        var rights = templated
            ? layout.GetStackStructure().GetChildren().Where(c => c.WasMeasured).Select(c => c.Destination.Right).ToList()
            : layout.Views.Select(v => v.DrawingRect.Right).ToList();
        Assert.NotEmpty(rights);
        Assert.All(rights, r => Assert.True(r <= 1000.01, $"past the width: right {r}"));
        Assert.True(rights.Max() > 990, $"the last column reaches the end: {rights.Max()}");
    }

    /// <summary>A templated masonry counts its columns the same way, and follows a MinimumColumnWidth change.</summary>
    [Fact]
    public void A_templated_masonry_follows_its_minimum_column_width()
    {
        using var host = new HeadlessCanvasHost(1000, 900);
        SkiaLayout layout = null;
        host.Canvas.Content = new SkiaLayout
        {
            Type = LayoutType.Masonry,
            MinimumColumnWidth = 300,
            Spacing = 16,
            HorizontalOptions = LayoutOptions.Fill,
            ItemsSource = Enumerable.Range(0, 8).ToList(),
            ItemTemplate = new DataTemplate(() => new SkiaShape { HorizontalOptions = LayoutOptions.Fill, HeightRequest = 60, BackgroundColor = Colors.Gray }),
        }.Assign(out layout);
        host.AdvanceFrames(8);
        int Columns() => layout.GetStackStructure().GetChildren().Where(c => c.WasMeasured).Select(c => (int)Math.Round(c.Destination.Left)).Distinct().Count();
        Assert.Equal(3, Columns());

        layout.MinimumColumnWidth = 450;
        host.AdvanceFrames(8);
        Assert.Equal(2, Columns());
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
