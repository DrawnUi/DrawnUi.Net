using DrawnUi.Controls;
using DrawnUi.Draw;
using Xunit;

namespace UnitTests;

/// <summary>What the shell reports about its stacks, a cancelled push and the arguments of a page.</summary>
public class ShellStackTests
{
    class ProbeShell : SkiaShell
    {
        public void Arguments(BindableObject page, IDictionary<string, object> arguments) => SetArguments(page, arguments);
    }

    static ProbeShell CreateShell()
    {
        var root = new SkiaViewSwitcher { Tag = "RootLayout" };
        return new ProbeShell
        {
            ShellLayout = new SkiaLayout { Tag = "ShellLayout", Children = { root } },
            RootLayout = root,
            NavigationLayout = root,
        };
    }

    static async Task InTime(Task task)
    {
        Assert.Same(task, await Task.WhenAny(task, Task.Delay(3000)));
        await task;
    }

    [Fact]
    public async Task CancelledPush_LeavesTheNavigationFree_AndPagesAreCounted()
    {
        var shell = CreateShell();
        var pages = new List<int>();
        shell.PagesStackChanged += (_, count) => pages.Add(count);
        var cancel = true;
        shell.Navigating += (_, e) => e.Cancel = cancel;

        await InTime(shell.PushAsync(new SkiaLayout(), false));
        Assert.Empty(pages);

        cancel = false;
        await InTime(shell.PushAsync(new SkiaLayout(), false));
        await InTime(shell.PushAsync(new SkiaLayout(), false));
        Assert.Equal(new[] { 1, 2 }, pages);

        await InTime(shell.PopToRootAsync());
        Assert.Equal(new[] { 1, 2, 0 }, pages);
    }

    [Fact]
    public async Task CloseAllPopups_ReportsPopups()
    {
        var shell = CreateShell();
        var popups = new List<int>();
        var toasts = 0;
        await InTime(shell.OpenPopupAsync(new SkiaLayout { WidthRequest = 50, HeightRequest = 50 }, false, showOverlay: false));
        shell.PopupsStackChanged += (_, count) => popups.Add(count);
        shell.ToastsStackChanged += (_, _) => toasts++;

        await InTime(shell.CloseAllPopups());

        Assert.Equal(new[] { 0 }, popups);
        Assert.Equal(0, toasts);
    }

    [Fact]
    public async Task ModalPoppedWithoutAnimation_ReportsThePageThatWasPushed()
    {
        var shell = CreateShell();
        var content = new SkiaLayout();
        var wrapper = new SkiaShell.ModalWrapper(true, true, false, Colors.Black, shell);
        wrapper.WrapContent(content);
        var inStack = new SkiaShell.PageInStack { Page = wrapper };
        shell.NavigationStackModals.AddLast(inStack);
        wrapper.SetParent(shell.ShellLayout);
        var popped = new List<SkiaControl>();
        shell.Navigated += (_, e) => popped.Add(e.View);

        var pop = shell.PopModalAsync(inStack, false);
        await InTime(pop);

        Assert.Same(content, await pop);
        Assert.Equal(new SkiaControl[] { content }, popped);
        Assert.Empty(shell.NavigationStackModals);
    }

    [QueryProperty(nameof(Id), "id")]
    [QueryProperty(nameof(Name), "name")]
    class PageModel
    {
        public string Id { get; set; } = "default";
        public string Name { get; set; }
    }

    [Fact]
    public void QueryProperties_AllAreSet_AndAMissingOneKeepsItsValue()
    {
        var model = new PageModel();
        var shell = CreateShell();
        shell.Arguments(new SkiaLayout { BindingContext = model }, null);
        Assert.Equal("default", model.Id);

        shell.Arguments(new SkiaLayout { BindingContext = model }, new Dictionary<string, object> { ["name"] = "two" });
        Assert.Equal(("default", "two"), (model.Id, model.Name));

        shell.Arguments(new SkiaLayout { BindingContext = model }, new Dictionary<string, object> { ["id"] = "7", ["name"] = "three" });
        Assert.Equal(("7", "three"), (model.Id, model.Name));
    }
}