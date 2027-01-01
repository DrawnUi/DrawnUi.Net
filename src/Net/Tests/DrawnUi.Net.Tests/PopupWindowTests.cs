using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// Popup windows (OpenPopupWindow, the API of DrawnUI for Rust): a menu opens at a point or below a control, flips
/// where the canvas ends, takes the input over it, and closes with a press outside (that press goes nowhere), Escape
/// or from code.
/// </summary>
[Collection("Tooltips")] // Escape goes through the static KeyboardManager
public class PopupWindowTests
{
    const int W = 400, H = 400;

    static SkiaControl Menu(List<string> picked, params string[] items) => new SkiaStack
    {
        WidthRequest = 120,
        Spacing = 0,
        HorizontalOptions = LayoutOptions.Start,
        BackgroundColor = Colors.DarkGray,
        Children = items.Select(text => (SkiaControl)new SkiaLayer
        {
            HeightRequest = 30,
            HorizontalOptions = LayoutOptions.Fill,
            Children = { new SkiaLabel(text) },
        }.OnHovered((me, on) => me.BackgroundColor = on ? Colors.Gray : Colors.Transparent).OnTapped(me => picked.Add(text))).ToList(),
    };

    static HeadlessCanvasHost Scene(out SkiaShape button, out List<string> tapped)
    {
        var list = new List<string>();
        tapped = list;
        var host = new HeadlessCanvasHost(W, H);
        host.Canvas.Content = new SkiaLayer
        {
            VerticalOptions = LayoutOptions.Fill,
            Children = new List<SkiaControl>
            {
                new SkiaShape { BackgroundColor = Colors.Gray, HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill }
                    .OnTapped(me => list.Add("background")),
                new SkiaShape { WidthRequest = 100, HeightRequest = 40, Margin = new Thickness(20, 20, 0, 0), BackgroundColor = Colors.Blue }
                    .Assign(out button),
            },
        };
        host.AdvanceFrames(3);
        return host;
    }

    static void Tap(HeadlessCanvasHost host, float x, float y)
    {
        host.Canvas.HandleDesktopPointerDown(x, y, W, H);
        host.Canvas.HandleDesktopPointerUp(x, y, W, H);
        host.AdvanceFrames(2);
    }

    [Fact]
    public void OpensAtThePoint_ItemTapPicks_NothingBelowGetsIt()
    {
        using var host = Scene(out _, out var tapped);
        var picked = new List<string>();

        var id = host.Canvas.OpenPopupWindow(Menu(picked, "Cut", "Copy", "Paste"), new SKPoint(150, 150));
        host.AdvanceFrames(3);

        Assert.True(host.Canvas.IsPopupWindowOpen(id));
        var root = host.Canvas.TopPopupWindow;
        var box = root.HitBoxAuto;
        Assert.Equal(150, box.Left, 1.5);
        Assert.Equal(150, box.Top, 1.5);

        Tap(host, 160, 150 + 45); // the second item
        Assert.Equal(new[] { "Copy" }, picked);
        Assert.Empty(tapped); // the background under the menu got nothing
    }

    [Fact]
    public void FlipsWhereTheCanvasEnds()
    {
        using var host = Scene(out _, out _);
        host.Canvas.OpenPopupWindow(Menu(new List<string>(), "A", "B", "C"), new SKPoint(380, 380));
        host.AdvanceFrames(3);

        var box = host.Canvas.TopPopupWindow.HitBoxAuto;
        Assert.Equal(380 - 120, box.Left, 1.5); // to the left of the point
        Assert.Equal(380 - 90, box.Top, 1.5); // above it
    }

    [Fact]
    public void PressOutside_Closes_AndThatPressGoesNowhere()
    {
        using var host = Scene(out _, out var tapped);
        var id = host.Canvas.OpenPopupWindow(Menu(new List<string>(), "A", "B"), new SKPoint(150, 150));
        host.AdvanceFrames(3);

        Tap(host, 50, 300);
        Assert.False(host.Canvas.IsPopupWindowOpen(id));
        Assert.Empty(tapped);

        Tap(host, 50, 300); // the next press works again
        Assert.Equal(new[] { "background" }, tapped);
    }

