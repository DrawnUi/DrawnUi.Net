using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Testing;
using DrawnUi.Views;
using Hello.Pages;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// The Hello apps' app menu bar (drawnui-hello-app rule 12, Hello.Shared AppMenuBar): File › Recent lists the screens
/// opened last, newest first; Help › About opens the dialog; a narrow window shows one hamburger whose menu leads to
/// both, with a way back. Driven from the keyboard, as every head delivers keys: the canvas first, then KeyboardManager.
/// </summary>
[Collection("Tooltips")] // KeyboardManager is static
public class AppMenuBarTests
{
    sealed class App : IDisposable
    {
        public readonly HeadlessCanvasHost Host;
        public readonly SkiaShell Shell = new();
        public readonly AppMenuBar Bar;

        public App(int width)
        {
            Host = new HeadlessCanvasHost(width, 700);
            Host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
            Shell.Routes = new Dictionary<string, Func<ShellArguments, SkiaControl>>
            {
                ["images"] = _ => new SkiaLayer { VerticalOptions = LayoutOptions.Fill },
                ["svg"] = _ => new SkiaLayer { VerticalOptions = LayoutOptions.Fill },
            };
            Shell.Titles = new Dictionary<string, string> { ["images"] = "Images", ["svg"] = "SVG" };
            Shell.RootContent = new SkiaLayer { VerticalOptions = LayoutOptions.Fill };
            Hello.HelloHead.Attach(Shell);
            Host.Canvas.Content = new SkiaLayer
            {
                VerticalOptions = LayoutOptions.Fill,
                Children = new List<SkiaControl>
                {
                    new SkiaLayer { VerticalOptions = LayoutOptions.Fill, Margin = new Thickness(0, 40, 0, 0), Children = new List<SkiaControl> { Shell } },
                    new AppMenuBar("DrawnUI for Tests", () => "DrawnUi test · SkiaSharp test") { VerticalOptions = LayoutOptions.Start, ZIndex = 100 }.Assign(out Bar),
                    Bar.DrawerLayer,
                },
            };
            Settle();
        }

        public void Settle()
        {
            for (var i = 0; i < 60 && Host.NeedsFrame; i++)
                Host.RenderFrame(16);
            Host.AdvanceFrames(3);
        }

        public void Go(string route) => Run(Shell.GoToAsync(route, animated: false));

        public void Home() => Run(Shell.PopToRootAsync());

        // the shell's navigation completes on drawn frames: draw until it is done (never block on it)
        void Run(Task task)
        {
            for (var i = 0; i < 300 && !task.IsCompleted; i++)
                Host.RenderFrame(16);
            Assert.True(task.IsCompleted, "navigation never completed");
            Settle();
        }

        public void Press(InputKey key)
        {
            Host.Canvas.HandleKeyboardNavigation(key, false);
            KeyboardManager.KeyboardPressed(key);
            KeyboardManager.KeyboardReleased(key);
            Settle();
        }

        public void Alt(InputKey with)
        {
            KeyboardManager.KeyboardPressed(InputKey.AltLeft);
            KeyboardManager.KeyboardPressed(with);
            KeyboardManager.KeyboardReleased(with);
            KeyboardManager.KeyboardReleased(InputKey.AltLeft);
            Settle();
        }

        public SkiaControl Menu => Host.Canvas.HasPopupWindows ? Find(Host.Canvas.TopPopupWindow, c => c.AccessibilityRole == Aria.RoleMenu)
            : Bar.DrawerLayer.Views[0].IsVisible ? Find(Bar.DrawerLayer, c => c.AccessibilityRole == Aria.RoleMenu) : null;

        public void MoveMouse(float x, float y)
        {
            Host.Canvas.HandleDesktopPointerMove(x, y, false, Host.Canvas.Width > 0 ? (int)Host.Canvas.Width : 1000, 700);
            Settle();
        }

        /// <summary>The open menu's lines, by their accessibility names.</summary>
        public string Lines => Menu == null ? "" : string.Join(" | ", Menu.Views.Where(v => v.AccessibilityRole == Aria.RoleMenuItem).Select(v => v.AccessibilityLabel));

        public bool HamburgerShown => Find(Bar, c => c.AccessibilityLabel == "Menu")?.IsVisible == true;

        public void Dispose() => Host.Dispose();
    }

