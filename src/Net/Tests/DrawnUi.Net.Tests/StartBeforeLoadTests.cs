using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// Start() before the frames are loaded, with AutoPlay off: it plays once they arrive, Stop() takes it back,
/// and it plays only that once.
/// </summary>
public class StartBeforeLoadTests
{
    private static HeadlessCanvasHost Host(SkiaControl content)
    {
        var host = new HeadlessCanvasHost(40, 40, 1f, Colors.Black);
        host.Canvas.Content = content;
        host.RenderFrame(16);
        return host;
    }

    private static SkiaSprite Sprite() => new()
    {
        Columns = 4, Rows = 1, FramesPerSecond = 20, AutoPlay = false, WidthRequest = 40, HeightRequest = 40,
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sprite_plays_once_the_sheet_arrives(bool startBeforeLayout)
    {
        using var sheet = new SKBitmap(16, 4);
        var sprite = Sprite();
        var started = 0;
        sprite.Started += (_, _) => started++;
        if (startBeforeLayout)
            sprite.Start();
        using var host = Host(sprite);
        if (!startBeforeLayout)
            sprite.Start();
        host.AdvanceFrames(5, 16);
        Assert.False(sprite.IsPlaying);

        sprite.SetSpriteSheet(sheet, false);
        host.AdvanceFrames(2, 16);
        Assert.True(sprite.IsPlaying);

        host.AdvanceFrames(60, 16);
        Assert.False(sprite.IsPlaying);

        // a later layout does not play it again
        sprite.WidthRequest = 30;
        host.AdvanceFrames(5, 16);
        Assert.False(sprite.IsPlaying);
        Assert.Equal(1, started);
    }

    [Fact]
    public void Stop_before_the_sheet_arrives_takes_Start_back()
    {
        using var sheet = new SKBitmap(16, 4);
        var sprite = Sprite();
        using var host = Host(sprite);
        sprite.Start();
        sprite.Stop();
        sprite.SetSpriteSheet(sheet, false);
        host.AdvanceFrames(5, 16);
        Assert.False(sprite.IsPlaying);
    }

    [Fact]
    public void Gif_plays_once_the_animation_arrives()
    {
        var gif = new SkiaGif { AutoPlay = false, WidthRequest = 40, HeightRequest = 40 };
        using var host = Host(gif);
        gif.Start();
        host.AdvanceFrames(5, 16);
        Assert.False(gif.IsPlaying);

        gif.SetAnimation(new AnimatedFramesTimingTests.TestGif(200, 200, 200), false);
        host.AdvanceFrames(2, 16);
        Assert.True(gif.IsPlaying);
    }

    [Fact]
    public void Lottie_plays_once_the_animation_arrives()
    {
        const string json = """{"v":"5.5.7","fr":30,"ip":0,"op":30,"w":40,"h":40,"nm":"t","ddd":0,"assets":[],"layers":[]}""";
        var lottie = new SkiaLottie { AutoPlay = false, WidthRequest = 40, HeightRequest = 40 };
        using var host = Host(lottie);
        lottie.Start();
        host.AdvanceFrames(5, 16);
        Assert.False(lottie.IsPlaying);

        lottie.SetAnimation(SkiaSharp.Skottie.Animation.Parse(json), false);
        host.AdvanceFrames(2, 16);
        Assert.True(lottie.IsPlaying);
    }
}
