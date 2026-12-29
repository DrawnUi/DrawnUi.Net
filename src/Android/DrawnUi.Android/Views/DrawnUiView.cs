using Android.Content;
using Android.Runtime;
using Android.Views;
using Android.Widget;
using AndroidX.Core.View;
using AppoMobi.Gestures;
using DrawnUi.Draw;
using DrawnUi.Views;
using View = Android.Views.View;

namespace DrawnUi.Droid;

/// <summary>
/// Hosts a DrawnUI <see cref="Canvas"/> in an Android app, beside native views. Add it anywhere a <see cref="View"/> goes,
/// or make it the whole activity, and set <see cref="Content"/> in code:
/// <code>
/// SetContentView(new DrawnUiView(this) { Content = new SkiaLabel("Hello") });
/// </code>
/// </summary>
[Register("net.drawnui.DrawnUiView")]
public class DrawnUiView : FrameLayout
{
    private static bool _superInitialized;

    private readonly SkiaViewAccelerated _gpuView;
    private readonly FrameTicker _ticker;
    private readonly float _density;
    private long _lastTick;
    private int _tickPosted;
    private bool _shown;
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

    /// <summary>
    /// Touch input of the canvas; <c>Disabled</c> hands touches to the views behind, <c>Lock</c> keeps a native scroll
    /// around this view from taking them.
    /// </summary>
    public GesturesMode Gestures
    {
        get => _gestures;
        set
        {
            _gestures = value;
            Canvas.Gestures = value;
        }
    }

    /// <summary>
    /// Raised when the system bars or cutouts over this view changed; the new values are in <see cref="Super.Screen"/>.
    /// </summary>
    public event EventHandler? SafeAreaChanged;

    /// <summary>Creates the host and its canvas.</summary>
    public DrawnUiView(Context context) : this(context, static () => new Canvas())
    {
    }

    /// <summary>
    /// Creates the host over a canvas of your own type (a game's rescaling canvas). The factory runs after DrawnUI is
    /// initialized.
    /// </summary>
    public DrawnUiView(Context context, Func<Canvas> createCanvas) : base(context)
    {
        ArgumentNullException.ThrowIfNull(createCanvas);
        EnsureSuperInitialized(context);
        _density = context.Resources?.DisplayMetrics?.Density ?? 1f;
        _ticker = new FrameTicker(this);

        Canvas = createCanvas() ?? throw new InvalidOperationException("The canvas factory returned null");
        Canvas.RenderingMode = RenderingModeType.Accelerated;
        Canvas.Gestures = _gestures;

        // the canvas takes the focus itself, so a native text field elsewhere lets go when it is tapped
        Focusable = true;
        FocusableInTouchMode = true;
        DescendantFocusability = DescendantFocusability.BeforeDescendants;

        if (OperatingSystem.IsAndroidVersionAtLeast(26))
            DefaultFocusHighlightEnabled = false; // the canvas draws the focus of its own controls

        _gpuView = new SkiaViewAccelerated(context)
        {
            OnDraw = DrawFrame,
        };
        _gpuView.ViewReplaced += OnGpuViewReplaced;
        AddView(_gpuView.View, 0, FillParent());
        Canvas.AttachHost(this);
        Canvas.ConnectDesktopDrawable(_gpuView);
        Canvas.FrameRequested += OnFrameRequested;
    }

    private static LayoutParams FillParent() => new(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);

