using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>The app can build the shell's nav bar and tab bar itself, or switch them off; built-in bars stay the default.</summary>
public class ShellCustomBarsTests
{
    static async Task Settle(HeadlessCanvasHost host, Task task)
    {
        for (var i = 0; i < 300 && !task.IsCompleted; i++)
            host.AdvanceFrames(1);
        await task;
        host.AdvanceFrames(6);
    }

    static SKColor Pixel(HeadlessCanvasHost host, int x, int y)
    {
        host.AdvanceFrames(2);
        using var image = host.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        return bitmap.GetPixel(x, y);
    }

    static SkiaLayer Page(Color color) => new() { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill, BackgroundColor = color };

    [Fact]
    public async Task AppNavBar_GetsThePageInfo_AndGoesBack()
    {
        using var host = new HeadlessCanvasHost(400, 600, scale: 1f, background: Colors.Black);
        var seen = new List<ShellNavBarInfo>();
        SkiaShell shell = null;
        shell = new SkiaShell
        {
            RootContent = Page(Colors.DarkBlue),
            Routes = { ["details"] = _ => Page(Colors.DarkGreen) },
            Titles = { ["details"] = "Details" },
            NavBarTemplate = info =>
            {
                seen.Add(info);
                return new SkiaShape
                {
                    HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill, BackgroundColor = Colors.Red,
                }.OnTapped(me => { _ = shell.GoBackAsync(false); });
            },
        };
        host.Canvas.Content = shell;
        host.AdvanceFrames(6);

        await Settle(host, shell.GoToAsync("details", animated: false));
        Assert.Equal(new ShellNavBarInfo("details", "Details", true, true), seen.Last());
        Assert.Equal(SKColors.Red, Pixel(host, 200, 20));       // the app's bar, NavBarHeight tall
        Assert.Equal(new SKColor(0, 100, 0), Pixel(host, 200, 300)); // the page below it

        new GestureRobot(host).Tap(200, 20);
        for (var i = 0; i < 100 && shell.CanGoBack; i++)
            host.AdvanceFrames(1);
        Assert.False(shell.CanGoBack);
    }

    static IEnumerable<SkiaControl> All(SkiaControl control) =>
        new[] { control }.Concat(control.Views.SelectMany(All));

    [Fact]
    public async Task BuiltInNavBar_ShowsTheAppsBackAndHomeText()
    {
        using var host = new HeadlessCanvasHost(400, 600, scale: 1f, background: Colors.Black);
        var shell = new SkiaShell
        {
            BackText = "‹  Retour",
            HomeText = "Accueil",
            RootContent = Page(Colors.DarkBlue),
            Routes = { ["details"] = _ => Page(Colors.DarkGreen) },
        };
        host.Canvas.Content = shell;
        host.AdvanceFrames(6);

        await Settle(host, shell.GoToAsync("details", animated: false));
        var buttons = All(shell).OfType<SkiaButton>().ToList();
        var back = Assert.Single(buttons, b => b.Text == "‹  Retour");
        Assert.Equal("Retour", back.AccessibilityLabel);
        Assert.Single(buttons, b => b.Text == "Accueil");
        Assert.DoesNotContain(buttons, b => b.Text is "‹  Back" or "Home");
    }

    [Fact]
    public async Task NavBarOff_ContentStartsAtTheTop()
    {
        using var host = new HeadlessCanvasHost(400, 600, scale: 1f, background: Colors.Black);
        var shell = new SkiaShell
        {
            ShowNavBar = false,
            RootContent = Page(Colors.DarkBlue),
            Routes = { ["details"] = _ => Page(Colors.DarkGreen) },
        };
        host.Canvas.Content = shell;
        host.AdvanceFrames(6);

        await Settle(host, shell.GoToAsync("details", animated: false));
        Assert.Equal(new SKColor(0, 100, 0), Pixel(host, 200, 4));
    }

    [Fact]
    public async Task AppTabBar_SelectsTabs_AndHearsTheChange()
    {
        using var host = new HeadlessCanvasHost(400, 600, scale: 1f, background: Colors.Black);
        var selected = new List<int>();
        SkiaShell shell = null;
        shell = new SkiaShell
        {
            Tabs = new List<ShellTab> { new("one", "One"), new("two", "Two") },
            Routes = { ["one"] = _ => Page(Colors.DarkBlue), ["two"] = _ => Page(Colors.DarkGreen) },
            TabBarTemplate = info => new SkiaRow
            {
                HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill, Spacing = 0,
                Children = info.Tabs.Select((tab, i) => (SkiaControl)new SkiaShape
                {
                    WidthRequest = 200, VerticalOptions = LayoutOptions.Fill, BackgroundColor = Colors.Red,
                }.OnTapped(me => { _ = shell.SelectTabAsync(i); })).ToList(),
            },
        };
        shell.TabSelected += (_, index) => selected.Add(index);
        host.Canvas.Content = shell;
        host.AdvanceFrames(6);

        Assert.Equal(SKColors.Red, Pixel(host, 300, 580));
        new GestureRobot(host).Tap(300, 580);
        for (var i = 0; i < 100 && shell.SelectedTab != 1; i++)
            host.AdvanceFrames(1);
        Assert.Equal(1, shell.SelectedTab);
        Assert.Equal(new[] { 1 }, selected);
        Assert.Equal(new SKColor(0, 100, 0), Pixel(host, 200, 300));
    }

    [Fact]
    public void TabBarOff_ContentFillsToTheBottom()
    {
        using var host = new HeadlessCanvasHost(400, 600, scale: 1f, background: Colors.Black);
        var shell = new SkiaShell
        {
            ShowTabBar = false,
            Tabs = new List<ShellTab> { new("one", "One"), new("two", "Two") },
            Routes = { ["one"] = _ => Page(Colors.DarkBlue), ["two"] = _ => Page(Colors.DarkGreen) },
        };
        host.Canvas.Content = shell;
        host.AdvanceFrames(6);
        Assert.Equal(new SKColor(0, 0, 139), Pixel(host, 200, 596));
    }
}
