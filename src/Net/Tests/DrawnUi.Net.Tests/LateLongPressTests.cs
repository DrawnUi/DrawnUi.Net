using AppoMobi.Gestures;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// The UI thread was busy past the long press time and the release of a short press still waits in its queue: the
/// press stays a tap. A press still held after the busy moment is one long press.
/// </summary>
[Collection("LatePress")]
public class LateLongPressTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_busy_ui_thread_does_not_turn_a_tap_into_a_long_press(bool touch, bool held)
    {
        var queue = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        var uiThread = Environment.CurrentManagedThreadId;
        MainThread.Configure(queue.Enqueue, () => Environment.CurrentManagedThreadId == uiThread);
        try
        {
            using var host = new HeadlessCanvasHost(300, 300);
            int taps = 0, longPresses = 0;
            host.Canvas.Content = new SkiaLayout { WidthRequest = 200, HeightRequest = 200, BackgroundColor = Colors.Red }
                .OnTapped(me => taps++)
                .OnLongPressing(me => longPresses++);
            host.AdvanceFrames(3);

            void Pump(int ms)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                do
                {
                    while (queue.TryDequeue(out var action))
                        action();
                    host.AdvanceFrames(1);
                    Thread.Sleep(5);
                } while (clock.ElapsedMilliseconds < ms);
            }

            void Up()
            {
                if (touch)
                    host.Canvas.HandleTouchUp(1, 100, 100, 300, 300);
                else
                    host.Canvas.HandleDesktopPointerUp(100, 100, 300, 300);
            }

            if (touch)
                host.Canvas.HandleTouchDown(1, 100, 100, 300, 300);
            else
                host.Canvas.HandleDesktopPointerDown(100, 100, 300, 300);
            Thread.Sleep(TouchEffect.LongPressTimeMsDefault + 250); // the UI thread is busy
            Pump(0); // what was posted meanwhile runs before the waiting input
            if (!held)
                Up();
            Pump(400);
            if (held)
                Up();
            Pump(50);

            Assert.Equal(held ? 0 : 1, taps);
            Assert.Equal(held ? 1 : 0, longPresses);
        }
        finally
        {
            MainThread.Reset();
        }
    }
}

[CollectionDefinition("LatePress", DisableParallelization = true)]
public class LatePressCollection;
