using System.Drawing;
using AppoMobi.Gestures;
using DrawnUi.Views;
using DrawnUi.Draw;
using DrawnUi.Testing;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// Taps react to a finger, a pen and the left mouse button only, as in DrawnUI for Rust and React; a right or middle click
/// raises no Tapped, while its context menu still arrives.
/// </summary>
public class PrimaryButtonTapTests
{
    static TouchActionEventArgs Press(MouseButton button, PointerDeviceType device) => new(1, TouchActionType.Released, new PointF(50, 50), null, 1f)
    {
        StartingLocation = new PointF(50, 50),
        NumberOfTouches = 1,
        IsInsideView = true,
        Pointer = new PointerData { DeviceType = device, Button = button },
    };

    static (HeadlessCanvasHost host, Func<int> taps, Func<int> menus) Scene()
    {
        int taps = 0, menus = 0;
        var host = new HeadlessCanvasHost(200, 200, 1f, Colors.Black);
        host.Canvas.Content = new SkiaLayer
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            BackgroundColor = Colors.Red,
        }.OnTapped(me => taps++).OnContextMenu((me, e) => { menus++; return true; });
        host.AdvanceFrames(3);
        return (host, () => taps, () => menus);
    }

    static void Tap(HeadlessCanvasHost host, MouseButton button, PointerDeviceType device)
    {
        host.Canvas.OnGestureEvent(TouchActionType.Pressed, Press(button, device), TouchActionResult.Down);
        host.Canvas.OnGestureEvent(TouchActionType.Released, Press(button, device), TouchActionResult.Up);
        host.Canvas.OnGestureEvent(TouchActionType.Released, Press(button, device), TouchActionResult.Tapped);
        host.AdvanceFrames(2);
    }

    [Fact]
    public void OnlyThePrimaryButtonTaps()
    {
        var (host, taps, menus) = Scene();
        Tap(host, MouseButton.Left, PointerDeviceType.Mouse);
        Assert.Equal(1, taps());
        Tap(host, MouseButton.Right, PointerDeviceType.Mouse);
        Tap(host, MouseButton.Middle, PointerDeviceType.Mouse);
        Assert.Equal(1, taps());
        Tap(host, default, PointerDeviceType.Touch);
        Tap(host, default, PointerDeviceType.Pen);
        Assert.Equal(3, taps());

        host.Canvas.OnGestureEvent(TouchActionType.ContextMenu, Press(MouseButton.Right, PointerDeviceType.Mouse), TouchActionResult.ContextMenu);
        host.AdvanceFrames(2);
        Assert.Equal(1, menus());
    }
}
