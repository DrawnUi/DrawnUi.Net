using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>A control that takes input by its own class default, on a page pushed into SkiaShell: a Tab stop once the page has settled.</summary>
public class AccessibilityPushedPageTests
{
    sealed class Knob : SkiaShape
    {
        readonly bool _takesInput;

        public Knob(string label, bool takesInput)
        {
            _takesInput = takesInput;
            InputTransparent = !takesInput;
            AccessibilityRole = Aria.RoleButton;
            AccessibilityLabel = label;
            WidthRequest = 80;
            HeightRequest = 40;
        }

        protected override bool DefaultAccessibilityCanInteract() => _takesInput;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ControlOnPushedPageIsATabStop(bool onlyRequestedFrames)
    {
        using var host = new HeadlessCanvasHost(400, 600, scale: 1f, background: Colors.Black);
        var shell = new SkiaShell
        {
            Tabs = new List<ShellTab> { new("one", "One") },
            Routes =
            {
                ["one"] = _ => new SkiaLayer { VerticalOptions = LayoutOptions.Fill, Children = { new Knob("Still", false) } },
                ["a"] = _ => new SkiaLayer { VerticalOptions = LayoutOptions.Fill, Children = { new Knob("Knob", true) } },
            },
        };
        var manager = host.Canvas.AccessibilityManager;
        // as the heads do: a rebuild the rate limit skipped is made once it allows, with no frame drawn
        long? due = null;
        manager.RebuildSkipped += remaining => due = remaining;
        host.Canvas.Content = shell;
        host.AdvanceFrames(6);

        Assert.Contains(manager.Snapshot, n => n.Label == "Still");

        var push = shell.GoToAsync("a");
        for (var i = 0; i < 400 && (!push.IsCompleted || host.NeedsFrame); i++)
        {
            if (!onlyRequestedFrames || host.NeedsFrame)
                host.RenderFrame(16);
            else
                await Task.Delay(1);
        }

        await push;
        // the covered page is hidden as the push ends: the frames that asks for
        for (var i = 0; i < 60 && host.NeedsFrame; i++)
            host.RenderFrame(16);

        if (due is { } wait)
        {
            await Task.Delay((int)wait + 16);
            manager.RefreshIfStale(1f);
        }

        Assert.DoesNotContain(manager.Snapshot, n => n.Label == "Still");
        var knob = Assert.Single(manager.Snapshot, n => n.Label == "Knob");
        Assert.True(knob.CanInteract);
        Assert.Equal("Knob", (manager.NextTabStop(null, true) as SkiaControl)?.AccessibilityLabel);
    }
}
