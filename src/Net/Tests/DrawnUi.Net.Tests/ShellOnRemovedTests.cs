using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// IVisibilityAware.OnRemoved: once per removal from a stack (page pop, popup, modal, toast), after the exit
/// animation and before the view is disposed; never for a page that is only covered or for a tab switch.
/// </summary>
public class ShellOnRemovedTests
{
    sealed class Probe : SkiaLayer, IVisibilityAware
    {
        public readonly List<string> Log = new();
        public bool DisposedAtRemoved;

        public Probe()
        {
            HorizontalOptions = LayoutOptions.Fill;
            VerticalOptions = LayoutOptions.Fill;
        }

        public override void OnAppearing() => Log.Add("appearing");
        public override void OnAppeared() => Log.Add("appeared");
        public override void OnDisappearing() => Log.Add("disappearing");
        public override void OnDisappeared() => Log.Add("disappeared");

        public void OnRemoved()
        {
            Log.Add("removed");
            DisposedAtRemoved = IsDisposed;
        }

        public int Removed => Log.Count(x => x == "removed");
    }

    static async Task Settle(HeadlessCanvasHost host, Task task)
    {
        for (var i = 0; i < 300 && !task.IsCompleted; i++)
            host.AdvanceFrames(1);
        await task;
        host.AdvanceFrames(6);
    }

    static (HeadlessCanvasHost Host, SkiaShell Shell, Dictionary<string, Probe> Made) Create()
    {
        var made = new Dictionary<string, Probe>();
        Probe Make(string name) => made[name] = new Probe();
        var host = new HeadlessCanvasHost(400, 600, scale: 1f, background: Colors.Black);
        var shell = new SkiaShell
        {
            Tabs = new List<ShellTab> { new("one", "One"), new("two", "Two") },
            Routes =
            {
                ["one"] = _ => Make("one"),
                ["two"] = _ => Make("two"),
                ["a"] = _ => Make("a"),
                ["b"] = _ => Make("b"),
            },
        };
        host.Canvas.Content = shell;
        host.AdvanceFrames(6);
        return (host, shell, made);
    }

    [Fact]
    public async Task PagePop_RemovedOnceAfterAnimationBeforeDispose_CoveredPageNot()
    {
        var (host, shell, made) = Create();
        using var _ = host;

        await Settle(host, shell.GoToAsync("a"));
        await Settle(host, shell.GoToAsync("b"));
        Assert.Equal(0, made["a"].Removed); // covered, not removed

        await Settle(host, shell.GoBackAsync());
        Assert.Equal(1, made["b"].Removed);
        Assert.False(made["b"].DisposedAtRemoved);
        Assert.Equal("removed", made["b"].Log[^1]);
        Assert.True(made["b"].Log.IndexOf("disappearing") < made["b"].Log.IndexOf("removed"));
        Assert.Equal(0, made["a"].Removed);

        await Settle(host, shell.GoBackAsync());
        Assert.Equal(1, made["a"].Removed);
        Assert.Equal(1, made["b"].Removed);
    }

    [Fact]
    public async Task TabSwitch_NoRemoved()
    {
        var (host, shell, made) = Create();
        using var _ = host;

        await Settle(host, shell.GoToAsync("a"));
        await Settle(host, shell.SelectTabAsync(1));
        await Settle(host, shell.SelectTabAsync(0));

        Assert.All(made.Values, p => Assert.Equal(0, p.Removed));
    }

    [Fact]
    public async Task PopToRoot_EachPoppedPageRemovedOnce()
    {
        var (host, shell, made) = Create();
        using var _ = host;

        await Settle(host, shell.GoToAsync("a"));
        await Settle(host, shell.GoToAsync("b"));
        await Settle(host, shell.PopToRootAsync());

        Assert.Equal(1, made["a"].Removed);
        Assert.Equal(1, made["b"].Removed);
        Assert.Equal(0, made["one"].Removed);
    }

    [Fact]
    public async Task PopTabToRoot_PagesPassedThroughNeverAppear()
    {
        var (host, shell, made) = Create();
        using var _ = host;

        await Settle(host, shell.GoToAsync("a"));
        await Settle(host, shell.GoToAsync("b"));
        var aBefore = made["a"].Log.Count;
        var rootAppeared = made["one"].Log.Count(x => x == "appeared");

        await Settle(host, shell.PopTabToRootAsync());

        var aAfter = made["a"].Log.Skip(aBefore).ToList();
        Assert.DoesNotContain("appeared", aAfter);
        Assert.Equal("removed", aAfter[^1]);
        Assert.Equal(1, made["b"].Removed);
        Assert.Equal(rootAppeared + 1, made["one"].Log.Count(x => x == "appeared"));
        Assert.Same(made["one"], shell.GetTopmostView());
    }

    [Fact]
    public async Task QuickTabChanges_LastOneShown()
    {
        var (host, shell, made) = Create();
        using var _ = host;
        shell.AnimateTabs = true;

        var a = shell.SelectTabAsync(1);
        var b = shell.SelectTabAsync(0);
        var c = shell.SelectTabAsync(1);
        await Settle(host, Task.WhenAll(a, b, c));

        Assert.Same(made["two"], shell.GetTopmostView());
    }

    [Fact]
    public async Task Overlays_RemovedOnceBeforeDispose()
    {
        var (host, shell, _) = Create();
        using var __ = host;

        var popup = new Probe { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, WidthRequest = 100, HeightRequest = 100 };
        await Settle(host, shell.OpenPopupAsync(popup));
        await Settle(host, shell.ClosePopupAsync());
        Assert.Equal(1, popup.Removed);
        Assert.False(popup.DisposedAtRemoved);

        var modal = new Probe();
        await Settle(host, shell.PushModalAsync(modal));
        await Settle(host, shell.PopModalAsync());
        Assert.Equal(1, modal.Removed);
        Assert.False(modal.DisposedAtRemoved);

        var toast = new Probe { HeightRequest = 40 };
        shell.ShowToast(toast, 10);
        host.AdvanceFrames(6);
        await Settle(host, shell.CloseAllToasts());
        Assert.Equal(1, toast.Removed);
        Assert.False(toast.DisposedAtRemoved);
    }
}
