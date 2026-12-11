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

    readonly List<(string Name, SkiaControl Screen, Button3D Tab, ActionOnTickAnimator Camera)> _screens = new();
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
        // The order of the Rust example's tabs; the screens not ported yet are left out.
        Add(tabs, screens, "City", CityScreen(), CityCamera);
        Add(tabs, screens, "Sunset", SunsetScreen(), SunsetCamera);
        Show(0);
    }

    void Add(SkiaRow tabs, SkiaLayer screens, string name, SkiaLayout content, Action<float> camera)
    {
        var index = _screens.Count;
        var screen = new SkiaScroll { VerticalOptions = LayoutOptions.Fill, IsVisible = false, Content = content };
        var tab = new Button3D(name, Theme.Quiet, 110) { AccessibilityRole = Aria.RoleTab }.OnTapped(_ => Show(index));
        tabs.AddSubView(tab);
        screens.AddSubView(screen);
        _screens.Add((name, screen, tab, new ActionOnTickAnimator(screen, _ => camera(Seconds))));
        camera(0);
    }

    /// <summary>Shows screen <paramref name="index"/>; the others stop.</summary>
    internal void Show(int index)
    {
        if (_shown == index)
            return;
        _shown = index;
        for (var i = 0; i < _screens.Count; i++)
        {
            var (_, screen, tab, camera) = _screens[i];
            var on = i == index;
            screen.IsVisible = on;
            tab.Fill = on ? Theme.Accent : Theme.Quiet;
            tab.AccessibilityIsPressed = on;
            if (on)
                camera.Start();
            else
                camera.Stop();
        }
    }

    /// <summary>For <see cref="PerfProbe"/>: shows the screen called <paramref name="name"/> (any case).</summary>
    internal void ProbeShow(string name) => Show(_screens.FindIndex(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));

    /// <summary>For <see cref="PerfProbe"/>: every 3D view of the shown screen has read its model.</summary>
    internal bool ProbeReady => Models3D(_screens[_shown].Screen).All(m => m.LoadState == LoadState3D.Ready);

    static IEnumerable<SkiaModel3D> Models3D(SkiaControl control) =>
        (control is SkiaModel3D model ? new[] { model } : Enumerable.Empty<SkiaModel3D>())
        .Concat((control is IWithContent { Content: SkiaControl content } ? new[] { content } : (IEnumerable<SkiaControl>)control.Views).SelectMany(Models3D));

    float _width;

    /// <summary>The views of the city: landscape on a desktop, taller than wide on a phone so the towers still fill it (as the Rust example).</summary>
    protected override void OnMeasured()
    {
        base.OnMeasured();
        var width = (float)MeasuredSize.Units.Width;
        if (width <= 0 || float.IsInfinity(width) || width == _width)
            return;
        _width = width;
        var height = Math.Clamp((width - 40) * 0.6f, 420, 620);
        foreach (var model in _screens.SelectMany(s => Models3D(s.Screen)))
            model.HeightRequest = height;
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

    /// <summary>A row of switches under a view.</summary>
    static SkiaRow Switches(params SkiaControl[] buttons) => new() { Spacing = 8, HorizontalOptions = LayoutOptions.Center, Children = buttons.ToList() };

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
