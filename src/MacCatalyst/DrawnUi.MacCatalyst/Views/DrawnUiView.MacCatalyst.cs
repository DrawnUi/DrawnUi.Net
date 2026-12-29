using System.Runtime.InteropServices;
using AppoMobi.Gestures;
using CoreGraphics;
using DrawnUi.Draw;
using DrawnUi.Views;
using Foundation;
using ObjCRuntime;
using UIKit;

namespace DrawnUi.Apple;

/// <summary>
/// What a Mac adds to the hosting view of the iOS head: the mouse (press, hover, right click), the trackpad and the wheel, Tab
/// and the Edit menu's shortcuts, the window losing focus.
/// </summary>
public partial class DrawnUiView : IUIContextMenuInteractionDelegate
{
    private UIHoverGestureRecognizer? _hover;
    private UIContextMenuInteraction? _contextMenu;
    private NSObject? _windowActive;
    private NSObject? _windowInactive;
    private Action<double, double, bool>? _onScroll;
    private CGPoint? _mouse; // where the pointer is over this view, null when it is elsewhere
    private bool _mouseDown;
    private bool _pressIgnored; // it stopped a coasting list or opened a context menu
    private long _contextMenuMs = -1000;
    private double _wheelRestX;
    private double _wheelRestY;

    partial void AttachPlatformInput()
    {
        _hover = new UIHoverGestureRecognizer(OnHover);
        AddGestureRecognizer(_hover);

        // a right click, a two-finger click and a Control-click come only as a context menu request
        _contextMenu = new UIContextMenuInteraction(this);
        AddInteraction(_contextMenu);

        // the monitor lives as long as the app: it holds this view weakly
        var weak = new WeakReference<DrawnUiView>(this);
        Action<double, double, bool>? handler = null;
        handler = (dx, dy, precise) =>
        {
            if (weak.TryGetTarget(out var view))
                view.OnScroll(dx, dy, precise);
            else
                MacScrollEvents.Scrolled -= handler;
        };
        _onScroll = handler;
        MacScrollEvents.Scrolled += handler;
        MacScrollEvents.Ensure();

        _windowActive = NSNotificationCenter.DefaultCenter.AddObserver(new NSString("NSWindowDidBecomeKeyNotification"),
            _ => OnWindowActive(weak, true));
        _windowInactive = NSNotificationCenter.DefaultCenter.AddObserver(new NSString("NSWindowDidResignKeyNotification"),
            _ => OnWindowActive(weak, false));
    }

    partial void DetachPlatformInput()
    {
        MacScrollEvents.Scrolled -= _onScroll;
        _onScroll = null;
        if (_windowActive != null)
            NSNotificationCenter.DefaultCenter.RemoveObserver(_windowActive);
        if (_windowInactive != null)
            NSNotificationCenter.DefaultCenter.RemoveObserver(_windowInactive);
        _windowActive = _windowInactive = null;
    }

    private static void OnWindowActive(WeakReference<DrawnUiView> weak, bool active)
    {
        if (!weak.TryGetTarget(out var view) || view._disposed)
            return;

        if (active)
            view.Canvas.OnWindowActivated();
        else
            view.Canvas.OnWindowDeactivated(); // open menus close
    }

    #region Mouse

    private float PixelWidth => (float)Bounds.Width * PixelScale;

    private float PixelHeight => (float)Bounds.Height * PixelScale;

    // UIKit marks clicks as pointer touches only when Info.plist sets UIApplicationSupportsIndirectInputEvents
    private bool TryMouse(NSSet touches, UITouchPhase phase, UIEvent? evt = null)
    {
        if (touches.AnyObject is not UITouch { Type: UITouchType.IndirectPointer } touch)
            return false;

        var at = touch.LocationInView(this);
        var x = (float)at.X * PixelScale;
        var y = (float)at.Y * PixelScale;
        switch (phase)
        {
            case UITouchPhase.Began:
                _mouseDown = true;
                _mouse = at;
                // a click that stopped a coasting list only stops it, as in native Mac apps
                _pressIgnored = MacScrollEvents.StopCoasting();
                if (!_pressIgnored && evt?.ModifierFlags.HasFlag(UIKeyModifierFlags.Control) == true)
                {
                    // UIKit asks for the menu of a Control-click only for the first one
                    _pressIgnored = true;
                    OpenContextMenu(at);
                }

                if (!_pressIgnored)
                    Canvas.HandleDesktopPointerDown(x, y, PixelWidth, PixelHeight, LeftButton(MouseButtonState.Pressed));
                break;

            case UITouchPhase.Moved:
                if (!_pressIgnored)
                    Canvas.HandleDesktopPointerMove(x, y, true, PixelWidth, PixelHeight, LeftButton(MouseButtonState.Pressed));
                break;

            default:
                _mouseDown = false;
                if (!_pressIgnored)
                    Canvas.HandleDesktopPointerUp(x, y, PixelWidth, PixelHeight, LeftButton(MouseButtonState.Released),
                        phase == UITouchPhase.Cancelled);
                break;
        }

        return true;
    }

    private static PointerData LeftButton(MouseButtonState state) => new()
    {
        Button = MouseButton.Left,
        ButtonNumber = 0,
        State = state,
        PressedButtons = state == MouseButtonState.Pressed ? MouseButtons.Left : MouseButtons.None,
        DeviceType = PointerDeviceType.Mouse,
    };

