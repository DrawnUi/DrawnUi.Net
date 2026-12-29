using System.Numerics;

namespace Add3dGallery;

/// <summary>
/// Whole 3D scenes with the add-on's effects (port of DrawnUI for Rust's shaders3d example): a row of screen tabs over one
/// screen at a time. A hidden screen draws nothing and its camera stops.
/// </summary>
public partial class ShadersPage : SkiaLayer
{
    /// <summary>The large models and panoramas, served next to the gallery (not shipped inside the app).</summary>
    internal static readonly string Files = "https://add3d.drawnui.net/files/";

    readonly List<(string Name, SkiaScroll Screen, Button3D Tab, ActionOnTickAnimator Camera, Action Load)> _screens = new();
    readonly long _start = System.Diagnostics.Stopwatch.GetTimestamp();
    int _shown = -1;

    /// <summary>Seconds since the page was made: every camera drift reads it.</summary>
    float Seconds => (float)System.Diagnostics.Stopwatch.GetElapsedTime(_start).TotalSeconds;

    public ShadersPage()
    {
        VerticalOptions = LayoutOptions.Fill;
        SkiaRow tabs;
        SkiaLayer screens;
        Children = new List<SkiaControl>
        {
            new SkiaGrid
            {
                RowSpacing = 0,
                VerticalOptions = LayoutOptions.Fill,
                Children =
                {
                    new SkiaScroll
                    {
                        Orientation = ScrollOrientation.Horizontal,
                        HorizontalOptions = LayoutOptions.Fill,
                        HeightRequest = 60,
                        Content = new SkiaRow
                        {
                            Spacing = 8,
                            Padding = new Thickness(20, 10),
                            HorizontalOptions = LayoutOptions.Center,
                            AccessibilityRole = Aria.RoleTabList,
                            AccessibilityLabel = "Scenes",
                        }.Assign(out tabs),
                    }.SetGrid(0, 0),
                    new SkiaLayer { VerticalOptions = LayoutOptions.Fill }.Assign(out screens).SetGrid(0, 1),
                }
            }.WithRowDefinitions("Auto,*"),
        };
        // The order of the Rust example's tabs.
        Add(tabs, screens, "Slots", SlotsScreen, SlotsFrame);
        Add(tabs, screens, "Lights", LightsScreen, LightsFrame);
        Add(tabs, screens, "Studio", StudioScreen, _ => { });
        Add(tabs, screens, "Street", StreetScreen, StreetCamera);
        Add(tabs, screens, "City", CityScreen, CityCamera);
        Add(tabs, screens, "Sunset", SunsetScreen, SunsetCamera);
        Add(tabs, screens, "Glow", GlowScreen, GlowCamera);
        Add(tabs, screens, "Motion", MotionScreen, MotionFrame);
        Add(tabs, screens, "Crowd", CrowdScreen, CrowdFrame);
        Show(0);
    }

    void Add(SkiaRow tabs, SkiaLayer screens, string name, Func<SkiaLayout> create, Action<float> camera)
    {
        var index = _screens.Count;
        var screen = new SkiaScroll { VerticalOptions = LayoutOptions.Fill, IsVisible = false };
        var tab = new Button3D(name, Theme.Quiet, 110) { AccessibilityRole = Aria.RoleTab }.OnTapped(_ => Show(index));
        tabs.AddSubView(tab);
        screens.AddSubView(screen);
        void Load()
        {
            screen.Content = create();
            camera(0);
            _width = 0; // Include newly created views on the next measure at the same width.
        }
        _screens.Add((name, screen, tab, new ActionOnTickAnimator(screen, _ => camera(Seconds)), Load));
        // In WebAssembly, decoding all the other tabs competes with the visible scene on the UI thread.
        if (!OperatingSystem.IsBrowser())
            Load();
    }

    /// <summary>Shows screen <paramref name="index"/>; the others stop.</summary>
    internal void Show(int index)
    {
        if (_shown == index)
            return;
        // the new screen first, then the others go: a step that fails never leaves the page empty
        var next = _screens[index];
        if (next.Screen.Content == null)
            next.Load();
        next.Screen.IsVisible = true;
        for (var i = 0; i < _screens.Count; i++)
        {
            var (_, screen, tab, camera, _) = _screens[i];
            var on = i == index;
            screen.IsVisible = on;
            tab.Fill = on ? Theme.Accent : Theme.Quiet;
            tab.AccessibilityIsPressed = on;
            if (on)
                camera.Start();
            else
                camera.Stop();
        }

        _shown = index;
    }

    /// <summary>For <see cref="PerfProbe"/>: shows the screen called <paramref name="name"/> (any case).</summary>
    internal void ProbeShow(string name) => Show(_screens.FindIndex(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));

    /// <summary>For <see cref="PerfProbe"/>: every 3D view of the shown screen has read its model.</summary>
    // Crowd uses a SkiaScene3D populated asynchronously, so it has no SkiaModel3D to wait for.
    internal bool ProbeReady => _screens[_shown].Name == "Crowd"
        ? _barrelReady && _crowdShown == _crowdAsked
        : Models3D(_screens[_shown].Screen).All(m => m.LoadState == LoadState3D.Ready);

    static IEnumerable<SkiaModel3D> Models3D(SkiaControl control) =>
        (control is SkiaModel3D model ? new[] { model } : Enumerable.Empty<SkiaModel3D>())
        .Concat((control is IWithContent { Content: SkiaControl content } ? new[] { content } : (IEnumerable<SkiaControl>)control.Views).SelectMany(Models3D));

    float _width;
    readonly List<(SkiaControl View, float Ratio, float Min, float Max)> _sized = new();

