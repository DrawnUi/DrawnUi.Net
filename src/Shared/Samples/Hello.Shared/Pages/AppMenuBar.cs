using System.IO;
using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Views;
using SkiaSharp;


namespace Hello.Pages;

/// <summary>
/// The app's menu bar (drawnui-hello-app rule 12), on every page above the shell: File and Help as titles on a wide
/// window, one hamburger button opening a full-height drawer on a narrow one. A dropdown's lines can lead further
/// ("Recent ›"): those replace its lines in place, with a "‹" line on top to go back; a menu taller than the window
/// scrolls. Drawn by DrawnUI on every head; the head's shell is reached through HelloHead (route, GoToAsync, popups). Mouse, keyboard (Alt alone onto the bar,
/// Alt + a title's letter, arrows, Enter, Escape one level) and screen readers.
/// </summary>
public sealed class AppMenuBar : SkiaShape
{
    /// <summary>Below this width (points) the hamburger shows instead of the titles.</summary>
    public const double Narrow = 500;

    private static readonly Color BarColor = Color.Parse("#2B3035");
    private static readonly Color Hover = Color.Parse("#495057");
    private static readonly Color Selected = Color.Parse("#0D6EFD");
    private static readonly Color LineHover = Color.Parse("#343B52");
    private static readonly Color Muted = Color.Parse("#ADB5BD");
    private static readonly Color Inactive = Color.Parse("#6C757D"); // the titles of a window behind another one
    private static readonly Color Edge = Color.Parse("#3B4256");
    private static readonly Color Accent = Color.Parse("#6EA8FE");

    private const string HamburgerIcon = "<svg viewBox='0 0 24 24'><path fill='#fff' d='M3 6h18v2H3zm0 5h18v2H3zm0 5h18v2H3z'/></svg>";

    /// <summary>A menu line. Text null: a separator. Sub: it leads to more lines. Run null and no Sub: dimmed.</summary>
    public sealed record Line(string Text, Action Run = null, Func<List<Line>> Sub = null)
    {
        public bool Enabled => Run != null || Sub != null;
    }

    private sealed record Menu(string Title, InputKey Accelerator, Func<List<Line>> Lines);

    /// <summary>A title, the hamburger or a menu line: Enter / Space of keyboard navigation and a screen reader's Invoke come here.</summary>
    private sealed class MenuNode : SkiaShape
    {
        public Action Activated { get; set; }

        public override void OnAccessibilityActivated() => Activated?.Invoke();
    }

    private readonly Func<string> _about;
    private readonly string _appName;
    private readonly Menu[] _menus;
    private readonly MenuNode[] _titles;
    private readonly List<string> _recent = new();
    private SkiaRow _titleRow;
    private MenuNode _hamburger;
    private string _route = "";
    private bool _narrow;

    // the open menu: its popup and the lines on show
    private PopupId _popup;
    private int _open = -1; // index of the open menu; Hamburger for the hamburger menu
    private const int Hamburger = int.MaxValue;
    private readonly List<(MenuNode View, Line Line)> _lines = new();
    private SkiaStack _stack;
    private SkiaScroll _scroll;
    private int _lit = -1;

    // the open submenu (Recent): its own popup beside the line it opens from, as native menus do
    private PopupId _sub;
    private bool _subOpen;
    private int _subOwner = -1; // the menu line it opens from
    private readonly List<(MenuNode View, Line Line)> _subLines = new();
    private readonly Dictionary<int, SkiaControl> _marks = new(); // per line that opens a submenu: the point it opens from
    private int _subLit = -1;
    private bool _inSub; // the keyboard is in the submenu

    // the keyboard on the bar: the title it is on (Hamburger for the hamburger), where it came from
    private int _title = -1;
    private bool _keys, _onBar, _altAlone;
    private SkiaControl _back;
    private (float X, float Y)? _pointerAt;
    private int _pointerMoves, _keysMoves;

    /// <param name="appName">"DrawnUI for &lt;Head&gt;": the drawer's and the About dialog's title.</param>
    /// <param name="about">The library and Skia versions for the About dialog.</param>
    public AppMenuBar(string appName, Func<string> about)
    {
        _about = about;
        _appName = appName;
        _menus = new[]
        {
            new Menu("File", InputKey.KeyF, FileLines),
            new Menu("Help", InputKey.KeyH, () => new List<Line> { new("About", ShowAbout) }),
        };
        _titles = new MenuNode[_menus.Length];

        HorizontalOptions = LayoutOptions.Fill;
        HeightRequest = 40;
        BackgroundColor = BarColor;
        Padding = new Thickness(8, 0);
        Children = new List<SkiaControl>
        {
            new SkiaRow
            {
                Spacing = 2,
                VerticalOptions = LayoutOptions.Center,
                AccessibilityRole = Aria.RoleMenuBar,
                AccessibilityLabel = "Menu bar",
                Children = _menus.Select((menu, index) => (SkiaControl)Title(menu.Title, index)).ToList(),
            }
            .WithKeyboardWrap()
            .Assign(out _titleRow),

            new MenuNode
            {
                WidthRequest = 36,
                HeightRequest = 32,
                VerticalOptions = LayoutOptions.Center,
                IsVisible = false,
                AccessibilityRole = Aria.RoleMenuItem,
                AccessibilityCanInteract = true,
                AccessibilityLabel = "Menu",
                AccessibilityIsExpanded = false,
                Activated = () => ActivateTitle(Hamburger),
                Children = new List<SkiaControl>
                {
                    new SkiaSvg { SvgString = HamburgerIcon, WidthRequest = 20, HeightRequest = 20, TintColor = Colors.White }.Center(),
                },
            }
            .Assign(out _hamburger)
            .OnHovered((me, on) => { _hovered = on ? Hamburger : _hovered == Hamburger ? -1 : _hovered; PaintBar(); })
            .OnTapped((me, e) => TapTitle(Hamburger, e)),

            // the line under the bar
            new SkiaShape { HeightRequest = 1, HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.End, BackgroundColor = Color.Parse("#343A40"), Margin = new Thickness(-8, 0) },
        };

        // titles on a wide window, the hamburger on a narrow one
        this.ObserveSelf((me, property) =>
        {
            if (property == nameof(Width) && me.Width > 0)
                SetNarrow(me.Width < Narrow);
        });

        // real mouse moves: a mouse resting on the bar never takes the highlight from the keyboard
        this.WithGestures((me, args, apply) => NotePointer(args));

        DrawerLayer = CreateDrawerLayer();
        _drawer.IsOpenChanged += OnDrawerIsOpenChanged;

        HelloHead.RouteChanged += OnRouteChanged;
        KeyboardManager.KeyDown += OnKeyDown;
        KeyboardManager.KeyUp += OnKeyUp;
    }

