using AppoMobi.Gestures;
using DrawnUi.Draw;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using PointerDeviceType = AppoMobi.Gestures.PointerDeviceType;
using WinDeviceType = Microsoft.UI.Input.PointerDeviceType;
using WinPoint = Windows.Foundation.Point;

namespace DrawnUi.WinUI;

public partial class DrawnUiElement
{
    private static readonly PointerData TouchPointer = new()
    {
        DeviceType = PointerDeviceType.Touch,
        Button = MouseButton.Left,
    };

    private readonly HashSet<uint> _touches = new();
    private uint? _pressedPointer; // the mouse or pen that owns the press
    private PointerUpdateKind _pressedButton;
    private WinPoint _lastPointer;
    private PointerDeviceType _lastDevice = PointerDeviceType.Mouse;

    private bool InputDisabled => Gestures == GesturesMode.Disabled || _disposed;

    /// <summary>Lock keeps everything; Enabled keeps only what a drawn control used.</summary>
    private bool KeepInput => Gestures == GesturesMode.Lock || Canvas.LastInputUsed;

    private float PixelWidth => (float)Math.Ceiling(ActualWidth * DpiScale);

    private float PixelHeight => (float)Math.Ceiling(ActualHeight * DpiScale);

    private SKPoint ToPixels(WinPoint point) => new((float)(point.X * DpiScale), (float)(point.Y * DpiScale));

    // WinUI decides between a tap and a ScrollViewer pan at the press, before the drawn tree can tell
    private void ApplyTouchMode() =>
        ManipulationMode = Gestures == GesturesMode.Disabled ? ManipulationModes.System : ManipulationModes.None;

    private void AttachInput()
    {
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCanceled += OnPointerLost;
        PointerCaptureLost += OnPointerLost;
        PointerExited += OnPointerExited;
        PointerWheelChanged += OnPointerWheel;
        ContextRequested += OnContextRequested;

        KeyDown += OnElementKeyDown;
        PreviewKeyDown += OnElementPreviewKeyDown;
        PreviewKeyUp += OnElementPreviewKeyUp;
        CharacterReceived += OnCharacter;

        Canvas.FocusedItemChanged += OnDrawnFocusChanged;
    }

    #region Pointer

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (InputDisabled)
            return;

        var point = e.GetCurrentPoint(this);
        _lastPointer = point.Position;
        _lastDevice = MapDevice(e.Pointer.PointerDeviceType);
        var at = ToPixels(point.Position);

        _peer?.ClearVirtualFocus(); // the pointer takes over from keyboard navigation
        _keyboardNavigating = false;
        UpdateFocusRing();
        if (!NativeInputHasFocus)
            Focus(FocusState.Pointer);

        if (e.Pointer.PointerDeviceType == WinDeviceType.Touch)
        {
            CapturePointer(e.Pointer);
            _touches.Add(e.Pointer.PointerId);
            Canvas.HandleTouchDown(e.Pointer.PointerId, at.X, at.Y, PixelWidth, PixelHeight, TouchPointer);
            e.Handled = true;
            return;
        }

        if (_pressedPointer != null)
            return;

        CapturePointer(e.Pointer);
        _pressedPointer = e.Pointer.PointerId;
        _pressedButton = point.Properties.PointerUpdateKind;
        Canvas.HandleDesktopPointerDown(at.X, at.Y, PixelWidth, PixelHeight, Describe(point, MouseButtonState.Pressed));
        e.Handled = KeepInput; // an unused press goes on to the WinUI parents
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (InputDisabled)
            return;

        var point = e.GetCurrentPoint(this);
        var at = ToPixels(point.Position);

        if (e.Pointer.PointerDeviceType == WinDeviceType.Touch)
        {
            if (_touches.Contains(e.Pointer.PointerId))
            {
                Canvas.HandleTouchMove(e.Pointer.PointerId, at.X, at.Y, PixelWidth, PixelHeight, TouchPointer);
                e.Handled = true;
            }
            return;
        }

