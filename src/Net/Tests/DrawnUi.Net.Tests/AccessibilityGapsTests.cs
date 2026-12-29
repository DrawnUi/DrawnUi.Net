using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// What a screen reader and the Tab key meet: Tab goes on from a control that disabled itself, a row is read left to
/// right whatever the heights in it, a container comes before what it holds, a rich label tells its new text, Enter
/// follows a link, the hidden part of a closed drawer is not there.
/// </summary>
public class AccessibilityGapsTests
{
    private static SkiaControl Box(string label, string role, double x, double y, double width, double height, bool input = false) => new SkiaControl
    {
        Margin = new Thickness(x, y, 0, 0),
        WidthRequest = width,
        HeightRequest = height,
        BackgroundColor = Colors.Gray,
        AccessibilityRole = role,
        AccessibilityLabel = label,
        AccessibilityCanInteract = input,
    };

    private static HeadlessCanvasHost Show(SkiaControl content, int width = 400, int height = 400)
    {
        var host = new HeadlessCanvasHost(width, height);
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        host.Canvas.Content = content;
        host.AdvanceFrames(4);
        return host;
    }

    private static SkiaLayer Page(params SkiaControl[] children)
    {
        var page = new SkiaLayer { VerticalOptions = LayoutOptions.Fill };
        foreach (var child in children)
            page.AddSubView(child);
        return page;
    }

    private static string[] Labels(HeadlessCanvasHost host) =>
        host.Canvas.AccessibilityManager.Snapshot.Select(n => n.Label ?? "").ToArray();

    [Theory]
    [InlineData(false, "Three")]
    [InlineData(true, "One")]
    public void Tab_GoesOnFromAControlThatDisabledItself(bool back, string expected)
    {
        var two = Box("Two", Aria.RoleButton, 0, 50, 100, 40, true);
        using var host = Show(Page(
            Box("One", Aria.RoleButton, 0, 0, 100, 40, true),
            two,
            Box("Three", Aria.RoleButton, 0, 100, 100, 40, true)));

        host.Canvas.HandleKeyboardNavigation(InputKey.Tab, false);
        host.Canvas.HandleKeyboardNavigation(InputKey.Tab, false);
        Assert.Same(two, host.Canvas.KeyboardFocusNode);

        two.AccessibilityCanInteract = false;
        host.AdvanceFrames(2);
        host.Canvas.HandleKeyboardNavigation(InputKey.Tab, back);
        Assert.Equal(expected, host.Canvas.KeyboardFocusNode?.AccessibilityLabel);
    }

    [Fact]
    public void ALowLabelBetweenTallButtons_IsReadInItsPlace()
    {
        using var host = Show(Page(
            Box("Minus", Aria.RoleButton, 0, 0, 60, 48, true),
            Box("Plus", Aria.RoleButton, 160, 0, 60, 48, true),
            Box("Amount", Aria.RoleText, 80, 16, 60, 16),
            Box("Below", Aria.RoleText, 0, 60, 60, 16)));

        Assert.Equal(new[] { "Minus", "Amount", "Plus", "Below" }, Labels(host));
    }

    [Fact]
    public void AColumnBesideATallPicture_StaysTopToBottom()
    {
        using var host = Show(Page(
            Box("Picture", "img", 0, 0, 100, 200),
            Box("Title", Aria.RoleText, 120, 0, 200, 20),
            Box("Middle", Aria.RoleText, 110, 90, 200, 20),
            Box("End", Aria.RoleText, 105, 180, 200, 20)));

        Assert.Equal(new[] { "Picture", "Title", "Middle", "End" }, Labels(host));
    }

    [Fact]
    public void AContainer_ComesBeforeWhatItHolds_AndItsRowsKeepTheirOrder()
    {
        var group = new SkiaLayer
        {
            WidthRequest = 300,
            HeightRequest = 200,
            HorizontalOptions = LayoutOptions.Start,
            AccessibilityRole = "radiogroup",
            AccessibilityLabel = "Size",
        };
        // the last one first: the order never comes from the order of registration
        group.AddSubView(Box("Large", Aria.RoleRadio, 0, 100, 100, 40, true));
        group.AddSubView(Box("Hint", Aria.RoleText, 110, 12, 60, 16));
        group.AddSubView(Box("Help", Aria.RoleButton, 180, 0, 60, 40, true));
        group.AddSubView(Box("Small", Aria.RoleRadio, 0, 0, 100, 40, true));
        group.AddSubView(Box("Medium", Aria.RoleRadio, 0, 50, 100, 40, true));
        using var host = Show(Page(group));

        Assert.Equal(new[] { "Size", "Small", "Hint", "Help", "Medium", "Large" }, Labels(host));
    }

