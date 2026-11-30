using System.Reflection;
using Hello;
using Hello.Pages;
using Thickness = DrawnUi.Views.Thickness;

namespace HelloBlazor;

/// <summary>
/// The drawn demo: a <see cref="SkiaShell"/> with the root menu underneath and the sample pages pushed on top,
/// wired as HelloWpf's MainWindow and the React demo's main.tsx do.
/// </summary>
public static class HelloApp
{
    private static AppMenuBar _menuBar;

    /// <summary>Builds the canvas content.</summary>
    public static SkiaControl BuildContent()
    {
        var shell = new SkiaShell();
        HelloHead.Attach(shell);
        // The Shapes and Shell pages need the shell itself, so the routes are attached after construction.
        shell.Routes = new Dictionary<string, Func<ShellArguments, SkiaControl>>
        {
            ["cells"] = _ => new CellsPage(),
            ["uneven"] = _ => new UnevenCellsPage(),
            ["images"] = _ => new ImagesPage(),
            ["shapes"] = _ => new ShapesPage(shell),
            ["svg"] = _ => new SvgPage(),
            ["text"] = _ => new TextPage(),
            ["layouts"] = _ => new LayoutsPage(),
            ["looks"] = _ => new LooksPage(),
            ["snapping"] = _ => new SnappingPage(),
            ["animations"] = _ => new AnimationsPage(),
            ["shell"] = _ => new ShellPage(shell),
            ["menus"] = _ => new TooltipsMenusPage(),
            ["editor"] = _ => new EditorPage(),
            ["keyboard"] = _ => new KeyboardPage(),
            ["scroll"] = _ => new ScrollPage(),
            ["shaders"] = _ => new ShadersPage(),
            ["sprites"] = _ => new SpritesPage(),
            ["transforms"] = _ => new TransformsPage(),
            ["reorder"] = _ => new ReorderPage(),
            ["pong"] = _ => new PongPage(),
            ["a11y"] = _ => new AccessibilityPage(),
        };
        shell.Titles = Catalog.Samples.ToDictionary(s => s.Route, s => s.Title);

        // A tap on a page's empty space (or a card's) takes the focus there, so a focused editor lets go of its caret;
        // buttons keep it. The shell's page layer blocks taps below without taking the focus (drawnui-hello-app).
        foreach (var route in shell.Routes.Keys.ToList())
        {
            var makePage = shell.Routes[route];
            shell.Routes[route] = arguments =>
            {
                var page = makePage(arguments);
                page.CanBeFocused = true;
                page.BlockGesturesBelow = true;
                return page;
            };
        }

        shell.RootContent = new RootPage
        {
            SampleSelected = sample => _ = shell.GoToAsync(sample.Route),
        };

        var main = shell;

        return new SkiaLayer
        {
            VerticalOptions = LayoutOptions.Fill,
            Children = new List<SkiaControl>
            {
                // the app menu bar above every page (drawnui-hello-app rule 12), the shell under it
                new SkiaLayer
                {
                    VerticalOptions = LayoutOptions.Fill,
                    Margin = new Thickness(0, 40, 0, 0),
                    Children = new List<SkiaControl> { main },
                },
                new AppMenuBar(HelloHead.Title, () => $"DrawnUi.Blazor {VersionOf(typeof(Canvas))} · SkiaSharp {VersionOf(typeof(SKCanvas))}")
                {
                    VerticalOptions = LayoutOptions.Start,
                    ZIndex = 100,
                }
                .Assign(out _menuBar),
                // the narrow window's menu: a drawer over everything
                _menuBar.DrawerLayer,
#if DEBUG
                // debug builds only, like the React demo's dev-server counter
                new SkiaLabelFps
                {
                    Margin = new Thickness(0, 0, 4, 24),
                    VerticalOptions = LayoutOptions.End,
                    HorizontalOptions = LayoutOptions.End,
                    Rotation = -45,
                    BackgroundColor = Color.Parse("#8B0000"),
                    TextColor = Colors.White,
                    ZIndex = 110,
                },
#endif
            },
        }
        // a right click (long press, Menu key) that no control took shows the library versions
        .OnContextMenu((me, e) =>
        {
            shell.ShowToast($"DrawnUi.Blazor {VersionOf(typeof(Canvas))} · SkiaSharp {VersionOf(typeof(SKCanvas))}", 3000);
            return true;
        });
    }

    private static string VersionOf(Type type)
    {
        var version = type.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                      ?? type.Assembly.GetName().Version?.ToString() ?? "?";
        var plus = version.IndexOf('+');
        return plus > 0 ? version[..plus] : version;
    }
}