    [Theory]
    [InlineData(AppoMobi.Gestures.PointerDeviceType.Mouse, 1)] // a right click elsewhere: the next menu opens there
    [InlineData(AppoMobi.Gestures.PointerDeviceType.Touch, 0)] // a finger held down only closes the open one
    public void ContextMenuRequestOfThePressThatClosedAMenu(AppoMobi.Gestures.PointerDeviceType device, int expected)
    {
        using var host = Scene(out _, out var tapped);
        var requests = 0;
        ((SkiaControl)host.Canvas.Content).ContextMenu = (_, _) =>
        {
            requests++;
            return true;
        };
        var id = host.Canvas.OpenPopupWindow(Menu(new List<string>(), "A", "B"), new SKPoint(150, 150));
        host.AdvanceFrames(3);

        Tap(host, 50, 300);
        host.Canvas.HandleDesktopContextMenu(50, 300, W, H, device);

        Assert.False(host.Canvas.IsPopupWindowOpen(id));
        Assert.Equal(expected, requests);
        Assert.Empty(tapped);
    }

    [Fact]
    public void EscapeCloses()
    {
        using var host = Scene(out _, out _);
        var id = host.Canvas.OpenPopupWindow(Menu(new List<string>(), "A"), new SKPoint(150, 150));
        host.AdvanceFrames(2);

        var handled = new List<(bool Handled, bool Open)>();
        void OnDown(object sender, InputKey key) => handled.Add((KeyboardManager.IsKeyHandled, host.Canvas.IsPopupWindowOpen(id)));
        KeyboardManager.KeyDown += OnDown;
        try
        {
            KeyboardManager.KeyboardPressed(InputKey.Escape); // closes it: the app's KeyDown hears a used key
            KeyboardManager.KeyboardReleased(InputKey.Escape);
            host.AdvanceFrames(2);
            KeyboardManager.KeyboardPressed(InputKey.Escape); // nothing to close: the app's key
            KeyboardManager.KeyboardReleased(InputKey.Escape);
        }
        finally
        {
            KeyboardManager.KeyDown -= OnDown;
        }

        Assert.False(host.Canvas.IsPopupWindowOpen(id));
        Assert.Equal(new[] { (true, false), (false, false) }, handled);
    }

    [Fact]
    public void Dropdown_OpensBelowItsControl()
    {
        using var host = Scene(out var button, out _);
        host.Canvas.OpenPopupWindow(Menu(new List<string>(), "A", "B"), button);
        host.AdvanceFrames(3);

        var box = host.Canvas.TopPopupWindow.HitBoxAuto;
        Assert.Equal(button.HitBoxAuto.Left, box.Left, 1.5);
        Assert.Equal(button.HitBoxAuto.Bottom, box.Top, 1.5);
    }

    [Fact]
    public void WheelOutside_Closes()
    {
        using var host = Scene(out _, out _);
        var id = host.Canvas.OpenPopupWindow(Menu(new List<string>(), "A", "B"), new SKPoint(150, 150));
        host.AdvanceFrames(2);

        host.Canvas.HandleDesktopWheel(50, 350, -120, W, H);
        host.AdvanceFrames(2);
        Assert.False(host.Canvas.IsPopupWindowOpen(id));
    }

    [Fact]
    public void WheelOverAScrollThatWasScrolling_Closes()
    {
        using var host = new HeadlessCanvasHost(W, H);
        host.Canvas.Content = new SkiaScroll
        {
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                Children = Enumerable.Range(0, 40).Select(i => (SkiaControl)new SkiaShape { HeightRequest = 50, HorizontalOptions = LayoutOptions.Fill, BackgroundColor = Colors.Gray }).ToList(),
            },
        };
        host.AdvanceFrames(3);
        host.Canvas.HandleDesktopWheel(200, 200, -120, W, H); // the scroll owns the wheel gesture now
        host.AdvanceFrames(10);

        var id = host.Canvas.OpenPopupWindow(Menu(new List<string>(), "A", "B"), new SKPoint(150, 150));
        host.AdvanceFrames(2);
        host.Canvas.HandleDesktopWheel(50, 350, -120, W, H);
        host.AdvanceFrames(2);

