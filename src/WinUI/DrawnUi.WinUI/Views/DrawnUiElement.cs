using DrawnUi.Draw;
using DrawnUi.Views;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SkiaSharp.Views.Windows;
using Canvas = DrawnUi.Views.Canvas;
using WinPoint = Windows.Foundation.Point;
using WinRect = Windows.Foundation.Rect;
using WinSize = Windows.Foundation.Size;

namespace DrawnUi.WinUI;

/// <summary>
/// Hosts a DrawnUI <see cref="Canvas"/> on a WinUI 3 page, beside native controls. Put it anywhere a
/// <see cref="FrameworkElement"/> goes and set <see cref="Content"/> (or <see cref="ContentBuilder"/>) in code:
/// <code>
/// &lt;drawn:DrawnUiElement x:Name="Drawn" xmlns:drawn="using:DrawnUi.WinUI" /&gt;
///
/// Drawn.Content = new SkiaLabel("Hello");
/// </code>
/// </summary>
public partial class DrawnUiElement : Panel, IDrawnUiA11yHost, IDisposable
{
    private static bool _superInitialized;

    private SkiaViewAccelerated? _gpuView;
    private SKXamlCanvas? _cpuView;
    private readonly SoftwareDrawable _cpuDrawable = new();
    private readonly CompositionFrameClock _clock = new();
    private TimeSpan _lastRenderingTime = TimeSpan.MinValue;
    private long _frameTime;
    private bool _renderingAttached;
    private int _idleTicks;
    private bool _running;
    private bool _disposed;
    private object? _content;
    private Func<SkiaControl>? _contentBuilder;
    private RenderingModeType _renderingMode = RenderingModeType.Accelerated;
    private GesturesMode _gestures = GesturesMode.Enabled;
    private XamlRoot? _root;

    /// <summary>The drawn canvas this element hosts. Configure it before or after adding content.</summary>
    public Canvas Canvas { get; }

    /// <summary>Root of the drawn tree.</summary>
    public object? Content
    {
        get => _content;
        set
        {
            _content = value;
            Canvas.Content = value;
            Canvas.BindingContext = DataContext;
        }
    }

    /// <summary>
    /// GPU (<c>Accelerated</c>, the default) or software (<c>Default</c>) rendering. Read when the element loads for
    /// the first time; later changes are ignored.
    /// </summary>
    public RenderingModeType RenderingMode
    {
        get => _renderingMode;
        set => _renderingMode = value;
    }

    /// <summary>
    /// How the canvas shares pointer input with WinUI. <c>Disabled</c>: no input. <c>Enabled</c> (default): what no
    /// drawn control used goes on to the WinUI parents, so a wheel keeps scrolling a hosting <c>ScrollViewer</c>.
    /// <c>Lock</c>: the canvas keeps every pointer event. Touch is always kept while enabled.
    /// </summary>
    public GesturesMode Gestures
    {
        get => _gestures;
        set
        {
            _gestures = value;
            Canvas.Gestures = value;
            ApplyTouchMode();
        }
    }

    /// <summary>
    /// Builds the drawn root. Set it instead of <see cref="Content"/>: it is called once now and again after every
    /// C# Hot Reload, so an edited <c>Build()</c> shows without restarting. The previous tree is disposed.
    /// </summary>
    public Func<SkiaControl>? ContentBuilder
    {
        get => _contentBuilder;
        set
        {
            _contentBuilder = value;
            Rebuild();
        }
    }

    /// <summary>Calls <see cref="ContentBuilder"/> and swaps the drawn root.</summary>
    public void Rebuild()
    {
        if (_contentBuilder == null || _disposed)
            return;

        var previous = Content;
        Content = _contentBuilder();
        if (previous != null && !ReferenceEquals(previous, Content))
            (previous as IDisposable)?.Dispose();
        Canvas.Update();
    }

    /// <summary>Creates the host and its canvas.</summary>
    public DrawnUiElement() : this(static () => new Canvas())
    {
    }

