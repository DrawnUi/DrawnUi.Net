using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>Desktop norm: the shell's own nav bar buttons and tabs show a tint under the mouse; touch never hovers.</summary>
public class ShellHoverTests
{
    [Fact]
    public async Task NavBarButtonsAndTabs_TintUnderTheMouse()
    {
        using var host = new HeadlessCanvasHost(400, 600, scale: 1f, background: Colors.Black);
        var shell = new SkiaShell
        {
            Tabs = new List<ShellTab> { new("one", "One"), new("two", "Two") },
            Routes =
            {
                ["one"] = _ => new SkiaLayer(),
                ["two"] = _ => new SkiaLayer(),
                ["details"] = _ => new SkiaLayer(),
            },
        };
        host.Canvas.Content = shell;
        host.AdvanceFrames(6);

        var going = shell.GoToAsync("details", animated: false);
        for (var i = 0; i < 200 && !going.IsCompleted; i++)
            host.AdvanceFrames(1);
        await going;
        host.AdvanceFrames(6);

        var robot = new GestureRobot(host);
        SKColor At(int x, int y)
        {
            host.AdvanceFrames(3);
            using var image = host.Snapshot();
            using var bitmap = SKBitmap.FromImage(image);
            return bitmap.GetPixel(x, y);
        }

        // Back sits at the bar's start, Home at its end, the tabs fill the bottom bar
        foreach (var (x, y, name) in new[] { (14, 28, "Back"), (386, 28, "Home"), (100, 580, "tab One") })
        {
            robot.Hover(390, 300);
            var before = At(x, y);
            robot.Hover(x, y);
            var hovered = At(x, y);
            robot.Hover(390, 300);
            var after = At(x, y);
            Assert.True(hovered.Red > before.Red, $"{name}: no tint under the mouse ({before} -> {hovered})");
            Assert.Equal(before, after);
        }
    }
}
