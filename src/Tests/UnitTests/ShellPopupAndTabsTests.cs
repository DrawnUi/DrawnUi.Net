using DrawnUi.Controls;
using DrawnUi.Draw;
using Xunit;

namespace UnitTests;

/// <summary>
/// OpenPopupAsync reports Navigated Push exactly once, animated or not, also when the popup never gets a layout
/// (no canvas here). SkiaViewSwitcher applies the last of several quick tab changes, also with tab animation on.
/// </summary>
public class ShellPopupAndTabsTests
{
    static SkiaShell CreateShell()
    {
        var root = new SkiaLayout { Tag = "RootLayout" };
        return new SkiaShell
        {
            ShellLayout = new SkiaLayout { Tag = "ShellLayout", Children = { root } },
            RootLayout = root,
        };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpenPopup_NavigatedPushOnce_ThenPopOnce(bool animated)
    {
        var shell = CreateShell();
        var events = new List<NavigationSource>();
        shell.Navigated += (_, e) => events.Add(e.Source);
        var content = new SkiaLayout { WidthRequest = 50, HeightRequest = 50 };

        var popup = await shell.OpenPopupAsync(content, animated, showOverlay: false);
        Assert.NotNull(popup);
        Assert.Equal(new[] { NavigationSource.Push }, events);

        // a late first layout does not report it a second time
        popup.Measure(400, 600, 1);
        await Task.Delay(50);
        Assert.Equal(new[] { NavigationSource.Push }, events);

        await shell.ClosePopupAsync(popup, false);
        Assert.Equal(new[] { NavigationSource.Push, NavigationSource.Pop }, events);
    }

    static async Task Until(Func<bool> condition, int ms = 3000)
    {
        for (var i = 0; i < ms / 10 && !condition(); i++)
            await Task.Delay(10);
    }

    [Theory]
    [InlineData(new[] { 1, 2, 3 }, 0)]
    [InlineData(new[] { 0, 1, 2, 3 }, 3)]
    public async Task QuickTabChanges_WithAnimation_LastOneShown(int[] burst, int start)
    {
        var tabs = Enumerable.Range(0, 4).Select(i => new SkiaLayout { Tag = $"tab{i}" }).ToList();
        var switcher = new SkiaViewSwitcher { AnimateTabs = true };
        foreach (var tab in tabs)
            switcher.AddSubView(tab);
        switcher.SelectedIndex = start;
        await Until(() => switcher.TopView == tabs[start] && !switcher.NavigationBusy);
        Assert.Same(tabs[start], switcher.TopView);

        foreach (var index in burst)
            switcher.SelectedIndex = index;

        await Until(() => switcher.TopView == tabs[burst[^1]] && !switcher.NavigationBusy);
        Assert.Equal(burst[^1], switcher.SelectedIndex);
        Assert.Same(tabs[burst[^1]], switcher.TopView);
    }
}