    /// <inheritdoc/>
    protected override void OnLayoutReady()
    {
        base.OnLayoutReady();
        if (Superview == null)
            return;
        Superview.AccessibilityManager.FocusChanged -= OnFocusMoved;
        Superview.AccessibilityManager.FocusChanged += OnFocusMoved;
        Superview.WindowActiveChanged -= OnWindowActiveChanged;
        Superview.WindowActiveChanged += OnWindowActiveChanged;
        PaintBar();
    }

    public override void OnDisposing()
    {
        HelloHead.RouteChanged -= OnRouteChanged;
        KeyboardManager.KeyDown -= OnKeyDown;
        KeyboardManager.KeyUp -= OnKeyUp;
        if (Superview != null)
        {
            Superview.PopupWindowClosed -= OnPopupWindowClosed;
            Superview.WindowActiveChanged -= OnWindowActiveChanged;
            Superview.AccessibilityManager.FocusChanged -= OnFocusMoved;
        }
        base.OnDisposing();
    }

    #region Recent screens and About

    private void OnRouteChanged(string route)
    {
        _route = route ?? "";
        if (TitleOf(route) == null)
            return;
        _recent.Remove(route);
        _recent.Insert(0, route);
        if (_recent.Count > 5)
            _recent.RemoveAt(5);
    }

    /// <summary>File: Home, Recent; Save screenshot and Exit where the head can (desktop windows).</summary>
    private List<Line> FileLines()
    {
        var lines = new List<Line>
        {
            new("Home", string.IsNullOrEmpty(_route) ? null : () => _ = HelloHead.GoHomeAsync()),
            // dimmed until a screen was opened, as in native menus: the arrows pass it and Right goes on to Help
            new("Recent", Sub: _recent.Count > 0 ? RecentLines : null),
        };
        if (HelloHead.CanSaveScreenshot)
        {
            lines.Add(new(null));
            lines.Add(new("Save screenshot", SaveScreenshot));
        }
        if (HelloHead.CanExit)
        {
            lines.Add(new(null));
            lines.Add(new("Exit", HelloHead.Exit));
        }
        return lines;
    }

    /// <summary>The window's picture as a PNG in Pictures\DrawnUI, the path in a toast.</summary>
    private async void SaveScreenshot()
    {
        var canvas = Superview;
        if (canvas == null)
            return;
        await Task.Delay(300); // the menu or the drawer leaves first, so the picture shows the screen alone
        canvas.TakeScreenShot(image =>
        {
            // on the drawing thread: only the pixels are read here, the file is written off it
            using (image)
            {
                var pixels = image.ToRasterImage(true);
                Task.Run(() =>
                {
                    try
                    {
                        using (pixels)
                        using (var png = pixels.Encode(SKEncodedImageFormat.Png, 100))
                        {
                            // Mac Catalyst names a folder inside Documents as MyPictures
                            var pictures = OperatingSystem.IsMacCatalyst()
                                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures")
                                : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                            var folder = Path.Combine(pictures, "DrawnUI");
                            Directory.CreateDirectory(folder);
                            var path = Path.Combine(folder, $"{HelloHead.Title.Replace(' ', '-')}-{DateTime.Now:yyyyMMdd-HHmmss}.png");
                            using (var file = File.Create(path))
                                png.SaveTo(file);
                            MainThread.BeginInvokeOnMainThread(() => HelloHead.Toast($"Screenshot saved to {path}"));
                        }
                    }
                    catch (Exception e)
                    {
                        MainThread.BeginInvokeOnMainThread(() => HelloHead.Toast($"Screenshot not saved: {e.Message}"));
                    }
                });
            }
        });
    }

    private List<Line> RecentLines()
    {
        return _recent.Select(route => new Line(TitleOf(route), () => OpenRecent(route))).ToList();
    }

    private static string TitleOf(string route) =>
        string.IsNullOrEmpty(route) ? null : Catalog.Samples.FirstOrDefault(x => x.Route == route)?.Title;

    private void OpenRecent(string route)
    {
        if (_route == route)
            return;
        _ = HelloHead.GoToAsync(route);
    }

    private SkiaControl _aboutView;

    private int _aboutDepth; // the shell's popup count with About open

    // About is shown: it also closes without CloseAbout (a tap on the dimmed page, the shell's own Escape)
    private bool AboutOpen
    {
        get
        {
            if (_aboutView != null && HelloHead.PopupsCount >= _aboutDepth)
                return true;
            _aboutView = null;
            return false;
        }
    }

