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
            ("", new PageMeta().WithTitle($"{HelloHead.SeoName} UI demo drawn with SkiaSharp")),
            ("cells", new PageMeta($"{HelloHead.AddressPrefix}-virtual-list").WithTitle($"Virtual list with recycled cells in {HelloHead.SeoName}")),
            ("uneven", new PageMeta($"{HelloHead.AddressPrefix}-list-variable-height").WithTitle($"List with variable row heights in {HelloHead.SeoName}")),
            ("images", new PageMeta($"{HelloHead.AddressPrefix}-images").WithTitle($"Images in {HelloHead.SeoName}: loading, caching, aspect")),
            ("svg", new PageMeta($"{HelloHead.AddressPrefix}-svg-rendering").WithTitle($"SVG rendering in {HelloHead.SeoName}")),
            ("shapes", new PageMeta($"{HelloHead.AddressPrefix}-shapes").WithTitle($"Shapes, gradients and shadows in {HelloHead.SeoName}")),
            ("text", new PageMeta($"{HelloHead.AddressPrefix}-text-rendering").WithTitle($"Text rendering in {HelloHead.SeoName}: spans, emoji, right to left")),
            ("layouts", new PageMeta($"{HelloHead.AddressPrefix}-layouts").WithTitle($"{HelloHead.SeoName} UI layouts: stack, row, grid, wrap")),
            ("looks", new PageMeta($"{HelloHead.AddressPrefix}-controls").WithTitle($"{HelloHead.SeoName} UI controls: buttons, switches, sliders")),
            ("snapping", new PageMeta($"{HelloHead.AddressPrefix}-carousel-drawer").WithTitle($"Carousel and drawer with snapping in {HelloHead.SeoName}")),
            ("animations", new PageMeta($"{HelloHead.AddressPrefix}-lottie-gif").WithTitle($"Lottie and GIF animations in {HelloHead.SeoName}")),
            ("shell", new PageMeta($"{HelloHead.AddressPrefix}-navigation").WithTitle($"Navigation in {HelloHead.SeoName}: pages, popups, toasts")),
            ("menus", new PageMeta($"{HelloHead.AddressPrefix}-context-menu").WithTitle($"Tooltips and context menus in {HelloHead.SeoName}")),
            ("editor", new PageMeta($"{HelloHead.AddressPrefix}-text-editor").WithTitle($"Text editor control in {HelloHead.SeoName}")),
            ("keyboard", new PageMeta($"{HelloHead.AddressPrefix}-keyboard-input").WithTitle($"Keyboard input in {HelloHead.SeoName}")),
            ("scroll", new PageMeta($"{HelloHead.AddressPrefix}-smooth-scrolling").WithTitle($"Smooth scrolling in {HelloHead.SeoName}")),
            ("shaders", new PageMeta($"{HelloHead.AddressPrefix}-shaders").WithTitle($"GPU shaders in {HelloHead.SeoName}")),
            ("sprites", new PageMeta($"{HelloHead.AddressPrefix}-sprite-animation").WithTitle($"Sprite animation in {HelloHead.SeoName}")),
            ("transforms", new PageMeta($"{HelloHead.AddressPrefix}-3d-transforms").WithTitle($"2D and 3D transforms in {HelloHead.SeoName}")),
            ("reorder", new PageMeta($"{HelloHead.AddressPrefix}-drag-and-drop-list").WithTitle($"Drag-and-drop list reordering in {HelloHead.SeoName}")),
            ("pong", new PageMeta($"{HelloHead.AddressPrefix}-pong-game").WithTitle($"Pong game in {HelloHead.SeoName}").WithImage("og/pong.jpg")
                .WithDescription($"Pong written in C# with {HelloHead.Title}: drawn with SkiaSharp, plays in the browser with keyboard and touch")),
            ("a11y", new PageMeta($"{HelloHead.AddressPrefix}-accessibility").WithTitle($"Accessible {HelloHead.SeoName} canvas UI: keyboard and screen readers")));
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
                new AppMenuBar(HelloHead.Title, () => $"{HelloHead.LibraryName} {VersionOf(typeof(Canvas))} · SkiaSharp {VersionOf(typeof(SKCanvas))}")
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
            shell.ShowToast($"{HelloHead.LibraryName} {VersionOf(typeof(Canvas))} · SkiaSharp {VersionOf(typeof(SKCanvas))}", 3000);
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