    /// <summary>A view whose height follows the page's width, clamped (as the Rust example): landscape on a desktop, taller on a phone.</summary>
    T Sized<T>(T view, float ratio, float min, float max) where T : SkiaControl
    {
        _sized.Add((view, ratio, min, max));
        return view;
    }

    /// <summary>A 3D view with <paramref name="text"/> over its middle until its file is there.</summary>
    static SkiaLayer Loading(SkiaModel3D view, string text)
    {
        SkiaLabel label = null;

        void Show(SkiaModel3D me)
        {
            label.IsVisible = me.LoadState != LoadState3D.Ready;
            label.Text = me.LoadState == LoadState3D.Failed ? "This model did not load. Check the connection and open the page again." : text;
        }

        view.LoadStateChanged += (_, _) => Show(view);
        return new SkiaLayer
        {
            Children =
            {
                view,
                new SkiaLabel(text)
                {
                    FontSize = 16,
                    FontFamily = Theme.Title,
                    TextColor = Theme.Page,
                    HorizontalTextAlignment = DrawTextAlignment.Center,
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.Center,
                    InputTransparent = true,
                }.Assign(out label).Initialize(_ => Show(view)),
            }
        };
    }

    readonly List<(SkiaLayout Box, float Width, float Height)> _fitted = new();
    readonly List<(SkiaLayout Row, float Width)> _tiles = new();

    /// <summary>A demo field drawn at <paramref name="width"/> x <paramref name="height"/> points, scaled down as a whole on a narrower screen.</summary>
    SkiaLayout Fitted(float width, float height, SkiaControl content)
    {
        var box = new SkiaLayout
        {
            WidthRequest = width, HeightRequest = height, HorizontalOptions = LayoutOptions.Center,
            Children = { new RescalingLayout { LogicalWidth = width, LogicalHeight = height, Children = { content } } },
        };
        _fitted.Add((box, width, height));
        return box;
    }

    /// <summary>A centered row of demo tiles <paramref name="width"/> points wide in all; a centered column when the screen is narrower.</summary>
    SkiaLayout Tiles(float width, params SkiaControl[] tiles)
    {
        var row = new SkiaLayout { Type = LayoutType.Row, Spacing = 18, HorizontalOptions = LayoutOptions.Center, Children = tiles.ToList() };
        _tiles.Add((row, width));
        return row;
    }

    /// <summary>How much a field <paramref name="width"/> points wide is scaled to fit the page.</summary>
    static float Fit(float page, float width) => MathF.Min(1, (page - 40) / width);

    protected override void OnMeasured()
    {
        base.OnMeasured();
        var width = (float)MeasuredSize.Units.Width;
        if (width <= 0 || float.IsInfinity(width) || width == _width)
            return;
        _width = width;
        foreach (var (view, ratio, min, max) in _sized)
            view.HeightRequest = Math.Clamp((width - 40) * ratio, min, max);
        foreach (var (box, w, h) in _fitted)
        {
            var k = Fit(width, w);
            box.WidthRequest = MathF.Round(w * k);
            box.HeightRequest = MathF.Round(h * k);
        }
        foreach (var (row, w) in _tiles)
            row.Type = Fit(width, w) < 1 ? LayoutType.Column : LayoutType.Row;
    }

    /// <summary>The page shows or hides as a whole: its shown screen's camera with it.</summary>
    protected override void OnPropertyChanged(string propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName != nameof(IsVisible) || _shown < 0)
            return;
        var camera = _screens[_shown].Camera;
        if (IsVisible)
            camera.Start();
        else
            camera.Stop();
    }

    /// <summary>A screen: its title, the 3D view, its switches and captions, in a column.</summary>
    static SkiaStack Screen(string title, SkiaControl view, SkiaControl switches, params string[] captions)
    {
        var column = new SkiaStack { Spacing = 10, Padding = new Thickness(20) };
        column.Children = new List<SkiaControl>
        {
            new SkiaLabel(title) { FontSize = 20, FontFamily = Theme.Title, TextColor = Theme.Ink, HorizontalOptions = LayoutOptions.Center, AccessibilityRole = Aria.RoleHeading },
            view,
            switches,
        }.Concat(captions.Select(Caption)).ToList();
        return column;
    }

    static SkiaLabel Caption(string text) => new(text) { FontSize = 12, TextColor = Theme.Muted, HorizontalOptions = LayoutOptions.Center, HorizontalTextAlignment = DrawTextAlignment.Center };

    /// <summary>A row of switches under a view; on a narrow phone they wrap instead of squeezing.</summary>
    static SkiaWrap Switches(params SkiaControl[] buttons) => new() { Spacing = 8, HorizontalOptions = LayoutOptions.Center, Children = buttons.ToList() };

    /// <summary>A switch: gold while on.</summary>
    static Button3D Toggle(string caption, bool on, Action<bool> apply, double width = 150)
    {
        var state = on;
        var button = new Button3D(caption, on ? Theme.Accent : Theme.Quiet, width) { AccessibilityIsPressed = on };
        return button.OnTapped(me =>
        {
            state = !state;
            me.Fill = state ? Theme.Accent : Theme.Quiet;
            me.AccessibilityIsPressed = state;
            apply(state);
        });
    }

    /// <summary>A sky gradient behind a 3D view, top to bottom.</summary>
    static SkiaGradient Sky(Color[] colors, float[] stops) => new()
    {
        StartXRatio = 0, StartYRatio = 0, EndXRatio = 0, EndYRatio = 1,
        Colors = colors.ToList(),
        ColorPositions = stops.Select(s => (double)s).ToList(),
    };

    static Vector3 V(float x, float y, float z) => new(x, y, z);
}