    [Fact]
    public void ARichLiveLabel_TellsItsNewText()
    {
        var label = new SkiaRichLabel("first") { AccessibilityRole = Aria.RoleText, AccessibilityLive = Aria.LivePolite };
        using var host = Show(Page(label));

        var heard = new List<string?>();
        host.Canvas.AccessibilityManager.LiveRegionUpdated += node => heard.Add(node.AccessibilityLabel);
        label.Text = "**second** one";
        host.AdvanceFrames(3);

        Assert.Equal(new[] { "second one" }, heard);
        Assert.Equal(new[] { "second one" }, Labels(host));
    }

    [Theory]
    [InlineData("[Terms](https://a.b)", "https://a.b")]
    [InlineData("Read the terms", null)]
    public void EnterOnALabelThatIsOnlyALink_FollowsIt(string text, string? expected)
    {
        var label = new SkiaRichLabel(text) { WidthRequest = 300, AccessibilityRole = Aria.RoleLink, AccessibilityCanInteract = true };
        string? followed = null;
        label.LinkTapped += (_, url) => followed = url;
        using var host = Show(Page(label));

        host.Canvas.HandleKeyboardNavigation(InputKey.Tab, false);
        host.Canvas.HandleKeyboardNavigation(InputKey.Enter, false);
        Assert.Equal(expected, followed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    public void AClosedDrawer_IsNotReadUntilItOpens_ItsHeaderIs(double header)
    {
        var items = new SkiaStack { Spacing = 0 };
        for (var i = 0; i < 12; i++)
            items.AddSubView(Box($"Item {i}", Aria.RoleButton, 0, 0, 100, 40, true));

        var body = new SkiaLayer { VerticalOptions = LayoutOptions.Fill, BackgroundColor = Colors.White };
        body.AddSubView(Box("Handle", Aria.RoleButton, 0, 5, 100, 40, true));
        body.AddSubView(new SkiaScroll { Margin = new Thickness(0, 60, 0, 0), HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill, Content = items });
        var drawer = new SkiaDrawer
        {
            Direction = DrawerDirection.FromBottom,
            HeaderSize = header,
            HeightRequest = 250,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.End,
            Content = body,
        };
        using var host = Show(Page(Box("Page", Aria.RoleButton, 0, 0, 100, 40, true), drawer));

        Assert.Equal(header > 0 ? new[] { "Page", "Handle" } : new[] { "Page" }, Labels(host));

        drawer.IsOpen = true;
        host.AdvanceFrames(120);
        Assert.Equal(new[] { "Page", "Handle" }.Concat(Enumerable.Range(0, 12).Select(i => $"Item {i}")), Labels(host));

        drawer.IsOpen = false;
        host.AdvanceFrames(120);
        Assert.Equal(header > 0 ? new[] { "Page", "Handle" } : new[] { "Page" }, Labels(host));
    }

    [Fact]
    public void ASheetAlwaysFlaggedModal_LeavesThePageAlone_WhileItsDrawerIsClosed()
    {
        var sheet = new SkiaLayer { VerticalOptions = LayoutOptions.Fill, BackgroundColor = Colors.White, AccessibilityModal = true, AccessibilityLabel = "Sheet" };
        sheet.AddSubView(Box("Close", Aria.RoleButton, 0, 5, 100, 40, true));
        var drawer = new SkiaDrawer
        {
            Direction = DrawerDirection.FromBottom,
            HeightRequest = 250,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.End,
            Content = sheet,
        };
        using var host = Show(Page(Box("Page", Aria.RoleButton, 0, 0, 100, 40, true), drawer));

        Assert.Equal(new[] { "Page" }, Labels(host));

        drawer.IsOpen = true;
        host.AdvanceFrames(120);
        Assert.Equal(new[] { "Sheet", "Close" }, Labels(host));

        drawer.IsOpen = false;
        host.AdvanceFrames(120);
        Assert.Equal(new[] { "Page" }, Labels(host));
    }
}
