using DrawnUi.Draw;
using DrawnUi.Testing;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A text field is named by its label or placeholder, its typed text is its value. A password field never gives its
/// typed text to screen readers or UI Automation.
/// </summary>
public class EditorPasswordAccessibilityTests
{
    [Fact]
    public void Password_text_is_never_the_accessibility_name()
    {
        var editor = new SkiaEditor { IsPassword = true, PlaceholderText = "Password", Text = "secret123" };
        Assert.Equal("Password", ((ISkiaAccessibilityNode)editor).AccessibilityLabel);
        Assert.Null(editor.GetAccessibilityText());
        Assert.False(editor.OnAccessibilitySetText("other"));
        Assert.Equal("secret123", editor.Text);
    }

    [Fact]
    public void A_plain_field_has_a_name_and_its_typed_text_as_value()
    {
        using var host = new HeadlessCanvasHost(300, 100);
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        var editor = new SkiaEditor { PlaceholderText = "Name", WidthRequest = 200, HeightRequest = 40 };
        host.Canvas.Content = editor;
        host.AdvanceFrames(4);

        var node = Assert.Single(host.Canvas.AccessibilityManager.Snapshot);
        Assert.Equal(("Name", ""), (node.Label, node.Text));

        editor.Text = "Nick";
        host.AdvanceFrames(4);
        node = Assert.Single(host.Canvas.AccessibilityManager.Snapshot);
        Assert.Equal(("Name", "Nick"), (node.Label, node.Text));

        editor.AccessibilityLabel = "First name";
        Assert.True(editor.OnAccessibilitySetText("Anna"));
        host.AdvanceFrames(4);
        node = Assert.Single(host.Canvas.AccessibilityManager.Snapshot);
        Assert.Equal(("First name", "Anna"), (node.Label, node.Text));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_a_field_draws_is_not_read_again(bool password)
    {
        using var host = new HeadlessCanvasHost(300, 100);
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        var editor = new SkiaEditor { PlaceholderText = "Name", Text = "Nick", IsPassword = password, WidthRequest = 200, HeightRequest = 40 };
        host.Canvas.Content = editor;
        host.AdvanceFrames(4);

        // as with SkiaLabel.DefaultAccessibilityRole = Aria.RoleText, set here on this field's own labels only
        foreach (var label in Labels(editor))
            label.AccessibilityRole = DrawnUi.Models.Aria.RoleText;
        editor.Update();
        host.AdvanceFrames(4);

        Assert.Equal("Name", Assert.Single(host.Canvas.AccessibilityManager.Snapshot).Label);
    }

    private static IEnumerable<SkiaLabel> Labels(SkiaControl control) =>
        control.Views.SelectMany(x => x is SkiaLabel label ? new[] { label } : Labels(x));
}
