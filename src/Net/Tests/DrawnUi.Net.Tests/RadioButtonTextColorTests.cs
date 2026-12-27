using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// The caption of a radio button is black until the app sets TextColor, in every built-in look, and a label of the
/// app's own content keeps its color.
/// </summary>
public class RadioButtonTextColorTests
{
    public static TheoryData<PrebuiltControlStyle> Looks => new()
    {
        PrebuiltControlStyle.Unset,
        PrebuiltControlStyle.Windows,
        PrebuiltControlStyle.Cupertino,
        PrebuiltControlStyle.Material,
        PrebuiltControlStyle.Material3,
    };

    [Theory]
    [MemberData(nameof(Looks))]
    public void Caption_is_black_until_set_and_follows_a_change_on_screen(PrebuiltControlStyle look)
    {
        using var host = new HeadlessCanvasHost(300, 60, 2f, Colors.Gray);
        var radio = new SkiaRadioButton("MMMM") { ControlStyle = look };
        host.Canvas.Content = radio;
        host.AdvanceFrames(4, 16);
        Assert.Equal(Colors.Black, radio.ViewText.TextColor);
        Assert.True(CaptionPixels(host, SKColors.Black) > 50);

        radio.TextColor = Colors.Yellow;
        host.AdvanceFrames(4, 16);
        Assert.True(CaptionPixels(host, SKColors.Yellow) > 50);
        Assert.Equal(0, CaptionPixels(host, SKColors.Black));
    }

    [Fact]
    public void Color_set_up_front_shows_from_the_start()
    {
        using var host = new HeadlessCanvasHost(300, 60, 2f, Colors.Gray);
        host.Canvas.Content = new SkiaRadioButton("MMMM") { TextColor = Colors.Yellow };
        host.AdvanceFrames(4, 16);
        Assert.True(CaptionPixels(host, SKColors.Yellow) > 50);
    }

    [Fact]
    public void Label_of_the_apps_own_content_keeps_its_color()
    {
        using var host = new HeadlessCanvasHost(300, 60, 2f, Colors.Gray);
        var label = new SkiaLabel { Tag = "Text", TextColor = Colors.Red };
        var radio = new SkiaRadioButton("MMMM") { Children = new List<SkiaControl> { label } };
        host.Canvas.Content = radio;
        host.AdvanceFrames(4, 16);
        Assert.Equal(Colors.Red, label.TextColor);

        radio.TextColor = Colors.Yellow;
        host.AdvanceFrames(4, 16);
        Assert.Equal(Colors.Yellow, label.TextColor);
    }

    // the caption starts 26 points from the left in the narrowest look: the ring is left out
    static int CaptionPixels(HeadlessCanvasHost host, SKColor color)
    {
        var file = Path.Combine(Path.GetTempPath(), $"radio-{Guid.NewGuid():N}.png");
        host.SavePng(file);
        try
        {
            using var picture = SKBitmap.Decode(file);
            var count = 0;
            for (var y = 0; y < picture.Height; y++)
            {
                for (var x = 52; x < picture.Width; x++)
                {
                    if (picture.GetPixel(x, y) == color)
                        count++;
                }
            }

            return count;
        }
        finally
        {
            File.Delete(file);
        }
    }
}