    static SkiaControl Find(SkiaControl root, Func<SkiaControl, bool> match)
    {
        if (root == null)
            return null;
        if (match(root))
            return root;
        foreach (var child in root.Views)
        {
            if (Find(child, match) is { } found)
                return found;
        }
        return null;
    }

    [Fact]
    public void The_wheel_scrolls_the_page_after_a_menu_was_opened_and_closed_with_clicks()
    {
        using var host = new HeadlessCanvasHost(1000, 700);
        SkiaScroll scroll = null;
        host.Canvas.Content = new SkiaLayer
        {
            VerticalOptions = LayoutOptions.Fill,
            Children = new List<SkiaControl>
            {
                new SkiaScroll
                {
                    Margin = new Thickness(0, 40, 0, 0),
                    VerticalOptions = LayoutOptions.Fill,
                    Content = new SkiaLayer { HeightRequest = 4000, HorizontalOptions = LayoutOptions.Fill },
                }.Assign(out scroll),
                new AppMenuBar("DrawnUI for Tests", () => "") { VerticalOptions = LayoutOptions.Start, ZIndex = 100 },
            },
        };
        void Settle() { for (var i = 0; i < 60 && host.NeedsFrame; i++) host.RenderFrame(16); host.AdvanceFrames(3); }
        Settle();
        var robot = new GestureRobot(host);

        float Wheel()
        {
            var before = scroll.ViewportOffsetY;
            robot.Hover(500, 400);
            robot.WheelScroll(500, 400, -120);
            host.AdvanceFrames(40);
            return scroll.ViewportOffsetY - before;
        }

        Assert.NotEqual(0, Wheel());
        robot.Tap(30, 20); // File opens
        Settle();
        Assert.True(host.Canvas.HasPopupWindows);
        robot.Tap(30, 20); // and closes
        Settle();
        Assert.False(host.Canvas.HasPopupWindows);
        Assert.NotEqual(0, Wheel());

        // closed by a click on the page: that press taps nothing, the wheel after it scrolls
        robot.Tap(30, 20);
        Settle();
        robot.Tap(500, 400);
        Settle();
        Assert.False(host.Canvas.HasPopupWindows);
        Assert.NotEqual(0, Wheel());
    }

    [Fact]
    public void Keys_the_bar_acts_on_are_reported_used_so_the_browser_heads_cancel_their_browser_action()
    {
        using var app = new App(1000);
        bool Down(InputKey key) { KeyboardManager.KeyboardPressed(key); return KeyboardManager.LastKeyUsed; }
        bool Up(InputKey key) { KeyboardManager.KeyboardReleased(key); var used = KeyboardManager.LastKeyUsed; app.Settle(); return used; }

        // a key no one acts on stays the browser's
        Assert.False(Down(InputKey.KeyQ));
        Assert.False(Up(InputKey.KeyQ));

        // Alt alone: its release puts the keyboard on the bar, the browser keeps its own menu out of it
        Assert.False(Down(InputKey.AltLeft));
        Assert.True(Up(InputKey.AltLeft));

        // the arrows move on the bar and open the next menu
        Assert.True(Down(InputKey.ArrowRight));
        Assert.False(Up(InputKey.ArrowRight)); // the release itself does nothing
        Assert.True(Down(InputKey.ArrowDown));
        Up(InputKey.ArrowDown);
        Assert.Equal("About", app.Lines);

        // the mark does not outlive its key: the next key no one acts on is the browser's again
        Assert.True(Down(InputKey.Escape));
        Up(InputKey.Escape);
        Assert.True(Down(InputKey.Escape)); // the bar lets the keyboard go
        Up(InputKey.Escape);
        Assert.False(Down(InputKey.KeyQ));
        Up(InputKey.KeyQ);
    }