    private void ShowAbout()
    {
        if (AboutOpen)
            return;
        _aboutDepth = HelloHead.PopupsCount + 1;
        HelloHead.OpenPopup(new SkiaShape
        {
            CornerRadius = 12,
            BackgroundColor = Color.Parse("#262B3B"),
            StrokeColor = Edge,
            StrokeWidth = 1.5,
            WidthRequest = 320,
            Padding = new Thickness(24, 20),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            AccessibilityRole = Aria.RoleDialog,
            AccessibilityLabel = "About",
            Children = new List<SkiaControl>
            {
                new SkiaStack
                {
                    Spacing = 10,
                    Children = new List<SkiaControl>
                    {
                        new SkiaSvg { Source = "images/drawnui.svg", WidthRequest = 96, HeightRequest = 80, HorizontalOptions = LayoutOptions.Center, AccessibilityRole = Aria.RolePresentation },
                        new SkiaLabel(_appName) { FontSize = 20, FontFamily = "FontTextBold", TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center },
                        new SkiaLabel(_about()) { FontSize = 13, TextColor = Muted, HorizontalOptions = LayoutOptions.Center, HorizontalTextAlignment = DrawTextAlignment.Center },
                        new SkiaLabel("github.com/DrawnUi/DrawnUi.Net") { FontSize = 13, TextColor = Accent, HorizontalOptions = LayoutOptions.Center },
                        new MenuNode
                        {
                            CornerRadius = 8,
                            BackgroundColor = Selected,
                            Padding = new Thickness(28, 8),
                            Margin = new Thickness(0, 8, 0, 0),
                            HorizontalOptions = LayoutOptions.Center,
                            AccessibilityRole = Aria.RoleButton,
                            AccessibilityCanInteract = true,
                            AccessibilityLabel = "OK",
                            Activated = CloseAbout,
                            Children = new List<SkiaControl> { new SkiaLabel("OK") { FontSize = 14, TextColor = Colors.White, AccessibilityRole = Aria.RolePresentation } },
                        }
                        .OnTapped(me => CloseAbout()),
                    },
                },
            },
        }
        .Assign(out _aboutView));
    }

    private void CloseAbout()
    {
        if (_aboutView == null)
            return;
        _aboutView = null;
        HelloHead.ClosePopup();
        GiveBack();
    }

    #endregion

    #region Bar

    private int _hovered = -1;

    private MenuNode Title(string title, int index) => new MenuNode
    {
        Padding = new Thickness(12, 6),
        BackgroundColor = Colors.Transparent,
        AccessibilityRole = Aria.RoleMenuItem,
        AccessibilityCanInteract = true,
        AccessibilityLabel = title,
        AccessibilityIsExpanded = false,
        Activated = () => ActivateTitle(index),
        Children = new List<SkiaControl>
        {
            // the accelerator letter (Alt + it opens the menu) is underlined, as in desktop menu bars
            new SkiaLabel
            {
                FontSize = 14,
                TextColor = Colors.White,
                AccessibilityRole = Aria.RolePresentation,
                Spans =
                {
                    new TextSpan { Text = title[..1], Underline = true },
                    new TextSpan { Text = title[1..] },
                },
            },
        },
    }
    .Assign(out _titles[index])
    .OnHovered((me, on) =>
    {
        _hovered = on ? index : _hovered == index ? -1 : _hovered;
        // a real move takes the highlight from the keyboard, as over the menu's lines
        if (on && MouseTakesOver())
            _keys = false;
        // while a menu is open, the mouse over another title opens that one
        if (on && IsOpen && _open != index && _open != Hamburger && MouseTakesOver())
        {
            _keys = false;
            OpenMenu(index, keyboard: false);
        }
        PaintBar();
    })
    .OnTapped((me, e) => TapTitle(index, e));

    private void TapTitle(int index, ControlTappedEventArgs e)
    {
        if (!Primary(e))
            return;
        _keys = false;
        if (IsOpen && _open == index)
            LeaveBar();
        else
            OpenMenu(index, keyboard: false);
    }

    private void SetNarrow(bool narrow)
    {
        if (_narrow == narrow && _titleRow.IsVisible != narrow)
            return;
        _narrow = narrow;
        if (IsOpen)
            LeaveBar();
        _titleRow.IsVisible = !narrow;
        _hamburger.IsVisible = narrow;
    }

    private bool IsOpen => _open == Hamburger ? _drawerOpen : _open != -1 && Superview?.IsPopupWindowOpen(_popup) == true;

    private MenuNode TitleNode(int index) => index == Hamburger ? _hamburger : _titles[index];

    /// <summary>Tab brought the keyboard to this title and no menu is open: it shows the selected look (menu titles draw no focus ring).</summary>
    private bool HoldsKeyboard(MenuNode node) => _title < 0 && _open < 0 && ReferenceEquals(Superview?.KeyboardFocusNode, node);

    /// <summary>The selected look where the keyboard is and on the open menu's title, the lighter hover under the mouse.</summary>
    private void PaintBar()
    {
        var open = IsOpen ? _open : -1;
        // a desktop window behind another one has gray titles (CanExit: the head runs in a window of its own)
        var color = HelloHead.CanExit && Superview?.IsWindowActive == false ? Inactive : Colors.White;
        foreach (var index in Enumerable.Range(0, _titles.Length).Append(Hamburger))
        {
            var node = TitleNode(index);
            // one selection at a time: an open menu's title hands the selected look to the line the keyboard lit in it
            // and keeps the open (hover) look until the selection comes back to the bar
            var litInside = index == open && _keys && _lit >= 0;
            var strong = !litInside && (index == open || index == _title || HoldsKeyboard(node));
            var hover = !strong && !_keys && index == _hovered;
            node.BackgroundColor = strong ? Selected : index == open || hover ? Hover : Colors.Transparent;
            node.AccessibilityIsExpanded = index == open;
            if (node.Children[0] is SkiaSvg icon)
                icon.TintColor = color;
            else if (node.Children[0] is SkiaLabel label)
                label.TextColor = color;
        }
    }