    private void OnHover(UIHoverGestureRecognizer recognizer)
    {
        if (_disposed || Gestures == GesturesMode.Disabled)
            return;

        if (recognizer.State is UIGestureRecognizerState.Began or UIGestureRecognizerState.Changed)
        {
            var at = recognizer.LocationInView(this);
            _mouse = at;
            if (!_mouseDown)
                Canvas.HandleDesktopPointerMove((float)at.X * PixelScale, (float)at.Y * PixelScale, false, PixelWidth, PixelHeight);
        }
        else if (!_mouseDown)
        {
            _mouse = null;
            Canvas.HandleDesktopPointerLeave();
        }
    }

    /// <summary>A right click, a two-finger click or a Control-click: the drawn controls get it, UIKit shows no menu of its own.</summary>
    [Export("contextMenuInteraction:configurationForMenuAtLocation:")]
    public UIContextMenuConfiguration? GetConfigurationForMenu(UIContextMenuInteraction interaction, CGPoint location)
    {
        OpenContextMenu(location);
        return null;
    }

    private void OpenContextMenu(CGPoint location)
    {
        var now = MonotonicTime.Ms;
        if (_disposed || Gestures == GesturesMode.Disabled || now - _contextMenuMs < 200) // one click can come both ways
            return;

        _contextMenuMs = now;
        Canvas.HandleDesktopContextMenu((float)location.X * PixelScale, (float)location.Y * PixelScale, PixelWidth, PixelHeight,
            PointerDeviceType.Mouse);
    }

    // macOS sends its own coasting after a trackpad swipe, so a list follows the curve every Mac app has
    private void OnScroll(double dx, double dy, bool precise)
    {
        if (_disposed || Window == null || Gestures == GesturesMode.Disabled || _mouse is not { } at)
            return;

        // a notch is 100 points of a trackpad, as on the MAUI Mac head; a plain wheel counts lines
        var unit = precise ? 1.2 : 48;
        var horizontal = Math.Abs(dx) > Math.Abs(dy);
        ref var rest = ref horizontal ? ref _wheelRestX : ref _wheelRestY;
        rest += (horizontal ? dx : dy) * unit;
        var delta = (int)rest;
        rest -= delta; // slow fingers send parts of a point: they add up
        if (delta != 0)
            Canvas.HandleDesktopWheel((float)at.X * PixelScale, (float)at.Y * PixelScale, delta, PixelWidth, PixelHeight, horizontal);
    }

    #endregion

    #region Mac keyboard

    private UIKeyCommand[]? _tabCommands;
    private long _lastTabMs = -1000;

    /// <summary>
    /// True for the first delivery of a Tab press: with Full Keyboard Access on it comes as a key command, else as a press, and
    /// both can bring the same one within one pass of the run loop. Key repeat is 30 ms apart at the fastest.
    /// </summary>
    private bool TakeTab()
    {
        var now = MonotonicTime.Ms;
        if (now - _lastTabMs < 15)
            return false;

        _lastTabMs = now;
        return true;
    }

    /// <summary>Tab and Shift+Tab, ahead of the system's focus navigation.</summary>
    public override UIKeyCommand[] KeyCommands
    {
        get
        {
            if (_tabCommands == null)
            {
                var forward = UIKeyCommand.Create((NSString)"\t", 0, new Selector("drawnUiTab:"));
                var backward = UIKeyCommand.Create((NSString)"\t", UIKeyModifierFlags.Shift, new Selector("drawnUiShiftTab:"));
                forward.WantsPriorityOverSystemBehavior = true;
                backward.WantsPriorityOverSystemBehavior = true;
                _tabCommands = [forward, backward];
            }

            return _tabCommands;
        }
    }

    [Export("drawnUiTab:")]
    private void OnTabCommand(UIKeyCommand command) => OnTab(false);

    [Export("drawnUiShiftTab:")]
    private void OnShiftTabCommand(UIKeyCommand command) => OnTab(true);

    private void OnTab(bool shift)
    {
        if (!TakeTab())
            return;

        Canvas.HandleKeyboardNavigation(InputKey.Tab, shift);
        KeyboardManager.KeyboardPressed(InputKey.Tab); // the app still gets Tab, as on the other platforms
        KeyboardManager.KeyboardReleased(InputKey.Tab);
    }

    // Cmd+C and Cmd+A never come as presses on a Mac: the Edit menu takes them and sends copy: / selectAll: down the responder
    // chain. They go on to KeyboardManager as the key combination the other platforms send.

    /// <inheritdoc/>
    public override bool CanPerform(Selector action, NSObject? withSender) =>
        action.Name is "copy:" or "selectAll:" || base.CanPerform(action, withSender);

    /// <summary>Cmd+C, sent to <see cref="KeyboardManager"/> as Meta+C.</summary>
    public override void Copy(NSObject? sender) => SendCommandShortcut(InputKey.KeyC);

    /// <summary>Cmd+A, sent to <see cref="KeyboardManager"/> as Meta+A.</summary>
    public override void SelectAll(NSObject? sender) => SendCommandShortcut(InputKey.KeyA);

    private static void SendCommandShortcut(InputKey key)
    {
        KeyboardManager.KeyboardPressed(InputKey.MetaLeft);
        KeyboardManager.KeyboardPressed(key);
        KeyboardManager.KeyboardReleased(key);
        KeyboardManager.KeyboardReleased(InputKey.MetaLeft);
    }

    #endregion
}
