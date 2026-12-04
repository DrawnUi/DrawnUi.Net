using DrawnUi.Draw;
using DrawnUi.Gaming;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A game loop with AllowInBackground = Loop keeps ticking while its canvas draws no frames (a minimized window), with
/// the real time between ticks; a game left at None rests with the frames. Once frames come again, they drive the loop.
/// </summary>
[Collection("Multithreaded")]
public class GameBackgroundTests
{
    private sealed class Game : DrawnGame
    {
        public int Ticks;
        public float Seconds;
        public override void GameLoop(float deltaSeconds)
        {
            Interlocked.Increment(ref Ticks);
            Seconds += deltaSeconds;
        }
    }

    [Fact]
    public void LoopTicksWhileNoFramesAreDrawn_NoneRests()
    {
        var host = new HeadlessCanvasHost(400, 300, 1f, Colors.Black);
        var loop = new Game { AllowInBackground = InBackground.Loop, HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill };
        var none = new Game { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill };
        host.Canvas.Content = new SkiaLayer { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill, Children = { loop, none } };
        host.AdvanceFrames(5, 16);
        loop.StartLoop();
        none.StartLoop();
        for (var i = 0; i < 20; i++)
        {
            host.RenderFrame(16);
            Thread.Sleep(16);
        }
        Assert.True(loop.Ticks > 10 && none.Ticks > 10, $"frames drove {loop.Ticks} / {none.Ticks} ticks");

        // frames flowing: the background ticker stays out
        var drawn = loop.Ticks - none.Ticks;
        Assert.InRange(drawn, -2, 2);

        // hidden: no frames for a second
        int loopBefore = loop.Ticks, noneBefore = none.Ticks;
        var secondsBefore = loop.Seconds;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Thread.Sleep(1000);
        var hiddenTicks = loop.Ticks - loopBefore;
        var gameSeconds = loop.Seconds - secondsBefore;
        var realSeconds = clock.Elapsed.TotalSeconds;
        Assert.Equal(noneBefore, none.Ticks);
        Assert.InRange(hiddenTicks, 30, 70);
        Assert.InRange(gameSeconds, realSeconds - 0.1, realSeconds + 0.1); // real time passes in the game too

        loop.StopLoop();
        var stopped = loop.Ticks;
        Thread.Sleep(300);
        Assert.Equal(stopped, loop.Ticks);
    }
}