    [Fact]
    public void File_recent_lists_the_screens_opened_last_newest_first()
    {
        using var app = new App(1000);
        Assert.False(app.HamburgerShown);

        // nothing opened yet: Recent is dimmed, as in native menus, and opens nothing
        app.Alt(InputKey.KeyF);
        Assert.Equal("Home | Recent | Save screenshot | Exit", app.Lines);
        var recent = Find(app.Menu, c => c.AccessibilityLabel == "Recent");
        Assert.False(recent.AccessibilityCanInteract);
        var at = recent.GetAccessibilityPixelRect();
        app.Host.Canvas.HandleDesktopPointerDown(at.MidX, at.MidY, 1000, 700);
        app.Host.Canvas.HandleDesktopPointerUp(at.MidX, at.MidY, 1000, 700);
        app.Settle();
        Assert.Equal("Home | Recent | Save screenshot | Exit", app.Lines); // a click on it does not open an empty level either
        app.Press(InputKey.Escape); // closes the menu
        app.Press(InputKey.Escape); // leaves the bar
        Assert.Equal("", app.Lines);

        app.Go("images");
        app.Home();
        app.Go("svg");

        app.Alt(InputKey.KeyF); // Home lit (a screen is open)
        app.Press(InputKey.ArrowDown);
        app.Press(InputKey.Enter); // Recent: Enter leads into it too
        Assert.Equal("SVG | Images", app.Lines);
    }

    /// <summary>File > Home goes back to the catalog from a screen; on the catalog it is dimmed.</summary>
    [Fact]
    public void One_selection_at_a_time_the_open_title_hands_it_to_the_lit_line()
    {
        var selected = Color.Parse("#0D6EFD");
        using var app = new App(1000);
        app.Go("images");
        var file = Find(app.Bar, c => c.AccessibilityLabel == "File");
        int Blue()
        {
            var n = 0;
            void Count(SkiaControl c) { if (c == null) return; if (Equals(c.BackgroundColor, selected)) n++; foreach (var v in c.Views) Count(v); }
            Count(app.Bar);
            if (app.Host.Canvas.HasPopupWindows) Count(app.Host.Canvas.TopPopupWindow);
            return n;
        }

        app.Alt(InputKey.KeyF); // File open from the keyboard, its first line lit: the line is the one selection
        Assert.Equal(1, Blue());
        Assert.NotEqual(selected, file.BackgroundColor);
        app.Press(InputKey.ArrowLeft); // Help open, About lit: still one
        Assert.Equal(1, Blue());
        app.Press(InputKey.Escape); // menu closed, the keyboard back on the title: the title is the selection
        Assert.Equal(1, Blue());
        app.Press(InputKey.Escape);
    }

    [Fact]
    public void On_the_catalog_right_from_file_goes_on_to_help()
    {
        using var app = new App(1000); // no screen opened yet: Recent has nothing and is dimmed
        app.Alt(InputKey.KeyF);
        Assert.DoesNotContain("Recent", app.Menu.Views.Where(v => v.AccessibilityCanInteract && v.AccessibilityRole == Aria.RoleMenuItem).Select(v => v.AccessibilityLabel));
        app.Press(InputKey.ArrowRight);
        Assert.Contains("About", app.Lines);
        app.Press(InputKey.Escape);
        app.Press(InputKey.Escape);
    }

    [Fact]
    public void Enter_on_a_lit_recent_screen_opens_it()
    {
        using var app = new App(1000);
        app.Host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 1000; // as in an app: the snapshot rebuilds at most once a second
        app.Go("images");
        app.Home();
        app.Alt(InputKey.KeyF); // Home dimmed on the catalog: Recent lit
        app.Press(InputKey.ArrowRight); // into Recent, its first screen lit
        Assert.Equal("Images", app.Lines);
        app.Press(InputKey.Enter);
        Assert.Equal("", app.Lines);
        Assert.EndsWith("images", app.Shell.Route ?? "");
    }

