using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;
using Xunit.Abstractions;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A container with a composite role (Aria.RoleList...) is an arrow-key group: the arrows move keyboard focus between its
/// items by index, like a native list. Recycled cells that are not realized yet are scrolled in and focused, items the
/// pointer cannot use are skipped, a control that uses the key itself keeps it, no wrap at the ends, and the whole group
/// is one Tab stop (its current item and the controls inside that item).
/// </summary>
public class KeyboardListNavigationTests
{
    private readonly ITestOutputHelper _out;
    public KeyboardListNavigationTests(ITestOutputHelper o) { _out = o; }

    /// <summary>A recycled cell that is itself the node, with an inner remove button; "locked" items take no input.</summary>
    private class ItemCell : SkiaLayout
    {
        public SkiaButton Remove;

        public ItemCell()
        {
            HeightRequest = 40;
            HorizontalOptions = LayoutOptions.Fill;
            AccessibilityRole = Aria.RoleButton;
            AccessibilityCanInteract = true;
            Children = new List<SkiaControl>
            {
                new SkiaButton("x") { WidthRequest = 30, HeightRequest = 30, HorizontalOptions = LayoutOptions.End, AccessibilityRole = Aria.RoleButton }.Assign(out Remove),
            };
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            var text = BindingContext as string;
            AccessibilityLabel = text;
            InputTransparent = text?.EndsWith("locked") == true;
        }
    }