    private static void EnsureSuperInitialized(Context context)
    {
        if (_superInitialized)
            return;

        _superInitialized = true;
        var main = new Android.OS.Handler(Android.OS.Looper.MainLooper!);
        MainThread.Configure(
            action => main.Post(action),
            () => Android.OS.Looper.MainLooper!.IsCurrentThread);

        Super.Services ??= new AppPackageServices("/");
        Super.SetClipboardText ??= text => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (Android.App.Application.Context.GetSystemService(Context.ClipboardService) is ClipboardManager clipboard)
                clipboard.PrimaryClip = ClipData.NewPlainText(null, text);
        });
        Super.Init();
        Super.StartThermalTracking();
        Super.StartAppStateTracking(context);
        var metrics = context.Resources!.DisplayMetrics!;
        Super.Screen.Density = metrics.Density;
        Super.Screen.WidthDip = metrics.WidthPixels / metrics.Density;
        Super.Screen.HeightDip = metrics.HeightPixels / metrics.Density;
        TouchEffect.Density = metrics.Density;
        DrawnExtensions.StartupSettings?.Startup?.Invoke(Super.Services);
    }

    #region Frames

    /// <inheritdoc/>
    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        if (Display is { RefreshRate: > 0 } display)
            Super.SetRefreshRate(display.RefreshRate);

        ReadSystemTheme(Resources?.Configuration);

        for (var context = Context; context != null; context = (context as ContextWrapper)?.BaseContext)
        {
            if (context is Android.App.Activity activity)
            {
                Super.StartKeyboardTracking(activity);
                break;
            }
        }

        ViewCompat.RequestApplyInsets(this);
        Canvas.Update();
    }

    /// <summary>The system's dark theme went on or off while an activity that handles uiMode itself is shown.</summary>
    protected override void OnConfigurationChanged(Android.Content.Res.Configuration? newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        ReadSystemTheme(newConfig);
    }

    private void ReadSystemTheme(Android.Content.Res.Configuration? configuration)
    {
        var night = configuration?.UiMode & Android.Content.Res.UiMode.NightMask;
        if (night == Android.Content.Res.UiMode.NightYes)
            Canvas.SetSystemTheme(global::DrawnUi.Views.SystemTheme.Dark);
        else if (night == Android.Content.Res.UiMode.NightNo)
            Canvas.SetSystemTheme(global::DrawnUi.Views.SystemTheme.Light);
    }

    /// <summary>The app went to the background or came back: no frames are drawn while the window is hidden.</summary>
    protected override void OnWindowVisibilityChanged(ViewStates visibility)
    {
        base.OnWindowVisibilityChanged(visibility);
        _shown = visibility == ViewStates.Visible;
        if (!_shown || _disposed)
            return;

        Canvas.Update();
        PostTick();
    }

    // raised on the thread that changed the canvas, once until the next frame starts
    private void OnFrameRequested(object? sender, EventArgs e)
    {
        if (MainThread.IsMainThread)
            PostTick();
        else
            MainThread.BeginInvokeOnMainThread(PostTick);
    }

    private void PostTick()
    {
        if (_shown && !_disposed && Interlocked.Exchange(ref _tickPosted, 1) == 0)
            Choreographer.Instance!.PostFrameCallback(_ticker);
    }

    // one display refresh, on the UI thread
    private void OnTick(long nanos)
    {
        Volatile.Write(ref _tickPosted, 0);
        if (_disposed || !_shown || !Canvas.IsDirty)
            return; // an idle canvas costs nothing until it asks for a frame

        PostTick(); // looks again at the next refresh, until the render thread took this change

        // whole nanoseconds: a float loses the time of a phone that has been on for hours
        var refresh = (long)(1_000_000_000L / (Super.RefreshRate > 0 ? Super.RefreshRate : 60));
        if (!Canvas.WantsFrame || Super.MaxFps > 0 && nanos - _lastTick < 1_000_000_000.0 / Super.MaxFps - refresh / 2)
            return;

        _lastTick = nanos;
        _gpuView.Update(nanos + refresh); // on screen at the next refresh
    }

    // render thread
    private bool DrawFrame(SKSurface surface, SKRect rect)
    {
        // points: the canvas derives its RenderingScale from pixels / points
        Canvas.WidthRequest = rect.Width / _density;
        Canvas.HeightRequest = rect.Height / _density;
        Canvas.RenderExternalSurface(surface, rect, _gpuView.FrameTime);
        return false;
    }

    private void OnGpuViewReplaced(object? sender, View failed)
    {
        RemoveView(failed);
        AddView(_gpuView.View, 0, FillParent());
        Canvas.Update();
    }

    private sealed class FrameTicker(DrawnUiView view) : Java.Lang.Object, Choreographer.IFrameCallback
    {
        // weak: a posted callback never keeps a view the app dropped
        private readonly WeakReference<DrawnUiView> _view = new(view);

        public void DoFrame(long frameTimeNanos)
        {
            if (_view.TryGetTarget(out var target))
                target.OnTick(frameTimeNanos);
        }
    }

    #endregion

    #region Layout

    /// <inheritdoc/>
    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        Canvas.Update();
    }

    /// <summary>Reads the system bars, cutouts and the keyboard; hands the insets on unchanged.</summary>
    public override WindowInsets? OnApplyWindowInsets(WindowInsets? insets)
    {
        if (insets != null)
        {
            var bars = WindowInsetsCompat.ToWindowInsetsCompat(insets, this)
                .GetInsets(WindowInsetsCompat.Type.SystemBars() | WindowInsetsCompat.Type.DisplayCutout());
            Super.Screen.TopInset = bars.Top / _density;
            Super.Screen.BottomInset = bars.Bottom / _density;
            Super.Screen.LeftInset = bars.Left / _density;
            Super.Screen.RightInset = bars.Right / _density;
            Super.UpdateKeyboardFromWindow();
            SafeAreaChanged?.Invoke(this, EventArgs.Empty);
        }

        return base.OnApplyWindowInsets(insets);
    }

    #endregion

    #region Touch

    /// <inheritdoc/>
    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null || _gestures == GesturesMode.Disabled)
            return false;

        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                if (_gestures != GesturesMode.Enabled)
                    Parent?.RequestDisallowInterceptTouchEvent(true);
                Canvas.HandleTouchDown(e.GetPointerId(0), e.GetX(0), e.GetY(0), Width, Height);
                break;

            case MotionEventActions.PointerDown:
                Canvas.HandleTouchDown(e.GetPointerId(e.ActionIndex), e.GetX(e.ActionIndex), e.GetY(e.ActionIndex), Width, Height);
                break;

            case MotionEventActions.Move:
                for (var i = 0; i < e.PointerCount; i++)
                    Canvas.HandleTouchMove(e.GetPointerId(i), e.GetX(i), e.GetY(i), Width, Height);
                break;

            case MotionEventActions.PointerUp:
                Canvas.HandleTouchUp(e.GetPointerId(e.ActionIndex), e.GetX(e.ActionIndex), e.GetY(e.ActionIndex), Width, Height, false);
                break;

            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                for (var i = 0; i < e.PointerCount; i++)
                    Canvas.HandleTouchUp(e.GetPointerId(i), e.GetX(i), e.GetY(i), Width, Height, e.ActionMasked == MotionEventActions.Cancel);
                break;

            default:
                return base.OnTouchEvent(e);
        }

        return true;
    }

    #endregion

    // the feedback MAUI gives for a click
    internal void PerformHapticClick() => PerformHapticFeedback(
        OperatingSystem.IsAndroidVersionAtLeast(23) ? FeedbackConstants.ContextClick : FeedbackConstants.KeyboardTap);

    #region Hardware keyboard

    /// <summary>The window came to the front: the canvas takes the keys when no other view has them.</summary>
    public override void OnWindowFocusChanged(bool hasWindowFocus)
    {
        base.OnWindowFocusChanged(hasWindowFocus);
        if (hasWindowFocus && RootView?.FindFocus() == null)
            RequestFocus();
    }

    /// <summary>
    /// Keys of a connected keyboard while this view, or the native field of a drawn editor in it, has the focus: the
    /// canvas navigation first, then <see cref="KeyboardManager.KeyDown"/> for the app. A key nobody used goes on to
    /// Android, so Back and the volume keys keep working.
    /// </summary>
    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e == null || _disposed)
            return base.DispatchKeyEvent(e);

        var key = KeyboardManager.MapToMaui(e.KeyCode);
        var typing = !IsFocused; // a native field has the key: the app hears it, the drawn controls do not
        if (e.Action == KeyEventActions.Up)
        {
            KeyboardManager.KeyboardReleased(key, typing);
            return KeyboardManager.LastKeyUsed && !typing || base.DispatchKeyEvent(e);
        }

        if (e.Action != KeyEventActions.Down)
            return base.DispatchKeyEvent(e);

        var used = !typing && key != InputKey.Unknown && Canvas.HandleKeyboardNavigation(key, e.IsShiftPressed);
        if (e.RepeatCount == 0)
        {
            KeyboardManager.KeyboardPressed(key, typing);
            used |= !typing && KeyboardManager.LastKeyUsed;
        }

        if (!typing && !e.IsCtrlPressed && e.UnicodeChar >= ' ')
            KeyboardManager.KeyboardChar(char.ConvertFromUtf32(e.UnicodeChar));

        return used || base.DispatchKeyEvent(e);
    }

    #endregion

    /// <summary>Stops drawing and releases the drawn tree. Call it when the view leaves for good.</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            Choreographer.Instance?.RemoveFrameCallback(_ticker);
            Canvas.FrameRequested -= OnFrameRequested;
            Canvas.DetachHost();
            Canvas.DisconnectedHandler();
            RemoveView(_gpuView.View);
            Canvas.Dispose();
            _gpuView.Dispose();
        }

        base.Dispose(disposing);
    }
}