    #endregion

    #region Menus

    /// <summary>Opens a title's menu (or the hamburger's) at its first level.</summary>
    private void OpenMenu(int index, bool keyboard)
    {
        var canvas = Superview;
        if (canvas == null)
            return;
        canvas.PopupWindowClosed -= OnPopupWindowClosed;
        canvas.PopupWindowClosed += OnPopupWindowClosed;

        CloseMenu();
        if (index == Hamburger)
        {
            OpenDrawer(keyboard, 0);
            return;
        }
        OpenPopup(index, keyboard);
    }

    /// <summary>
    /// The hamburger's menu, mobile style (<see cref="DrawerLayer"/>): a drawer over the full height of the window that
    /// slides in from the left over a dimmed page and slides out again; a finger can drag it closed. It holds every menu
    /// under its name (a line that leads further shows its lines under a caption) and scrolls when it is taller than the
    /// window. A tap on the dimmed page, Escape or a picked line closes it.
    /// </summary>
    public SkiaLayer DrawerLayer { get; private set; }

    private SkiaDrawer _drawer;
    private SkiaLayer _dim;
    private SkiaStack _drawerStack;
    private SkiaScroll _drawerScroll;
    private bool _drawerOpen;

    private SkiaLayer _drawerHost;

    // Over the whole window, drawing nothing but the drawer when it is open. A press anywhere off the bar takes the
    // keyboard off it, as in desktop menu bars (Alt alone, then a click on the page); the press goes on to what is under.
    private SkiaLayer CreateDrawerLayer() => new SkiaLayer
    {
        VerticalOptions = LayoutOptions.Fill,
        ZIndex = 200,
        Children = new List<SkiaControl> { CreateDrawerHost() },
    }
    .WithGestures((me, args, apply) =>
    {
        if (args.Type == AppoMobi.Gestures.TouchActionResult.Down && _onBar && !IsOpen
            && !DrawingRect.Contains(args.Event.Location.X, args.Event.Location.Y))
            LetGoOnPress();
        else if (args.Type == AppoMobi.Gestures.TouchActionResult.Down && !_onBar)
            PaintBar(); // the press took the keyboard off a title Tab had brought it to
        return NotePointer(args);
    });

    private SkiaLayer CreateDrawerHost() => new SkiaLayer
    {
        VerticalOptions = LayoutOptions.Fill,
        IsVisible = false,
        Children = new List<SkiaControl>
        {
            new SkiaLayer { VerticalOptions = LayoutOptions.Fill, BackgroundColor = Color.Parse("#99000000"), Opacity = 0 }
                .Assign(out _dim)
                .OnTapped(me => LeaveBar()), // the dimmed page: closes it
            new SkiaDrawer
            {
                Direction = DrawerDirection.FromLeft,
                HeaderSize = 0,
                Bounces = false,
                WidthRequest = 320,
                HorizontalOptions = LayoutOptions.Start,
                VerticalOptions = LayoutOptions.Fill,
                Content = new SkiaShape
                {
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill,
                    BackgroundColor = Color.Parse("#262B3B"),
                    Children = new List<SkiaControl>
                    {
                        new SkiaStack
                        {
                            Spacing = 0,
                            VerticalOptions = LayoutOptions.Fill,
                            Children = new List<SkiaControl>
                            {
                                new SkiaLabel(_appName)
                                {
                                    FontSize = 18, FontFamily = "FontTextBold", TextColor = Colors.White, Margin = new Thickness(16, 18, 16, 10),
                                    AccessibilityRole = Aria.RolePresentation,
                                },
                                new SkiaShape { HeightRequest = 1, HorizontalOptions = LayoutOptions.Fill, BackgroundColor = Edge },
                                // every line in reach, whatever the window's height
                                new SkiaScroll
                                {
                                    Orientation = ScrollOrientation.Vertical,
                                    VerticalOptions = LayoutOptions.Fill,
                                    Content = new SkiaStack
                                    {
                                        Spacing = 0,
                                        Padding = new Thickness(4, 0, 4, 16),
                                        AccessibilityRole = Aria.RoleMenu,
                                        AccessibilityLabel = "Menu",
                                    }
                                    .WithKeyboardWrap()
                                    .Assign(out _drawerStack),
                                }
                                .Assign(out _drawerScroll),
                            },
                        },
                    },
                }
                .OnTapped(me => LeaveBar()), // a tap on the drawer's empty space closes it too (lines take their own taps)
            }
            .Assign(out _drawer),
        },
    }
    .Assign(out _drawerHost);

