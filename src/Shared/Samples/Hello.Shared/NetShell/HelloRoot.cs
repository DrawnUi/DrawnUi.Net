using DrawnUi.Draw;
using DrawnUi.Views;
using Hello.Pages;

namespace Hello;

/// <summary>The whole Hello screen for a head without MAUI: the shell with every page, the app menu bar above it.</summary>
public static class HelloRoot
{
    /// <summary>The canvas background of every Hello app.</summary>
    public static Color Background => Color.Parse("#212529");

    /// <summary>Creates the shell with the root menu and the sample pages.</summary>
    public static SkiaShell CreateShell()
    {
        // tooltips in the app's popup palette (the menus' panel and edge), so they stand out on the #2B3035 cards
        Super.TooltipStyle = new TooltipStyle
        {
            BackgroundColor = Color.Parse("#262B3B"),
            BorderColor = Color.Parse("#3B4256"),
            TextColor = DrawnUi.Draw.Colors.White,
        };

        var shell = new SkiaShell();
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
        return shell;
    }

    /// <summary>Puts the shell under the app menu bar. <paramref name="versions"/> is what About and a long press show.</summary>
    public static SkiaLayer Build(SkiaShell shell, string title, Func<string> versions)
    {
        var menuBar = new AppMenuBar(title, versions)
        {
            VerticalOptions = LayoutOptions.Start,
            ZIndex = 100,
        };

        return new SkiaLayer
        {
            VerticalOptions = LayoutOptions.Fill,
            Children = new List<SkiaControl>
            {
                new SkiaLayer
                {
                    VerticalOptions = LayoutOptions.Fill,
                    Margin = new Thickness(0, 40, 0, 0),
                    Children = new List<SkiaControl> { shell },
                },
                menuBar,
                // the narrow window's menu: a drawer over everything
                menuBar.DrawerLayer,
#if DEBUG
                new SkiaLabelFps
                {
                    Margin = new Thickness(0, 0, 4, 24),
                    VerticalOptions = LayoutOptions.End,
                    HorizontalOptions = LayoutOptions.End,
                    Rotation = -45,
                    BackgroundColor = Color.Parse("#8B0000"),
                    TextColor = DrawnUi.Draw.Colors.White,
                    ZIndex = 110,
                },
#endif
            },
        }
        .OnContextMenu((me, e) =>
        {
            shell.ShowToast(versions(), 3000);
            return true;
        });
    }
}
