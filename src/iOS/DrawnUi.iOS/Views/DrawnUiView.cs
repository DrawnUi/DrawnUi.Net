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
public class DrawnUiView : UIView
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
        };
        AddSubview(_gpuView);
        Canvas.AttachHost(this);
        Canvas.ConnectDesktopDrawable(_gpuView);
        Canvas.FrameRequested += OnFrameRequested;
    }

    private static void EnsureSuperInitialized()
    {
        if (_superInitialized)
            return;

        _superInitialized = true;
        MainThread.Configure(
            action => NSRunLoop.Main.BeginInvokeOnMainThread(action),
            () => NSThread.IsMain);

        Super.Services ??= new AppPackageServices(NSBundle.MainBundle.BundlePath);
        Super.SetClipboardText ??= text => MainThread.BeginInvokeOnMainThread(() => UIPasteboard.General.String = text);
        Super.Init();
        Super.StartKeyboardTracking();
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
        link.PreferredFrameRateRange = CAFrameRateRange.Create(Math.Min(60, max), max, max);
        link.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common); // Common: frames go on while a native scroll moves
        _displayLink = link;
        Canvas.Update();
    }

    // raised on the thread that changed the canvas, once until the next frame starts
    private void OnFrameRequested(object? sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (_displayLink != null)
            _displayLink.Paused = false;
    });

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
        Send(touches, (id, x, y, w, h) => Canvas.HandleTouchUp(id, x, y, w, h, cancelled));
        foreach (var touch in touches.Cast<UITouch>())
            _touchIds.Remove(touch.Handle);
    }

    /// <inheritdoc/>
    public override void TouchesBegan(NSSet touches, UIEvent? evt) =>
        Send(touches, (id, x, y, w, h) => Canvas.HandleTouchDown(id, x, y, w, h));

    /// <inheritdoc/>
    public override void TouchesMoved(NSSet touches, UIEvent? evt) =>
        Send(touches, (id, x, y, w, h) => Canvas.HandleTouchMove(id, x, y, w, h));

    /// <inheritdoc/>
    public override void TouchesEnded(NSSet touches, UIEvent? evt) => Release(touches, false);

    /// <inheritdoc/>
    public override void TouchesCancelled(NSSet touches, UIEvent? evt) => Release(touches, true);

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
            Canvas.DetachHost();
            Canvas.DisconnectedHandler();
            Canvas.Dispose();
            _gpuView.RemoveFromSuperview();
            _gpuView.Dispose();
        }

        base.Dispose(disposing);
    }
}
