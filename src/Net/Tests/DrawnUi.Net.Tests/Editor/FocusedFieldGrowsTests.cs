using System.Collections.ObjectModel;
using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A focused field whose text wraps to a new line makes its page be laid out once, not in every frame: placing the
/// caret asks for no measure. A list above it that measures its rows in the background would never get done.
/// </summary>
public class FocusedFieldGrowsTests
{
    private class CountingGrid : SkiaGrid
    {
        public int MeasureCount;

        public override ScaledSize MeasureLayout(MeasureRequest request, bool force)
        {
            MeasureCount++;
            return base.MeasureLayout(request, force);
        }
    }

    private class Row : SkiaDynamicDrawnCell
    {
        private readonly SkiaLabel _label;

        public Row()
        {
            HorizontalOptions = LayoutOptions.Fill;
            Children = new List<SkiaControl>
            {
                new SkiaLabel { FontSize = 20, TextColor = Colors.Black }.Assign(out _label),
            };
        }

        protected override void SetContent(object ctx)
        {
            base.SetContent(ctx);
            _label.Text = ctx as string;
        }
    }

    [Fact]
    public void AFocusedFieldThatGrows_LaysThePageOutOnce_AndTheListAboveStays()
    {
        using var host = new HeadlessCanvasHost(390, 640, 1);
        SkiaScroll scroll;
        SkiaLayout list;
        SkiaEditor editor;
        var grid = new CountingGrid
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            RowSpacing = 0,
            BackgroundColor = Colors.White,
            Children =
            {
                new SkiaScroll
                {
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill,
                    Content = new SkiaStack
                    {
                        Spacing = 8,
                        RecyclingTemplate = RecyclingTemplate.Enabled,
                        MeasureItemsStrategy = MeasuringStrategy.MeasureVisible,
                        ItemTemplate = new DataTemplate(() => new Row()),
                        ItemsSource = new ObservableCollection<string>(Enumerable.Range(0, 60).Select(i => $"Message {i}")),
                    }.Assign(out list),
                }.Assign(out scroll),
                new SkiaEditor
                {
                    HorizontalOptions = LayoutOptions.Fill,
                    MaxLines = 3,
                    AutoHeight = true,
                    FontSize = 17,
                }.Assign(out editor).WithRow(1),
            }
        };
        grid.WithRowDefinitions("*,Auto");
        host.Canvas.Content = grid;

        void Frames(int count)
        {
            for (var i = 0; i < count; i++)
            {
                host.RenderFrame(16);
                Thread.Sleep(4);
            }
        }

        Frames(40);
        scroll.ScrollToIndex(59, false, RelativePositionType.End);
        Frames(40);
        editor.IsFocused = true;
        Frames(20);
        var height = editor.DrawingRect.Height;

        editor.Text = "One line that is long enough to need a second line in this field";
        Frames(40);
        Assert.True(editor.DrawingRect.Height > height + 10, "the field did not grow");

        var measured = grid.MeasureCount;
        Frames(20);

        Assert.Equal(measured, grid.MeasureCount);
        Assert.Equal(59, list.LastVisibleIndex);
    }
}