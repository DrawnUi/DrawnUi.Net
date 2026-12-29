using AppKit;
using AppoMobi.Gestures;
using CoreAnimation;
using CoreGraphics;
using DrawnUi.Draw;
using DrawnUi.Views;
using Foundation;
using ObjCRuntime;

namespace DrawnUi.MacOS;

/// <summary>
/// Hosts a DrawnUI <see cref="Canvas"/> in a native AppKit app, beside other views. Add it anywhere an <see cref="NSView"/>
/// goes, or make it the content view of a window:
/// <code>
/// window.ContentView = new DrawnUiView { Content = new SkiaLabel("Hello") };
/// </code>
/// </summary>
[Register("DrawnUiView")]
public partial class DrawnUiView : NSView, INSTextInputClient
{
    private readonly SkiaViewAccelerated _gpuView;
    private CADisplayLink? _link;
    private NSTrackingArea? _tracking;
    private NSObject? _windowActive;
    private NSObject? _windowInactive;
    private double _lastTick;
    private bool _disposed;
    private object? _content;
    private GesturesMode _gestures = GesturesMode.Enabled;
    private bool _pressStoppedScroll;
    private bool _pressIsMenu;
    private bool _coastingStopped;
    private double _coastedAt = -10;
    private double _restX;
    private double _restY;
    private string _marked = string.Empty;

    /// <summary>Creates the host and its canvas.</summary>
    public DrawnUiView() : this(static () => new Canvas())
    {
    }

    /// <summary>Creates the host over a canvas of your own type. The factory runs after DrawnUI is initialized.</summary>
    public DrawnUiView(Func<Canvas> createCanvas) : base(CGRect.Empty)
    {
        ArgumentNullException.ThrowIfNull(createCanvas);
        Super.InitMacOS();

        Canvas = createCanvas() ?? throw new InvalidOperationException("The canvas factory returned null");
        Canvas.RenderingMode = RenderingModeType.Accelerated;
        Canvas.Gestures = _gestures;
        Canvas.NativeHost = this;

        _gpuView = new SkiaViewAccelerated { OnDraw = DrawFrame };
        AddSubview(_gpuView);
        Canvas.ConnectDesktopDrawable(_gpuView);
        Canvas.FrameRequested += OnFrameRequested;
    }

    /// <summary>The drawn canvas this view hosts.</summary>
    public Canvas Canvas { get; }

    /// <summary>Root of the drawn tree.</summary>
    public object? Content
    {
        get => _content;
        set
        {
            _content = value;
            Canvas.Content = value;
        }
    }

    /// <summary>Input of the canvas; <c>Disabled</c> hands the mouse to the views behind.</summary>
    public GesturesMode Gestures
    {
        get => _gestures;
        set
        {
            _gestures = value;
            Canvas.Gestures = value;
        }
    }

    /// <summary>Top left is the origin, as on the canvas.</summary>
    public override bool IsFlipped => true;

    /// <inheritdoc/>
    public override NSView? HitTest(CGPoint point) => _gestures == GesturesMode.Disabled ? null : base.HitTest(point);

    #region Frames