    private void OpenDrawer(bool keyboard, int section)
    {
        var canvas = Superview;
        if (canvas == null || DrawerLayer == null)
            return;
        _open = Hamburger;
        _title = -1;
        _lines.Clear();
        _lit = -1;
        _drawerOpen = true;

        // the menus' lines, built anew each time (Recent changes)
        _drawerStack.ClearChildren();
        var sectionStart = new int[_menus.Length];
        for (var m = 0; m < _menus.Length; m++)
        {
            if (m > 0)
                _drawerStack.AddSubView(Separator());
            sectionStart[m] = _lines.Count;
            _drawerStack.AddSubView(new SkiaLabel(_menus[m].Title.ToUpperInvariant())
            {
                FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = Accent, Margin = new Thickness(12, 12, 12, 4),
                AccessibilityRole = Aria.RoleHeading,
            });
            foreach (var line in _menus[m].Lines())
            {
                if (line.Text == null)
                {
                    _drawerStack.AddSubView(Separator());
                    continue;
                }
                if (line.Sub == null)
                {
                    _drawerStack.AddSubView(LineView(line, 0));
                    continue;
                }
                // a line that leads further: its lines under a caption, a step in
                _drawerStack.AddSubView(new SkiaLabel(line.Text) { FontSize = 13, TextColor = Muted, Margin = new Thickness(12, 6, 12, 2), AccessibilityRole = Aria.RoleHeading });
                foreach (var sub in line.Sub())
                    _drawerStack.AddSubView(LineView(sub, 0).WithMargin(12, 0, 0, 0));
            }
        }
        _drawerScroll.ViewportOffsetY = 0;

        _drawer.WidthRequest = Math.Min(320, canvas.Width * 0.85);
        _drawerHost.IsVisible = true;
        _ = _dim.FadeToAsync(1, 200);
        _drawer.IsOpen = true;

        if (keyboard)
        {
            Keys();
            var first = Enumerable.Range(sectionStart[section], _lines.Count - sectionStart[section]).FirstOrDefault(i => _lines[i].Line.Enabled, -1);
            Light(first >= 0 ? first : Step(_lines, -1, InputKey.Home));
        }
        PaintLines();
        PaintBar();
    }

    /// <summary>The drawer slides out and the dim fades; the layer hides once it is out.</summary>
    private void CloseDrawer()
    {
        if (!_drawerOpen)
            return;
        _drawerOpen = false;
        _drawer.IsOpen = false;
        _ = HideDrawerLayer();
    }

    private async Task HideDrawerLayer()
    {
        await _dim.FadeToAsync(0, 200);
        if (!_drawerOpen) // not opened again meanwhile
            _drawerHost.IsVisible = false;
    }

    /// <summary>A finger dragged the drawer closed.</summary>
    private void OnDrawerIsOpenChanged(object sender, bool open)
    {
        if (!open && _drawerOpen && _open == Hamburger)
            LeaveBar();
    }

    /// <summary>A menu's or a submenu's panel: lines on the popup color, a scroll when it is taller than the window.</summary>
    private SkiaShape Panel(string title, out SkiaStack stack, out SkiaScroll scroll) => new SkiaShape
        {
            BackgroundColor = Color.Parse("#262B3B"),
            StrokeColor = Edge,
            StrokeWidth = 1,
            WidthRequest = 240,
            Padding = new Thickness(0, 4), // room above and below the lines; a highlight runs edge to edge
            Shadows = new List<SkiaShadow> { new SkiaShadow { Blur = 12, Y = 4, Opacity = 0.45, Color = Colors.Black } },
            Children = new List<SkiaControl>
            {
                // taller than the window: it scrolls, nothing is out of reach
                new SkiaScroll
                {
                    Orientation = ScrollOrientation.Vertical,
                    Content = new SkiaStack { Spacing = 0, AccessibilityRole = Aria.RoleMenu, AccessibilityLabel = title }
                        .WithKeyboardWrap()
                        .Assign(out stack),
                }
                .Assign(out scroll),
            },
        }
        .WithGestures((me, args, apply) => NotePointer(args));

    /// <summary>As tall as its lines (measured, never guessed: a shorter scroll would shift them), never taller than the
    /// window under the bar: the panel scrolls then.</summary>
    private void FitPanel(SkiaStack stack, SkiaScroll scroll)
    {
        var scale = Superview?.RenderingScale ?? 1f;
        var content = stack.Measure(240 * scale, float.PositiveInfinity, scale).Units.Height;
        var room = Superview == null ? 600 : Superview.Height - 60;
        scroll.HeightRequest = Math.Min(content, Math.Max(120, room));
        scroll.ViewportOffsetY = 0;
    }

    /// <summary>The popup of a menu.</summary>
    private void OpenPopup(int index, bool keyboard)
    {
        var canvas = Superview;
        _open = index;
        _title = -1;
        var panel = Panel(_menus[index].Title, out _stack, out _scroll);
        _lines.Clear();
        _marks.Clear();
        foreach (var line in _menus[index].Lines())
            _stack.AddSubView(line.Text == null ? Separator() : LineView(line, 0));
        FitPanel(_stack, _scroll);
        _popup = canvas.OpenPopupWindow(panel, TitleNode(index));

        _lit = -1;
        if (keyboard)
        {
            Keys();
            Light(Step(_lines, -1, InputKey.Home));
        }
        PaintLines();
    }

    private static SkiaControl Separator() =>
        new SkiaShape { HeightRequest = 1, HorizontalOptions = LayoutOptions.Fill, BackgroundColor = Edge, Margin = new Thickness(8, 4), AccessibilityRole = Aria.RoleSeparator };