    /// <summary>
    /// Creates the host over a canvas of your own type (a game's rescaling canvas). The factory runs after DrawnUI is
    /// initialized.
    /// </summary>
    public DrawnUiElement(Func<Canvas> createCanvas)
    {
        ArgumentNullException.ThrowIfNull(createCanvas);

        EnsureSuperInitialized();

        Super.SetClipboardText ??= text => MainThread.BeginInvokeOnMainThread(() => SetClipboard(text));

        Canvas = createCanvas() ?? throw new InvalidOperationException("The canvas factory returned null");
        Canvas.NativeHost = this;
        Canvas.Gestures = Gestures;

        Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent); // takes the pointer over empty places too
        IsTabStop = true;
        KeyboardManager.RegisterCanvasElement(this); // raises its keys itself, after the canvas navigation
        UseSystemFocusVisuals = false;
        ApplyTouchMode();

        AttachInput();
        AttachAccessibility();

        Super.AddHotReloadListener(this, OnHotReload);

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += (_, _) => Canvas.Update();
        DataContextChanged += (_, e) => Canvas.BindingContext = e.NewValue;
    }

    private void OnHotReload(Type[] types) => Post(Rebuild);

    private void Post(Action action) => DispatcherQueue.TryEnqueue(() => action());

    private static void SetClipboard(string text)
    {
        try
        {
            var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
            data.SetText(text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
            Windows.ApplicationModel.DataTransfer.Clipboard.Flush(); // stays there after the app closes
        }
        catch (Exception e)
        {
            Super.Log(e); // another app holds the clipboard
        }
    }

    private void EnsureSuperInitialized()
    {
        if (_superInitialized)
            return;

        _superInitialized = true;

        var dispatcher = DispatcherQueue;
        MainThread.Configure(
            action => dispatcher.TryEnqueue(() => action()),
            () => dispatcher.HasThreadAccess);

        AppPackageServices.EnsureInstalled(); // relative "package" paths resolve to files next to the exe
        Super.Init();
        WinUIStartup.RunStartup();
    }

    private double DpiScale => XamlRoot?.RasterizationScale ?? 1.0;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_disposed)
            return;

        if (_running)
        {
            FollowWindow();
            return;
        }

        _running = true;
        _root = XamlRoot;
        _root.Changed += OnRootChanged;
        Super.Screen.Density = (float)DpiScale;

        AttachWindow();

        if (_gpuView == null && _cpuView == null)
        {
            // before connecting: with a handler present, changing it recreates the canvas view
            Canvas.RenderingMode = RenderingMode;

            if (Canvas.IsUsingHardwareAcceleration)
            {
                _gpuView = new SkiaViewAccelerated
                {
                    OwnerCanvas = Canvas,
                    OnDraw = DrawGpuFrame,
                };
                Children.Insert(0, _gpuView);
                Canvas.ConnectDesktopDrawable(_gpuView);
            }
            else
            {
                ShowSoftwareView();
            }
        }

        Canvas.FrameRequested -= OnCanvasFrameRequested;
        Canvas.FrameRequested += OnCanvasFrameRequested;
        Canvas.Update();
        AttachRendering(true);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (!_running)
            return;

        // WinUI may raise the Unloaded of an old place after the Loaded of the new one
        if (IsLoaded)
        {
            FollowWindow();
            return;
        }

        _running = false;
        if (_root != null)
            _root.Changed -= OnRootChanged;
        _root = null;
        AttachRendering(false);
        Canvas.CloseTooltipOnInput();
        DetachWindow();
    }

    /// <summary>Moved to another window without leaving the first one before: from now on it lives with the new one.</summary>
    private bool FollowWindow()
    {
        if (XamlRoot is not { } root || root.Equals(_root))
            return false;

        if (_root != null)
            _root.Changed -= OnRootChanged;
        Canvas.CloseTooltipOnInput();
        Canvas.ClosePopupWindows();
        DetachWindow();

        _root = root;
        _root.Changed += OnRootChanged;
        Super.Screen.Density = (float)DpiScale;
        AttachWindow();
        Canvas.Update();
        return true;
    }

    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        var density = (float)sender.RasterizationScale;
        if (density == Super.Screen.Density)
            return;

        Super.Screen.Density = density;
        Canvas.Update();
    }

    #region Frames

    /// <summary>
    /// WinUI composes a frame every vsync for as long as a Rendering handler is attached, so the handler is attached
    /// only while the canvas has frames to draw: an idle canvas costs no CPU.
    /// </summary>
    private void AttachRendering(bool on)
    {
        if (on && _running && !_renderingAttached)
        {
            _idleTicks = 0;
            _renderingAttached = true;
            CompositionTarget.Rendering += OnCompositionRendering;
        }
        else if (!on && _renderingAttached)
        {
            _renderingAttached = false;
            CompositionTarget.Rendering -= OnCompositionRendering;
        }
    }

    // raised on the thread that changed the canvas, once until the next frame starts
    private void OnCanvasFrameRequested(object? sender, EventArgs e) => Post(() => AttachRendering(true));

    private void OnCompositionRendering(object? sender, object e)
    {
        // minimized: the canvas stays dirty and draws when the window is back
        if (!_running || _hwnd != IntPtr.Zero && IsIconic(_hwnd))
            return;

        if (!Canvas.CheckCanDraw() || !Canvas.CanDraw)
        {
            // nothing to draw for a while: stop the per-vsync composition until the canvas asks for a frame again
            if (!Canvas.IsDirty && ++_idleTicks > 30)
                AttachRendering(false);
            return;
        }

        _idleTicks = 0;

        var time = (e as RenderingEventArgs)?.RenderingTime;
        if (time is { } now)
        {
            if (now == _lastRenderingTime)
                return;
            _lastRenderingTime = now;
        }

        _frameTime = _clock.Next(time);
        if (_gpuView != null && !_gpuView.HasNoSurface)
        {
            if (_cpuView != null)
                HideSoftwareView();
            _gpuView.Update(_frameTime);
            return;
        }

        if (_cpuView == null)
            ShowSoftwareView();
        _cpuView!.Invalidate();
    }

    // the only view of a software canvas; over the GPU view while the GPU has no surface of this size
    private void ShowSoftwareView()
    {
        _cpuView = new SKXamlCanvas
        {
            IsHitTestVisible = false,
        };
        _cpuView.PaintSurface += DrawSoftwareFrame;
        Children.Insert(_gpuView == null ? 0 : 1, _cpuView);
        Canvas.ConnectDesktopDrawable(_cpuDrawable);
    }

    private void HideSoftwareView()
    {
        _cpuView!.PaintSurface -= DrawSoftwareFrame;
        Children.Remove(_cpuView);
        _cpuView = null;
        Canvas.ConnectDesktopDrawable(_gpuView!);
    }

    private bool DrawGpuFrame(SKSurface surface, SKRect rect)
    {
        Draw(surface, rect, _gpuView!.FrameTime);
        return false;
    }

    private void DrawSoftwareFrame(object? sender, SKPaintSurfaceEventArgs e)
    {
        if (_disposed || !Super.EnableRendering)
            return;

        var time = _frameTime > 0 ? _frameTime : Super.GetCurrentTimeNanos();
        _cpuDrawable.Surface = e.Surface;
        _cpuDrawable.CanvasSize = new SKSize(e.Info.Width, e.Info.Height);
        _cpuDrawable.SignalFrame(time);
        Draw(e.Surface, new SKRect(0, 0, e.Info.Width, e.Info.Height), time);
        _cpuDrawable.Surface = null; // it lives for this paint only
    }

    private void Draw(SKSurface surface, SKRect rect, long time)
    {
        // points: the canvas derives its RenderingScale from pixels / points
        Canvas.WidthRequest = ActualWidth;
        Canvas.HeightRequest = ActualHeight;
        Canvas.RenderExternalSurface(surface, rect, time);
    }

    #endregion

    #region Layout

    /// <inheritdoc/>
    protected override WinSize MeasureOverride(WinSize availableSize)
    {
        foreach (var child in Children)
            child.Measure(availableSize);

        // takes the place it is given; where that has no end (a StackPanel, a ScrollViewer) set Width / Height
        return new WinSize(0, 0);
    }

    /// <inheritdoc/>
    protected override WinSize ArrangeOverride(WinSize finalSize)
    {
        foreach (var child in Children)
        {
            if (child is TextBox)
                child.Arrange(new WinRect(-10, -10, 1, 1)); // a drawn editor's native input stays out of sight
            else
                child.Arrange(new WinRect(0, 0, finalSize.Width, finalSize.Height));
        }

        return finalSize;
    }

    #endregion

    #region Window

    private AppWindow? _window;
    private InputActivationListener? _activation;
    private InputNonClientPointerSource? _nonClient;
    private Windows.UI.ViewManagement.UISettings? _uiSettings;
    private IntPtr _hwnd;
    private bool _popupPressed;

    private void AttachWindow()
    {
        var id = XamlRoot.ContentIslandEnvironment.AppWindowId;
        var window = AppWindow.GetFromWindowId(id);
        if (window == null)
            return;

        _window = window;
        _hwnd = Microsoft.UI.Win32Interop.GetWindowFromWindowId(id);

        window.Changed += OnWindowChanged;
        window.Destroying += OnWindowDestroying;

        _activation = InputActivationListener.GetForWindowId(id);
        _activation.InputActivationChanged += OnWindowActivation;

        _nonClient = InputNonClientPointerSource.GetForWindowId(id);
        _nonClient.EnteringMoveSize += OnEnteringMoveSize;

        _uiSettings = new Windows.UI.ViewManagement.UISettings();
        _uiSettings.ColorValuesChanged += OnSystemColorsChanged;
        ReadSystemTheme();

        // tooltips, menus and dropdowns in windows of their own, so they can go past the window's edge
        Canvas.TooltipHost = new Win32TooltipHost(() => _hwnd, CanvasScreenOrigin, Post);
        Canvas.PopupWindowHost = new Win32PopupHost(() => _hwnd, CanvasScreenOrigin, Post, OnPopupPointer);

        WinUIStartup.ApplyToWindow(window, XamlRoot);
        if (Super.FullscreenHost == null)
            Super.AttachFullscreen(window, DispatcherQueue);
    }

    private void DetachWindow()
    {
        if (_window != null)
        {
            _window.Changed -= OnWindowChanged;
            _window.Destroying -= OnWindowDestroying;
            _window = null;
        }

        if (_activation != null)
        {
            _activation.InputActivationChanged -= OnWindowActivation;
            _activation = null;
        }

        if (_nonClient != null)
        {
            _nonClient.EnteringMoveSize -= OnEnteringMoveSize;
            _nonClient = null;
        }

        if (_uiSettings != null)
        {
            _uiSettings.ColorValuesChanged -= OnSystemColorsChanged;
            _uiSettings = null;
        }

        (Canvas.TooltipHost as IDisposable)?.Dispose();
        Canvas.TooltipHost = null;
        (Canvas.PopupWindowHost as IDisposable)?.Dispose();
        Canvas.PopupWindowHost = null;
    }

    private (double X, double Y) CanvasScreenOrigin()
    {
        if (_root == null || _hwnd == IntPtr.Zero)
            return (0, 0);

        var origin = new NativePoint();
        ClientToScreen(_hwnd, ref origin);
        var local = TransformToVisual(null).TransformPoint(new WinPoint(0, 0));
        return (origin.X + local.X * DpiScale, origin.Y + local.Y * DpiScale);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hwnd, ref NativePoint point);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    // menus and the tooltip close when the window moves, resizes or loses the focus, as desktop menus do
    private void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs e)
    {
        if (e.DidPositionChange || e.DidSizeChange)
            Canvas.OnWindowMoved();
    }

    private void OnEnteringMoveSize(InputNonClientPointerSource sender, EnteringMoveSizeEventArgs e) => Canvas.OnWindowMoved();

    private void OnWindowActivation(InputActivationListener sender, InputActivationListenerActivationChangedEventArgs e)
    {
        if (sender.State == InputActivationState.Deactivated)
            Canvas.OnWindowDeactivated();
        else
            Canvas.OnWindowActivated();
    }

    private void OnWindowDestroying(AppWindow sender, object e)
    {
        if (!IsLoaded || !FollowWindow())
            Dispose();
    }

    // raised on a background thread
    private void OnSystemColorsChanged(Windows.UI.ViewManagement.UISettings sender, object e) => Post(ReadSystemTheme);

    private void ReadSystemTheme()
    {
        if (DrawnView.ReadWindowsSystemTheme() is { } theme)
            Canvas.SetSystemTheme(theme);
    }

    private void OnPopupPointer(PopupPointerKind kind, SKPoint at, float wheel)
    {
        switch (kind)
        {
            case PopupPointerKind.Move:
                Canvas.HandleDesktopPointerMove(at.X, at.Y, _popupPressed, PixelWidth, PixelHeight);
                break;

            case PopupPointerKind.Down:
                _popupPressed = true;
                Canvas.HandleDesktopPointerDown(at.X, at.Y, PixelWidth, PixelHeight);
                break;

            case PopupPointerKind.Up:
                _popupPressed = false;
                Canvas.HandleDesktopPointerUp(at.X, at.Y, PixelWidth, PixelHeight);
                break;

            case PopupPointerKind.Wheel:
                Canvas.HandleDesktopWheel(at.X, at.Y, (int)wheel, PixelWidth, PixelHeight);
                break;
        }
    }

    #endregion

    /// <summary>
    /// Stops rendering and releases the drawn tree. Called when the hosting window closes; call it yourself when
    /// discarding the element earlier (a page that will not come back).
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _running = false;
        Super.RemoveHotReloadListener(this);
        AttachRendering(false);
        Canvas.FrameRequested -= OnCanvasFrameRequested;
        if (_root != null)
            _root.Changed -= OnRootChanged;
        _root = null;
        DetachAccessibility();
        DetachWindow();

        Canvas.DisconnectedHandler();
        Canvas.Dispose();
        Canvas.NativeHost = null;
        _gpuView?.Dispose();
        GC.SuppressFinalize(this);
    }
}

/// <summary>What the shared engine sees of a software canvas: the surface of the paint in progress.</summary>
internal sealed class SoftwareDrawable : ISkiaDrawable
{
    private long _lastFrameNanos;

    public Func<SKSurface, SKRect, bool> OnDraw { get; set; } = static (_, _) => false;

    public SKSurface? Surface { get; set; }

    public bool IsHardwareAccelerated => false;

    public double FPS { get; private set; }

    public bool IsDrawing => Surface != null;

    public bool HasDrawn => _lastFrameNanos > 0;

    public long FrameTime { get; private set; }

    public Guid Uid { get; } = Guid.NewGuid();

    public SKSize CanvasSize { get; set; }

    public bool Update(long nanos = 0) => true; // the element paints on its composition tick

    public void SignalFrame(long nanoseconds)
    {
        if (_lastFrameNanos > 0 && nanoseconds > _lastFrameNanos)
            FPS = FPS * 0.9 + 1_000_000_000.0 / (nanoseconds - _lastFrameNanos) * 0.1;

        _lastFrameNanos = nanoseconds;
        FrameTime = nanoseconds;
    }

    public void Dispose()
    {
    }
}
