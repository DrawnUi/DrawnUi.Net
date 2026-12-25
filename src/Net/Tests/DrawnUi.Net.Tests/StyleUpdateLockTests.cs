using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A control with a Style keeps reporting its changes: applying a style locks updates only while its setters run. Inside
/// a cached parent the changed control must reach the cache, or the parent keeps showing the old picture.
/// </summary>
public class StyleUpdateLockTests
{
    static Style LabelStyle() => new()
    {
        TargetType = typeof(SkiaLabel),
        Class = "StyleUpdateLockTests",
        Setters =
        {
            new Setter { Property = SkiaLabel.FontSizeProperty, Value = 20.0 },
            new Setter { Property = SkiaLabel.TextColorProperty, Value = Colors.White },
        },
    };

    [Fact]
    public void ApplyingAStyle_LeavesNoUpdateLock()
    {
        var label = new SkiaLabel("1") { Style = LabelStyle() };
        Assert.Equal(0, label.UpdateLocks);

        label.Style = null;
        label.Style = LabelStyle();
        Assert.Equal(0, label.UpdateLocks);
    }

    [Fact]
    public void AStyleOfAnotherType_ThrowsAndLeavesNoUpdateLock()
    {
        var shape = new SkiaShape();
        Assert.ThrowsAny<Exception>(() => shape.Style = LabelStyle());
        Assert.Equal(0, shape.UpdateLocks);
    }

    [Theory]
    [InlineData(SkiaCacheType.ImageComposite, true)]
    [InlineData(SkiaCacheType.ImageComposite, false)]
    [InlineData(SkiaCacheType.Image, false)]
    [InlineData(SkiaCacheType.Operations, false)]
    public void StyledLabelInACachedParent_IsRedrawn(SkiaCacheType cache, bool independent)
    {
        using var host = new HeadlessCanvasHost(300, 200, scale: 1f, background: Colors.Black);
        SkiaLabel label = null;
        host.Canvas.Content = new SkiaLayer
        {
            VerticalOptions = LayoutOptions.Fill,
            UseCache = cache,
            Children = new List<SkiaControl>
            {
                new SkiaLayer
                {
                    HeightRequest = 60,
                    UseCache = SkiaCacheType.Operations,
                    Children = new List<SkiaControl>
                    {
                        new SkiaLabel("1") { Style = LabelStyle(), IsParentIndependent = independent }.Assign(out label),
                    },
                },
            },
        };
        host.AdvanceFrames(4);

        var before = host.NonBackgroundFraction(Colors.Black);
        Assert.True(before > 0);
        for (var length = 3; length < 12; length += 2)
        {
            label.Text = new string('8', length);
            host.AdvanceFrames(4);
            var now = host.NonBackgroundFraction(Colors.Black);
            Assert.True(now > before * 1.1, $"{length} digits drawn as before");
            before = now;
        }
    }
}