    /// <summary>A line of the menu (<paramref name="level"/> 0) or of its submenu (1).</summary>
    private MenuNode LineView(Line line, int level)
    {
        var list = level == 0 ? _lines : _subLines;
        var index = list.Count;
        var opens = level == 0 && line.Sub != null;
        var view = new MenuNode
        {
            HorizontalOptions = LayoutOptions.Fill,
            Padding = new Thickness(12, 7),
            AccessibilityRole = Aria.RoleMenuItem,
            AccessibilityCanInteract = line.Enabled,
            AccessibilityLabel = line.Text,
            AccessibilityIsExpanded = opens ? false : null,
            Activated = () => Pick(level, index),
            Children = new List<SkiaControl>
            {
                new SkiaLabel(line.Text) { FontSize = 14, TextColor = line.Enabled ? Colors.White : Muted, VerticalOptions = LayoutOptions.Center, AccessibilityRole = Aria.RolePresentation },
                new SkiaLabel(opens ? "›" : "") { FontSize = 14, TextColor = Muted, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center, AccessibilityRole = Aria.RolePresentation },
            },
        }
        .OnHovered((me, on) =>
        {
            if (!on)
            {
                // the mouse left the line it lit: no line is lit (a line the keyboard lit, an open submenu's line stay)
                if (_keys)
                    return;
                if (level == 0 && _lit == index && _subOwner != index)
                    _lit = -1;
                else if (level == 1 && _subLit == index)
                    _subLit = -1;
                PaintLines();
                return;
            }
            // a menu opening under a resting mouse leaves the keyboard's line lit; a real move takes over
            if (!MouseTakesOver() || !line.Enabled)
                return;
            _keys = false;
            if (level == 1)
            {
                _inSub = true;
                _subLit = index;
                PaintLines();
                return;
            }
            // the mouse on a line that opens a submenu opens it, on another line the one open closes
            _inSub = false;
            Light(index);
            if (opens)
                OpenSub(index, keyboard: false);
            else
                CloseSub();
        })
        .OnTapped((me, e) =>
        {
            if (Primary(e))
                Pick(level, index);
        });
        if (opens)
        {
            // a point at the line's top-right corner: the submenu opens below it, beside the line, its first line level
            // with this one wherever the menu ended up on the screen
            view.AddSubView(new SkiaShape
            {
                WidthRequest = 1,
                HeightRequest = 1,
                BackgroundColor = Colors.Transparent,
                HorizontalOptions = LayoutOptions.End,
                VerticalOptions = LayoutOptions.Start,
                // on the line's outer edge: past its 12 pt padding to the right, up its 7 pt padding, the panel's 4 pt
                // padding and 1 pt stroke, plus the point itself
                TranslationX = 12,
                TranslationY = -13,
                AccessibilityRole = Aria.RolePresentation,
            }.Assign(out SkiaShape mark));
            _marks[index] = mark;
        }
        list.Add((view, line));
        return view;
    }

    /// <summary>A line picked by a click, Enter or a screen reader: it runs, or opens its submenu with the keyboard in it.</summary>
    private void Pick(int level, int index)
    {
        var list = level == 0 ? _lines : _subLines;
        if (index < 0 || index >= list.Count)
            return;
        var line = list[index].Line;
        if (level == 0 && line.Sub != null)
        {
            OpenSub(index, keyboard: true);
            return;
        }
        if (line.Run == null)
            return;
        LeaveBar();
        line.Run();
    }

    /// <summary>Opens the submenu of menu line <paramref name="owner"/> beside it. <paramref name="keyboard"/>: the keyboard goes into it, on its first line.</summary>
    private void OpenSub(int owner, bool keyboard)
    {
        if (_subOpen && _subOwner == owner)
        {
            if (keyboard)
                EnterSub();
            return;
        }
        CloseSub();
        var line = _lines[owner].Line;
        // a submenu with nothing to pick (Recent before any screen was opened) opens nothing
        var lines = line.Sub?.Invoke();
        if (lines == null || !lines.Any(l => l.Enabled) || !_marks.TryGetValue(owner, out var mark) || Superview == null)
            return;
        var panel = Panel(line.Text, out var stack, out var scroll);
        _subLines.Clear();
        foreach (var l in lines)
            stack.AddSubView(l.Text == null ? Separator() : LineView(l, 1));
        FitPanel(stack, scroll);
        _subOwner = owner;
        _subLit = -1;
        _subOpen = true;
        _lines[owner].View.AccessibilityIsExpanded = true;
        _sub = Superview.OpenPopupWindow(panel, mark);
        if (keyboard)
            EnterSub();
        PaintLines();
    }

    /// <summary>The keyboard goes into the open submenu, on its first line.</summary>
    private void EnterSub()
    {
        _inSub = true;
        Keys();
        LightSub(Step(_subLines, -1, InputKey.Home));
    }

    /// <summary>Closes the submenu (the menu stays).</summary>
    private void CloseSub()
    {
        var wasOpen = _subOpen;
        _subOpen = false; // first: a submenu closed here is no submenu closed from outside
        if (_subOwner >= 0 && _subOwner < _lines.Count)
            _lines[_subOwner].View.AccessibilityIsExpanded = false;
        _subOwner = -1;
        _subLit = -1;
        _inSub = false;
        _subLines.Clear();
        if (wasOpen)
            Superview?.ClosePopupWindow(_sub);
    }

    private void Light(int index)
    {
        _lit = index;
        PaintLines();
        if (index >= 0)
            Superview?.SetAccessibilityFocus(_lines[index].View);
    }

    private void LightSub(int index)
    {
        _subLit = index;
        PaintLines();
        if (index >= 0)
            Superview?.SetAccessibilityFocus(_subLines[index].View);
    }

    /// <summary>The usable line a key moves to: round past either end, dimmed lines skipped.</summary>
    private static int Step(List<(MenuNode View, Line Line)> lines, int from, InputKey key)
    {
        var usable = Enumerable.Range(0, lines.Count).Where(i => lines[i].Line.Enabled).ToList();
        if (usable.Count == 0)
            return -1;
        var at = usable.IndexOf(from);
        return key switch
        {
            InputKey.Home => usable[0],
            InputKey.End => usable[^1],
            InputKey.ArrowDown => at < 0 ? usable[0] : usable[(at + 1) % usable.Count],
            _ => at < 0 ? usable[^1] : usable[(at - 1 + usable.Count) % usable.Count],
        };
    }

