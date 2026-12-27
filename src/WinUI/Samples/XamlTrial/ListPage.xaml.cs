using DrawnUi.Draw;
using DrawnUi.WinUI;
using Microsoft.UI.Xaml.Controls;

namespace XamlTrial;

/// <summary>A long recycled list whose rows are written in XAML.</summary>
public sealed partial class ListPage : UserControl
{
    /// <summary>Fills the list and scrolls it.</summary>
    public ListPage()
    {
        InitializeComponent();
        Rows.MeasureItemsStrategy = Enum.Parse<MeasuringStrategy>(Environment.GetEnvironmentVariable("LIST"));
        Rows.ItemsSource = Enumerable.Range(1, 10000).Select(x => $"Person {x}").ToList();
        if (Environment.GetEnvironmentVariable("CELL") == "cs")
            Rows.ItemTemplate = new CellTemplate { Cell = typeof(PlainCell) };
        _ = Check();
    }

    private async Task Check()
    {
        try
        {
            await Task.Delay(1500);
            foreach (var to in new[] { -3000, -9000, -9500, 0 })
            {
                Scroll.ScrollTo(0, to, 600, true);
                await Task.Delay(900);
                TrialPage.Say($"{Rows.MeasureItemsStrategy} at {Scroll.ViewportOffsetY:0}: rows {Rows.FirstVisibleIndex}-{Rows.LastVisibleIndex}");
            }
            foreach (var index in new[] { 5000, 9999, 0 })
            {
                Scroll.ScrollToIndex(index, false, RelativePositionType.Start);
                await Task.Delay(900);
                TrialPage.Say($"to index {index}: rows {Rows.FirstVisibleIndex}-{Rows.LastVisibleIndex}");
            }
            var made = PersonCell.Made.ToArray();
            TrialPage.Say($"cells made {made.Length}, on pool threads {made.Count(x => x)}, binds {PersonCell.Bound.Count}, on pool threads {PersonCell.Bound.Count(x => x.Contains("True"))}");
        }
        catch (Exception e)
        {
            TrialPage.Say("LIST " + e);
        }
    }
}
