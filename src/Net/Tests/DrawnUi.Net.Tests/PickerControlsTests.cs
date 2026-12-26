using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// SkiaTabsSelector, SkiaWheelPicker, SkiaSpinner and SkiaPicker do what their properties say: an index past the end selects
/// the last tab, a tab asked for before the tabs exist is reported once, the wheel takes its colors and VisibleItems,
/// the spinner draws its slices inside the wheel in both directions.
/// </summary>
public class PickerControlsTests
{
    class Tabs : SkiaTabsSelector
    {
        public readonly List<int> Selections = new();

        public int[] Selected => SelectableTabs.Select((tab, i) => tab.IsSelected ? i : -1).Where(i => i >= 0).ToArray();

        public override Task OnTabSelectionChanged(bool tabsChanged, int index)
        {
            Selections.Add(index);
            return base.OnTabSelectionChanged(tabsChanged, index);
        }
    }

    static List<SkiaControl> Labels() => new[] { "One", "Two", "Three" }.Select(t => (SkiaControl)new SkiaLabel(t)).ToList();

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 2)]
    [InlineData(3, 2)] // past the end: the last one
    [InlineData(9, 2)]
    public void Tabs_select_the_index_asked_for_or_the_last_one(int index, int expected)
    {
        var tabs = new Tabs { Type = LayoutType.Row, Children = Labels() };
        tabs.SelectedIndex = index;
        Assert.Equal([expected], tabs.Selected);
        Assert.Equal(expected, tabs.Selections[^1]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Tabs_report_an_index_set_before_them_once_when_its_tab_comes(int index)
    {
        var tabs = new Tabs { Type = LayoutType.Row, SelectedIndex = index, Children = Labels() };
        Assert.Equal([index], tabs.Selected);
        Assert.Equal([index], tabs.Selections);
    }

    [Fact]
    public void Removing_the_selected_last_tab_selects_the_new_last_one()
    {
        var tabs = new Tabs { Type = LayoutType.Row, Children = Labels(), SelectedIndex = 2 };
        tabs.RemoveSubView(tabs.Views[2]);
        Assert.Equal([1], tabs.Selected);
        Assert.Equal(1, tabs.Selections[^1]);
    }

    static (HeadlessCanvasHost Host, SkiaWheelPicker Picker) Wheel(Action<SkiaWheelPicker> setup)
    {
        var host = new HeadlessCanvasHost(240, 300, 1f, Colors.Black);
        var picker = new SkiaWheelPicker
        {
            WidthRequest = 200,
            HeightRequest = 250,
            ItemsSource = Enumerable.Range(0, 20).Select(i => $"Item {i}").ToList(),
            SelectedIndex = 4,
        };
        setup(picker);
        host.Canvas.Content = picker;
        host.AdvanceFrames(30);
        return (host, picker);
    }

    static SkiaLabel LabelOf(SkiaControl root, string text)
    {
        if (root is SkiaLabel label && label.Text == text)
            return label;
        IEnumerable<SkiaControl> children = root is SkiaLayout { IsTemplated: true } list
            ? Enumerable.Range(0, 20).Select(i => list.ChildrenFactory.GetViewForIndex(i)).Where(v => v != null)
            : root.Views;
        return children.Select(c => LabelOf(c, text)).FirstOrDefault(l => l != null);
    }

    [Fact]
    public void Wheel_takes_VisibleItems_set_before_it_is_shown()
    {
        var (host, picker) = Wheel(p => p.VisibleItems = 5);
        using var _ = host;
        Assert.Equal(5, picker.Scroller.VisibleItemCount);
    }

    [Fact]
    public void Wheel_colors_the_selected_text_when_asked_to_and_follows_later_changes()
    {
        var (host, picker) = Wheel(p =>
        {
            p.TextColor = Colors.White;
            p.TextSelectedColor = Colors.Lime;
        });
        using var _ = host;
        Assert.Equal(Colors.Lime, LabelOf(picker, "Item 4").TextColor);
        Assert.Equal(Colors.White, LabelOf(picker, "Item 3").TextColor);

        picker.SelectedIndex = 3;
        host.AdvanceFrames(60);
        Assert.Equal(Colors.White, LabelOf(picker, "Item 4").TextColor);
        Assert.Equal(Colors.Lime, LabelOf(picker, "Item 3").TextColor);

        picker.TextColor = Colors.Yellow;
        picker.TextSelectedColor = Colors.Orange;
        host.AdvanceFrames(10);
        Assert.Equal(Colors.Yellow, LabelOf(picker, "Item 4").TextColor);
        Assert.Equal(Colors.Orange, LabelOf(picker, "Item 3").TextColor);
    }

    [Fact]
    public void Wheel_keeps_one_text_color_until_the_selected_one_is_set()
    {
        var (host, picker) = Wheel(p => p.TextColor = Colors.White);
        using var _ = host;
        Assert.Equal(Colors.White, LabelOf(picker, "Item 4").TextColor);
    }

    /// <summary>White text pixels between two rows of the canvas.</summary>
    static int Ink(HeadlessCanvasHost host, int top, int bottom)
    {
        using var image = host.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        var sum = 0;
        for (var y = top; y < bottom; y++)
            for (var x = 0; x < bitmap.Width; x++)
                sum += bitmap.GetPixel(x, y).Green;
        return sum / 255;
    }

    [Fact]
    public void Wheel_rests_exactly_on_an_item_after_a_drag_and_draws_it_as_at_the_start()
    {
        var (host, picker) = Wheel(p =>
        {
            p.ItemsSource = Enumerable.Repeat("08:45", 12).ToList();
            p.HeightRequest = 198; // items 60.33 px apart: they do not rest on whole pixels
            p.VisibleItems = 5;
            p.TextColor = Colors.White;
            p.LinesColor = Colors.Transparent;
        });
        using var _ = host;
        var first = Ink(host, 75, 123);

        new GestureRobot(host).Pan(100, 99, 100, 39, 600, 20);
        host.AdvanceFrames(200);
        Assert.Equal(5, picker.SelectedIndex);
        Assert.InRange(Ink(host, 75, 123), first - 5, first + 5);
    }

    static SKColor[] SpinnerAround(int items, bool inverse)
    {
        using var host = new HeadlessCanvasHost(240, 240, 1f, Colors.White);
        var spinner = new SkiaSpinner
        {
            WidthRequest = 240,
            HeightRequest = 240,
            InverseVisualRotation = inverse,
            SidePosition = inverse ? SidePosition.Left : SidePosition.Right,
        };
        if (items > 0)
            spinner.ItemsSource = Enumerable.Range(0, items).Select(i => $"{i}").ToList();
        host.Canvas.Content = spinner;
        host.AdvanceFrames(20);
        using var image = host.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        // near the rim, in the middle of each slice
        return Enumerable.Range(0, Math.Max(1, items)).Select(i =>
        {
            var angle = i * 2 * Math.PI / Math.Max(1, items);
            return bitmap.GetPixel((int)(120 + 105 * Math.Cos(angle)), (int)(120 + 105 * Math.Sin(angle)));
        }).ToArray();
    }

    [Theory]
    [InlineData(6, false)]
    [InlineData(6, true)]
    [InlineData(4, false)]
    [InlineData(3, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(1, false)]
    public void Spinner_draws_every_slice_inside_the_wheel(int items, bool inverse)
    {
        Assert.All(SpinnerAround(items, inverse), color => Assert.NotEqual(SKColors.Black, color));
    }

    [Fact]
    public void Spinner_without_items_draws_its_wheel()
    {
        Assert.Equal(SKColors.Black, SpinnerAround(0, false)[0]);
    }

    static (HeadlessCanvasHost Host, SkiaPicker Picker) Dropdown(int items, int selected = -1)
    {
        var host = new HeadlessCanvasHost(320, 500, 1f, Colors.White);
        var picker = new SkiaPicker
        {
            Margin = new Thickness(20),
            Items = Enumerable.Range(0, items).Select(i => $"City {i}").ToList(),
            SelectedIndex = selected,
        };
        host.Canvas.Content = new SkiaLayer { VerticalOptions = LayoutOptions.Fill, Children = { picker } };
        host.AdvanceFrames(5);
        return (host, picker);
    }

    static SkiaControl Option(HeadlessCanvasHost host, string text)
    {
        SkiaControl Find(SkiaControl root) => root.AccessibilityRole == DrawnUi.Models.Aria.RoleOption && root.AccessibilityLabel == text
            ? root
            : root.Views.Select(Find).FirstOrDefault(v => v != null);
        return Find(host.Canvas.TopPopupWindow);
    }

    [Fact]
    public void Picker_tap_opens_a_list_and_a_row_tap_selects_it()
    {
        var (host, picker) = Dropdown(5);
        using var _ = host;
        var changes = new List<int>();
        picker.SelectedIndexChanged += (_, index) => changes.Add(index);
        var robot = new GestureRobot(host);

        robot.Tap(100, 44);
        host.AdvanceFrames(10);
        Assert.NotNull(host.Canvas.TopPopupWindow);
        Assert.Equal(picker.DrawingRect.Width, host.Canvas.TopPopupWindow.DrawingRect.Width, 2.0);

        var row = Option(host, "City 3").GetAccessibilityPixelRect();
        robot.Tap(row.MidX, row.MidY);
        host.AdvanceFrames(10);
        Assert.Null(host.Canvas.TopPopupWindow);
        Assert.Equal(3, picker.SelectedIndex);
        Assert.Equal("City 3", picker.SelectedItem);
        Assert.Equal(new[] { 3 }, changes);
    }

    [Fact]
    public async Task Picker_closed_by_a_press_outside_keeps_its_selection()
    {
        var (host, picker) = Dropdown(5, 1);
        using var _ = host;
        var open = picker.OpenSelectionAsync();
        host.AdvanceFrames(10);
        new GestureRobot(host).Tap(160, 480);
        host.AdvanceFrames(10);
        Assert.Null(host.Canvas.TopPopupWindow);
        Assert.False(await open.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, picker.SelectedIndex);
    }

    [Fact]
    public void Picker_with_a_long_list_opens_on_the_selected_row()
    {
        var (host, picker) = Dropdown(60, 40);
        using var _ = host;
        picker.OpenSelectionAsync();
        host.AdvanceFrames(20);
        var popup = host.Canvas.TopPopupWindow.GetAccessibilityPixelRect();
        var row = Option(host, "City 40").GetAccessibilityPixelRect();
        Assert.InRange(popup.Height, 200, 330);
        Assert.InRange(row.MidY, popup.Top, popup.Bottom);
    }

    [Fact]
    public void Picker_list_takes_the_larger_side_and_leaves_the_field_visible()
    {
        var (host, picker) = Dropdown(30);
        using var _ = host;
        picker.Margin = new Thickness(20, 300, 20, 0);
        host.AdvanceFrames(5);
        picker.OpenSelectionAsync();
        host.AdvanceFrames(20);
        var popup = host.Canvas.TopPopupWindow.GetAccessibilityPixelRect();
        Assert.InRange(popup.Bottom, 250, picker.DrawingRect.Top);
        Assert.InRange(popup.Top, 0, 20);
    }

    [Fact]
    public void Picker_texts_for_a_native_sheet_are_all_different()
    {
        var method = typeof(SkiaPicker).GetMethod("MakeDistinct", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var texts = (string[])method.Invoke(null, [new[] { "Springfield", "Paris", "Springfield", "Cancel", "Springfield" }, "Cancel"]);
        Assert.Equal(5, texts.Append("Cancel").Distinct().Count() - 1);
        Assert.Equal("Springfield", texts[0]);
        Assert.Equal("Springfield", texts[2].TrimEnd('\u200B'));
        Assert.Equal("Cancel", texts[3].TrimEnd('\u200B'));
    }
}
