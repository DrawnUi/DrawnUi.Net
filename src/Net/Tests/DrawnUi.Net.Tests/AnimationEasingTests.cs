using DrawnUi.Draw;
using DrawnUi.Testing;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>The *ToAsync animations follow the easing they are given and end exactly at the value they were asked for.</summary>
public class AnimationEasingTests
{
    private static async Task<List<double>> Record(Func<SkiaControl, Task> start, Func<SkiaControl, double> read)
    {
        using var host = new HeadlessCanvasHost(200, 200);
        var box = new SkiaControl { WidthRequest = 50, HeightRequest = 50, BackgroundColor = Colors.Red };
        host.Canvas.Content = box;
        host.AdvanceFrames(3);

        var values = new List<double>();
        var run = start(box);
        for (var i = 0; i < 60 && !run.IsCompleted; i++)
        {
            host.RenderFrame(16);
            values.Add(read(box));
        }

        await run.WaitAsync(TimeSpan.FromSeconds(5));
        values.Add(read(box));
        return values;
    }

    [Fact]
    public async Task Translate_Rotate_Scale_FollowTheEasing_AndEndExactly()
    {
        foreach (var (start, read) in new (Func<SkiaControl, Easing, Task>, Func<SkiaControl, double>)[]
                 {
                     ((c, e) => c.TranslateToAsync(100, 0, 320, e), c => c.TranslationX),
                     ((c, e) => c.RotateToAsync(100, 320, e), c => c.Rotation),
                     ((c, e) => c.ScaleToAsync(101, 101, 320, e), c => c.ScaleX - 1),
                 })
        {
            var linear = await Record(c => start(c, Easing.Linear), read);
            var slowStart = await Record(c => start(c, Easing.CubicIn), read);
            var spring = await Record(c => start(c, Easing.SpringOut), read);

            var middle = linear.FindIndex(v => v >= 45);
            Assert.InRange(slowStart[middle], 5, 25); // 0.5³ of the way, not half
            Assert.True(spring.Max() > 105, $"a spring goes past its end, max {spring.Max()}");
            Assert.Equal(100, linear[^1], 6);
            Assert.Equal(100, slowStart[^1], 6);
            Assert.Equal(100, spring[^1], 6);
        }
    }

    [Fact]
    public async Task Fade_WithASpring_StaysAValidOpacity()
    {
        var values = await Record(async c =>
        {
            c.Opacity = 0.2;
            await c.FadeToAsync(1, 320, Easing.SpringOut);
        }, c => c.Opacity);

        Assert.All(values, v => Assert.InRange(v, 0, 1));
        Assert.Equal(1, values[^1], 6);
    }

    [Fact]
    public async Task ColorBlend_FollowsTheEasing_AndTakesNoEasing()
    {
        async Task<List<double>> Blend(Easing? easing)
        {
            var values = new List<double>();
            await Record(c => new ColorBlendAnimator(c).AnimateAsync(color => values.Add(color.Red), Colors.Black, Colors.White, 320, easing), _ => 0);
            return values;
        }

        var linear = await Blend(null);
        var slowStart = await Blend(Easing.CubicIn);
        await Blend(Easing.SpringOut);
        Assert.True(slowStart[slowStart.Count / 2] < linear[linear.Count / 2] - 0.2);
        Assert.Equal(1, slowStart[^1], 3);
    }
}
