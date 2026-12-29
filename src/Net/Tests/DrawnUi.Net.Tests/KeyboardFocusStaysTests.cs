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
/// The keyboard focus stays with what the user works on: Back returns it to the row that opened the page, a picker opens
/// on the chosen item and gives it back, a row with fresh data keeps it, and Enter right after End goes to the last row.
/// </summary>
[Collection("GlobalKeyboard")]
public class KeyboardFocusStaysTests
{
    private sealed class Row : SkiaDynamicDrawnCell
    {
        public Row(Action<string> tapped)
        {
            HeightRequest = 60;
            HorizontalOptions = LayoutOptions.Fill;
            AccessibilityRole = Aria.RoleButton;
            this.OnTapped(_ => tapped(AccessibilityLabel));
        }

        protected override void SetContent(object ctx)
        {
            base.SetContent(ctx);
            if (ctx is Item item)
                AccessibilityLabel = item.Name;
        }
    }

    private sealed class Item(string name)
    {
        public string Name => name;
    }

    private static HeadlessCanvasHost Host(SkiaControl content)
    {
        var host = new HeadlessCanvasHost(360, 600);
        host.Canvas.Gestures = GesturesMode.Enabled;
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        host.Canvas.Content = content;
        Settle(host);
        return host;
    }

    private static void Settle(HeadlessCanvasHost host, int frames = 40)
    {
        for (var i = 0; i < frames; i++)
        {
            host.AdvanceFrames(1);
            Thread.Sleep(2);
        }
    }

    private static void Press(HeadlessCanvasHost host, InputKey key)
    {
        if (host.Canvas.HandleKeyboardNavigation(key, false))
            KeyboardManager.MarkKeyHandled(key);
        KeyboardManager.KeyboardPressed(key);
        KeyboardManager.KeyboardReleased(key);
    }

    private static string? Focus(HeadlessCanvasHost host) => host.Canvas.KeyboardFocusNode?.AccessibilityLabel;

    private static SkiaControl? Find(SkiaControl root, string label)
    {
        if (root.AccessibilityLabel == label && root.WasInLastFrame())
            return root;
        return root.Views.Select(view => Find(view, label)).LastOrDefault(found => found != null);
    }

    private static SkiaScroll List(IList<Item> items, MeasuringStrategy strategy, string? role, Action<string> tapped) => new()
    {
        HorizontalOptions = LayoutOptions.Fill,
        VerticalOptions = LayoutOptions.Fill,
        Content = new SkiaStack
        {
            Spacing = 0,
            AccessibilityRole = role,
            RecyclingTemplate = RecyclingTemplate.Enabled,
            MeasureItemsStrategy = strategy,
            ItemsSource = (System.Collections.IList)items,
            ItemTemplate = new DataTemplate(() => new Row(tapped)),
        }
    };

    private static ObservableCollection<Item> Items(int count) => new(Enumerable.Range(0, count).Select(i => new Item($"Row {i}")));

    [Theory]
    [InlineData(MeasuringStrategy.MeasureAll, 1)]
    [InlineData(MeasuringStrategy.MeasureFirst, 1)]
    [InlineData(MeasuringStrategy.MeasureVisible, 1)]
    [InlineData(MeasuringStrategy.MeasureFirst, 2)] // home from the second page
    public void Back_returns_to_the_row_that_opened_the_page(MeasuringStrategy strategy, int pages)
    {
        var shell = new SkiaShell { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill };
        var list = List(Items(60), strategy, null, row => { _ = shell.GoToAsync("page"); });
        shell.Routes["page"] = args => new SkiaStack
        {
            Children =
            {
                new SkiaButton("Next") { HeightRequest = 40 }.WithAccessibilityButton("Next").OnTapped(me => { _ = shell.GoToAsync("page"); }),
                new SkiaButton("Home") { HeightRequest = 40 }.WithAccessibilityButton("Home button").OnTapped(me => { _ = shell.PopToRootAsync(); }),
            }
        };
        shell.RootContent = list;
        using var host = Host(shell);
        list.ScrollTo(0, -1200, 0, false);
        Settle(host);
        var row = Find(shell, "Row 24");
        host.Canvas.SetAccessibilityFocus(row);
        Settle(host);
        Press(host, InputKey.Tab); // the keyboard is in use from here
        Settle(host);
        var opener = Focus(host);
        Assert.StartsWith("Row", opener);
        var offset = list.ViewportOffsetY;

        for (var i = 0; i < pages; i++)
        {
            Press(host, InputKey.Enter);
            Settle(host);
            if (i < pages - 1)
            {
                host.Canvas.SetAccessibilityFocus(Find(shell, "Next"));
                Settle(host);
            }
        }

        host.Canvas.SetAccessibilityFocus(Find(shell, "Home button"));
        Settle(host);
        Assert.Equal("Home button", Focus(host));
        Press(host, InputKey.Enter);
        Settle(host);

        Assert.False(shell.CanGoBack);
        Assert.Equal(opener, Focus(host));
        Assert.Equal(offset, list.ViewportOffsetY, 1.0);
    }

