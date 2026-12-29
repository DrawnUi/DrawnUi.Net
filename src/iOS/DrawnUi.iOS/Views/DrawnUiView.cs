using AppoMobi.Gestures;
using CoreAnimation;
using CoreGraphics;
using DrawnUi.Draw;
using DrawnUi.Views;
using Foundation;
using UIKit;

namespace DrawnUi.Apple;

/// <summary>
/// Hosts a DrawnUI <see cref="Canvas"/> in a UIKit app, beside native views. Add it anywhere a <see cref="UIView"/> goes, or
/// make it the view of a controller, and set <see cref="Content"/> in code:
/// <code>
/// View = new DrawnUiView { Content = new SkiaLabel("Hello") };
/// </code>
/// </summary>
[Register("DrawnUiView")]
public partial class DrawnUiView : UIView
{
    private static bool _superInitialized;

    private readonly SkiaViewAccelerated _gpuView;
    private readonly Dictionary<IntPtr, long> _touchIds = new();
    private long _nextTouchId;
    private CADisplayLink? _displayLink;
    private double _lastTick;
    private bool _disposed;
    private object? _content;
    private GesturesMode _gestures = GesturesMode.Enabled;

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

    /// <summary>Touch input of the canvas; <c>Disabled</c> hands touches to the views behind.</summary>
    public GesturesMode Gestures
    {
        get => _gestures;
        set
        {
            _gestures = value;
            Canvas.Gestures = value;
            UserInteractionEnabled = value != GesturesMode.Disabled;
        }
    }

    /// <summary>Raised when the safe area of the view changed (status bar, notch, home indicator, a turned phone).</summary>
    public event EventHandler? SafeAreaChanged;

    /// <summary>Creates the host and its canvas.</summary>
    public DrawnUiView() : this(static () => new Canvas())
    {
    }

    /// <summary>
    /// Creates the host over a canvas of your own type (a game's rescaling canvas). The factory runs after DrawnUI is
    /// initialized.
    /// </summary>
    public DrawnUiView(Func<Canvas> createCanvas) : base(CGRect.Empty)
    {
        ArgumentNullException.ThrowIfNull(createCanvas);
        EnsureSuperInitialized();

        Canvas = createCanvas() ?? throw new InvalidOperationException("The canvas factory returned null");
        Canvas.RenderingMode = RenderingModeType.Accelerated;
        Canvas.Gestures = _gestures;

        MultipleTouchEnabled = true;
        _gpuView = new SkiaViewAccelerated
        {
            OnDraw = DrawFrame,
            HostReady = () => !HoldsFirstFrame(),
        };
        AddSubview(_gpuView);
        Canvas.AttachHost(this);
        Canvas.ConnectDesktopDrawable(_gpuView);
        Canvas.FrameRequested += OnFrameRequested;
        Canvas.FocusedItemChanged += OnDrawnFocusChanged;
        AttachPlatformInput();
    }

    /// <summary>Input only one of the Apple heads has (Mac: DrawnUiView.Mac.cs).</summary>
    partial void AttachPlatformInput();

    partial void DetachPlatformInput();

    /// <summary>Whether the first frame waits for something its head is told late.</summary>
    partial void HoldFirstFrame(ref bool hold);

    private bool HoldsFirstFrame()
    {
        var hold = false;
        HoldFirstFrame(ref hold);
        return hold;
    }

    private static void EnsureSuperInitialized()
    {
        if (_superInitialized)
            return;

        _superInitialized = true;
        MainThread.Configure(
            action => NSRunLoop.Main.BeginInvokeOnMainThread(action),
            () => NSThread.IsMain);

        Super.Services ??= new AppPackageServices(AppFiles.Directory);
        Super.SetClipboardText ??= text => MainThread.BeginInvokeOnMainThread(() => UIPasteboard.General.String = text);
        Super.Init();
        Super.StartKeyboardTracking();
        Super.StartThermalTracking();
        Super.StartAppStateTracking();
        Super.Screen.Density = UIScreen.MainScreen.Scale;
        Super.Screen.WidthDip = UIScreen.MainScreen.Bounds.Width;
        Super.Screen.HeightDip = UIScreen.MainScreen.Bounds.Height;
        TouchEffect.Density = (float)UIScreen.MainScreen.Scale;
        DrawnExtensions.StartupSettings?.Startup?.Invoke(Super.Services);
    }

    #region Frames

