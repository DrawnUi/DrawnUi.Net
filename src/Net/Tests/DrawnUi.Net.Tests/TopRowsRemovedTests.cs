#nullable enable
using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Testing;
using DrawnUi.Views;
using System.Collections.ObjectModel;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// The first row of a scrolled list is removed together with another change: the list stays drawn in every frame, and rows
/// taken off the top do not move the ones on screen.
/// </summary>
public class TopRowsRemovedTests
{
    private const int RowHeight = 50;

    private sealed class Row : SkiaDynamicDrawnCell
    {
        public Row()
        {
            HorizontalOptions = LayoutOptions.Fill;
            HeightRequest = RowHeight;
            BackgroundColor = DrawnUi.Draw.Colors.Red;
        }
    }

    private static readonly Dictionary<string, (Action<ObservableCollection<string>> Change, int Moved)> Changes = new()
    {
        ["the first two"] = (l =>
        {
            l.RemoveAt(0);
            l.RemoveAt(0);
        }, 0),
        ["the first and one above"] = (l =>
        {
            l.RemoveAt(0);
            l.RemoveAt(5);
        }, -1),
        ["the first and one below"] = (l =>
        {
            l.RemoveAt(0);
            l.RemoveAt(60);
        }, 0),
        ["the first, then a new first"] = (l =>
        {
            l.RemoveAt(0);
            l.Insert(0, "new");
        }, 0),
        ["the first, new ones, one above"] = (l =>
        {
            l.RemoveAt(0);
            l.Insert(0, "new");
            l.Insert(0, "newer");
            l.RemoveAt(5);
        }, -1),
    };

    public static TheoryData<string> Cases => new(Changes.Keys);

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_list_stays_drawn_and_in_place(string change)
    {
        var items = new ObservableCollection<string>(Enumerable.Range(0, 400).Select(i => "row " + i));
        var host = new HeadlessCanvasHost(300, 500, 1f, DrawnUi.Draw.Colors.Black);
        var scroll = new SkiaScroll
        {
            Orientation = ScrollOrientation.Vertical,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                Spacing = 0,
                MeasureItemsStrategy = MeasuringStrategy.MeasureVisible,
                RecyclingTemplate = RecyclingTemplate.Enabled,
                ItemsSource = items,
                ItemTemplate = new DataTemplate(() => new Row()),
            },
        };
        host.Canvas.Content = scroll;
        Settle(host);
        scroll.ScrollTo(0, -20 * RowHeight, 0, true);
        Settle(host);

        var seen = items[24];
        float Place() => items.IndexOf(seen) * RowHeight + scroll.ViewportOffsetY;
        var before = Place();
        var (apply, moved) = Changes[change];
        apply(items);
        for (var i = 0; i < 40; i++)
        {
            host.RenderFrame(16);
            Assert.True(host.NonBackgroundFraction(DrawnUi.Draw.Colors.Black) > 0.99, $"frame {i} is not fully drawn");
            Thread.Sleep(2);
        }

        Assert.Equal(before + moved * RowHeight, Place(), 1f);
    }

    private static void Settle(HeadlessCanvasHost host)
    {
        for (var i = 0; i < 40; i++)
        {
            host.RenderFrame(16);
            Thread.Sleep(2);
        }
    }
}