    /// <inheritdoc/>
    public override void ViewDidMoveToWindow()
    {
        base.ViewDidMoveToWindow();
        StopWatching();
        if (Window == null || _disposed)
            return;

        var weak = new WeakReference<DrawnUiView>(this);
        _windowActive = NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.DidBecomeKeyNotification, _ =>
        {
            if (weak.TryGetTarget(out var view))
                view.Canvas.OnWindowActivated();
        }, Window);
        _windowInactive = NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.DidResignKeyNotification, _ =>
        {
            if (weak.TryGetTarget(out var view))
                view.Canvas.OnWindowDeactivated(); // open menus close
        }, Window);
        Canvas.SetWindowActive(Window.IsKeyWindow); // a window opened behind another app is told neither

        // follows the display the window is on, also a 120 Hz one
        _link = GetDisplayLink(this, new Selector("drawnUiTick:"));
        _link.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
        Super.SetScreen(Window.Screen);
        ReadSystemTheme();
        // a native field beside this view keeps the keyboard
        if (Window.FirstResponder is not { } responder || responder.Handle == Window.Handle)
            Window.MakeFirstResponder(this);
        Canvas.Update();
    }

    private void StopWatching()
    {
        _link?.Invalidate();
        _link = null;
        if (_windowActive != null)
            NSNotificationCenter.DefaultCenter.RemoveObserver(_windowActive);
        if (_windowInactive != null)
            NSNotificationCenter.DefaultCenter.RemoveObserver(_windowInactive);
        _windowActive = _windowInactive = null;
    }

    private void OnFrameRequested(object? sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (_link != null)
            _link.Paused = false;
    });

    [Export("drawnUiTick:")]
    private void OnTick(CADisplayLink link)
    {
        if (_disposed)
            return;

        if (Super.MaxFps > 0 && link.TargetTimestamp - _lastTick < 1.0 / Super.MaxFps - 0.001)
            return;

        if (!Canvas.CheckCanDraw() || !Canvas.CanDraw)
        {
            if (!Canvas.IsDirty)
                link.Paused = true; // an idle canvas costs nothing until it asks for a frame
            return;
        }

        _lastTick = link.TargetTimestamp;
        if (_gpuView.Update((long)(link.TargetTimestamp * 1_000_000_000.0)) && _gpuView.PresentMissed)
            Canvas.Update(); // the canvas counts that frame as drawn: on a still screen its last change would never show
    }

    private bool DrawFrame(SKSurface surface, SKRect rect)
    {
        Canvas.WidthRequest = Bounds.Width;
        Canvas.HeightRequest = Bounds.Height;
        Canvas.RenderExternalSurface(surface, rect, _gpuView.FrameTime);
        return false;
    }

    /// <inheritdoc/>
    public override void Layout()
    {
        base.Layout();
        if (_gpuView.Frame == Bounds)
            return;

        _gpuView.Frame = Bounds;
        Canvas.Update();

        // a frame of the display link would come after the new size is on screen
        if (Window != null && !Bounds.IsEmpty && Canvas.CheckCanDraw() && Canvas.CanDraw
            && _gpuView.UpdateWithLayout() && _gpuView.PresentMissed)
            Canvas.Update();
    }

    /// <inheritdoc/>
    public override void DidChangeBackingProperties()
    {
        base.DidChangeBackingProperties();
        Super.SetScreen(Window?.Screen);
        Canvas?.Update();
    }

    /// <inheritdoc/>
    public override void ViewDidChangeEffectiveAppearance()
    {
        base.ViewDidChangeEffectiveAppearance();
        ReadSystemTheme();
    }

    private void ReadSystemTheme() =>
        Canvas?.SetSystemTheme(EffectiveAppearance.Name.ToString().Contains("Dark") ? SystemTheme.Dark : SystemTheme.Light);

    #endregion

    #region Mouse and trackpad

    private float Scale => (float)(Window?.BackingScaleFactor ?? 1);

    private float W => (float)Bounds.Width * Scale;

    private float H => (float)Bounds.Height * Scale;

    private (float X, float Y) At(NSEvent e)
    {
        var p = ConvertPointFromView(e.LocationInWindow, null);
        return ((float)p.X * Scale, (float)p.Y * Scale);
    }

    /// <summary>The click that brings the window to the front only does that, as in most Mac apps.</summary>
    public override bool AcceptsFirstMouse(NSEvent? theEvent) => false;

    /// <inheritdoc/>
    public override void UpdateTrackingAreas()
    {
        base.UpdateTrackingAreas();
        if (_tracking != null)
            RemoveTrackingArea(_tracking);
        _tracking = new NSTrackingArea(Bounds, NSTrackingAreaOptions.MouseMoved | NSTrackingAreaOptions.MouseEnteredAndExited
            | NSTrackingAreaOptions.ActiveInKeyWindow | NSTrackingAreaOptions.InVisibleRect, this, null);
        AddTrackingArea(_tracking);
    }

    private static PointerData Left(MouseButtonState state) => new()
    {
        Button = MouseButton.Left,
        ButtonNumber = 0,
        State = state,
        PressedButtons = state == MouseButtonState.Pressed ? MouseButtons.Left : MouseButtons.None,
        DeviceType = PointerDeviceType.Mouse,
    };

    /// <inheritdoc/>
    public override void MouseDown(NSEvent theEvent)
    {
        EndComposition();
        Window?.MakeFirstResponder(this);
        _pressIsMenu = theEvent.ModifierFlags.HasFlag(NSEventModifierMask.ControlKeyMask);
        if (_pressIsMenu)
        {
            RightMouseDown(theEvent);
            return;
        }

        // a click that stopped a coasting list only stops it, as in native Mac apps
        _pressStoppedScroll = theEvent.Timestamp - _coastedAt < 0.25;
        _coastingStopped = true;
        _coastedAt = -10;
        if (_pressStoppedScroll)
            return;

        var (x, y) = At(theEvent);
        Canvas.HandleDesktopPointerDown(x, y, W, H, Left(MouseButtonState.Pressed));
    }

    /// <inheritdoc/>
    public override void MouseDragged(NSEvent theEvent)
    {
        if (_pressStoppedScroll || _pressIsMenu)
            return;

        var (x, y) = At(theEvent);
        Canvas.HandleDesktopPointerMove(x, y, true, W, H, Left(MouseButtonState.Pressed));
    }

    /// <inheritdoc/>
    public override void MouseUp(NSEvent theEvent)
    {
        if (_pressStoppedScroll || _pressIsMenu)
            return;

        var (x, y) = At(theEvent);
        Canvas.HandleDesktopPointerUp(x, y, W, H, Left(MouseButtonState.Released));
    }

    /// <summary>A right click, a two-finger click or a Control-click.</summary>
    public override void RightMouseDown(NSEvent theEvent)
    {
        var (x, y) = At(theEvent);
        Canvas.HandleDesktopContextMenu(x, y, W, H, PointerDeviceType.Mouse);
    }

    /// <inheritdoc/>
    public override void MouseMoved(NSEvent theEvent)
    {
        var (x, y) = At(theEvent);
        Canvas.HandleDesktopPointerMove(x, y, false, W, H);
    }

    /// <inheritdoc/>
    public override void MouseExited(NSEvent theEvent) => Canvas.HandleDesktopPointerLeave();

    /// <summary>The wheel, the trackpad and the coasting macOS adds after a swipe.</summary>
    public override void ScrollWheel(NSEvent theEvent)
    {
        var coasting = theEvent.MomentumPhase != NSEventPhase.None;
        if ((theEvent.Phase & (NSEventPhase.Began | NSEventPhase.MayBegin)) != 0)
            _coastingStopped = false;
        if (coasting && _coastingStopped)
            return;
        if (coasting)
            _coastedAt = theEvent.Timestamp;

        double dx = theEvent.ScrollingDeltaX, dy = theEvent.ScrollingDeltaY;
        var unit = theEvent.HasPreciseScrollingDeltas ? 1.2 : 48; // the units of the Mac Catalyst head
        var horizontal = Math.Abs(dx) > Math.Abs(dy);
        ref var rest = ref horizontal ? ref _restX : ref _restY;
        rest += (horizontal ? dx : dy) * unit;
        var delta = (int)rest;
        rest -= delta;
        if (delta == 0)
            return;

        var (x, y) = At(theEvent);
        Canvas.HandleDesktopWheel(x, y, delta, W, H, horizontal);
    }

    #endregion

    /// <summary>A light tap on a Force Touch trackpad; other pointing devices give none.</summary>
    internal void PerformHapticClick() =>
        NSHapticFeedbackManager.DefaultPerformer.PerformFeedback(NSHapticFeedbackPattern.Alignment, NSHapticFeedbackPerformanceTime.Default);

    #region Keyboard

    /// <inheritdoc/>
    public override bool AcceptsFirstResponder() => true;

    private SkiaEditor? Editor => Canvas.FocusedChild as SkiaEditor;

    /// <inheritdoc/>
    public override void KeyDown(NSEvent theEvent)
    {
        var key = KeyboardManager.MapKey(theEvent.KeyCode);
        var shift = theEvent.ModifierFlags.HasFlag(NSEventModifierMask.ShiftKeyMask);
        var typing = Editor != null && key != InputKey.Tab;
        if (_marked.Length == 0)
        {
            if (!typing && key != InputKey.Unknown)
                Canvas.HandleKeyboardNavigation(key, shift);
            KeyboardManager.KeyboardPressed(key, typing);
        }

        if (typing)
        {
            InterpretKeyEvents([theEvent]); // InsertText or DoCommandBySelector: input methods, dead keys, key bindings
            return;
        }

        if ((theEvent.ModifierFlags & (NSEventModifierMask.ControlKeyMask | NSEventModifierMask.CommandKeyMask)) == 0
            && theEvent.Characters is { Length: 1 or 2 } text && !char.IsControl(text[0]) && text[0] is < '\uF700' or > '\uF8FF')
            KeyboardManager.KeyboardChar(text);
    }

    /// <inheritdoc/>
    public override void KeyUp(NSEvent theEvent) => KeyboardManager.KeyboardReleased(KeyboardManager.MapKey(theEvent.KeyCode), Editor == null);

    /// <inheritdoc/>
    public override void FlagsChanged(NSEvent theEvent)
    {
        var key = KeyboardManager.MapKey(theEvent.KeyCode);
        var mask = key switch
        {
            InputKey.ShiftLeft or InputKey.ShiftRight => NSEventModifierMask.ShiftKeyMask,
            InputKey.ControlLeft or InputKey.ControlRight => NSEventModifierMask.ControlKeyMask,
            InputKey.AltLeft or InputKey.AltRight => NSEventModifierMask.AlternateKeyMask,
            InputKey.MetaLeft or InputKey.MetaRight => NSEventModifierMask.CommandKeyMask,
            _ => default,
        };
        if (mask != default)
        {
            if (theEvent.ModifierFlags.HasFlag(mask))
                KeyboardManager.KeyboardPressed(key, Editor != null);
            else
                KeyboardManager.KeyboardReleased(key, Editor == null);
        }
    }

    /// <summary>The editing commands of the system's key bindings (arrows, delete, Return...).</summary>
    [Export("doCommandBySelector:")]
    public void DoCommandBySelector(Selector selector)
    {
        if (Editor is not { } editor)
            return;

        switch (selector.Name)
        {
            case "deleteBackward:": Canvas.DesktopEditorBackspace(); break;
            case "deleteForward:": Canvas.DesktopEditorDelete(); break;
            case "insertNewline:": Canvas.DesktopEditorEnter(); break;
            case "insertLineBreak:": Canvas.DesktopEditorEnter(false, true); break;
            case "insertNewlineIgnoringFieldEditor:": Canvas.DesktopEditorEnter(true); break;
            case "moveLeft:": Canvas.DesktopEditorMoveCursor(-1, false); break;
            case "moveRight:": Canvas.DesktopEditorMoveCursor(1, false); break;
            case "moveLeftAndModifySelection:": Canvas.DesktopEditorMoveCursor(-1, true); break;
            case "moveRightAndModifySelection:": Canvas.DesktopEditorMoveCursor(1, true); break;
            case "moveUp:": editor.StubMoveLine(-1, false); break;
            case "moveDown:": editor.StubMoveLine(1, false); break;
            case "moveUpAndModifySelection:": editor.StubMoveLine(-1, true); break;
            case "moveDownAndModifySelection:": editor.StubMoveLine(1, true); break;
            case "moveToLeftEndOfLine:" or "moveToBeginningOfDocument:" or "scrollToBeginningOfDocument:": Canvas.DesktopEditorMoveToStart(false); break;
            case "moveToRightEndOfLine:" or "moveToEndOfDocument:" or "scrollToEndOfDocument:": Canvas.DesktopEditorMoveToEnd(false); break;
            case "moveToLeftEndOfLineAndModifySelection:" or "moveToBeginningOfDocumentAndModifySelection:": Canvas.DesktopEditorMoveToStart(true); break;
            case "moveToRightEndOfLineAndModifySelection:" or "moveToEndOfDocumentAndModifySelection:": Canvas.DesktopEditorMoveToEnd(true); break;
        }

        Canvas.Update();
    }

    /// <summary>Cmd+C, from the Edit menu.</summary>
    [Export("copy:")]
    public void Copy(NSObject? sender)
    {
        if (Editor is { } editor)
            CopySelection(editor);
        else
            SendCommand(InputKey.KeyC);
    }

    /// <summary>Cmd+X, from the Edit menu.</summary>
    [Export("cut:")]
    public void Cut(NSObject? sender)
    {
        if (Editor is { } editor && CopySelection(editor))
            Canvas.DesktopEditorBackspace();
    }

    /// <summary>Cmd+V, from the Edit menu.</summary>
    [Export("paste:")]
    public void Paste(NSObject? sender)
    {
        if (Editor != null && NSPasteboard.GeneralPasteboard.GetStringForType(NSPasteboard.NSPasteboardTypeString) is { Length: > 0 } text)
            Canvas.HandleDesktopTextInput(text.Replace("\r\n", "\n"));
    }

    /// <summary>Cmd+A, from the Edit menu.</summary>
    [Export("selectAll:")]
    public void SelectAllText(NSObject? sender)
    {
        if (Editor != null)
            Canvas.DesktopEditorSelectAll();
        else
            SendCommand(InputKey.KeyA);
    }

    private static bool CopySelection(SkiaEditor editor)
    {
        var text = editor.GetSelectedText();
        if (string.IsNullOrEmpty(text))
            return false;

        Super.SetClipboardText?.Invoke(text);
        return true;
    }

    private static void SendCommand(InputKey key)
    {
        KeyboardManager.KeyboardPressed(key);
        KeyboardManager.KeyboardReleased(key);
    }

    #endregion

    #region Text input (NSTextInputClient)

    private static string TextOf(NSObject value) => (value as NSAttributedString)?.Value ?? value.ToString();

    private static SKRect CaretRect(SkiaEditor editor)
    {
        var caret = editor.Cursor?.GetAccessibilityPixelRect() ?? SKRect.Empty;
        return caret.IsEmpty ? editor.LastDrawnAt : caret;
    }

    private SKRect _markedRect;

    // the composition stands in the editor as normal text, from here, until it is finished
    private int _markedAt;

    /// <summary>Typed text, an accent, an emoji, a finished composition.</summary>
    [Export("insertText:replacementRange:")]
    public void InsertText(NSObject text, NSRange replacementRange)
    {
        ReplaceText(TextOf(text), replacementRange);
        _marked = string.Empty;
    }

    /// <summary>A composition in progress (an input method, a dead key): shown in place while it is typed.</summary>
    [Export("setMarkedText:selectedRange:replacementRange:")]
    public void SetMarkedText(NSObject text, NSRange selectedRange, NSRange replacementRange)
    {
        if (Editor is not { } editor)
            return;

        if (_marked.Length == 0)
            _markedRect = CaretRect(editor);
        var value = TextOf(text);
        ReplaceText(value, replacementRange);
        _markedAt = Math.Max(0, editor.CursorPosition - value.Length);
        _marked = value;
        if (value.Length > 0 && selectedRange.Location != NSRange.NotFound && selectedRange.Location + selectedRange.Length <= value.Length)
            editor.StubSelectRange(_markedAt + (int)selectedRange.Location, (int)selectedRange.Length);
    }

    private void ReplaceText(string text, NSRange replacementRange)
    {
        if (Editor is not { } editor)
            return;

        if (_marked.Length > 0)
            editor.StubSelectRange(_markedAt, _marked.Length);
        else if (replacementRange.Location != NSRange.NotFound && replacementRange.Length > 0)
            editor.StubSelectRange((int)replacementRange.Location, (int)replacementRange.Length); // the accent panel: the letter before the caret

        if (text.Length > 0)
            Canvas.HandleDesktopTextInput(text);
        else if (_marked.Length > 0)
            Canvas.DesktopEditorBackspace();
        Canvas.Update();
    }

    // a click or a focus change ends the composition; what is typed stays
    private void EndComposition()
    {
        if (_marked.Length == 0)
            return;

        _marked = string.Empty;
        InputContext?.DiscardMarkedText();
    }

    /// <inheritdoc/>
    [Export("unmarkText")]
    public void UnmarkText() => _marked = string.Empty;

    /// <inheritdoc/>
    [Export("hasMarkedText")]
    public bool HasMarkedText => _marked.Length > 0;

    /// <inheritdoc/>
    [Export("markedRange")]
    public NSRange MarkedRange => _marked.Length > 0 ? new NSRange(_markedAt, _marked.Length) : new NSRange(NSRange.NotFound, 0);

    /// <inheritdoc/>
    [Export("selectedRange")]
    public NSRange SelectedRange => Editor is { } editor
        ? new NSRange(editor.CursorPosition, editor.SelectionLength)
        : new NSRange(NSRange.NotFound, 0);

    /// <inheritdoc/>
    [Export("attributedSubstringForProposedRange:actualRange:")]
    public NSAttributedString GetAttributedSubstring(NSRange proposedRange, out NSRange actualRange)
    {
        var text = Editor?.Text ?? string.Empty;
        var start = Math.Clamp((int)proposedRange.Location, 0, text.Length);
        var length = Math.Clamp((int)proposedRange.Length, 0, text.Length - start);
        actualRange = new NSRange(start, length);
        return new NSAttributedString(text.Substring(start, length));
    }

    /// <inheritdoc/>
    [Export("validAttributesForMarkedText")]
    public NSString[] ValidAttributesForMarkedText => [];

    /// <summary>Where the system puts its panels (accents, emoji, input methods): at the caret of the focused editor.</summary>
    [Export("firstRectForCharacterRange:actualRange:")]
    public CGRect GetFirstRect(NSRange characterRange, out NSRange actualRange)
    {
        actualRange = characterRange;
        if (Editor is not { } editor || Window == null)
            return CGRect.Empty;

        // the candidate list of an input method stays where the composition began
        var r = _marked.Length > 0 && !_markedRect.IsEmpty ? _markedRect : CaretRect(editor);
        var local = new CGRect(r.Left / Scale, r.Top / Scale, 1, r.Height / Scale);
        return Window.ConvertRectToScreen(ConvertRectToView(local, null));
    }

    /// <inheritdoc/>
    [Export("characterIndexForPoint:")]
    public nuint GetCharacterIndex(CGPoint point) => 0;

    #endregion

    /// <summary>Stops drawing and releases the drawn tree.</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            StopWatching();
            ReleaseAccessibility();
            Canvas.FrameRequested -= OnFrameRequested;
            Canvas.NativeHost = null;
            Canvas.DisconnectedHandler();
            Canvas.Dispose();
            _gpuView.RemoveFromSuperview();
            _gpuView.Dispose();
        }

        base.Dispose(disposing);
    }
}
