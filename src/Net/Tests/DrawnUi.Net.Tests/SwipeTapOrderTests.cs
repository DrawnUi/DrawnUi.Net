using AppoMobi.Gestures;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using System.Drawing;
using Xunit;
namespace DrawnUi.Net.Tests;
/// <summary>
/// A short flick a scroll panned and flung taps no row, whatever order Tapped and Up arrive in (Android sends its own
/// Tapped after Up for a press it saw as a micro-pan); a press with no pan is still a tap.
/// </summary>
public class SwipeTapOrderTests
{
    [Theory]
    [InlineData(2, 12f, false, false)] // Up, then Tapped
    [InlineData(2, 12f, true, false)]  // Tapped, then Up
    [InlineData(0, 12f, true, true)]   // no pan: a tap
    public void A_flick_the_scroll_flung_taps_no_row(int pans, float dy, bool tapFirst, bool expectTap)
    {
        var clock = new DateTime(2026, 1, 1);
        var f = typeof(DrawnUi.Draw.VelocityAccumulator).GetField("ClockOverrideNanos", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        f.SetValue(null, (Func<long>)(() => clock.Ticks * 100));
        try
        {
            using var host = new HeadlessCanvasHost(400, 600);
            int taps = 0;
            SkiaScroll scroll = null;
            host.Canvas.Content = new SkiaScroll
            {
                VerticalOptions = LayoutOptions.Fill,
                Content = new SkiaStack { Spacing = 0, Children = Enumerable.Range(0, 30).Select(i => (SkiaControl)new SkiaShape { HeightRequest = 80, HorizontalOptions = LayoutOptions.Fill, BackgroundColor = Colors.Red }.OnTapped(me => taps++)).ToList() },
            }.Assign(out scroll);
            host.AdvanceFrames(5);
            TouchActionEventArgs A(TouchActionType t, float y, TouchActionEventArgs prev)
            {
                var a = new TouchActionEventArgs(1, t, new PointF(200, y), null, 1f) { Timestamp = clock, NumberOfTouches = 1, StartingLocation = new PointF(200, 300), IsInsideView = true, IsInContact = t != TouchActionType.Released };
                if (prev != null) TouchActionEventArgs.FillDistanceInfo(a, prev);
                return a;
            }
            var down = A(TouchActionType.Pressed, 300, null);
            host.Canvas.OnGestureEvent(TouchActionType.Pressed, down, TouchActionResult.Down); host.RenderFrame(16);
            var prev = down;
            for (int i = 1; i <= pans; i++)
            {
                clock = clock.AddMilliseconds(12);
                var m = A(TouchActionType.Moved, 300 - dy * i / pans, prev);
                                host.Canvas.OnGestureEvent(TouchActionType.Moved, m, TouchActionResult.Panning); host.RenderFrame(16);
                prev = m;
            }
            clock = clock.AddMilliseconds(12);
            var up = A(TouchActionType.Released, 300 - dy, prev);
            if (tapFirst)
            {
                host.Canvas.OnGestureEvent(TouchActionType.Released, up, TouchActionResult.Tapped);
                host.Canvas.OnGestureEvent(TouchActionType.Released, up, TouchActionResult.Up);
            }
            else
            {
                // Android micro-pan: Up first, then the programmatic Tapped
                host.Canvas.OnGestureEvent(TouchActionType.Released, up, TouchActionResult.Up);
                host.Canvas.OnGestureEvent(TouchActionType.Released, up, TouchActionResult.Tapped);
            }
            host.RenderFrame(16);
            var atUp = scroll.ViewportOffsetY;
            host.AdvanceFrames(40);
            Assert.Equal(expectTap ? 1 : 0, taps);
            if (!expectTap)
                Assert.True(scroll.ViewportOffsetY < atUp - 20, $"the flick flings: {atUp} -> {scroll.ViewportOffsetY}");
        }
        finally { f.SetValue(null, null); }
    }
}
