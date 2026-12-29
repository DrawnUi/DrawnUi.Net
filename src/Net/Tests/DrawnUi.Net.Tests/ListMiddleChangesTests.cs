#nullable enable
using AppoMobi.Gestures;
using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Testing;
using DrawnUi.Views;
using System.Collections.ObjectModel;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// Items inserted, replaced and removed among the measured rows of a MeasureVisible list: every row takes its place,
/// the rows after it follow, nothing overlaps and nothing is missing.
/// </summary>
public class ListMiddleChangesTests
{
    private sealed record Item(int Id, double Size);

    private sealed class Row : SkiaDynamicDrawnCell
    {
        private readonly bool _horizontal;

        public Row(bool horizontal)
        {
            _horizontal = horizontal;
            if (horizontal)
                VerticalOptions = LayoutOptions.Fill;
            else
                HorizontalOptions = LayoutOptions.Fill;
        }

        protected override void SetContent(object ctx)
        {
            base.SetContent(ctx);
            if (ctx is not Item item)
                return;

            if (_horizontal)
                WidthRequest = item.Size;
            else
                HeightRequest = item.Size;
        }
    }

    private static int _id = 1000;

    private static Item New(double size) => new(Interlocked.Increment(ref _id), size);

    private static readonly Dictionary<string, Action<ObservableCollection<Item>>> Changes = new()
    {
        ["insert"] = l => l.Insert(4, New(90)),
        ["insert two places"] = l =>
        {
            l.Insert(4, New(90));
            l.Insert(8, New(30));
        },
        ["insert many"] = l =>
        {
            for (var i = 0; i < 24; i++)
                l.Insert(4 + i, New(40 + i));
        },
        ["replace"] = l => l[4] = New(90),
        ["replace first"] = l => l[0] = New(90),
        ["replace several"] = l =>
        {
            l[4] = New(90);
            l[5] = New(20);
            l[9] = New(120);
        },
        ["replace and append"] = l =>
        {
            l[4] = New(90);
            for (var i = 0; i < 20; i++)
                l.Add(New(50));
        },
        ["remove and insert"] = l =>
        {
            l.RemoveAt(4);
            l.Insert(4, New(90));
        },
        ["insert and remove above"] = l =>
        {
            l.Insert(6, New(90));
            l.RemoveAt(2);
        },
        ["insert at the top and in the middle"] = l =>
        {
            l.Insert(0, New(70));
            l.Insert(6, New(90));
        },
        ["insert at the top and replace it"] = l =>
        {
            l.Insert(0, New(70));
            l[0] = New(110);
        },
        ["insert at the top and remove below"] = l =>
        {
            l.Insert(0, New(70));
            l.RemoveAt(6);
        },
        ["move"] = l =>
        {
            l[4] = New(90);
            l.Move(4, 9);
        },
        ["insert in the middle and at the top"] = l =>
        {
            l.Insert(6, New(90));
            l.Insert(0, New(70));
        },
    };

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var layout in new[] { "column", "row", "two columns" })
        foreach (var change in Changes.Keys)
            data.Add(layout, change);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_row_takes_its_place(string layout, string change)
    {
        var horizontal = layout == "row";
        var split = layout == "two columns" ? 2 : 0;
        var items = new ObservableCollection<Item>(Enumerable.Range(0, 60).Select(i => new Item(i, 60)));
        SkiaLayout list = null!;
        using var host = new HeadlessCanvasHost(400, 400, 1);
        host.Canvas.Content = new SkiaScroll
        {
            Orientation = horizontal ? ScrollOrientation.Horizontal : ScrollOrientation.Vertical,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaLayout
            {
                Type = horizontal ? LayoutType.Row : LayoutType.Column,
                HorizontalOptions = horizontal ? LayoutOptions.Start : LayoutOptions.Fill,
                VerticalOptions = horizontal ? LayoutOptions.Fill : LayoutOptions.Start,
                Split = split,
                Spacing = 4,
                RecyclingTemplate = RecyclingTemplate.Enabled,
                MeasureItemsStrategy = MeasuringStrategy.MeasureVisible,
                ItemsSource = items,
                ItemTemplate = new DataTemplate(() => new Row(horizontal)),
            }.Assign(out list),
        };

        Assert.Null(Settle(host, list, items, horizontal, split));
        Changes[change](items);
        Assert.Null(Settle(host, list, items, horizontal, split));

        // and it stays so
        for (var i = 0; i < 20; i++)
        {
            host.AdvanceFrames(1);
            Thread.Sleep(2);
        }

        Assert.Null(Wrong(list, items, horizontal, split));
    }

    private static string? Settle(HeadlessCanvasHost host, SkiaLayout list, IList<Item> items, bool horizontal, int split)
    {
        string? wrong = null;
        var deadline = Environment.TickCount64 + 4000;
        do
        {
            host.AdvanceFrames(1);
            Thread.Sleep(2);
            wrong = Wrong(list, items, horizontal, split);
        } while (wrong != null && Environment.TickCount64 < deadline);

        return wrong;
    }

    /// <summary>The first difference between the list's layout and where its items belong, or null.</summary>
    private static string? Wrong(SkiaLayout list, IList<Item> items, bool horizontal, int split)
    {
        var cells = list.GetStackStructure()?.GetChildren().Where(c => c != null).OrderBy(c => c.ControlIndex).ToList();
        if (cells == null || cells.Count != items.Count)
            return $"{cells?.Count ?? 0} cells for {items.Count} items";

        var columns = Math.Max(1, split);
        double start = 0;
        double line = 0;
        for (var i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            if (cell.ControlIndex != i)
                return $"no cell for item {i}";

            var at = horizontal ? cell.Destination.Left : cell.Destination.Top;
            var size = horizontal ? cell.Measured.Pixels.Width : cell.Measured.Pixels.Height;
            if (Math.Abs(at - start) > 1 || Math.Abs(size - items[i].Size) > 1)
                return $"item {i}: at {at} size {size}, expected {start} size {items[i].Size}";

            line = Math.Max(line, items[i].Size);
            if ((i + 1) % columns == 0)
            {
                start += line + 4;
                line = 0;
            }
        }

        return null;
    }
}
