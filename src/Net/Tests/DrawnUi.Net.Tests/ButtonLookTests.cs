using DrawnUi.Draw;
using DrawnUi.Testing;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>Elevation and corners of <see cref="SkiaButton"/>.</summary>
public class ButtonLookTests
{
    static SkiaButton Show(SkiaButton button)
    {
        var host = new HeadlessCanvasHost(300, 100);
        host.Canvas.Content = button;
        host.AdvanceFrames(3, 16);
        return button;
    }

    [Theory]
    [InlineData(PrebuiltControlStyle.Unset)]
    [InlineData(PrebuiltControlStyle.Cupertino)]
    [InlineData(PrebuiltControlStyle.Material)]
    [InlineData(PrebuiltControlStyle.Material3)]
    [InlineData(PrebuiltControlStyle.Windows)]
    public void Elevation_switches_off_and_on(PrebuiltControlStyle style)
    {
        var button = Show(new SkiaButton("Save") { ControlStyle = style, ElevationEnabled = true, });
        Assert.Contains(button.MainFrame.VisualEffects, x => x is SkiaButton.ButtonElevationShadowEffect);

        button.ElevationEnabled = false;
        Assert.DoesNotContain(button.MainFrame.VisualEffects, x => x is SkiaButton.ButtonElevationShadowEffect);

        button.ElevationEnabled = true;
        Assert.Contains(button.MainFrame.VisualEffects, x => x is SkiaButton.ButtonElevationShadowEffect);
    }

    [Fact]
    public void Material3_draws_the_corners_of_its_style_unless_the_app_sets_its_own()
    {
        Assert.Equal(20, Show(new SkiaButton("Save") { ControlStyle = PrebuiltControlStyle.Material3, }).MainFrame.CornerRadius.TopLeft);
        Assert.Equal(12, Show(new SkiaButton("Save") { ControlStyle = PrebuiltControlStyle.Material3, CornerRadius = 12, }).MainFrame.CornerRadius.TopLeft);
    }
}