    /// <summary>A line that leads further opens its submenu in its own popup beside it under the mouse, as native menus
    /// do: the menu stays open, the submenu's first line level with its line; another line closes it.</summary>
    sealed class OwnWindows : IPopupWindowHost
    {
        public SKRect ScreenBounds() => new(0, 0, 3000, 2000);
        public readonly Dictionary<PopupId, SKRect> Shown = new(); // canvas points
        public void ShowPopup(PopupId id, SKImage image, SKRect canvasRect) { image.Dispose(); Shown[id] = canvasRect; }
        public void HidePopup(PopupId id) => Shown.Remove(id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the desktop heads: each popup in its own window
    public void Hovering_recent_opens_its_submenu_beside_it_and_the_menu_stays(bool ownWindows)
    {
        using var app = new App(1000);
        var windows = new OwnWindows();
        if (ownWindows)
            app.Host.Canvas.PopupWindowHost = windows;
        app.Go("images");
        app.Home();
        var file = Find(app.Bar, c => c.AccessibilityLabel == "File");
        var at = file.GetAccessibilityPixelRect();
        app.MoveMouse(at.MidX, at.MidY);
        app.Host.Canvas.HandleDesktopPointerDown(at.MidX, at.MidY, 1000, 700);
        app.Host.Canvas.HandleDesktopPointerUp(at.MidX, at.MidY, 1000, 700);
        app.Settle();
        var menu = app.Menu;
        var recent = Find(menu, c => c.AccessibilityLabel == "Recent").GetAccessibilityPixelRect();
        app.MoveMouse(recent.MidX - 20, recent.MidY);
        app.MoveMouse(recent.MidX, recent.MidY);

        Assert.Equal("Images", app.Lines); // the submenu is the top popup now
        if (ownWindows)
        {
            // each in its own window, with room for its shadow around the box: the submenu's box starts at the menu's
            // right edge (both popups have the same look, so the same room)
            Assert.Equal(2, windows.Shown.Count);
            var room = app.Host.Canvas.TopPopupWindow.AggregatedEffectsMarginPixels;
            var rects = windows.Shown.Values.OrderBy(x => x.Left).ToList();
            Assert.InRange(rects[1].Left + room.Left, rects[0].Right - room.Right - 3, rects[0].Right - room.Right + 3);
        }
        else
        {
            var sub = app.Menu.GetAccessibilityPixelRect();
            var parent = menu.GetAccessibilityPixelRect();
            Assert.InRange(sub.Left, parent.Right - 1.5f, parent.Right + 0.5f);
            var first = Find(app.Menu, c => c.AccessibilityLabel == "Images").GetAccessibilityPixelRect();
            Assert.InRange(first.Top, recent.Top - 0.5f, recent.Top + 0.5f);
        }
        Assert.NotNull(Find(menu, c => c.AccessibilityLabel == "Home")); // the menu stays open

        var save = Find(menu, c => c.AccessibilityLabel == "Save screenshot").GetAccessibilityPixelRect();
        app.MoveMouse(save.MidX, save.MidY);
        Assert.Equal("Home | Recent | Save screenshot | Exit", app.Lines); // another line closes the submenu
        app.Press(InputKey.Escape);
        app.Press(InputKey.Escape);
    }

    /// <summary>By keyboard: Right opens the submenu on its first line, Left and Escape close it only, Enter picks.</summary>
    [Fact]
    public void Right_opens_the_submenu_left_and_escape_go_back_to_its_line()
    {
        using var app = new App(1000);
        app.Go("images");
        app.Home();
        app.Alt(InputKey.KeyF); // Recent lit (Home dimmed on the catalog)
        app.Press(InputKey.ArrowRight);
        Assert.Equal("Images", app.Lines);
        app.Press(InputKey.ArrowLeft);
        Assert.Equal("Home | Recent | Save screenshot | Exit", app.Lines);
        app.Press(InputKey.ArrowRight);
        app.Press(InputKey.Escape);
        Assert.Equal("Home | Recent | Save screenshot | Exit", app.Lines);
        app.Press(InputKey.ArrowRight);
        app.Press(InputKey.Enter);
        Assert.Equal("", app.Lines);
        Assert.EndsWith("images", app.Shell.Route ?? "");
    }

    [Fact]
    public void File_home_goes_back_to_the_catalog()
    {
        using var app = new App(1000);
        app.Go("images");
        app.Alt(InputKey.KeyF);
        Assert.True(Find(app.Menu, c => c.AccessibilityLabel == "Home").AccessibilityCanInteract);
        app.Press(InputKey.Enter); // Home is the first line, lit
        for (var i = 0; i < 300 && app.Shell.NavigationStack.Count > 0; i++)
            app.Host.RenderFrame(16);
        app.Settle();
        app.Alt(InputKey.KeyF);
        Assert.False(Find(app.Menu, c => c.AccessibilityLabel == "Home").AccessibilityCanInteract);
    }

    [Fact]
    public void A_dropdown_is_as_tall_as_its_lines()
    {
        // a scroll shorter than its lines shifts them when the mouse comes onto one (the text jumped 3 px on Windows)
        using var app = new App(1000);
        app.Alt(InputKey.KeyF);
        var scroll = (SkiaScroll)Find(app.Host.Canvas.TopPopupWindow, c => c is SkiaScroll);
        var lines = (SkiaControl)scroll.Content;
        Assert.True(scroll.MeasuredSize.Pixels.Height >= lines.MeasuredSize.Pixels.Height - 0.5,
            $"scroll {scroll.MeasuredSize.Pixels.Height} px, lines {lines.MeasuredSize.Pixels.Height} px");
    }

    [Fact]
    public void Help_about_opens_the_dialog_and_enter_closes_it()
    {
        using var app = new App(1000);
        app.Alt(InputKey.KeyH);
        Assert.Equal("About", app.Lines);
        app.Press(InputKey.Enter);
        Assert.Equal("", app.Lines);
        Assert.Equal(1, app.Shell.PopupsCount);
        app.Press(InputKey.Enter);
        Assert.Equal(0, app.Shell.PopupsCount);
    }

    /// <summary>About closed by a tap on the dimmed page (not its OK button) opens again, and the keys still reach the bar.</summary>
    [Fact]
    public void Help_about_closed_by_a_tap_outside_opens_again()
    {
        using var app = new App(1000);
        app.Alt(InputKey.KeyH);
        app.Press(InputKey.Enter);
        Assert.Equal(1, app.Shell.PopupsCount);
        app.Host.Canvas.HandleDesktopPointerDown(20, 650, 1000, 700); // the dimmed page around the dialog
        app.Host.Canvas.HandleDesktopPointerUp(20, 650, 1000, 700);
        for (var i = 0; i < 60 && app.Shell.PopupsCount > 0; i++)
            app.Host.RenderFrame(16);
        app.Settle();
        Assert.Equal(0, app.Shell.PopupsCount);

        app.Alt(InputKey.KeyH);
        Assert.Equal("About", app.Lines); // the keys reach the bar again
        app.Press(InputKey.Enter);
        Assert.Equal(1, app.Shell.PopupsCount); // and About opens again
    }

    [Fact]
    public void A_narrow_window_opens_a_full_height_drawer_holding_both_menus()
    {
        using var app = new App(400);
        Assert.True(app.HamburgerShown);

        app.Go("svg");
        app.Home();
        app.Alt(InputKey.KeyF); // the drawer: every menu's lines in one list, Recent's under its caption
        Assert.Equal("Home | SVG | Save screenshot | Exit | About", app.Lines);
        var drawer = Find(app.Bar.DrawerLayer, c => c is SkiaDrawer);
        Assert.Equal(700, drawer.MeasuredSize.Pixels.Height, 1); // the window's full height

        app.Press(InputKey.ArrowDown); // SVG lit, Down: Save screenshot, Exit, About
        app.Press(InputKey.ArrowDown);
        app.Press(InputKey.ArrowDown);
        app.Press(InputKey.Enter);
        Assert.Equal("", app.Lines); // picked: the drawer slid out, its layer hidden
        Assert.Equal(1, app.Shell.PopupsCount); // About shows
    }

    [Fact]
    public void A_click_on_the_hamburger_opens_the_drawer_and_a_click_on_the_dim_closes_it()
    {
        using var app = new App(400);
        var hamburger = Find(app.Bar, c => c.AccessibilityLabel == "Menu");
        var at = hamburger.GetAccessibilityPixelRect();
        Assert.False(at.IsEmpty);
        app.Host.Canvas.HandleDesktopPointerDown(at.MidX, at.MidY, 400, 700);
        app.Host.Canvas.HandleDesktopPointerUp(at.MidX, at.MidY, 400, 700);
        app.Settle();
        Assert.Equal("Home | Recent | Save screenshot | Exit | About", app.Lines);

        app.Host.Canvas.HandleDesktopPointerDown(390, 600, 400, 700); // the dimmed page right of the drawer
        app.Host.Canvas.HandleDesktopPointerUp(390, 600, 400, 700);
        app.Settle();
        Assert.Equal("", app.Lines);
    }

    [Fact]
    public void The_hamburger_takes_clicks_after_the_window_became_narrow()
    {
        using var app = new App(1000);
        Assert.False(app.HamburgerShown);
        // the window shrinks below the narrow width while the app runs (what a resize does)
        typeof(AppMenuBar).GetMethod("SetNarrow", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(app.Bar, new object[] { true });
        app.Settle();
        Assert.True(app.HamburgerShown);
        // screen readers see it too: the snapshot holds the hamburger, not the titles
        for (var i = 0; i < 5; i++) app.Host.RenderFrame(16);
        var names = app.Host.Canvas.AccessibilityManager.Snapshot.Select(n => n.Label).ToList();
        Assert.Contains("Menu", names);
        Assert.DoesNotContain("File", names);

        var hamburger = Find(app.Bar, c => c.AccessibilityLabel == "Menu");
        var at = hamburger.GetAccessibilityPixelRect();
        app.Host.Canvas.HandleDesktopPointerDown(at.MidX, at.MidY, 1000, 700);
        app.Host.Canvas.HandleDesktopPointerUp(at.MidX, at.MidY, 1000, 700);
        app.Settle();
        Assert.Equal("Home | Recent | Save screenshot | Exit | About", app.Lines);
    }

    [Fact]
    public void A_tap_on_the_drawers_empty_space_closes_it_and_a_line_still_runs()
    {
        using var app = new App(400);
        var at = Find(app.Bar, c => c.AccessibilityLabel == "Menu").GetAccessibilityPixelRect();
        void Click(float x, float y)
        {
            app.Host.Canvas.HandleDesktopPointerDown(x, y, 400, 700);
            app.Host.Canvas.HandleDesktopPointerUp(x, y, 400, 700);
            app.Settle();
        }

        Click(at.MidX, at.MidY);
        Assert.Equal("Home | Recent | Save screenshot | Exit | About", app.Lines);
        Click(100, 650); // inside the drawer, below its lines
        Assert.Equal("", app.Lines);

        Click(at.MidX, at.MidY);
        var about = Find(app.Menu, c => c.AccessibilityLabel == "About").GetAccessibilityPixelRect();
        Click(about.MidX, about.MidY); // a line: runs, About shows
        Assert.Equal(1, app.Shell.PopupsCount);
    }

    [Fact]
    public void Escape_slides_the_drawer_out()
    {
        using var app = new App(400);
        app.Alt(InputKey.KeyH);
        Assert.Equal("Home | Recent | Save screenshot | Exit | About", app.Lines);
        app.Press(InputKey.Escape);
        Assert.Equal("", app.Lines);
        Assert.False(app.Bar.DrawerLayer.Views[0].IsVisible);
    }

    /// <summary>Alt alone puts the keyboard on the bar (File lit); a click on the page, or another window taking the
    /// keyboard, takes it off, as in desktop menu bars.</summary>
    [Fact]
    public void Alt_alone_lights_the_bar_and_a_click_on_the_page_or_leaving_the_window_clears_it()
    {
        using var app = new App(1000);
        var file = Find(app.Bar, c => c.AccessibilityLabel == "File");
        void AltAlone()
        {
            KeyboardManager.KeyboardPressed(InputKey.AltLeft);
            KeyboardManager.KeyboardReleased(InputKey.AltLeft);
            app.Settle();
        }

        AltAlone();
        Assert.NotEqual(DrawnUi.Draw.Colors.Transparent, file.BackgroundColor);
        app.Host.Canvas.HandleDesktopPointerDown(500, 400, 1000, 700); // the page
        app.Host.Canvas.HandleDesktopPointerUp(500, 400, 1000, 700);
        app.Settle();
        Assert.Equal(DrawnUi.Draw.Colors.Transparent, file.BackgroundColor);
        Assert.Equal("", app.Lines);

        AltAlone();
        Assert.NotEqual(DrawnUi.Draw.Colors.Transparent, file.BackgroundColor);
        app.Host.Canvas.OnWindowDeactivated();
        app.Settle();
        Assert.Equal(DrawnUi.Draw.Colors.Transparent, file.BackgroundColor);
    }

    /// <summary>The titles (the hamburger in a narrow window) are gray while another window is in front, white again after.</summary>
    [Theory]
    [InlineData(1000)]
    [InlineData(400)]
    public void Titles_are_gray_while_the_window_is_inactive(int width)
    {
        using var app = new App(width);
        var file = (SkiaLabel)Find(app.Bar, c => c.AccessibilityLabel == "File").Children[0];
        var menu = (SkiaSvg)Find(app.Bar, c => c.AccessibilityLabel == "Menu").Children[0];
        Assert.Equal(DrawnUi.Draw.Colors.White, file.TextColor);
        Assert.Equal(DrawnUi.Draw.Colors.White, menu.TintColor);

        app.Host.Canvas.OnWindowDeactivated();
        app.Settle();
        Assert.Equal(DrawnUi.Color.Parse("#ADB5BD"), file.TextColor);
        Assert.Equal(DrawnUi.Color.Parse("#ADB5BD"), menu.TintColor);

        app.Host.Canvas.OnWindowActivated();
        app.Settle();
        Assert.Equal(DrawnUi.Draw.Colors.White, file.TextColor);
        Assert.Equal(DrawnUi.Draw.Colors.White, menu.TintColor);
    }

    /// <summary>Alt alone, then Tab: the keyboard leaves the bar for the page, and the bar shows nothing lit.</summary>
    [Fact]
    public void Tab_takes_the_keyboard_off_the_bar()
    {
        using var app = new App(1000);
        var file = Find(app.Bar, c => c.AccessibilityLabel == "File");
        app.Shell.RootContent.AddSubView(new SkiaShape { WidthRequest = 100, HeightRequest = 60, AccessibilityRole = Aria.RoleButton, AccessibilityLabel = "Card", AccessibilityCanInteract = true });
        app.Settle();
        KeyboardManager.KeyboardPressed(InputKey.AltLeft);
        KeyboardManager.KeyboardReleased(InputKey.AltLeft);
        app.Settle();
        Assert.NotEqual(DrawnUi.Draw.Colors.Transparent, file.BackgroundColor);
        app.Press(InputKey.Tab);
        Assert.Equal(DrawnUi.Draw.Colors.Transparent, file.BackgroundColor);
        Assert.Equal("", app.Lines);
    }

    /// <summary>Tab onto a title or the hamburger shows where the keyboard is; Tab on, or a press on the page, clears it.</summary>
    [Theory]
    [InlineData(1000, "File")]
    [InlineData(400, "Menu")]
    public void Tab_onto_the_bar_lights_the_title(int width, string label)
    {
        using var app = new App(width);
        var title = Find(app.Bar, c => c.AccessibilityLabel == label && c.AccessibilityRole == Aria.RoleMenuItem);
        app.Shell.RootContent.AddSubView(new SkiaShape { WidthRequest = 100, HeightRequest = 60, AccessibilityRole = Aria.RoleButton, AccessibilityLabel = "Card", AccessibilityCanInteract = true });
        app.Settle();
        void TabTo()
        {
            for (var i = 0; i < 8 && !ReferenceEquals(app.Host.Canvas.KeyboardFocusNode, title); i++)
                app.Press(InputKey.Tab);
        }

        TabTo();
        Assert.Same(title, app.Host.Canvas.KeyboardFocusNode);
        Assert.Equal(Color.Parse("#0D6EFD"), title.BackgroundColor);
        app.Press(InputKey.Tab);
        Assert.Equal(DrawnUi.Draw.Colors.Transparent, title.BackgroundColor);

        TabTo();
        Assert.Equal(Color.Parse("#0D6EFD"), title.BackgroundColor);
        app.Host.Canvas.HandleDesktopPointerDown(width / 2, 500, width, 700); // the page
        app.Host.Canvas.HandleDesktopPointerUp(width / 2, 500, width, 700);
        app.Settle();
        Assert.Equal(DrawnUi.Draw.Colors.Transparent, title.BackgroundColor);
    }

    [Fact]
    public void A_line_the_mouse_lit_clears_when_the_mouse_leaves()
    {
        using var app = new App(1000);
        app.Alt(InputKey.KeyH);
        app.Press(InputKey.Escape); // the menu closes, the keyboard on Help
        app.Press(InputKey.Escape); // leaves the bar
        var help = Find(app.Bar, c => c.AccessibilityLabel == "Help");
        var at = help.GetAccessibilityPixelRect();
        app.Host.Canvas.HandleDesktopPointerDown(at.MidX, at.MidY, 1000, 700);
        app.Host.Canvas.HandleDesktopPointerUp(at.MidX, at.MidY, 1000, 700);
        app.Settle();
        Assert.Equal("About", app.Lines);

        var about = Find(app.Menu, c => c.AccessibilityLabel == "About");
        var line = about.GetAccessibilityPixelRect();
        app.MoveMouse(line.MidX - 20, line.MidY);
        app.MoveMouse(line.MidX, line.MidY);
        Assert.NotEqual(DrawnUi.Draw.Colors.Transparent, about.BackgroundColor); // lit under the mouse
        app.MoveMouse(line.MidX, line.Bottom + 60); // off the menu
        Assert.Equal(DrawnUi.Draw.Colors.Transparent, about.BackgroundColor);
    }
}
