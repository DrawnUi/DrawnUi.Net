using DrawnUi.Controls;
using DrawnUi.Draw;
using Xunit;

namespace UnitTests;

/// <summary>
/// SkiaViewSwitcher pages (the MAUI SkiaShell's NavigationLayout): IVisibilityAware.OnRemoved once per pop, also for a
/// preserved page (kept, not disposed), never for a covered page; PopTabToRoot leaves the switcher on the tab root.
/// </summary>
public class SwitcherOnRemovedTests
{
    class Probe : SkiaLayout, IVisibilityAware
    {
        public int Removed;
        public bool DisposedAtRemoved;

        public void OnRemoved()
        {
            Removed++;
            DisposedAtRemoved = IsDisposed;
        }
    }

    static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(10);
        Assert.True(condition());
    }

    static (SkiaViewSwitcher Switcher, SkiaLayout Root) Create()
    {
        var root = new SkiaLayout { Tag = "root" };
        var switcher = new SkiaViewSwitcher { AnimatePages = false, AnimateTabs = false };
        switcher.AddSubView(root);
        switcher.SelectedIndex = 0;
        return (switcher, root);
    }

    static async Task Push(SkiaViewSwitcher switcher, SkiaControl page, bool preserve = false)
    {
        await Until(() => !switcher.NavigationBusy);
        switcher.PushView(page, false, preserve);
        await Until(() => switcher.TopView == page && !switcher.NavigationBusy);
    }

    [Fact]
    public async Task Pop_RemovedOnce_CoveredNot()
    {
        var (switcher, root) = Create();
        await Until(() => switcher.TopView == root);
        var a = new Probe();
        var b = new Probe();
        await Push(switcher, a);
        await Push(switcher, b);
        Assert.Equal(0, a.Removed);

        await switcher.PopPage();
        await Until(() => switcher.TopView == a && b.Removed > 0);
        await Task.Delay(50);
        Assert.Equal(1, b.Removed);
        Assert.False(b.DisposedAtRemoved);
        Assert.Equal(0, a.Removed);
        Assert.Null(b.Parent);
    }

    [Fact]
    public async Task PreservedPop_RemovedNotDisposed()
    {
        var (switcher, root) = Create();
        await Until(() => switcher.TopView == root);
        var kept = new Probe();
        await Push(switcher, kept, preserve: true);

        await switcher.PopPage();
        await Until(() => switcher.TopView == root && kept.Removed > 0);
        Assert.Equal(1, kept.Removed);
        Assert.False(kept.IsDisposed);

        // pushed again and popped again: removed again
        await Push(switcher, kept, preserve: true);
        await switcher.PopPage();
        await Until(() => switcher.TopView == root && kept.Removed > 1);
        Assert.Equal(2, kept.Removed);
        Assert.False(kept.IsDisposed);
    }

    [Fact]
    public async Task PreservedReuse_PopTabToRoot_ReturnsToRoot()
    {
        var (switcher, root) = Create();
        await Until(() => switcher.TopView == root);
        var kept = new Probe();
        var top = new Probe();

        await Push(switcher, kept, preserve: true);
        await switcher.PopPage();
        await Until(() => switcher.TopView == root);
        await Push(switcher, kept, preserve: true);
        await Push(switcher, top);

        await switcher.PopTabToRoot();

        Assert.Same(root, switcher.TopView);
        Assert.Same(root, switcher.ActiveView?.View);
        Assert.Equal(2, kept.Removed);
        Assert.Equal(1, top.Removed);
        Assert.False(kept.IsDisposed);
        Assert.True(top.IsDisposed);
        Assert.Equal(0, switcher.GetCurrentTabNavigationIndex());

        // the switcher works on after it: a push shows the page, a pop comes back to the root
        var next = new Probe();
        await Push(switcher, next);
        await switcher.PopPage();
        await Until(() => switcher.TopView == root && next.Removed == 1);
        Assert.Equal(2, kept.Removed);
    }
}
