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
        // search engines and link previews: each page's address and title (the static pre-render, HelloBlazor.Prerender)
        shell.WithPageMeta(
            ("", new PageMeta().WithTitle("Blazor UI demo drawn with SkiaSharp")),
            ("cells", new PageMeta("blazor-virtual-list").WithTitle("Virtual list with recycled cells in Blazor")),
            ("uneven", new PageMeta("blazor-list-variable-height").WithTitle("List with variable row heights in Blazor")),
            ("images", new PageMeta("blazor-images").WithTitle("Images in Blazor: loading, caching, aspect")),
            ("svg", new PageMeta("blazor-svg-rendering").WithTitle("SVG rendering in Blazor")),
            ("shapes", new PageMeta("blazor-shapes").WithTitle("Shapes, gradients and shadows in Blazor")),
            ("text", new PageMeta("blazor-text-rendering").WithTitle("Text rendering in Blazor: spans, emoji, right to left")),
            ("layouts", new PageMeta("blazor-layouts").WithTitle("Blazor UI layouts: stack, row, grid, wrap")),
            ("looks", new PageMeta("blazor-controls").WithTitle("Blazor UI controls: buttons, switches, sliders")),
            ("snapping", new PageMeta("blazor-carousel-drawer").WithTitle("Carousel and drawer with snapping in Blazor")),
            ("animations", new PageMeta("blazor-lottie-gif").WithTitle("Lottie and GIF animations in Blazor")),
            ("shell", new PageMeta("blazor-navigation").WithTitle("Navigation in Blazor: pages, popups, toasts")),
            ("menus", new PageMeta("blazor-context-menu").WithTitle("Tooltips and context menus in Blazor")),
            ("editor", new PageMeta("blazor-text-editor").WithTitle("Text editor control in Blazor")),
            ("keyboard", new PageMeta("blazor-keyboard-input").WithTitle("Keyboard input in Blazor")),
            ("scroll", new PageMeta("blazor-smooth-scrolling").WithTitle("Smooth scrolling in Blazor")),
            ("shaders", new PageMeta("blazor-shaders").WithTitle("GPU shaders in Blazor")),
            ("sprites", new PageMeta("blazor-sprite-animation").WithTitle("Sprite animation in Blazor")),
            ("transforms", new PageMeta("blazor-3d-transforms").WithTitle("2D and 3D transforms in Blazor")),
            ("reorder", new PageMeta("blazor-drag-and-drop-list").WithTitle("Drag-and-drop list reordering in Blazor")),
            ("pong", new PageMeta("blazor-pong-game").WithTitle("Pong game in Blazor").WithImage("og/pong.jpg")
                .WithDescription("Pong written in C# with DrawnUI for Blazor: drawn with SkiaSharp, plays in the browser with keyboard and touch")),
            ("a11y", new PageMeta("blazor-accessibility").WithTitle("Accessible Blazor canvas UI: keyboard and screen readers")));
        // each page's description: its catalog card text
        foreach (var sample in Catalog.Samples)
        {
            if (shell.PageMeta.TryGetValue(sample.Route, out var meta) && meta.Description.Length == 0)
                shell.PageMeta[sample.Route] = meta.WithDescription(sample.Text);
        }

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