    [Theory]
    [InlineData(InputKey.Enter)]
    [InlineData(InputKey.Space)]
    public void Picker_opens_on_the_chosen_item_and_gets_the_focus_back(InputKey key)
    {
        SkiaPicker? picker = null;
        using var host = Host(new SkiaStack
        {
            Padding = new Thickness(20),
            Children =
            {
                new SkiaPicker
                {
                    Items = Enumerable.Range(0, 20).Select(i => $"City {i}").ToList(),
                    SelectedIndex = 12,
                    HorizontalOptions = LayoutOptions.Fill,
                }.WithAccessibilityButton("Destination").Assign(out picker),
                new SkiaButton("Book") { HeightRequest = 40 }.WithAccessibilityButton("Book"),
            }
        });

        Press(host, InputKey.Tab);
        Settle(host);
        Assert.Equal("Destination", Focus(host));

        Press(host, key);
        Settle(host);
        Assert.True(host.Canvas.HasPopupWindows);
        Assert.Equal("City 12", Focus(host));

        Press(host, InputKey.ArrowDown);
        Settle(host);
        Press(host, key);
        Settle(host);
        Assert.False(host.Canvas.HasPopupWindows);
        Assert.Equal(13, picker!.SelectedIndex);
        Assert.Equal("Destination", Focus(host));
    }

    [Theory]
    [InlineData(MeasuringStrategy.MeasureAll)]
    [InlineData(MeasuringStrategy.MeasureFirst)]
    [InlineData(MeasuringStrategy.MeasureVisible)]
    public void A_replaced_item_keeps_the_focus_on_its_row(MeasuringStrategy strategy)
    {
        var items = Items(30);
        using var host = Host(List(items, strategy, Aria.RoleList, _ => { }));
        Press(host, InputKey.Tab);
        Settle(host);
        for (var i = 0; i < 3; i++)
        {
            Press(host, InputKey.ArrowDown);
            Settle(host);
        }
        Assert.Equal("Row 3", Focus(host));

        for (var i = 0; i < 2; i++)
        {
            items[3] = new Item($"Fresh {i}");
            Settle(host);
            Assert.Equal($"Fresh {i}", Focus(host));
        }

        Press(host, InputKey.ArrowDown);
        Settle(host);
        Assert.Equal("Row 4", Focus(host));
    }

    [Theory]
    [InlineData(24, 0)]
    [InlineData(24, 2)]
    [InlineData(1000, 0)]
    [InlineData(1000, 4)]
    [InlineData(1000, 8)]
    public void Enter_right_after_End_opens_the_last_row(int count, int framesBetween)
    {
        var opened = new List<string>();
        using var host = Host(List(Items(count), MeasuringStrategy.MeasureFirst, Aria.RoleList, opened.Add));
        Press(host, InputKey.Tab);
        Settle(host);

        Press(host, InputKey.End);
        Settle(host, framesBetween);
        Press(host, InputKey.Enter);
        Settle(host, 90);

        Assert.Equal(new[] { $"Row {count - 1}" }, opened);
        Assert.Equal($"Row {count - 1}", Focus(host));
    }
}