    /// <summary>The selected look where the keyboard is (one place at a time), the lighter look under the mouse and on the line an open submenu belongs to.</summary>
    private void PaintLines()
    {
        for (var i = 0; i < _lines.Count; i++)
        {
            var lit = i == _lit || i == _subOwner;
            var selected = i == _lit && _keys && !_inSub;
            _lines[i].View.BackgroundColor = selected ? Selected : lit ? LineHover : Colors.Transparent;
        }
        for (var i = 0; i < _subLines.Count; i++)
        {
            var lit = i == _subLit;
            _subLines[i].View.BackgroundColor = lit && _keys && _inSub ? Selected : lit ? LineHover : Colors.Transparent;
        }
        PaintBar(); // the open title gives up the selected look while the keyboard lights a line
    }

    private void OnPopupWindowClosed(object sender, PopupId id)
    {
        if (_subOpen && id == _sub)
        {
            // the submenu alone closed (Escape, a click on its menu): the menu stays, the keyboard back on its line
            var owner = _subOwner;
            _subOpen = false;
            CloseSub();
            if (KeyboardManager.IsDispatchingKeyDown)
            {
                _closedByKey = true;
                Light(owner);
            }
            else
                PaintLines();
            return;
        }
        if (id != _popup || _open == -1)
            return;
        var open = _open;
        CloseSub();
        _open = -1;
        _lit = -1;
        if (KeyboardManager.IsDispatchingKeyDown)
        {
            // Escape: the canvas closed the menu; one level back, the keyboard stays on its title
            _title = open;
            _closedByKey = true;
            Superview?.SetAccessibilityFocus(TitleNode(open));
            PaintBar();
            return;
        }
        LeaveBar(); // closed from outside: a click elsewhere, the window deactivated
    }

    private bool _closedByKey;

    private void CloseMenu()
    {
        CloseSub();
        var open = _open;
        _open = -1; // first: a menu closed here is no menu closed from outside
        _lit = -1;
        if (open == Hamburger)
            CloseDrawer();
        else if (open != -1)
            Superview?.ClosePopupWindow(_popup);
        PaintBar();
    }

    #endregion

    #region Keyboard

    private static bool Primary(ControlTappedEventArgs e) =>
        (e.Parameters?.Event?.Pointer?.Button ?? AppoMobi.Gestures.MouseButton.Left) == AppoMobi.Gestures.MouseButton.Left;

    private void Keys()
    {
        _keys = true;
        _keysMoves = _pointerMoves;
    }

    private ISkiaGestureListener NotePointer(SkiaGesturesParameters args)
    {
        if (args.Type == AppoMobi.Gestures.TouchActionResult.Pointer)
        {
            var at = (args.Event.Location.X, args.Event.Location.Y);
            if (_pointerAt != at)
            {
                _pointerAt = at;
                _pointerMoves++;
            }
        }
        return null;
    }

    private bool MouseTakesOver() => !_keys || _pointerMoves != _keysMoves;

    private void EnterBar()
    {
        Keys();
        if (_onBar || Superview == null)
            return;
        _onBar = true;
        _back = Superview.KeyboardFocusNode as SkiaControl;
    }

    // Tab (or a screen reader) moved the keyboard focus off the bar and its menus: the bar lets go and leaves the
    // focus where it went, as desktop menu bars do
    private void OnFocusMoved(ISkiaAccessibilityNode node)
    {
        if (!_onBar || node is not SkiaControl control || IsMenuNode(control))
        {
            PaintBar();
            return;
        }

        _onBar = false;
        LeaveBar();
    }

    // a press off the bar: the bar lets go and the press keeps what it reached (no give-back, as desktop menu bars);
    // a title that held the keyboard focus drops it
    private void LetGoOnPress()
    {
        _onBar = false;
        var canvas = Superview;
        if (canvas?.KeyboardFocusNode is SkiaControl node && IsMenuNode(node))
            canvas.KeyboardFocusNode = null;
        LeaveBar();
        if (canvas?.AccessibilityManager.FocusedNode is SkiaControl reader && IsMenuNode(reader))
            canvas.AccessibilityManager.NotifyFocused(null);
    }

    private bool IsMenuNode(SkiaControl control)
    {
        for (var c = control; c != null; c = c.Parent as SkiaControl)
        {
            if (c.AccessibilityRole is { } role && role.StartsWith(Aria.RoleMenu, StringComparison.Ordinal) || ReferenceEquals(c, _aboutView))
                return true;
        }
        return false;
    }

    // another window took the keyboard: the bar lets go of it and its titles turn gray, as desktop menu bars do
    private void OnWindowActiveChanged(object sender, bool active)
    {
        if (!active && _onBar)
            LeaveBar();
        PaintBar();
    }

    private void LeaveBar()
    {
        CloseMenu();
        _title = -1;
        _keys = false;
        if (_onBar)
        {
            _onBar = false;
            GiveBack();
        }
        PaintBar();
    }

    private void GiveBack()
    {
        var canvas = Superview;
        if (canvas == null)
            return;
        canvas.SetAccessibilityFocus(_back); // wins over the canvas' return to the closed menu's title; null cancels it
        if (_back == null)
        {
            canvas.KeyboardFocusNode = null;
            canvas.AccessibilityManager.NotifyFocused(null);
        }
    }

    private void ActivateTitle(int index)
    {
        EnterBar();
        if (IsOpen && _open == index)
        {
            CloseMenu();
            _title = index;
            PaintBar();
        }
        else
            OpenMenu(index, keyboard: true);
    }

    /// <summary>The bar's titles in keyboard order: File, Help when wide, the hamburger alone when narrow.</summary>
    private int[] BarOrder => _narrow ? new[] { Hamburger } : Enumerable.Range(0, _titles.Length).ToArray();

    private int Neighbour(int index, int step)
    {
        var order = BarOrder;
        var at = Array.IndexOf(order, index);
        return order[((at < 0 ? 0 : at) + step + order.Length) % order.Length];
    }