        Assert.False(host.Canvas.IsPopupWindowOpen(id));
    }

    [Fact]
    public void WindowDeactivated_ClosesPopupsAndTooltip()
    {
        using var host = Scene(out _, out _);
        var id = host.Canvas.OpenPopupWindow(Menu(new List<string>(), "A"), new SKPoint(150, 150));
        host.AdvanceFrames(2);

        host.Canvas.OnWindowDeactivated();
        host.AdvanceFrames(2);
        Assert.False(host.Canvas.IsPopupWindowOpen(id));
    }

    /// <summary>
    /// A submenu (Beside) from the third line of a menu at <paramref name="menuX"/>: the boxes of both, on the canvas
    /// or in windows of their own.
    /// </summary>
    static (SKRect Menu, SKRect Line, SKRect Sub) OpenSubmenu(float menuX, float menuY, int lines, bool byPoint = false,
        bool beside = true, FakeHost windows = null, float width = 120)
    {
        using var host = Scene(out _, out _);
        host.Canvas.PopupWindowHost = windows;
        var menu = Menu(new List<string>(), "New", "Open", "Recent");
        host.Canvas.OpenPopupWindow(menu, new SKPoint(menuX, menuY));
        host.AdvanceFrames(3);

        var line = menu.Views[2];
        var at = line.GetAccessibilityPixelRect();
        var sub = Menu(new List<string>(), Enumerable.Range(1, lines).Select(i => $"File {i}").ToArray());
        sub.WidthRequest = width;
        host.Canvas.OpenPopupWindow(sub, byPoint ? new SKPoint(at.Right, at.Top) : line, new PopupWindowOptions
        {
            Beside = beside,
        });
        host.AdvanceFrames(3);
        return (menu.GetAccessibilityPixelRect(), at, sub.GetAccessibilityPixelRect());
    }

    [Theory]
    [InlineData(50, false, true)]  // room on the right
    [InlineData(50, true, true)]
    [InlineData(250, false, false)] // none on the right: the other side of the menu
    [InlineData(250, true, false)]
    public void Beside_OpensNextToTheParentMenu_AndNeverOverIt(float menuX, bool byPoint, bool right)
    {
        var (menu, line, sub) = OpenSubmenu(menuX, 100, 3, byPoint);

        Assert.Equal(right ? menu.Right : menu.Left - sub.Width, sub.Left, 1.5);
        Assert.Equal(line.Top, sub.Top, 1.5);
    }

    [Fact]
    public void Beside_NearTheBottom_MovesUpOnlyAsFarAsNeeded()
    {
        var (menu, _, sub) = OpenSubmenu(50, 250, 5); // the line at 310, 150 tall, the canvas ends at 400

        Assert.Equal(menu.Right, sub.Left, 1.5);
        Assert.Equal(H, sub.Bottom, 1.5);
    }

    [Theory]
    [InlineData(600, true)]  // the screen goes on past the canvas
    [InlineData(0, false)]
    public void Beside_InItsOwnWindow_UsesTheScreen(float past, bool right)
    {
        var (menu, line, sub) = OpenSubmenu(250, 100, 3, windows: new FakeHost { Screen = new SKRect(-200, -200, W + past, H) });

        Assert.Equal(250, menu.Left, 1.5);
        Assert.Equal(160, line.Top, 1.5);
        Assert.Equal(right ? menu.Right : menu.Left - sub.Width, sub.Left, 1.5);
        Assert.Equal(line.Top, sub.Top, 1.5);
    }

    /// <summary>The page behind draws on while an open menu, in a window of its own, does not change.</summary>
    [Fact]
    public void OwnWindow_MenuStaysInTheAccessibilityLayer_WhileOnlyThePageRedraws()
    {
        using var host = Scene(out var button, out _);
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        host.Canvas.PopupWindowHost = new FakeHost();
        var menu = Menu(new List<string>(), "New", "Open");
        foreach (var line in menu.Views)
        {
            line.AccessibilityRole = Aria.RoleMenuItem;
            line.AccessibilityLabel = "line";
        }
        host.Canvas.OpenPopupWindow(menu, new SKPoint(150, 150));
        host.AdvanceFrames(3);
        Assert.Equal(2, host.Canvas.AccessibilityManager.Snapshot.Count(n => n.Label == "line"));

        for (var i = 0; i < 5; i++)
        {
            button.BackgroundColor = i % 2 == 0 ? Colors.Red : Colors.Green;
            host.AdvanceFrames(2);
            var lines = host.Canvas.AccessibilityManager.Snapshot.Where(n => n.Label == "line").ToList();
            Assert.Equal(2, lines.Count);
            Assert.All(lines, n => Assert.True(n.Rect.Left is > 148 and < 152 && n.Rect.Width > 100, $"{n.Rect}"));
        }

        // a submenu that draws again and again leaves the lines of its menu where they are
        var sub = Menu(new List<string>(), "File 1");
        host.Canvas.OpenPopupWindow(sub, menu.Views[1]);
        for (var i = 0; i < 5; i++)
        {
            sub.BackgroundColor = i % 2 == 0 ? Colors.Red : Colors.Green;
            host.AdvanceFrames(2);
            Assert.Equal(180, menu.Views[1].GetAccessibilityPixelRect().Top, 1.5);
            Assert.Equal(210, sub.GetAccessibilityPixelRect().Top, 1.5); // below its line, never somewhere else
        }
    }

    [Theory]
    [InlineData(50, 240, 160)] // 230 right of the menu, 50 left: right, pushed in from the canvas edge
    [InlineData(250, 260, 0)]  // 30 right of the menu, 250 left: left, pushed in
    public void Beside_NoRoomOnEitherSide_TakesTheRoomierOne_AndStaysInside(float menuX, float width, float left)
    {
        var (_, _, sub) = OpenSubmenu(menuX, 100, 3, width: width);

        Assert.Equal(left, sub.Left, 1.5);
        Assert.Equal(width, sub.Width, 1.5);
    }

    [Fact]
    public void WithoutBeside_ASubmenuOpensBelowItsLine()
    {
        var (_, line, sub) = OpenSubmenu(50, 100, 3, beside: false);

        Assert.Equal(line.Left, sub.Left, 1.5);
        Assert.Equal(line.Bottom, sub.Top, 1.5);
    }

    sealed class FakeHost : IPopupWindowHost
    {
        public SKRect Screen = new(-200, -200, W + 600, H + 600);
        public readonly List<(PopupId Id, SKRect Rect)> Shown = new();
        public readonly List<PopupId> Hidden = new();
        public SKRect ScreenBounds() => Screen;
        public SKBitmap Last;
        public void ShowPopup(PopupId id, SKImage image, SKRect canvasRect)
        {
            Last?.Dispose();
            Last = SKBitmap.FromImage(image);
            image.Dispose();
            Shown.Add((id, canvasRect));
        }
        public void HidePopup(PopupId id) => Hidden.Add(id);
    }

    /// <summary>
    /// A popup in a window of its own keeps room for what its content draws outside its box (a shadow): the box stays
    /// at the anchor, the window reaches that much further out and holds the shadow.
    /// </summary>
    [Fact]
    public void OwnWindow_KeepsRoomForTheShadow_BoxStaysAtTheAnchor()
    {
        using var host = Scene(out _, out _);
        var windows = new FakeHost();
        host.Canvas.PopupWindowHost = windows;
        var menu = new SkiaShape
        {
            WidthRequest = 120,
            HeightRequest = 90,
            BackgroundColor = Colors.DarkGray,
            Shadows = new List<SkiaShadow> { new SkiaShadow { Blur = 12, Y = 4, Opacity = 0.6, Color = Colors.Black } },
        };
        host.Canvas.OpenPopupWindow(menu, new SKPoint(200, 150));
        host.AdvanceFrames(3);

        Assert.NotEmpty(windows.Shown);
        var window = windows.Shown[^1].Rect;
        var box = menu.GetAccessibilityPixelRect();
        Assert.Equal(200, box.Left, 1.5);
        Assert.Equal(150, box.Top, 1.5);
        Assert.True(window.Left < box.Left - 4 && window.Top < box.Top - 4 && window.Right > box.Right + 4 && window.Bottom > box.Bottom + 4,
            $"no room for the shadow: window {window}, box {box}");

        // the shadow is in the picture, under the box
        var below = windows.Last.GetPixel((int)(box.MidX - window.Left), (int)(box.Bottom + 4 - window.Top));
        Assert.True(below.Alpha > 0, "the shadow under the box is not in the window's picture");
        Assert.Equal(0, windows.Last.GetPixel(0, 0).Alpha); // the room's far corner stays clear
    }

    [Fact]
    public void OwnWindow_PastTheCanvasEdge_TakesClicks_RedrawsOnHover_HidesOnClose()
    {
        using var host = Scene(out _, out var tapped);
        var windows = new FakeHost();
        host.Canvas.PopupWindowHost = windows;
        var picked = new List<string>();
        SkiaControl first = null;
        var menu = Menu(picked, "Cut", "Copy", "Paste");
        var id = host.Canvas.OpenPopupWindow(menu, new SKPoint(350, 380));
        host.AdvanceFrames(3);

        // placed inside the screen, not the canvas: past its right and bottom edges
        Assert.NotEmpty(windows.Shown);
        var rect = windows.Shown[^1].Rect;
        var room = menu.AggregatedEffectsMarginPixels; // the window keeps room around the box for what it draws outside
        Assert.Equal(350, rect.Left + room.Left, 1.5);
        Assert.Equal(380, rect.Top + room.Top, 1.5);
        Assert.True(rect.Right > W && rect.Bottom > H);

        // nothing changed: no new picture
        var count = windows.Shown.Count;
        host.AdvanceFrames(3);
        Assert.Equal(count, windows.Shown.Count);

        // the mouse over an item changes its look: the window gets a new picture
        host.Canvas.HandleDesktopPointerMove(360, 380 + 15, false, W, H);
        host.AdvanceFrames(3);
        Assert.True(windows.Shown.Count > count, "no new picture after a hover change");

        // a click in its window comes back at the canvas point, beyond the canvas
        host.Canvas.HandleDesktopPointerDown(360, 380 + 45, W, H);
        host.Canvas.HandleDesktopPointerUp(360, 380 + 45, W, H);
        host.AdvanceFrames(3);
        Assert.Equal(new[] { "Copy" }, picked);
        Assert.Empty(tapped);

        host.Canvas.ClosePopupWindow(id);
        host.AdvanceFrames(2);
        Assert.Contains(id, windows.Hidden);
    }

    [Fact]
    public void Keyboard_KeyDownReportsTheKeysTheCanvasUsed()
    {
        using var host = MenuScene(new List<string>(), out _, out _);
        var seen = new List<(InputKey Key, bool Handled)>();
        void OnDown(object sender, InputKey key) => seen.Add((key, KeyboardManager.IsKeyHandled));
        KeyboardManager.KeyDown += OnDown;
        try
        {
            Key(host, InputKey.KeyA); // nothing used it
            Key(host, InputKey.Tab); // moved the focus to the title
            Key(host, InputKey.Enter); // opened its menu
            Key(host, InputKey.ArrowDown); // moved inside the menu

            // used and released before its KeyDown came: the next press of that key is not reported as used
            host.Canvas.HandleKeyboardNavigation(InputKey.ArrowDown, false);
            KeyboardManager.KeyboardReleased(InputKey.ArrowDown);
            KeyboardManager.KeyboardPressed(InputKey.ArrowDown);
            KeyboardManager.KeyboardReleased(InputKey.ArrowDown);
        }
        finally
        {
            KeyboardManager.KeyDown -= OnDown;
        }

        Assert.Equal(new[]
        {
            (InputKey.KeyA, false), (InputKey.Tab, true), (InputKey.Enter, true), (InputKey.ArrowDown, true), (InputKey.ArrowDown, false),
        }, seen);
        Assert.False(KeyboardManager.IsKeyHandled);
    }

    [Fact]
    public void Keyboard_AppFocusWhenAMenuCloses_WinsOverTheReturnToItsTitle()
    {
        using var host = MenuScene(new List<string>(), out _, out var after);
        host.Canvas.PopupWindowClosed += (_, _) => host.Canvas.SetAccessibilityFocus(after);

        Key(host, InputKey.Tab);
        Key(host, InputKey.Enter);
        Assert.True(host.Canvas.HasPopupWindows);

        Key(host, InputKey.Escape);
        Assert.False(host.Canvas.HasPopupWindows);
        Assert.Equal("After", (host.Canvas.AccessibilityManager.FocusedNode as SkiaControl)?.AccessibilityLabel);
    }

    /// <summary>A menu line whose action puts the keyboard on another control (the one it acts on) and closes the menu:
    /// the focus stays where the app put it, never back on the menu's title (drawnui-cross 6ct, as DrawnUI for Rust).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Keyboard_AppFocusFromAMenuLine_StaysWhereTheAppPutIt(bool accessibilityFocus)
    {
        SkiaShape after = null;
        SkiaEditor field = null;
        using var host = MenuScene(new List<string>(), out _, out after, lineAction: line =>
        {
            if (line == "Open")
            {
                if (accessibilityFocus)
                    after.Superview.SetAccessibilityFocus(after);
                else
                    field.Superview.FocusedChild = field; // a field the line acts on takes the keyboard
            }
        });
        if (!accessibilityFocus)
        {
            ((SkiaLayout)host.Canvas.Content).AddSubView(new SkiaEditor { WidthRequest = 120, HeightRequest = 30, AccessibilityLabel = "Field" }.Assign(out field));
            host.AdvanceFrames(4);
        }
        var expected = accessibilityFocus ? "After" : "Field";

        Key(host, InputKey.Tab);
        Key(host, InputKey.Enter); // File opens, New lit
        Assert.True(host.Canvas.HasPopupWindows);
        Key(host, InputKey.ArrowDown); // Open
        Key(host, InputKey.Enter); // picks Open: its action focuses After, then the menu closes
        Assert.False(host.Canvas.HasPopupWindows);
        for (var i = 0; i < 10; i++)
            host.RenderFrame(16);
        Assert.Equal(expected, (host.Canvas.AccessibilityManager.FocusedNode as SkiaControl)?.AccessibilityLabel);
    }

    /// <summary>A menu bar title that opens a menu (a panel whose stack holds the lines, role menu), as the Hello apps.</summary>
    static HeadlessCanvasHost MenuScene(List<string> picked, out SkiaShape title, out SkiaShape after, Func<PopupId> opened = null, Action<string> lineAction = null)
    {
        var host = new HeadlessCanvasHost(W, H);
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        SkiaShape Line(string text) => new SkiaShape
        {
            HeightRequest = 30,
            HorizontalOptions = LayoutOptions.Fill,
            AccessibilityRole = Aria.RoleMenuItem,
            AccessibilityCanInteract = true,
            AccessibilityLabel = text,
        }.OnTapped(me => { picked.Add(text); lineAction?.Invoke(text); me.Superview?.ClosePopupWindows(); });

        SkiaShape titleView = null;
        host.Canvas.Content = new SkiaStack
        {
            Spacing = 10,
            Children = new List<SkiaControl>
            {
                new SkiaShape
                {
                    WidthRequest = 80, HeightRequest = 30, AccessibilityRole = Aria.RoleMenuItem, AccessibilityCanInteract = true, AccessibilityLabel = "File",
                }.Assign(out titleView).OnTapped(me => me.Superview.OpenPopupWindow(new SkiaShape
                {
                    WidthRequest = 120,
                    Children = new List<SkiaControl>
                    {
                        new SkiaStack { Spacing = 0, AccessibilityRole = Aria.RoleMenu, Children = { Line("New"), Line("Open"), Line("Save") } },
                    },
                }, me)),
                new SkiaShape { WidthRequest = 80, HeightRequest = 30, AccessibilityRole = Aria.RoleButton, AccessibilityCanInteract = true, AccessibilityLabel = "After" }
                    .Assign(out var afterView),
            },
        };
        title = titleView;
        after = afterView;
        host.AdvanceFrames(4);
        return host;
    }

    static void Key(HeadlessCanvasHost host, InputKey key)
    {
        // as OpenTK and the other heads: the canvas navigation first, then KeyboardManager
        host.Canvas.HandleKeyboardNavigation(key, false);
        KeyboardManager.KeyboardPressed(key);
        KeyboardManager.KeyboardReleased(key);
        // as an app draws: only the frames asked for (OpenTK and WPF draw on demand)
        for (var i = 0; i < 30 && host.NeedsFrame; i++)
            host.RenderFrame(16);
    }

    static string Focused(HeadlessCanvasHost host) => (host.Canvas.KeyboardFocusNode as SkiaControl)?.AccessibilityLabel;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Keyboard_MenuTakesFocus_ArrowsWalkIt_TabStaysInside_EscapeGivesItBack(bool ownWindow)
    {
        var picked = new List<string>();
        using var host = MenuScene(picked, out var title, out _);
        if (ownWindow)
            host.Canvas.PopupWindowHost = new FakeHost();

        Key(host, InputKey.Tab);
        Assert.Equal("File", Focused(host));

        Key(host, InputKey.Enter); // opens the menu: its first line takes the keyboard
        Assert.True(host.Canvas.HasPopupWindows);
        Assert.Equal("New", Focused(host));

        Key(host, InputKey.ArrowDown);
        Assert.Equal("Open", Focused(host));

        Key(host, InputKey.Tab); // the menu is one stop: Tab goes round inside it, never to "After"
        Assert.Equal("Open", Focused(host));

        Key(host, InputKey.Escape); // closes, the keyboard goes back to the title
        Assert.False(host.Canvas.HasPopupWindows);
        Assert.Equal("File", Focused(host));
        Assert.DoesNotContain(host.Canvas.AccessibilityManager.Snapshot, n => n.Label is "New" or "Open" or "Save");
        Assert.Empty(picked);
    }

    [Fact]
    public void Keyboard_EnterOnALinePicks_FocusBackToTheTitle()
    {
        var picked = new List<string>();
        using var host = MenuScene(picked, out _, out _);

        Key(host, InputKey.Tab);
        Key(host, InputKey.Enter);
        Key(host, InputKey.ArrowDown);
        Key(host, InputKey.ArrowDown);
        Key(host, InputKey.Enter);

        Assert.Equal(new[] { "Save" }, picked);
        Assert.False(host.Canvas.HasPopupWindows);
        Assert.Equal("File", Focused(host));
    }

    [Fact]
    public void Mouse_OpenedMenu_DoesNotTakeTheKeyboard()
    {
        var picked = new List<string>();
        using var host = MenuScene(picked, out var title, out _);
        var box = title.HitBoxAuto;
        Tap(host, box.MidX, box.MidY);

        Assert.True(host.Canvas.HasPopupWindows);
        Assert.Null(host.Canvas.KeyboardFocusNode);
    }

    [Fact]
    public void ClosedFromCode()
    {
        using var host = Scene(out _, out _);
        var id = host.Canvas.OpenPopupWindow(Menu(new List<string>(), "A"), new SKPoint(10, 10));
        host.AdvanceFrames(2);

        host.Canvas.ClosePopupWindow(id);
        host.AdvanceFrames(2);
        Assert.False(host.Canvas.IsPopupWindowOpen(id));
        Assert.Null(host.Canvas.TopPopupWindow);
    }

    /// <summary>
    /// A popup's lines reach screen readers (the accessibility snapshot) the moment it shows, not at the next timed
    /// rebuild up to a second later: a reader user hears the menu that just opened.
    /// </summary>
    [Fact]
    public void OpenedPopup_ItsLinesAreInTheSnapshotAtOnce()
    {
        using var host = Scene(out var opener, out _);
        opener.AccessibilityRole = Aria.RoleButton;
        opener.AccessibilityLabel = "Open";
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        host.AdvanceFrames(3); // the page is in the snapshot
        Assert.Contains(host.Canvas.AccessibilityManager.Snapshot, n => n.Label == "Open");
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 60_000; // from now on only forced rebuilds happen

        // as an app's menu panel: a frame with the menu inside it
        host.Canvas.OpenPopupWindow(new SkiaShape
        {
            WidthRequest = 120,
            BackgroundColor = Colors.DarkGray,
            Children =
            {
                new SkiaStack
                {
                    AccessibilityRole = Aria.RoleMenu,
                    AccessibilityLabel = "Text",
                    Children =
                    {
                        new SkiaShape { HeightRequest = 30, HorizontalOptions = LayoutOptions.Fill, AccessibilityRole = Aria.RoleMenuItem, AccessibilityCanInteract = true, AccessibilityLabel = "Copy" },
                        new SkiaShape { HeightRequest = 30, HorizontalOptions = LayoutOptions.Fill, AccessibilityRole = Aria.RoleMenuItem, AccessibilityCanInteract = true, AccessibilityLabel = "Cancel" },
                    }
                }
            }
        }, new SKPoint(150, 150));
        host.AdvanceFrames(3);

        var labels = host.Canvas.AccessibilityManager.Snapshot.Where(n => n.Role == Aria.RoleMenuItem).Select(n => n.Label).ToArray();
        Assert.Equal(new[] { "Copy", "Cancel" }, labels);
    }
}
