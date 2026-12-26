using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// SkiaTabsSelector and SkiaWheelPicker do what their properties say: an index past the end selects
/// the last tab, a tab asked for before the tabs exist is reported once, the wheel takes its colors and VisibleItems.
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
}