    // the Tooltips & Menus page has its own demo bar with the same letters: Alt is its own while it is open
    private bool Suspended => _route == "menus" || Superview == null || IsDisposed;

    private void OnKeyDown(object sender, InputKey key)
    {
        if (Suspended)
            return;

        if (AboutOpen)
        {
            // the key that opened it (Enter on About) was already used by the canvas
            if (!KeyboardManager.IsKeyHandled && key is InputKey.Escape or InputKey.Enter)
                CloseAbout();
            return;
        }

        _altAlone = key is InputKey.AltLeft or InputKey.AltRight
                    && !KeyboardManager.IsControlPressed && !KeyboardManager.IsShiftPressed && !KeyboardManager.IsMetaPressed;

        // Alt + a title's letter opens its menu, its first line lit; narrow: the hamburger menu, at that section
        if (KeyboardManager.IsAltPressed)
        {
            var index = Array.FindIndex(_menus, m => m.Accelerator == key);
            if (index < 0)
                return;
            // every key the bar acts on is marked used: the browser then does nothing of its own with it (Alt let go
            // would put the keyboard on the browser's menu, an arrow would scroll the page)
            KeyboardManager.MarkKeyHandled(key);
            EnterBar();
            if (_narrow)
            {
                CloseMenu();
                OpenDrawer(keyboard: true, index); // the drawer, the keyboard on that section's first line
            }
            else
                OpenMenu(index, keyboard: true);
            return;
        }

        var closedByKey = _closedByKey;
        _closedByKey = false;
        if (closedByKey && key == InputKey.Escape || KeyboardManager.IsKeyHandled && key is InputKey.Enter or InputKey.Space)
            return;

        if (!IsOpen)
        {
            // keyboard navigation (Tab) brought the keyboard to a title: the keys move on the bar from there
            if (_title < 0 && Superview.KeyboardFocusNode is MenuNode node
                && (node == _hamburger || Array.IndexOf(_titles, node) >= 0)
                && key is InputKey.ArrowLeft or InputKey.ArrowRight or InputKey.ArrowDown)
            {
                EnterBar();
                _title = node == _hamburger ? Hamburger : Array.IndexOf(_titles, node);
            }
            if (_title < 0)
                return;

            switch (key)
            {
                case InputKey.ArrowLeft:
                    _title = Neighbour(_title, -1);
                    break;
                case InputKey.ArrowRight:
                    _title = Neighbour(_title, 1);
                    break;
                case InputKey.ArrowDown:
                case InputKey.Enter:
                case InputKey.Space:
                    KeyboardManager.MarkKeyHandled(key);
                    OpenMenu(_title, keyboard: true);
                    return;
                case InputKey.Escape:
                    KeyboardManager.MarkKeyHandled(key);
                    LeaveBar();
                    return;
                default:
                    return;
            }
            KeyboardManager.MarkKeyHandled(key);
            Keys();
            Superview.SetAccessibilityFocus(TitleNode(_title));
            PaintBar();
            return;
        }

        if (key is not (InputKey.ArrowDown or InputKey.ArrowUp or InputKey.Home or InputKey.End or InputKey.ArrowLeft
            or InputKey.ArrowRight or InputKey.Enter or InputKey.Space or InputKey.Escape))
            return;

        KeyboardManager.MarkKeyHandled(key);
        EnterBar(); // a menu the mouse opened: the keyboard comes along

        // in the submenu: its lines; Left back to the menu (Escape: the canvas closed it, OnPopupWindowClosed)
        if (_inSub && _subOpen)
        {
            switch (key)
            {
                case InputKey.ArrowLeft:
                    var owner = _subOwner;
                    CloseSub();
                    Keys();
                    Light(owner);
                    break;
                case InputKey.Enter:
                case InputKey.Space:
                    if (_subLit >= 0)
                        Pick(1, _subLit);
                    break;
                case InputKey.ArrowRight:
                case InputKey.Escape:
                    break;
                default:
                    Keys();
                    LightSub(Step(_subLines, _subLit, key));
                    break;
            }
            return;
        }

        var litLine = _lit >= 0 ? _lines[_lit].Line : null;
        switch (key)
        {
            case InputKey.ArrowRight when litLine?.Sub != null:
                OpenSub(_lit, keyboard: true);
                break;
            case InputKey.ArrowLeft:
            case InputKey.ArrowRight:
                if (_open != Hamburger)
                    OpenMenu(Neighbour(_open, key == InputKey.ArrowLeft ? -1 : 1), keyboard: true);
                break;
            case InputKey.Enter:
            case InputKey.Space:
                if (_lit >= 0)
                    Pick(0, _lit);
                break;
            case InputKey.Escape:
                var open = _open;
                CloseMenu();
                _title = open;
                Superview.SetAccessibilityFocus(TitleNode(open));
                PaintBar();
                break;
            default:
                CloseSub(); // a submenu the mouse opened closes: the keyboard moves in its menu now
                Keys();
                Light(Step(_lines, _lit, key));
                break;
        }
    }

    /// <summary>Alt let go with nothing pressed with it: the keyboard goes onto the bar, or, when it is there, back where it was.</summary>
    private void OnKeyUp(object sender, InputKey key)
    {
        if (Suspended || key is not (InputKey.AltLeft or InputKey.AltRight) || !_altAlone)
            return;
        _altAlone = false;
        KeyboardManager.MarkKeyHandled(key);
        if (_open != -1 || _title >= 0)
        {
            LeaveBar();
            return;
        }
        EnterBar();
        _title = BarOrder[0];
        Superview.SetAccessibilityFocus(TitleNode(_title));
        PaintBar();
    }

    #endregion
}
