using DrawnUi.Draw;
using DrawnUi.Testing;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>A control with a Style of its own keeps drawing its later changes.</summary>
public class StyledControlUpdateTests
{
    [Theory]
    [InlineData(SkiaCacheType.None)]
    [InlineData(SkiaCacheType.Operations)]
    public void Changed_text_of_a_styled_label_is_drawn(SkiaCacheType cache)
    {
        SkiaLabel label = null;
        var host = new HeadlessCanvasHost(400, 200, 1f, Colors.Black);
        host.Canvas.Content = new SkiaStack
        {
            UseCache = cache,
            Children = new List<SkiaControl>
            {
                new SkiaLabel
                {
                    Text = "WWWWWWWW",
                    Style = new Style
                    {
                        TargetType = typeof(SkiaLabel),
                        Class = nameof(StyledControlUpdateTests),
                        Setters =
                        {
                            new Setter { Property = SkiaLabel.TextColorProperty, Value = Colors.White },
                            new Setter { Property = SkiaLabel.FontSizeProperty, Value = 30.0 },
                        },
                    },
                }.Assign(out label),
            },
        };
        host.AdvanceFrames(10, 16);
        var before = host.NonBackgroundFraction(Colors.Black);
        Assert.True(before > 0);

        label.Text = "I";
        for (var i = 0; host.NeedsFrame && i < 30; i++)
            host.RenderFrame(16);

        Assert.True(host.NonBackgroundFraction(Colors.Black) < before / 2, "the old text is still on screen");
        Assert.Equal(0, label.UpdateLocks);
    }
}