    /// <inheritdoc/>
    public override void MovedToWindow()
    {
        base.MovedToWindow();
        if (Window == null)
        {
            _displayLink?.Invalidate();
            _displayLink = null;
            return;
        }

        ReadSystemTheme();

        if (_displayLink != null || _disposed)
            return;

        // the link holds its target: a weak one, so a view the app drops is freed
        var weak = new WeakReference<DrawnUiView>(this);
        CADisplayLink? link = null;
        link = CADisplayLink.Create(() =>
        {
            if (weak.TryGetTarget(out var view))
                view.OnTick(link!);
            else
                link!.Invalidate();
        });

        var max = (float)Window.Screen.MaximumFramesPerSecond;
        Super.SetRefreshRate(max);
        link.PreferredFrameRateRange = CAFrameRateRange.Create(Math.Min(60, max), max, max);
        link.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common); // Common: frames go on while a native scroll moves
        _displayLink = link;
        Canvas.Update();
        TakeKeys();
    }

    // raised on the thread that changed the canvas, once until the next frame starts
    /// <summary>The system's dark appearance went on or off.</summary>
    public override void TraitCollectionDidChange(UITraitCollection? previousTraitCollection)
    {
        base.TraitCollectionDidChange(previousTraitCollection);
        ReadSystemTheme();
    }

    private void ReadSystemTheme()
    {
        // UIKit may call before the constructor made the canvas
        if (TraitCollection.UserInterfaceStyle == UIUserInterfaceStyle.Dark)
            Canvas?.SetSystemTheme(global::DrawnUi.Views.SystemTheme.Dark);
        else if (TraitCollection.UserInterfaceStyle == UIUserInterfaceStyle.Light)
            Canvas?.SetSystemTheme(global::DrawnUi.Views.SystemTheme.Light);
    }

    private void OnFrameRequested(object? sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (_displayLink != null)
            _displayLink.Paused = false;
    });

    private void OnTick(CADisplayLink link)
    {
        if (_disposed)
            return;

        // iOS allows no GPU work in the background, where an app with background time still gets ticks
        if (UIApplication.SharedApplication.ApplicationState == UIApplicationState.Background)
            return;

        if (Super.MaxFps > 0 && link.TargetTimestamp - _lastTick < 1.0 / Super.MaxFps - 0.001)
            return;

        if (!Canvas.CheckCanDraw() || !Canvas.CanDraw)
        {
            if (!Canvas.IsDirty)
                link.Paused = true; // an idle canvas costs nothing until it asks for a frame
            return;
        }

        if (_lastTick == 0 && HoldsFirstFrame())
            return;

        _lastTick = link.TargetTimestamp;
        _gpuView.Update((long)(link.TargetTimestamp * 1_000_000_000.0));
    }

    private bool DrawFrame(SKSurface surface, SKRect rect)
    {
        // points: the canvas derives its RenderingScale from pixels / points
        Canvas.WidthRequest = Bounds.Width;
        Canvas.HeightRequest = Bounds.Height;
        Canvas.RenderExternalSurface(surface, rect, _gpuView.FrameTime);
        return false;
    }

    #endregion

    #region Layout

    /// <inheritdoc/>
    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        if (_gpuView.Frame == Bounds)
            return;

        _gpuView.Frame = Bounds;
        Canvas.Update();
    }

    /// <inheritdoc/>
    public override void SafeAreaInsetsDidChange()
    {
        base.SafeAreaInsetsDidChange();
        Super.Screen.TopInset = SafeAreaInsets.Top;
        Super.Screen.BottomInset = SafeAreaInsets.Bottom;
        Super.Screen.LeftInset = SafeAreaInsets.Left;
        Super.Screen.RightInset = SafeAreaInsets.Right;
        SafeAreaChanged?.Invoke(this, EventArgs.Empty);
    }

    #endregion

    #region Touch

    private float PixelScale => (float)UIScreen.MainScreen.Scale;

    private void Send(NSSet touches, Action<long, float, float, float, float> handle)
    {
        var scale = PixelScale;
        var width = (float)Bounds.Width * scale;
        var height = (float)Bounds.Height * scale;
        foreach (var touch in touches.Cast<UITouch>())
        {
            if (!_touchIds.TryGetValue(touch.Handle, out var id))
                _touchIds[touch.Handle] = id = ++_nextTouchId;

            var at = touch.LocationInView(this);
            handle(id, (float)at.X * scale, (float)at.Y * scale, width, height);
        }
    }

    private void Release(NSSet touches, bool cancelled)
    {
#if DRAWNUI_MACCATALYST

        if (TryMouse(touches, cancelled ? UITouchPhase.Cancelled : UITouchPhase.Ended))
            return;

#endif

        Send(touches, (id, x, y, w, h) => Canvas.HandleTouchUp(id, x, y, w, h, cancelled));
        foreach (var touch in touches.Cast<UITouch>())
            _touchIds.Remove(touch.Handle);
    }

    /// <inheritdoc/>
    public override void TouchesBegan(NSSet touches, UIEvent? evt)
    {
#if DRAWNUI_MACCATALYST

        if (TryMouse(touches, UITouchPhase.Began, evt))
            return;

#endif

        Send(touches, (id, x, y, w, h) => Canvas.HandleTouchDown(id, x, y, w, h));
    }

    /// <inheritdoc/>
    public override void TouchesMoved(NSSet touches, UIEvent? evt)
    {
#if DRAWNUI_MACCATALYST

        if (TryMouse(touches, UITouchPhase.Moved))
            return;

#endif

        Send(touches, (id, x, y, w, h) => Canvas.HandleTouchMove(id, x, y, w, h));
    }

    /// <inheritdoc/>
    public override void TouchesEnded(NSSet touches, UIEvent? evt) => Release(touches, false);

    /// <inheritdoc/>
    public override void TouchesCancelled(NSSet touches, UIEvent? evt) => Release(touches, true);

    #endregion

    // the feedback MAUI gives for a click
    internal void PerformHapticClick()
    {
        using var feedback = new UIImpactFeedbackGenerator(UIImpactFeedbackStyle.Light);
        feedback.Prepare();
        feedback.ImpactOccurred();
    }

    #region Hardware keyboard

    /// <summary>The canvas can have the keys of a connected keyboard; this shows no keyboard on screen.</summary>
    public override bool CanBecomeFirstResponder => true;

    // a drawn editor let go of the keyboard: the keys come back to the canvas
    private void OnDrawnFocusChanged(object? sender, EventArgs e) => TakeKeys();

    private void TakeKeys() => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (!_disposed && Window != null && Canvas.FocusedChild is not SkiaEditor && SkiaEditor.FindFirstResponder(Window) == null)
            BecomeFirstResponder();
    });

    /// <summary>
    /// Keys of a connected keyboard while this view, or the native field of a drawn editor in it, has them: the canvas
    /// navigation first, then <see cref="KeyboardManager.KeyDown"/> for the app. A key nobody used goes on to iOS.
    /// </summary>
    public override void PressesBegan(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        var typing = !IsFirstResponder; // a native field has the key: the app hears it, the drawn controls do not
        var used = false;
        foreach (var press in presses.ToArray<UIPress>())
        {
            var key = KeyboardManager.MapToMaui((int)press.Type);
            var flags = press.Key?.ModifierFlags ?? 0;
#if DRAWNUI_MACCATALYST

            if (!typing && key == InputKey.Tab && !TakeTab())
            {
                used = true;
                continue;
            }

#endif

            if (!typing && key != InputKey.Unknown)
                Canvas.HandleKeyboardNavigation(key, flags.HasFlag(UIKeyModifierFlags.Shift));

            KeyboardManager.KeyboardPressed(key, typing);
            used |= !typing && KeyboardManager.LastKeyUsed;

            // named keys (arrows, F1) come as "UIKeyInput..." texts
            if (!typing && (flags & (UIKeyModifierFlags.Control | UIKeyModifierFlags.Command)) == 0
                        && press.Key?.Characters is { Length: 1 or 2 } text && !char.IsControl(text[0]))
                KeyboardManager.KeyboardChar(text);
        }

        if (!used)
            base.PressesBegan(presses, evt);
    }

    /// <inheritdoc/>
    public override void PressesEnded(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        ReleaseKeys(presses);
        base.PressesEnded(presses, evt);
    }

    /// <inheritdoc/>
    public override void PressesCancelled(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        ReleaseKeys(presses);
        base.PressesCancelled(presses, evt);
    }

    private void ReleaseKeys(NSSet<UIPress> presses)
    {
        foreach (var press in presses.ToArray<UIPress>())
            KeyboardManager.KeyboardReleased(KeyboardManager.MapToMaui((int)press.Type), !IsFirstResponder);
    }

    #endregion

    /// <summary>Stops drawing and releases the drawn tree. Call it when the view leaves for good.</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _displayLink?.Invalidate();
            _displayLink = null;
            Canvas.FrameRequested -= OnFrameRequested;
            Canvas.FocusedItemChanged -= OnDrawnFocusChanged;
            DetachPlatformInput();
            Canvas.DetachHost();
            Canvas.DisconnectedHandler();
            Canvas.Dispose();
            _gpuView.RemoveFromSuperview();
            _gpuView.Dispose();
        }

        base.Dispose(disposing);
    }
}
