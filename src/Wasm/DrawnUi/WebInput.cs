using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using AppoMobi.Gestures;
using DrawnUi.Views;

namespace DrawnUi.Draw;

/// <summary>
/// Input handling for DrawnUI.Web - routes JS input to DrawnUI gesture system
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class WebInput
{
    // by pointer: the distance of a move is measured from the same finger's last event
    private static readonly Dictionary<long, TouchActionEventArgs> PointerDownArgs = new();
    private static readonly Dictionary<long, TouchActionEventArgs> PreviousArgs = new();
    private static readonly HashSet<long> ActiveTouchIds = new();

    /// <summary>Turns the moves of two fingers into a pinch, as on the other heads.</summary>
    private static readonly MultitouchTracker Pinch = new();

    /// <summary>More than one finger was down since the first one landed: their release is no tap.</summary>
    private static bool _multiTouch;
    private static CancellationTokenSource? _longPressCts;
    private static bool _longPressFired;

    /// <summary>
    /// The canvas that will receive input events
    /// </summary>
    public static Canvas? TargetCanvas { get; set; }

    /// <summary>
    /// Current rendering scale
    /// </summary>
    public static float RenderingScale { get; set; } = 1.0f;

    /// <summary>
    /// Called by JS when pointer goes down
    /// </summary>
    [JSExport]
    public static void OnPointerDown(int pointerId, double x, double y, int button, int buttons, string pointerType)
    {
        var scale = Math.Max(0.1f, RenderingScale);
        var location = new PointF((float)x * scale, (float)y * scale);
        var args = MakeTouchArgs(pointerId, TouchActionType.Pressed, location);
        args.Pointer = PointerOf(pointerType, button);

        ActiveTouchIds.Add(pointerId);
        _multiTouch = ActiveTouchIds.Count > 1;
        if (_multiTouch)
            Pinch.AddMovement(pointerId, location);
        else
            Pinch.Restart(pointerId, location);

        args.NumberOfTouches = ActiveTouchIds.Count;
        args.StartingLocation = location;
        args.IsInsideView = true;
        args.IsInContact = true;
        args.Distance = new TouchActionEventArgs.DistanceInfo();

        PointerDownArgs[pointerId] = args;
        PreviousArgs[pointerId] = args;

        TargetCanvas?.OnGestureEvent(TouchActionType.Pressed, args, TouchActionResult.Down);

        // a long press, as the other heads raise it: the main button (or a finger) held still for
        // TouchEffect.LongPressTimeMsDefault; a second finger, a move or the release cancels it
        CancelLongPress();
        _longPressFired = false;
        if (button == 0 && ActiveTouchIds.Count == 1)
            _ = LongPressAfterDelay(args);
    }

    static async Task LongPressAfterDelay(TouchActionEventArgs downArgs)
    {
        var cts = new CancellationTokenSource();
        _longPressCts = cts;
        try
        {
            await Task.Delay(TouchEffect.LongPressTimeMsDefault, cts.Token);
        }
        catch (TaskCanceledException)
        {
            return;
        }
        if (cts.IsCancellationRequested || !ReferenceEquals(PointerDownArgs.GetValueOrDefault(downArgs.Id), downArgs))
            return;
        _longPressFired = true;
        TargetCanvas?.OnGestureEvent(TouchActionType.Pressing, downArgs, TouchActionResult.LongPressing);
    }

    static void CancelLongPress()
    {
        _longPressCts?.Cancel();
        _longPressCts = null;
    }

    /// <summary>
    /// Called by JS when pointer moves
    /// </summary>
    [JSExport]
    public static void OnPointerMove(int pointerId, double x, double y, int buttons, string pointerType)
    {
        var scale = Math.Max(0.1f, RenderingScale);
        var location = new PointF((float)x * scale, (float)y * scale);
        var isDragging = buttons != 0;
        var actionType = isDragging ? TouchActionType.Moved : TouchActionType.Pointer;
        var args = MakeTouchArgs(pointerId, actionType, location);
        args.Pointer = PointerOf(pointerType, (buttons & 4) != 0 ? 1 : (buttons & 2) != 0 ? 2 : 0);

        if (PreviousArgs.TryGetValue(pointerId, out var previous))
        {
            TouchActionEventArgs.FillDistanceInfo(args, previous);
        }

        args.StartingLocation = PointerDownArgs.TryGetValue(pointerId, out var down) ? down.StartingLocation : location;

        if (actionType == TouchActionType.Pointer)
        {
            TargetCanvas?.OnGestureEvent(actionType, args, TouchActionResult.Pointer);
            PreviousArgs[pointerId] = args;
            return;
        }

        if (ActiveTouchIds.Contains(pointerId))
            args.Manipulation = Pinch.AddMovement(pointerId, location);

        if (_longPressCts != null)
        {
            var moved = TouchEffect.TappedCancelMoveThresholdPoints * Math.Max(0.1f, TouchEffect.Density);
            if (Math.Abs(args.Distance.Total.X) >= moved || Math.Abs(args.Distance.Total.Y) >= moved)
                CancelLongPress();
        }

        if (args.Distance.Delta.X != 0 || args.Distance.Delta.Y != 0)
        {
            TargetCanvas?.OnGestureEvent(actionType, args, TouchActionResult.Panning);
        }

        PreviousArgs[pointerId] = args;
    }

    /// <summary>
    /// Called by JS when pointer goes up
    /// </summary>
    [JSExport]
    public static void OnPointerUp(int pointerId, double x, double y, int button, int buttons, string pointerType)
    {
        var scale = Math.Max(0.1f, RenderingScale);
        var location = new PointF((float)x * scale, (float)y * scale);
        var args = MakeTouchArgs(pointerId, TouchActionType.Released, location);
        args.Pointer = PointerOf(pointerType, button);

        CancelLongPress();

        if (PreviousArgs.TryGetValue(pointerId, out var previous))
        {
            TouchActionEventArgs.FillDistanceInfo(args, previous);
        }

        args.IsInContact = ActiveTouchIds.Count > 1;

        if (PointerDownArgs.TryGetValue(pointerId, out var down))
        {
            args.StartingLocation = down.StartingLocation;

            // Check for tap
            var threshold = TouchEffect.TappedCancelMoveThresholdPoints * Math.Max(0.1f, TouchEffect.Density);
            // a long press that fired is not a tap too, as on the other heads
            if (!_longPressFired && !_multiTouch && Math.Abs(args.Distance.Total.X) < threshold && Math.Abs(args.Distance.Total.Y) < threshold)
            {
                WebTextInput.FocusOnTap(TargetCanvas, x, y, pointerType); // inside the browser event: iOS raises its keyboard
                TargetCanvas?.OnGestureEvent(TouchActionType.Released, args, TouchActionResult.Tapped);
            }
        }

        TargetCanvas?.OnGestureEvent(TouchActionType.Released, args, TouchActionResult.Up);
        Forget(pointerId);
    }

    /// <summary>The pointer left. It still counts in <c>NumberOfTouches</c> of its own Up, as on the other heads.</summary>
    static void Forget(long pointerId)
    {
        ActiveTouchIds.Remove(pointerId);
        PointerDownArgs.Remove(pointerId);
        PreviousArgs.Remove(pointerId);
        if (ActiveTouchIds.Count > 0)
            Pinch.RemoveTouch(pointerId);
        else
            Pinch.Reset();
    }

    /// <summary>
    /// Device and button of a DOM pointer event (e.pointerType, e.button), as the other heads report them.
    /// </summary>
    static PointerData PointerOf(string pointerType, int button) => new()
    {
        DeviceType = pointerType switch { "touch" => PointerDeviceType.Touch, "pen" => PointerDeviceType.Pen, _ => PointerDeviceType.Mouse },
        Button = button switch { 1 => MouseButton.Middle, 2 => MouseButton.Right, _ => MouseButton.Left },
        ButtonNumber = Math.Max(0, button),
    };

    /// <summary>
    /// Called by JS on the browser contextmenu event (right click, long press on touch, keyboard Menu key).
    /// Returns true when a control took it (the JS side then calls preventDefault); false = browser menu shows.
    /// </summary>
    [JSExport]
    public static bool OnContextMenu(double x, double y, string pointerType)
    {
        var scale = Math.Max(0.1f, RenderingScale);
        var location = new PointF((float)x * scale, (float)y * scale);
        var args = MakeTouchArgs(0, TouchActionType.ContextMenu, location);
        args.IsInsideView = true;
        args.StartingLocation = location;
        args.Distance = new TouchActionEventArgs.DistanceInfo();
        if (pointerType != "keyboard") // a focused node's request (Menu key) carries no pointer: Source = Keyboard
        {
            args.Pointer = new PointerData
            {
                Button = MouseButton.Right,
                ButtonNumber = 2,
                State = MouseButtonState.Released,
                DeviceType = pointerType switch { "touch" => PointerDeviceType.Touch, "pen" => PointerDeviceType.Pen, _ => PointerDeviceType.Mouse },
            };
        }

        TargetCanvas?.OnGestureEvent(TouchActionType.ContextMenu, args, TouchActionResult.ContextMenu);

        return args.Handled;
    }

    /// <summary>
    /// Called by JS when pointer is cancelled
    /// </summary>
    [JSExport]
    public static void OnPointerCancel(int pointerId)
    {
        var location = new PointF(0, 0);
        var args = MakeTouchArgs(pointerId, TouchActionType.Cancelled, location);

        args.IsInContact = ActiveTouchIds.Count > 1;
        CancelLongPress();

        TargetCanvas?.OnGestureEvent(TouchActionType.Cancelled, args, TouchActionResult.Up);
        Forget(pointerId);
    }

    /// <summary>
    /// Called by JS when a mouse wheel / trackpad scroll occurs.
    /// Mirrors the Net <c>GestureRobot.WheelScroll</c> contract: emits a
    /// <see cref="TouchActionType.Wheel"/> gesture carrying <see cref="WheelEventArgs"/>.
    /// SkiaScroll scrolls by the event's share of a notch, 100 CSS pixels (the canvas'
    /// <c>WheelDeltaPerNotch</c>), so a touchpad scrolls as far as the fingers moved; zoom controls
    /// use its magnitude. Browser <c>deltaY &gt; 0</c> (scroll down) maps to a negative
    /// Delta so content scrolls down (DrawnUI decreases ViewportOffsetY when scrolling down).
    /// </summary>
    /// <param name="deltaX">Horizontal wheel delta (browser units).</param>
    /// <param name="deltaY">Vertical wheel delta (browser units).</param>
    /// <param name="deltaMode">0 = pixel, 1 = line, 2 = page.</param>
    /// <param name="x">Cursor X in CSS pixels.</param>
    /// <param name="y">Cursor Y in CSS pixels.</param>
    /// <param name="zoom">Ctrl or Cmd was held, or a touchpad pinch (the browser sets ctrlKey on it): <see cref="WheelEventArgs.IsZoom"/>.</param>
    [JSExport]
    public static bool OnWheel(double deltaX, double deltaY, int deltaMode, double x, double y, bool zoom)
    {
        // Normalize line/page modes to an approximate pixel magnitude (sign preserved).
        var factor = deltaMode switch
        {
            1 => 40.0,  // lines
            2 => 800.0, // pages
            _ => 1.0,   // pixels
        };
        var dominant = Math.Abs(deltaY) >= Math.Abs(deltaX) ? deltaY : deltaX;

        var scale = Math.Max(0.1f, RenderingScale);
        var location = new PointF((float)x * scale, (float)y * scale);
        var args = MakeTouchArgs(0, TouchActionType.Wheel, location);
        args.NumberOfTouches = Math.Max(1, ActiveTouchIds.Count);
        args.Wheel = new WheelEventArgs
        {
            // Negate: browser down (positive) → DrawnUI scroll down (negative Delta).
            Delta = (float)(-dominant * factor),
            Scale = 1f,
            Center = location,
            IsZoom = zoom,
        };

        if (TargetCanvas != null)
            TargetCanvas.WheelDeltaPerNotch = 100; // pixels after the deltaMode conversion: 100 a mouse notch in Chrome and Edge
        TargetCanvas?.OnGestureEvent(TouchActionType.Wheel, args, TouchActionResult.Wheel);
        return TargetCanvas?.LastInputUsed ?? false; // Gestures="Enabled": the page scrolls unless a control used it
    }

    /// <summary>
    /// Called by JS on keydown. <paramref name="code"/> is the DOM <c>KeyboardEvent.code</c>
    /// (e.g. "ArrowLeft", "Space", "Enter"), parsed into <see cref="InputKey"/>. <paramref name="forOtherElement"/>:
    /// a page element outside the canvas has the key, see <see cref="KeyboardManager.IsKeyForOtherElement"/>.
    /// <paramref name="usedByCanvas"/>: a node of the accessibility overlay used it first (activated, stepped, moved
    /// focus in its group), see <see cref="KeyboardManager.IsKeyHandled"/>. <paramref name="text"/>: what the key types
    /// (the DOM <c>KeyboardEvent.key</c> of a character key), null for other keys and shortcuts; raised right after the
    /// key as <see cref="KeyboardManager.KeyChar"/>, which a focused drawn editor types.
    /// </summary>
    /// <returns>The key was used (<see cref="KeyboardManager.LastKeyUsed"/>): the page cancels the browser's own action.</returns>
    [JSExport]
    public static bool OnKeyDown(string code, bool forOtherElement, bool usedByCanvas, string text)
    {
        var key = MapCode(code);

        if (!forOtherElement && TargetCanvas is { HasNoKeyboardFocus: true } canvas)
        {
            // the focused list item was scrolled away: the keys go on from it. Nothing in focus yet: an arrow starts
            // keyboard navigation as Tab does, when the app asked for it
            if (canvas.AccessibilityManager.MoveFromLostRow(key))
                usedByCanvas = true;
            else if (canvas.ArrowStartsNavigation(key) is { } forward)
                usedByCanvas = canvas.AccessibilityManager.FocusFirstTabStop(forward, (float)canvas.RenderingScale);
        }

        if (usedByCanvas)
            KeyboardManager.MarkKeyHandled(key);
        KeyboardManager.KeyboardPressed(key, forOtherElement);
        var used = KeyboardManager.LastKeyUsed;
        if (!string.IsNullOrEmpty(text))
            KeyboardManager.KeyboardChar(text, forOtherElement);
        return used;
    }

    /// <summary>
    /// Called by JS on keyup. See <see cref="OnKeyDown"/> for the code contract.
    /// </summary>
    /// <returns>The key was used (<see cref="KeyboardManager.LastKeyUsed"/>): the page cancels the browser's own action.</returns>
    [JSExport]
    public static bool OnKeyUp(string code, bool forOtherElement)
    {
        KeyboardManager.KeyboardReleased(MapCode(code), forOtherElement);
        return KeyboardManager.LastKeyUsed;
    }

    private static InputKey MapCode(string? code) => KeyboardManager.MapBrowserCode(code);

    private static TouchActionEventArgs MakeTouchArgs(long pointerId, TouchActionType type, PointF location)
    {
        var args = new TouchActionEventArgs(
            pointerId,
            type,
            location,
            null,
            Math.Max(0.1f, RenderingScale));

        args.IsInsideView = true;
        args.NumberOfTouches = ActiveTouchIds.Count;
        args.StartingLocation = PointerDownArgs.TryGetValue(pointerId, out var down) ? down.StartingLocation : location;

        return args;
    }
}