        _lastPointer = point.Position;
        var pressed = _pressedPointer == e.Pointer.PointerId;

        // WinUI reports a release as a move while another button is still down
        if (pressed && IsReleaseOf(_pressedButton, point.Properties.PointerUpdateKind))
        {
            Release(point);
            return;
        }

        Canvas.HandleDesktopPointerMove(at.X, at.Y, pressed, PixelWidth, PixelHeight,
            pressed ? Describe(point, MouseButtonState.Pressed) : null);
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);

        if (_touches.Remove(e.Pointer.PointerId))
        {
            var at = ToPixels(point.Position);
            Canvas.HandleTouchUp(e.Pointer.PointerId, at.X, at.Y, PixelWidth, PixelHeight, false, TouchPointer);
            ReleasePointerCapture(e.Pointer);
            return;
        }

        if (_pressedPointer != e.Pointer.PointerId)
            return;

        var button = _pressedButton;
        Release(point);
        ReleasePointerCapture(e.Pointer);

        // a handled right release never becomes a context request
        e.Handled = KeepInput && button != PointerUpdateKind.RightButtonPressed;
    }

    private void Release(PointerPoint point, bool cancelled = false)
    {
        var at = ToPixels(point.Position);
        var pointer = Describe(point, MouseButtonState.Released);
        _pressedPointer = null;
        Canvas.HandleDesktopPointerUp(at.X, at.Y, PixelWidth, PixelHeight, pointer, cancelled);
    }

    // the system took the pointer (a pan of a parent, a window switch)
    private void OnPointerLost(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);

        if (_touches.Remove(e.Pointer.PointerId))
        {
            var at = ToPixels(point.Position);
            Canvas.HandleTouchUp(e.Pointer.PointerId, at.X, at.Y, PixelWidth, PixelHeight, true, TouchPointer);
        }
        else if (_pressedPointer == e.Pointer.PointerId)
        {
            Release(point, true);
        }
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType != WinDeviceType.Touch && _pressedPointer == null)
            Canvas.HandleDesktopPointerLeave(); // hover ends when the mouse leaves the element
    }

    private void OnPointerWheel(object sender, PointerRoutedEventArgs e)
    {
        if (InputDisabled)
            return;

        var point = e.GetCurrentPoint(this);
        var at = ToPixels(point.Position);
        var horizontal = point.Properties.IsHorizontalMouseWheel;
        var delta = point.Properties.MouseWheelDelta;

        // Windows reports the horizontal wheel positive to the right; the canvas takes positive toward the start
        Canvas.HandleDesktopWheel(at.X, at.Y, horizontal ? -delta : delta, PixelWidth, PixelHeight, horizontal);
        e.Handled = KeepInput; // an unused wheel goes on to a hosting ScrollViewer unless locked
    }

    /// <summary>Right click, touch or pen press-and-hold, Shift+F10, the Menu key: routed to <c>SkiaControl.ContextMenu</c>.</summary>
    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (InputDisabled || e.OriginalSource is TextBox)
            return;

        PointerDeviceType? device = null;
        var position = _lastPointer;
        if (e.TryGetPosition(this, out var point))
        {
            position = point;
            device = _lastDevice;
        }

        var at = ToPixels(position);
        if (Canvas.HandleDesktopContextMenu(at.X, at.Y, PixelWidth, PixelHeight, device))
            e.Handled = true; // no WinUI ContextFlyout on top
    }

    private static PointerDeviceType MapDevice(WinDeviceType type) => type switch
    {
        WinDeviceType.Touch => PointerDeviceType.Touch,
        WinDeviceType.Pen => PointerDeviceType.Pen,
        _ => PointerDeviceType.Mouse, // touchpad included
    };

    private static bool IsReleaseOf(PointerUpdateKind pressed, PointerUpdateKind now) => pressed switch
    {
        PointerUpdateKind.LeftButtonPressed => now == PointerUpdateKind.LeftButtonReleased,
        PointerUpdateKind.RightButtonPressed => now == PointerUpdateKind.RightButtonReleased,
        PointerUpdateKind.MiddleButtonPressed => now == PointerUpdateKind.MiddleButtonReleased,
        PointerUpdateKind.XButton1Pressed => now == PointerUpdateKind.XButton1Released,
        PointerUpdateKind.XButton2Pressed => now == PointerUpdateKind.XButton2Released,
        _ => false,
    };

    /// <summary>Button numbers as in the browser: 0 left, 1 middle, 2 right, 3 / 4 the side buttons.</summary>
    private PointerData Describe(PointerPoint point, MouseButtonState state)
    {
        var (button, number) = _pressedButton switch
        {
            PointerUpdateKind.MiddleButtonPressed => (MouseButton.Middle, 1),
            PointerUpdateKind.RightButtonPressed => (MouseButton.Right, 2),
            PointerUpdateKind.XButton1Pressed => (MouseButton.XButton1, 3),
            PointerUpdateKind.XButton2Pressed => (MouseButton.XButton2, 4),
            _ => (MouseButton.Left, 0),
        };

        var pressed = MouseButtons.None;
        if (point.Properties.IsLeftButtonPressed) pressed |= MouseButtons.Left;
        if (point.Properties.IsRightButtonPressed) pressed |= MouseButtons.Right;
        if (point.Properties.IsMiddleButtonPressed) pressed |= MouseButtons.Middle;
        if (point.Properties.IsXButton1Pressed) pressed |= MouseButtons.XButton1;
        if (point.Properties.IsXButton2Pressed) pressed |= MouseButtons.XButton2;

        return new PointerData
        {
            Button = button,
            ButtonNumber = number,
            State = state,
            PressedButtons = pressed,
            DeviceType = MapDevice(point.PointerDeviceType),
        };
    }

    #endregion

    #region Keyboard

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// <summary>The element itself holds the keyboard: the canvas navigation first, then KeyDown for the app.</summary>
    private void OnElementKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, this))
            return;

        var mapped = KeyboardManager.MapToMaui(e.Key);
        if (HandleNavigationKey(e.Key))
        {
            e.Handled = true;
            KeyboardManager.MarkKeyHandled(mapped);
        }

        if (!e.KeyStatus.WasKeyDown)
            KeyboardManager.KeyboardPressed(mapped);
    }

    // a drawn editor types through its native text box; the app still hears the key
    private void OnElementPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!KeyboardManager.IsAttached && !ReferenceEquals(e.OriginalSource, this) && !e.KeyStatus.WasKeyDown)
            KeyboardManager.KeyboardPressed(KeyboardManager.MapToMaui(e.Key));
    }

    private void OnElementPreviewKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (!KeyboardManager.IsAttached)
            KeyboardManager.KeyboardReleased(KeyboardManager.MapToMaui(e.Key));
    }

    private void OnCharacter(UIElement sender, CharacterReceivedRoutedEventArgs e)
    {
        if (!char.IsControl(e.Character))
            KeyboardManager.KeyboardChar(e.Character.ToString());
    }

    /// <summary>A drawn editor's native text box holds the keyboard.</summary>
    private bool NativeInputHasFocus =>
        XamlRoot is { } root && FocusManager.GetFocusedElement(root) is TextBox box && Children.Contains(box);

    /// <summary>The keyboard is on a control outside this element, in the same window.</summary>
    internal bool IsFocusElsewhere
    {
        get
        {
            var at = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
            if (at == null)
                return false;

            while (at != null)
            {
                if (ReferenceEquals(at, this))
                    return false;

                at = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(at);
            }

            return true;
        }
    }

    // the last focused editor let go: its native text box must not go on typing into it
    private void OnDrawnFocusChanged(object? sender, DrawnUi.Views.DrawnView.FocusedItemChangedArgs e)
    {
        if (e.IsFocused)
            return;

        Post(() =>
        {
            if (!_disposed && Canvas.FocusedChild is not SkiaEditor && NativeInputHasFocus)
                Focus(FocusState.Programmatic);
        });
    }

    #endregion
}
