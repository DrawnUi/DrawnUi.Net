using DrawnUi.Draw;
using DrawnUi.WinUI;
using Microsoft.UI.Xaml.Controls;

namespace WinUiTests;

/// <summary>A long recycled list whose rows are written in XAML or in C#.</summary>
public sealed partial class ListPage : UserControl
{
    /// <summary>Fills the list.</summary>
    public ListPage(MeasuringStrategy strategy, Type cell)
    {
        InitializeComponent();
        Rows.MeasureItemsStrategy = strategy;
        Rows.ItemTemplate = new CellTemplate { Cell = cell };
        Rows.ItemsSource = Enumerable.Range(1, 10000).Select(x => $"Person {x}").ToList();
    }

    internal async Task Check(bool uiThreadOnly)
    {
        PersonCell.Made.Clear();
        await Tests.Until(() => Rows.LastVisibleIndex > 0, "first rows");
        Scroll.ScrollTo(0, -3000, 300, true);
        await Tests.Until(() => Rows.FirstVisibleIndex > 50, "scrolled");
        foreach (var index in new[] { 5000, 9999, 0 })
        {
            Scroll.ScrollToIndex(index, false, RelativePositionType.Start);
            await Tests.Until(() => Rows.FirstVisibleIndex <= index && Rows.LastVisibleIndex >= index, $"row {index} shown");
        }

        if (uiThreadOnly)
            Tests.True(!PersonCell.Made.Contains(true), "XAML cells are made on the UI thread");
        else
            Tests.True(PersonCell.Made.Contains(true), "C# cells are made on background threads too");
    }
}
