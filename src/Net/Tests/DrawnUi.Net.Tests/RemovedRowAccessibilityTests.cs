using System.Collections.ObjectModel;
using AppoMobi.Gestures;
using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A list row removed and put back: readers and Tab reach it again. A row removed by its own button whose handler sends
/// the focus somewhere: the focus goes there, not to the next row.
/// </summary>
[Collection("GlobalKeyboard")]
public class RemovedRowAccessibilityTests
{
    private sealed class Row : SkiaDynamicDrawnCell
    {
        private readonly SkiaButton _remove;
        private string _item = "";

        public Row(Action<string> remove)
        {
            HeightRequest = 48;
            HorizontalOptions = LayoutOptions.Fill;
            Children = new List<SkiaControl>
            {
                new SkiaButton("Remove") { HeightRequest = 40, AccessibilityRole = Aria.RoleButton }
                    .OnTapped(me => remove(_item))
                    .Assign(out _remove),
            };
        }

        protected override void SetContent(object ctx)
        {
            base.SetContent(ctx);
            if (ctx is string item)
            {
                _item = item;
                _remove.AccessibilityLabel = item;
            }
        }
    }

    private static HeadlessCanvasHost Scene(MeasuringStrategy strategy, ObservableCollection<string> items, Action<string> remove, out SkiaButton undo)
    {
        var host = new HeadlessCanvasHost(390, 400);
        host.Canvas.Gestures = GesturesMode.Enabled;
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        host.Canvas.Content = new SkiaStack
        {
            Children =
            {
                new SkiaStack
                {
                    MeasureItemsStrategy = strategy,
                    ItemsSource = items,
                    ItemTemplate = new DataTemplate(() => new Row(remove)),
                },
                new SkiaButton("Undo") { HeightRequest = 44 }.WithAccessibilityButton("Undo").Assign(out undo),
            }
        };
        host.AdvanceFrames(10);
        return host;
    }

    [Theory]
    [InlineData(MeasuringStrategy.MeasureAll)]
    [InlineData(MeasuringStrategy.MeasureFirst)]
    public void A_row_put_back_is_read_again(MeasuringStrategy strategy)
    {
        var items = new ObservableCollection<string> { "A", "B", "C" };
        using var host = Scene(strategy, items, _ => { }, out var undo);

        items.RemoveAt(1);
        host.AdvanceFrames(10);
        items.Insert(1, "B");
        host.AdvanceFrames(10);

        Assert.Equal(new[] { "A", "B", "C", "Undo" }, host.Canvas.AccessibilityManager.Snapshot.Select(n => n.Label));
    }

    [Theory]
    [InlineData(MeasuringStrategy.MeasureAll)]
    [InlineData(MeasuringStrategy.MeasureFirst)]
    public void The_app_says_where_the_focus_goes_when_the_row_leaves(MeasuringStrategy strategy)
    {
        var items = new ObservableCollection<string> { "A", "B", "C" };
        SkiaButton undo = null;
        HeadlessCanvasHost host = null;
        host = Scene(strategy, items, item =>
        {
            items.Remove(item);
            host.Canvas.SetAccessibilityFocus(undo);
        }, out undo);
        using var _ = host;

        host.Canvas.HandleKeyboardNavigation(InputKey.Tab, false);
        host.AdvanceFrames(5);
        host.Canvas.HandleKeyboardNavigation(InputKey.Enter, false);
        host.AdvanceFrames(10);

        Assert.Equal(new[] { "B", "C" }, items);
        Assert.Same(undo, host.Canvas.KeyboardFocusNode);
    }
}