    private static (HeadlessCanvasHost host, SkiaScroll scroll, SkiaStack stack) TemplatedList(int count, Func<int, string> item = null)
    {
        var host = new HeadlessCanvasHost(300, 300, background: Colors.Black);
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        SkiaScroll scroll = null;
        SkiaStack stack = null;
        host.Canvas.Content = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                AccessibilityRole = Aria.RoleList,
                Spacing = 0,
                RecyclingTemplate = RecyclingTemplate.Enabled,
                MeasureItemsStrategy = MeasuringStrategy.MeasureFirst,
                ItemsSource = Enumerable.Range(0, count).Select(i => item?.Invoke(i) ?? $"item {i}").ToList(),
                ItemTemplate = new DataTemplate(() => new ItemCell()),
            }.Assign(out stack)
        }.Assign(out scroll);
        host.AdvanceFrames(4);
        return (host, scroll, stack);
    }

    private static SkiaControl Cell(SkiaStack stack, int index) => stack.ChildrenFactory.GetCellInUseOrNull(index);

    private static void Press(HeadlessCanvasHost host, InputKey key)
    {
        var focused = host.Canvas.AccessibilityManager.FocusedNode;
        Assert.True(SkiaAccessibilityManager.Key(focused, key), $"{key} was not used");
        host.AdvanceFrames(40); // scroll animation + focus at the frame end after the cell is drawn
    }

    private static string FocusedLabel(HeadlessCanvasHost host) => host.Canvas.AccessibilityManager.FocusedNode?.AccessibilityLabel;

    private static void AssertFocusedOnScreen(HeadlessCanvasHost host)
    {
        var node = host.Canvas.AccessibilityManager.FocusedNode;
        Assert.Same(node, host.Canvas.KeyboardFocusNode); // the ring follows
        var rect = node.GetAccessibilityPixelRect();
        Assert.True(rect.Top >= -0.5f && rect.Bottom <= 300.5f, $"focused item not in the viewport: {rect}");
    }

    private static void Focus(HeadlessCanvasHost host, ISkiaAccessibilityNode node) =>
        host.Canvas.AccessibilityManager.NotifyFocused(node);

    /// <summary>
    /// VoiceOver steps to the next element there is and tells the canvas once it stands there: the next row of a long list is
    /// an element by then, in both directions, and the unnamed list is no stop.
    /// </summary>
    [Fact]
    public void RecycledList_AReaderSteppingFromElementToElement_MeetsEveryRow()
    {
        var (host, _, stack) = TemplatedList(64);
        using var _ = host;
        stack.Spacing = 10; // a row scrolled just into view shows nothing of the next one
        host.AdvanceFrames(4);
        var manager = host.Canvas.AccessibilityManager;
        ISkiaAccessibilityNode at = null;

        void Step(int by)
        {
            var rows = manager.Snapshot.Where(n => n.Label?.StartsWith("item") == true).Select(n => n.Label).ToList();
            var next = at == null ? 0 : rows.IndexOf(at.AccessibilityLabel) + by;
            Assert.InRange(next, 0, rows.Count - 1);
            at = Cell(stack, int.Parse(rows[next][5..]));
            manager.NotifyReaderFocused(at);
            SkiaAccessibilityManager.ScrollIntoReach(at);
            host.AdvanceFrames(30);
        }
        Assert.Contains(manager.Snapshot, n => n.Role == Aria.RoleList && SkiaAccessibilityManager.IsSilentGroup(n));
        for (var i = 0; i < 64; i++)
        {
            Step(1);
            Assert.Equal($"item {i}", at.AccessibilityLabel);
            var rect = at.GetAccessibilityPixelRect();
            Assert.True(rect.Top >= -0.5f && rect.Bottom <= 300.5f, $"item {i} not in the viewport: {rect}");
        }

        for (var i = 62; i >= 0; i--)
        {
            Step(-1);
            Assert.Equal($"item {i}", at.AccessibilityLabel);
        }
    }

    [Fact]
    public void RecycledList_ArrowsWalkEveryItem_ScrollingUnrealizedCellsIn()
    {
        var (host, scroll, stack) = TemplatedList(64);
        using var _ = host;

        Focus(host, Cell(stack, 0));
        for (int i = 1; i <= 20; i++)
        {
            Press(host, InputKey.ArrowDown);
            Assert.Equal($"item {i}", FocusedLabel(host));
            AssertFocusedOnScreen(host);
        }
        _out.WriteLine($"offset after 20 downs: {scroll.ViewportOffsetY}");
        Assert.True(scroll.ViewportOffsetY < -500); // item 20 is at 800..840, far below the first screen

        Press(host, InputKey.End);
        Assert.Equal("item 63", FocusedLabel(host));
        AssertFocusedOnScreen(host);

        Press(host, InputKey.ArrowDown); // no wrap: the key is used, nothing moves
        Assert.Equal("item 63", FocusedLabel(host));

        Press(host, InputKey.ArrowUp);
        Assert.Equal("item 62", FocusedLabel(host));

        Press(host, InputKey.Home);
        Assert.Equal("item 0", FocusedLabel(host));
        AssertFocusedOnScreen(host);

        Press(host, InputKey.PageDown); // one viewport: 300 / 40 = 7 items
        Assert.Equal("item 7", FocusedLabel(host));
        AssertFocusedOnScreen(host);
    }

    /// <summary>
    /// The focus belongs to the item, not to its row. Scrolled away with the wheel, its row goes to another item: that one
    /// never has the focus (Enter would act on it), no neighbour takes it, nothing scrolls the list back, and the keys go
    /// on from the item.
    /// </summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)] // the web heads cannot know: they count on a reader
    [InlineData(1000, false)] // the default: the snapshot is up to a second behind
    [InlineData(1000, true)]
    public void RecycledList_FocusedItemScrolledAway_LosesTheFocus_AndTheKeysGoOnFromIt(int snapshotIntervalMs, bool reader)
    {
        var (host, scroll, stack) = TemplatedList(400);
        using var _ = host;
        Focus(host, Cell(stack, 0));
        Press(host, InputKey.ArrowDown);
        Press(host, InputKey.ArrowDown);
        Assert.Equal("item 2", FocusedLabel(host));
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = snapshotIntervalMs;
        host.Canvas.AccessibilityManager.IsScreenReaderRunning = () => reader;
        host.Canvas.AccessibilityManager.NotifyReaderFocused(host.Canvas.AccessibilityManager.FocusedNode);
        var readerSentTo = 0;
        host.Canvas.AccessibilityManager.ReaderRefocusRequested += _ => readerSentTo++;
        // as the web heads: an element whose node left the snapshot is dropped, which takes the focus off it
        host.Canvas.AccessibilityManager.Changed += () =>
        {
            var manager = host.Canvas.AccessibilityManager;
            if (reader && manager.FocusedNode is { } node && manager.Snapshot.All(n => n.Id != node.AccessibilityId))
                manager.NotifyFocused(null);
        };

        var row = Cell(stack, 2);
        var reused = false;
        for (var i = 0; i < 80; i++)
        {
            if (i < 25)
                host.Canvas.HandleDesktopWheel(150, 150, -120, 300, 300);
            var before = scroll.ViewportOffsetY;
            host.AdvanceFrames(1);
            Assert.True(FocusedLabel(host) is null or "item 2", $"frame {i}: the focus went to {FocusedLabel(host)}");
            var ring = host.Canvas.KeyboardFocusNode?.AccessibilityLabel;
            Assert.True(ring is null or "item 2", $"frame {i}: the ring went to {ring}");
            Assert.True(scroll.ViewportOffsetY <= before + 1, $"frame {i}: scrolled back from {before} to {scroll.ViewportOffsetY}");
            reused |= row.AccessibilityLabel != "item 2";
        }

        Assert.True(reused, "the row was never given to another item: this run proves nothing");
        Assert.True(scroll.ViewportOffsetY < -25 * 150 + 50, $"the wheel did not get its way: {scroll.ViewportOffsetY}");
        Assert.Null(FocusedLabel(host));
        Assert.Equal(0, readerSentTo);

        var stays = scroll.ViewportOffsetY;
        Assert.False(host.Canvas.HandleKeyboardNavigation(InputKey.Enter, false)); // nothing the user cannot see
        host.AdvanceFrames(5);
        Assert.Equal(stays, scroll.ViewportOffsetY);

        Assert.True(host.Canvas.HandleKeyboardNavigation(InputKey.ArrowDown, false));
        host.AdvanceFrames(60);
        Assert.Equal("item 3", FocusedLabel(host));
        AssertFocusedOnScreen(host);
    }

    /// <summary>After the focused item was scrolled away, Tab enters its list at a row on screen, not where the item was.</summary>
    [Theory]
    [InlineData(true)] // an arrow-key group
    [InlineData(false)] // a plain list, walked with Tab
    public void RecycledList_FocusedItemScrolledAway_TabTakesARowOnScreen(bool group)
    {
        var (host, scroll, stack) = TemplatedList(400);
        using var _ = host;
        if (!group)
            stack.AccessibilityRole = null;
        Focus(host, Cell(stack, 1));
        host.AdvanceFrames(5);
        for (var i = 0; i < 80; i++)
        {
            if (i < 25)
                host.Canvas.HandleDesktopWheel(150, 150, -120, 300, 300);
            host.AdvanceFrames(1);
        }

        var stays = scroll.ViewportOffsetY;
        host.Canvas.HandleKeyboardNavigation(InputKey.Tab, false);
        host.AdvanceFrames(40);
        AssertFocusedOnScreen(host);
        Assert.InRange(scroll.ViewportOffsetY, stays - 45, stays + 45); // at most the cut first row comes in whole

        // the focus is there now: the arrows go on from it, not from the item that was scrolled away
        var at = int.Parse(FocusedLabel(host).Split(' ')[1]);
        Assert.True(at > 50);
        if (group)
        {
            Press(host, InputKey.ArrowDown);
            Assert.Equal($"item {at + 1}", FocusedLabel(host));
        }
    }

    /// <summary>
    /// End or PageDown moves through a long list while the old row is already recycled: whatever has the focus after a
    /// frame, which Enter would activate, is the item the key left or the one it goes to, never one passed on the way.
    /// </summary>
    [Theory]
    [InlineData(InputKey.End)]
    [InlineData(InputKey.PageDown)]
    [InlineData(InputKey.Home)]
    public void RecycledList_KeyOnItsWay_NoPassedItemHasTheFocus(InputKey key)
    {
        var (host, scroll, stack) = TemplatedList(400);
        using var _ = host;
        Focus(host, Cell(stack, 2));
        host.AdvanceFrames(3);
        if (key == InputKey.Home)
            Press(host, InputKey.End);

        var from = FocusedLabel(host);
        Assert.True(host.Canvas.HandleKeyboardNavigation(key, false));
        var seen = new List<string>();
        for (var i = 0; i < 80; i++)
        {
            host.AdvanceFrames(1);
            seen.Add(FocusedLabel(host));
        }

        var target = seen[^1];
        Assert.NotNull(target);
        Assert.NotEqual(from, target);
        Assert.All(seen, label => Assert.True(label == null || label == from || label == target, $"{key}: {label} had the focus"));
        AssertFocusedOnScreen(host);
    }

    /// <summary>Rows added above, the focused item still on screen: the focus follows the item to its new row.</summary>
    [Fact]
    public void RecycledList_ItemsAddedAbove_TheFocusFollowsItsItem()
    {
        var (host, scroll, stack) = TemplatedList(64);
        using var _ = host;
        var items = new System.Collections.ObjectModel.ObservableCollection<string>(Enumerable.Range(0, 64).Select(i => $"item {i}"));
        stack.ItemsSource = items;
        host.AdvanceFrames(10);
        Focus(host, Cell(stack, 2));

        items.Insert(0, "new");
        host.AdvanceFrames(20);
        Assert.Equal("item 2", FocusedLabel(host));
        Press(host, InputKey.ArrowDown);
        Assert.Equal("item 3", FocusedLabel(host));
    }

    /// <summary>
    /// Fast key repeat: each press targets the next item before the previous scroll finished; focus ends exactly on the
    /// item pressed to and the list stays there. (On MAUI Windows a ScrollToIndex order left pending pulled the list back
    /// and rebound cells gave extra moves; both were seen only on the device, this checks the contract.)
    /// </summary>
    [Theory]
    [InlineData(64)]
    [InlineData(100000)] // windowed source, like the HelloMaui recycled list
    public void FastPresses_ListStaysOnTheFocusedItem(int count)
    {
        var (host, scroll, stack) = TemplatedList(count);
        using var _ = host;

        Focus(host, Cell(stack, 0));
        for (int i = 0; i < 15; i++)
        {
            Assert.True(SkiaAccessibilityManager.Key(host.Canvas.AccessibilityManager.FocusedNode, InputKey.ArrowDown));
            host.AdvanceFrames(1);
        }

        host.AdvanceFrames(200); // long settle: nothing may move the list afterwards
        Assert.Equal("item 15", FocusedLabel(host));
        AssertFocusedOnScreen(host);
    }

    [Fact]
    public void WindowedRecycledList_EndGoesToTheLastOfThousands()
    {
        var (host, scroll, stack) = TemplatedList(5000); // above WindowSourceThreshold: built-in source window
        using var _ = host;
        _out.WriteLine($"window: {stack.ItemsWindow?.WindowStart}..{stack.ItemsWindow?.WindowEnd}");

        Focus(host, Cell(stack, 0));
        Press(host, InputKey.End);
        host.AdvanceFrames(60);
        Assert.Equal("item 4999", FocusedLabel(host));
        AssertFocusedOnScreen(host);

        Press(host, InputKey.ArrowUp);
        Assert.Equal("item 4998", FocusedLabel(host));
    }

    [Fact]
    public void StackWithoutGroupRole_LeavesTheArrowsAlone()
    {
        using var host = new HeadlessCanvasHost(300, 300);
        SkiaButton first = null;
        host.Canvas.Content = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                Children =
                {
                    new SkiaButton("a") { WidthRequest = 100, HeightRequest = 40, AccessibilityRole = Aria.RoleButton }.Assign(out first),
                    new SkiaButton("b") { WidthRequest = 100, HeightRequest = 40, AccessibilityRole = Aria.RoleButton },
                }
            }
        };
        host.AdvanceFrames(4);

        Assert.False(SkiaAccessibilityManager.Key(first, InputKey.ArrowDown));
    }

    [Fact]
    public void Group_IsOneTabStop_TheCurrentItemAndItsInnerControls()
    {
        var (host, scroll, stack) = TemplatedList(20);
        using var _ = host;
        var manager = host.Canvas.AccessibilityManager;
        host.AdvanceFrames(2);

        List<ISkiaAccessibilityNode> Stops() => stack.ChildrenFactory.GetCellsInUse().Cast<ItemCell>()
            .SelectMany(c => new ISkiaAccessibilityNode[] { c, c.Remove })
            .Where(n => n.AccessibilityCanInteract && manager.IsTabStop(n)).ToList();

        var stops = Stops();
        var first = (ItemCell)Cell(stack, 0);
        Assert.Equal(2, stops.Count); // the first item and its remove button
        Assert.Contains(first, stops);
        Assert.Contains(first.Remove, stops);

        Focus(host, Cell(stack, 3)); // focus moved inside the group: the stop moves with it
        stops = Stops();
        Assert.Equal(2, stops.Count);
        Assert.Contains(Cell(stack, 3), stops);
    }

    [Fact]
    public void WrapGroup_UpDownMoveByARow()
    {
        using var host = new HeadlessCanvasHost(300, 400);
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        var tiles = new List<SkiaShape>();
        host.Canvas.Content = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaWrap
            {
                AccessibilityRole = Aria.RoleGrid,
                Spacing = 0,
                Children = Enumerable.Range(0, 12).Select(i => (SkiaControl)new SkiaShape
                {
                    WidthRequest = 100,
                    HeightRequest = 60,
                    BackgroundColor = Colors.DarkGray,
                    AccessibilityRole = Aria.RoleButton,
                    AccessibilityLabel = $"tile {i}",
                    AccessibilityCanInteract = true,
                }.Adapt(t => tiles.Add(t))).ToList()
            }
        };
        host.AdvanceFrames(4);

        // tiles per row as the wrap laid them out
        var row = tiles.Count(t => Math.Abs(t.GetAccessibilityPixelRect().Top - tiles[0].GetAccessibilityPixelRect().Top) < 1);
        _out.WriteLine($"tiles per row: {row}");
        Assert.True(row > 1);

        Focus(host, tiles[1]);
        Press(host, InputKey.ArrowDown);
        Assert.Equal($"tile {1 + row}", FocusedLabel(host));
        Press(host, InputKey.ArrowRight);
        Assert.Equal($"tile {2 + row}", FocusedLabel(host));
        Press(host, InputKey.ArrowUp);
        Assert.Equal("tile 2", FocusedLabel(host));
    }

    // Masonry Split 2, heights 100,20,20,100,100,20: col0 = #0 (0..100), #4 (100..200); col1 = #1, #2, #3, #5 stacked
    // (0..20, 20..40, 40..140, 140..160). Index + Split is rarely the tile underneath (#1 + 2 = #3 skips #2 below it).
    private static readonly int[] MasonryHeights = { 100, 20, 20, 100, 100, 20 };

    private class MasonryCell : SkiaShape
    {
        public MasonryCell()
        {
            BackgroundColor = Colors.DarkGray;
            HorizontalOptions = LayoutOptions.Fill;
            AccessibilityRole = Aria.RoleButton;
            AccessibilityCanInteract = true;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (BindingContext is int i)
            {
                HeightRequest = MasonryHeights[i % MasonryHeights.Length];
                AccessibilityLabel = $"tile {i}";
            }
        }
    }

    private static void WalkMasonry(HeadlessCanvasHost host, Func<int, ISkiaAccessibilityNode> tile)
    {
        Focus(host, tile(1));
        Press(host, InputKey.ArrowDown);
        Assert.Equal("tile 2", FocusedLabel(host)); // right below, not #3
        Press(host, InputKey.ArrowDown);
        Assert.Equal("tile 3", FocusedLabel(host));
        Press(host, InputKey.ArrowLeft);
        Assert.Equal("tile 0", FocusedLabel(host)); // middle 90: #0 (50) is nearer than #4 (150)
        Press(host, InputKey.ArrowDown);
        Assert.Equal("tile 4", FocusedLabel(host)); // index + Split would be #2, in the other column
        Press(host, InputKey.ArrowRight);
        Assert.Equal("tile 5", FocusedLabel(host)); // same middle, 150
        Press(host, InputKey.ArrowUp);
        Assert.Equal("tile 3", FocusedLabel(host));
        Press(host, InputKey.ArrowRight); // no column on the right: the key is used, nothing moves
        Assert.Equal("tile 3", FocusedLabel(host));
    }

    [Fact]
    public void MasonryChildren_ArrowsMoveToTheTileOnScreenThatWay()
    {
        using var host = new HeadlessCanvasHost(200, 400, scale: 1f);
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        var tiles = new List<MasonryCell>();
        host.Canvas.Content = new SkiaMasonry
        {
            AccessibilityRole = Aria.RoleGrid,
            Spacing = 0,
            Children = Enumerable.Range(0, 6).Select(i => (SkiaControl)new MasonryCell { BindingContext = i }.Adapt(t => tiles.Add(t))).ToList()
        };
        host.AdvanceFrames(4);

        WalkMasonry(host, i => tiles[i]);
    }

    [Fact]
    public void MasonryTemplated_ArrowsAndPageDownFollowTheColumn()
    {
        using var host = new HeadlessCanvasHost(200, 300, scale: 1f);
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        SkiaMasonry masonry = null;
        host.Canvas.Content = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaMasonry
            {
                AccessibilityRole = Aria.RoleGrid,
                Spacing = 0,
                RecyclingTemplate = RecyclingTemplate.Enabled,
                ItemsSource = Enumerable.Range(0, 60).ToList(),
                ItemTemplate = new DataTemplate(() => new MasonryCell()),
            }.Assign(out masonry)
        };
        host.AdvanceFrames(4);

        WalkMasonry(host, i => masonry.ChildrenFactory.GetCellInUseOrNull(i));

        // PageDown from #3 (col1, top 40): the last tile of col1 starting within one 300 px viewport below it
        var structure = masonry.GetStackStructure().GetChildren().Where(c => c != null).ToList();
        var from = structure.First(c => c.ControlIndex == 3).Destination.Top;
        var expected = structure.Where(c => c.Column == 1 && c.Destination.Top > from && c.Destination.Top <= from + 300)
            .OrderBy(c => c.Destination.Top).Last().ControlIndex;
        Press(host, InputKey.PageDown);
        Assert.Equal($"tile {expected}", FocusedLabel(host));
        AssertFocusedOnScreen(host);
    }

    [Fact]
    public void ItemsThatCannotTakeInput_AreSkipped()
    {
        var (host, scroll, stack) = TemplatedList(20, i => i is 3 or 4 ? $"item {i} locked" : $"item {i}");
        using var _ = host;

        Focus(host, Cell(stack, 2));
        Press(host, InputKey.ArrowDown);
        Assert.Equal("item 5", FocusedLabel(host));
        Press(host, InputKey.ArrowUp);
        Assert.Equal("item 2", FocusedLabel(host));
    }

    [Fact]
    public void FromTheInnerButton_ArrowGoesToTheNextCell_NotItsButton()
    {
        var (host, scroll, stack) = TemplatedList(20);
        using var _ = host;

        var remove = ((ItemCell)Cell(stack, 1)).Remove;
        Focus(host, remove);
        Press(host, InputKey.ArrowDown);
        Assert.Same(Cell(stack, 2), host.Canvas.AccessibilityManager.FocusedNode);
    }

    [Fact]
    public void ControlThatUsesTheKey_KeepsIt()
    {
        using var host = new HeadlessCanvasHost(300, 300);
        SkiaSlider slider = null;
        host.Canvas.Content = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                AccessibilityRole = Aria.RoleList,
                Children =
                {
                    new SkiaSlider { WidthRequest = 200, HeightRequest = 40, Min = 0, Max = 10, Step = 1, End = 5 }.Assign(out slider),
                    new SkiaButton("next") { WidthRequest = 100, HeightRequest = 40, AccessibilityRole = Aria.RoleButton },
                }
            }
        };
        host.AdvanceFrames(4);

        Focus(host, slider);
        Press(host, InputKey.ArrowDown);
        Assert.Equal(4, slider.End);
        Assert.Same(slider, host.Canvas.AccessibilityManager.FocusedNode);
    }

    [Fact]
    public void PlainStackOfCards_BehavesTheSame()
    {
        using var host = new HeadlessCanvasHost(300, 300);
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        var cards = new List<SkiaShape>();
        host.Canvas.Content = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                AccessibilityRole = Aria.RoleList,
                Spacing = 10,
                Children = Enumerable.Range(0, 12).Select(i => (SkiaControl)new SkiaShape
                {
                    HeightRequest = 80,
                    HorizontalOptions = LayoutOptions.Fill,
                    BackgroundColor = Colors.DarkGray,
                    AccessibilityRole = Aria.RoleButton,
                    AccessibilityLabel = $"card {i}",
                    AccessibilityCanInteract = true,
                }.Adapt(c => cards.Add(c))).ToList()
            }
        };
        host.AdvanceFrames(4);

        Focus(host, cards[0]);
        for (int i = 1; i < 12; i++)
        {
            Press(host, InputKey.ArrowDown);
            Assert.Equal($"card {i}", FocusedLabel(host));
            AssertFocusedOnScreen(host);
        }
    }
}
