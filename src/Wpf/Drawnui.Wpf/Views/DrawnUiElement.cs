using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using AppoMobi.Gestures;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DrawnUi.Draw;
using DrawnUi.Views;
using SkiaSharp;
using Canvas = DrawnUi.Views.Canvas;
using WpfDrawingContext = System.Windows.Media.DrawingContext;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;
using WpfSize = System.Windows.Size;
using WpfMouseButton = System.Windows.Input.MouseButton;
using WpfContextMenuEventArgs = System.Windows.Controls.ContextMenuEventArgs;

namespace DrawnUi.Wpf;

/// <summary>
/// Hosts a DrawnUI <see cref="Canvas"/> inside a WPF window. Put it anywhere a
/// <see cref="FrameworkElement"/> goes and set <see cref="Content"/> to the drawn root:
/// <code>
/// &lt;drawn:DrawnUiElement&gt;
///     &lt;draw:SkiaStack&gt; ... &lt;/draw:SkiaStack&gt;
/// &lt;/drawn:DrawnUiElement&gt;
/// </code>
/// <para>
/// <see cref="RenderingMode"/> picks the surface. <c>Default</c> paints into a
/// <see cref="WriteableBitmap"/>; <c>Accelerated</c> paints on the GPU through
/// <see cref="SkiaViewAccelerated"/>, which also gives GPU cache types a real GPU context. Both
/// composite with the rest of the WPF tree like any other visual.
/// </para>
/// </summary>
[System.Windows.Markup.ContentProperty(nameof(Content))]
public class DrawnUiElement : FrameworkElement, IDisposable
{
    private readonly WpfDrawable _drawable = new();
    private WriteableBitmap _bitmap;
    private SKSurface _surface;
    private int _pixelWidth;
    private int _pixelHeight;
    private bool _running;
    private bool _pointerDown;
    private WpfMouseButton _pressedButton;
    private SkiaViewAccelerated _gpuView;
    private Window _window;
    private WpfPoint _lastPointer;
    private bool _disposed;
    private static bool _superInitialized;

    /// <summary>The drawn canvas this element hosts. Configure it before or after adding content.</summary>
    public Canvas Canvas { get; }

    /// <summary>Root of the drawn tree.</summary>
    public static readonly DependencyProperty ContentProperty = DependencyProperty.Register(
        nameof(Content), typeof(object), typeof(DrawnUiElement),
        new FrameworkPropertyMetadata(null, OnContentChanged));

    /// <summary>Root of the drawn tree. Accepts a single control or a collection of controls.</summary>
    public object Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    private static void OnContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var element = (DrawnUiElement)d;
        element.Canvas.Content = e.NewValue;
        element.Canvas.BindingContext = element.DataContext;
    }

    /// <summary>Software or GPU rendering. Read when the element loads; later changes are ignored.</summary>
    public static readonly DependencyProperty RenderingModeProperty = DependencyProperty.Register(
        nameof(RenderingMode), typeof(RenderingModeType), typeof(DrawnUiElement),
        new FrameworkPropertyMetadata(RenderingModeType.Default));

    /// <summary>
    /// Software (<c>Default</c>) or GPU (<c>Accelerated</c>) rendering. Read when the element loads;
    /// later changes are ignored, because GPU cache surfaces already created on one context cannot
    /// be carried over to another surface type.
    /// </summary>
    public RenderingModeType RenderingMode
    {
        get => (RenderingModeType)GetValue(RenderingModeProperty);
        set => SetValue(RenderingModeProperty, value);
    }

    /// <summary>How the canvas shares pointer input with WPF. See <see cref="Gestures"/>.</summary>
    public static readonly DependencyProperty GesturesProperty = DependencyProperty.Register(
        nameof(Gestures), typeof(GesturesMode), typeof(DrawnUiElement),
        new FrameworkPropertyMetadata(GesturesMode.Enabled, (d, e) => ((DrawnUiElement)d).Canvas.Gestures = (GesturesMode)e.NewValue));

    /// <summary>
    /// Same modes as <c>Canvas.Gestures</c> on the other heads, in WPF terms:
    /// <list type="bullet">
    /// <item><c>Disabled</c>: the canvas takes no mouse, touch or wheel input; everything stays with WPF.</item>
    /// <item><c>Enabled</c> (default here, a desktop canvas is interactive): input goes to the drawn tree, and
    /// what no drawn control used is left unhandled so WPF parents still get it. A wheel over drawn content
    /// that does not scroll keeps scrolling a hosting <c>ScrollViewer</c>; an unused click still bubbles.</item>
    /// <item><c>Lock</c>: the canvas keeps every pointer event, used or not. For a canvas inside a
    /// <c>ScrollViewer</c> whose own panning / wheel must never move the page.</item>
    /// </list>
    /// Touch is always kept while enabled: WPF decides between touch and pan at TouchDown, before the
    /// drawn tree can know whether it will use the gesture.
    /// </summary>
    public GesturesMode Gestures
    {
        get => (GesturesMode)GetValue(GesturesProperty);
        set => SetValue(GesturesProperty, value);
    }

    private Func<SkiaControl> _contentBuilder;

    /// <summary>
    /// Builds the drawn root. Set it instead of <see cref="Content"/> for code-behind UI: it is called
    /// once now and again after every C# Hot Reload, so an edited <c>Build()</c> shows up without
    /// restarting. The previous tree is disposed. Hot reload never fires in a published app.
    /// </summary>
    public Func<SkiaControl> ContentBuilder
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

    private void OnHotReload(Type[] types) => Dispatcher.BeginInvoke(Rebuild);

    private bool InputDisabled => Gestures == GesturesMode.Disabled;

    /// <summary>Lock keeps everything; Enabled keeps only what a drawn control used.</summary>
    private bool KeepInput => Gestures == GesturesMode.Lock || Canvas.LastInputUsed;

    /// <summary>Creates the host and its canvas.</summary>
    public DrawnUiElement() : this(static () => new Canvas())
    {
    }

    /// <summary>
    /// Creates the host over a canvas of your own type. The factory runs after DrawnUI is initialized,
    /// so a <c>Canvas</c> subclass (a game's rescaling canvas, one with an overridden draw) is hosted
    /// exactly like the default one; <see cref="Gestures"/> and <see cref="RenderingMode"/> still apply.
    /// </summary>
    public DrawnUiElement(Func<Canvas> createCanvas)
    {
        ArgumentNullException.ThrowIfNull(createCanvas);

        EnsureSuperInitialized();

        // Copy of a selected SkiaLabel text goes to the Windows clipboard, on the UI thread.
        var uiDispatcher = Dispatcher;
        Super.SetClipboardText ??= text => uiDispatcher.Invoke(() => SetClipboardText(text));

        Canvas = createCanvas() ?? throw new InvalidOperationException("The canvas factory returned null");
        Canvas.Gestures = Gestures;
        Canvas.TooltipHost = new WpfTooltipHost(this); // tooltips may go past the window edge

        // The canvas joins the WPF logical tree so DataContext flows into it the ordinary WPF way;
        // DrawnUI then propagates that context down its own tree (SkiaControl.ApplyBindingContext).
        AddLogicalChild(Canvas);

        Focusable = true;
        FocusVisualStyle = null;

        Canvas.AccessibilityManager.Changed += OnAccessibilityChanged;
        Canvas.AccessibilityManager.FocusChanged += OnAccessibilityFocusChanged;
        Canvas.AccessibilityManager.LiveRegionUpdated += OnAccessibilityLiveRegion;
        Canvas.AccessibilityManager.RebuildSkipped += OnAccessibilityRebuildSkipped;
        Canvas.AccessibilityManager.ReaderRefocusRequested += OnAccessibilityReaderRefocus;

        Super.AddHotReloadListener(this, OnHotReload);

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        DataContextChanged += (_, e) => Canvas.BindingContext = e.NewValue;
    }

    private void EnsureSuperInitialized()
    {
        if (_superInitialized)
            return;

        _superInitialized = true;

        var uiDispatcher = Dispatcher;
        MainThread.Configure(
            action => uiDispatcher.BeginInvoke(action),
            () => uiDispatcher.CheckAccess());

        AppPackageServices.EnsureInstalled(); // relative "package" paths resolve to files next to the exe
        Super.Init();
        WpfStartup.RunStartup(); // DrawnUiStartupSettings.Startup, once
    }

    private double DpiScale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_disposed || _running)
            return;

        _running = true;
        AttachWindowMessages(true);

        Super.Screen.Density = (float)DpiScale;

        // WPF has no "destroyed" event; the hosting window closing is the end of this canvas' life.
        // Unloaded is not: it also fires on tab switches and re-parenting, after which we come back.
        if (Window.GetWindow(this) is { } window && window != _window)
        {
            DetachWindow();
            _window = window;
            _window.Closed += OnWindowClosed;
            _window.Deactivated += OnWindowDeactivated;
            _window.Activated += OnWindowActivated;

            // menus and dropdowns in windows of their own, the mouse over them coming back into the canvas
            var popupPressed = false;
            var owner = new WindowInteropHelper(window).Handle;
            Canvas.PopupWindowHost = new Win32PopupHost(
                () => owner,
                () =>
                {
                    var origin = PointToScreen(new WpfPoint(0, 0)); // physical pixels
                    return (origin.X, origin.Y);
                },
                action => Dispatcher.BeginInvoke(action),
                (kind, at, wheel) =>
                {
                    switch (kind)
                    {
                        case PopupPointerKind.Move: Canvas.HandleDesktopPointerMove(at.X, at.Y, popupPressed, ClientPixelWidth, ClientPixelHeight); break;
                        case PopupPointerKind.Down: popupPressed = true; Canvas.HandleDesktopPointerDown(at.X, at.Y, ClientPixelWidth, ClientPixelHeight); break;
                        case PopupPointerKind.Up: popupPressed = false; Canvas.HandleDesktopPointerUp(at.X, at.Y, ClientPixelWidth, ClientPixelHeight); break;
                        case PopupPointerKind.Wheel: Canvas.HandleDesktopWheel(at.X, at.Y, (int)wheel, ClientPixelWidth, ClientPixelHeight); break;
                    }
                });
            WpfStartup.ApplyToWindow(window); // DesktopWindow size + window-level keyboard, first window only
            WpfFullscreen.Attach(window); // Super.SetFullscreen, first window only
        }

        if (_gpuView == null)
        {
            // Before connecting: with a handler present, changing it recreates the canvas view.
            Canvas.RenderingMode = RenderingMode;

            if (Canvas.IsUsingHardwareAcceleration)
            {
                _gpuView = new SkiaViewAccelerated
                {
                    // Input is handled here, on the host, for both modes.
                    IsHitTestVisible = false,
                    OnDraw = DrawGpuFrame,
                };
                AddVisualChild(_gpuView);
                Canvas.ConnectDesktopDrawable(_gpuView);
                InvalidateMeasure();
                InvalidateVisual();
            }
            else
            {
                Canvas.ConnectDesktopDrawable(_drawable);
            }
        }

        Canvas.FrameRequested -= OnCanvasFrameRequested;
        Canvas.FrameRequested += OnCanvasFrameRequested;
        Canvas.Update();
        AttachRendering(true);
    }

    private bool _renderingAttached;
    private int _idleTicks;

    /// <summary>
    /// WPF composes a frame every vsync for as long as a Rendering handler is attached, so the handler is attached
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
    private void OnCanvasFrameRequested(object sender, EventArgs e) => Dispatcher.BeginInvoke(() => AttachRendering(true));

    private bool DrawGpuFrame(SKSurface surface, SKRect rect)
    {
        Canvas.WidthRequest = ActualWidth;
        Canvas.HeightRequest = ActualHeight;
        Canvas.RenderExternalSurface(surface, rect, _gpuView.FrameTime);
        return false;
    }

    /// <inheritdoc/>
    protected override int VisualChildrenCount => _gpuView != null ? 1 : 0;

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index)
    {
        if (_gpuView != null && index == 0)
            return _gpuView;

        throw new ArgumentOutOfRangeException(nameof(index));
    }

    #region Accessibility

    private DrawnUiElementAutomationPeer _peer;

    /// <inheritdoc/>
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        _peer = new DrawnUiElementAutomationPeer(this);

    private DrawnUiElementAutomationPeer EnsurePeer() =>
        _peer ?? System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(this) as DrawnUiElementAutomationPeer;

    private System.Windows.Threading.DispatcherTimer _a11yRefresh;

    /// <summary>
    /// The snapshot went stale inside its rebuild interval: rebuild it once the interval is over, even when no frame
    /// comes (the canvas went idle after a page opened). A one-shot timer and the rebuild itself, never a frame;
    /// rendering runs on this thread, so the rebuild reads the tree safely.
    /// </summary>
    private void OnAccessibilityRebuildSkipped(long remainingMs) => Dispatcher.BeginInvoke(() =>
    {
        if (_a11yRefresh == null)
        {
            _a11yRefresh = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, Dispatcher);
            _a11yRefresh.Tick += (_, _) =>
            {
                _a11yRefresh.Stop();
                Canvas?.AccessibilityManager.RefreshIfStale(Canvas.RenderingScale); // raises Changed when it differs
            };
        }

        _a11yRefresh.Stop();
        _a11yRefresh.Interval = TimeSpan.FromMilliseconds(Math.Max(1, remainingMs) + 16);
        _a11yRefresh.Start();
    });

    private void OnAccessibilityChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (_peer == null)
            return;

        _peer.NotifyStructureChanged();
        InvalidateFocusRing();
    });

    // Narrator follows UI Automation focus: the node in focus is the reader's node; when a rebuild drops it (its page
    // closed), focus moves to the first node that says something instead of staying on an empty spot
    private void OnAccessibilityReaderRefocus(AccessibilityNode next)
    {
        var source = next.Source;
        if (source != null)
            Dispatcher.BeginInvoke(() => Canvas.AccessibilityManager.NotifyFocused(source));
    }

    private void OnAccessibilityFocusChanged(ISkiaAccessibilityNode node) => Dispatcher.BeginInvoke(() =>
    {
        Canvas.AccessibilityManager.NotifyReaderFocused(node);
        // the app may set the focus before any key was pressed: Enter then goes to that control
        var peer = node == null ? _peer : EnsurePeer();
        peer?.NotifyFocusChanged(node);
        InvalidateFocusRing();
    });

    private void OnAccessibilityLiveRegion(ISkiaAccessibilityNode node) => Dispatcher.BeginInvoke(() => _peer?.NotifyLiveRegion(node));

    // the ring shows once the keyboard was used, never at launch or after a click (a tapped button takes focus too)
    private bool _keyboardNavigating;

    /// <summary>
    /// Hands the node in keyboard focus to the canvas (<c>DrawnView.KeyboardFocusNode</c>), which draws the focus ring
    /// where the node is drawn and keeps the scroll bars around it visible, same as MAUI Windows.
    /// </summary>
    internal void InvalidateFocusRing()
    {
        var focused = _peer?.FocusedPeer?.Source;
        Canvas.KeyboardFocusNode = IsKeyboardFocused && _keyboardNavigating ? focused : null;
    }

    /// <inheritdoc/>
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);

        // Tab came in from the native control before or after: the first or the last drawn control. Coming back to the
        // window (no old focus) keeps the control that had the keyboard
        if (ReferenceEquals(e.NewFocus, this) && e.OldFocus != null && !_pointerDown
            && e.KeyboardDevice.IsKeyDown(Key.Tab) && EnsurePeer() is { FocusedPeer: null } peer)
        {
            _keyboardNavigating = true;
            peer.MoveFocus(!e.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Shift));
        }

        InvalidateFocusRing();
    }

    /// <inheritdoc/>
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);

        // another window is in front: WPF gives the keyboard back to this element when its window returns, so the
        // drawn control (a field being typed in) keeps its focus meanwhile
        if (_window is not { IsActive: false })
            _peer?.ClearVirtualFocus();
        InvalidateFocusRing();
    }

    /// <summary>Tab / Shift+Tab walk the interactive nodes, Enter / Space activate, Escape leaves, other keys go to the node (slider arrows).</summary>
    private bool HandleAccessibilityKey(KeyEventArgs e)
    {
        var peer = EnsurePeer();
        if (peer == null)
            return false;

        // a control behind a dialog (tapped before it opened) is no focus: Tab, an arrow or Enter starts in the dialog
        if (Canvas.AccessibilityManager.IsOutsideModal(peer.FocusedPeer?.Source))
            peer.ClearVirtualFocus();

        switch (e.Key)
        {
            case Key.Tab:
                _keyboardNavigating = true;
                var moved = peer.MoveFocus(!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                InvalidateFocusRing();
                return moved; // false past either end: WPF moves focus out of the canvas

            case Key.Enter or Key.Space when peer.FocusedPeer != null:
                peer.ActivateFocused();
                return true;

            case Key.Escape when peer.FocusedPeer != null:
                peer.ClearVirtualFocus();
                InvalidateFocusRing();
                return true;
        }

        // the focused list item was scrolled away: the keys go on from it
        if (peer.FocusedPeer == null && Canvas.AccessibilityManager.MoveFromLostRow(KeyboardManager.MapKey(e.Key)))
        {
            _keyboardNavigating = true;
            return true;
        }

        // nothing in focus yet: an arrow starts keyboard navigation as Tab does, when the app asked for it
        if (peer.FocusedPeer == null && Canvas.ArrowStartsNavigation(KeyboardManager.MapKey(e.Key)) is { } forward)
        {
            _keyboardNavigating = true;
            var started = peer.MoveFocus(forward);
            InvalidateFocusRing();
            return started;
        }

        // arrows / Home / End / PageUp / PageDown go to the node in focus (a slider steps its value), else move focus
        // between the items of the list around it; the keyboard is in use, so the ring shows
        if (!SkiaAccessibilityManager.Key(peer.FocusedPeer?.Source, KeyboardManager.MapKey(e.Key)))
            return false;

        _keyboardNavigating = true;
        InvalidateFocusRing();
        return true;
    }

    #endregion

    /// <inheritdoc/>
    protected override WpfSize MeasureOverride(WpfSize availableSize)
    {
        _gpuView?.Measure(availableSize);
        return base.MeasureOverride(availableSize);
    }

    /// <inheritdoc/>
    protected override WpfSize ArrangeOverride(WpfSize finalSize)
    {
        _gpuView?.Arrange(new WpfRect(finalSize));
        return finalSize;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (!_running)
            return;

        _running = false;
        AttachWindowMessages(false);
        AttachRendering(false);
        Canvas.CloseTooltipOnInput();
        ReleaseSurface();
    }

    private void OnWindowClosed(object sender, EventArgs e)
    {
        // moved to another window meanwhile: it lives on there
        if (Window.GetWindow(this) is { } now && now != _window)
            DetachWindow();
        else
            Dispose();
    }

    private void DetachWindow()
    {
        if (_window == null)
            return;

        Canvas.ClosePopupWindows();
        _window.Closed -= OnWindowClosed;
        _window.Deactivated -= OnWindowDeactivated;
        _window.Activated -= OnWindowActivated;
        _window = null;
    }

    private void OnWindowDeactivated(object sender, EventArgs e) => Canvas.OnWindowDeactivated();

    private void OnWindowActivated(object sender, EventArgs e) => Canvas.OnWindowActivated();

    /// <summary>
    /// Stops rendering and releases the drawn tree, its animators and every GPU object. Called
    /// automatically when the hosting window closes; call it yourself when discarding the element
    /// earlier than that.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _running = false;
        // Dispose may run before Unloaded, which then skips its normal detach.
        AttachWindowMessages(false);
        Super.RemoveHotReloadListener(this);
        AttachRendering(false);
        Canvas.FrameRequested -= OnCanvasFrameRequested;
        _a11yRefresh?.Stop();
        Canvas.AccessibilityManager.RebuildSkipped -= OnAccessibilityRebuildSkipped;
        Canvas.AccessibilityManager.ReaderRefocusRequested -= OnAccessibilityReaderRefocus;

        DetachWindow();

        _gpuView?.MakeCurrentForRelease();
        Canvas.DisconnectedHandler();
        Canvas.Dispose();

        ReleaseSurface();
        _gpuView?.Dispose();
    }

    /// <inheritdoc/>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        // The next frame makes the surface of the new size and draws it in the same tick, so WPF never shows an
        // empty view between them; the last frame stays up until then.
        Canvas.Update();
    }

    /// <inheritdoc/>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Super.Screen.Density = (float)newDpi.DpiScaleX;
        ReleaseSurface();
        Canvas.Update();
    }

    private void ReleaseSurface()
    {
        _surface?.Dispose();
        _surface = null;
        _bitmap = null;
        _pixelWidth = 0;
        _pixelHeight = 0;
    }

    private bool EnsureSurface()
    {
        var scale = DpiScale;
        var width = (int)Math.Ceiling(ActualWidth * scale);
        var height = (int)Math.Ceiling(ActualHeight * scale);

        if (width <= 0 || height <= 0)
            return false;

        if (_surface != null && width == _pixelWidth && height == _pixelHeight)
            return true;

        _surface?.Dispose();

        _pixelWidth = width;
        _pixelHeight = height;
        _bitmap = new WriteableBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null);

        // Pbgra32 is premultiplied BGRA, which is exactly Bgra8888/Premul on the Skia side, so the
        // surface can be created straight over the bitmap's back buffer with no intermediate copy.
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        _surface = SKSurface.Create(info, _bitmap.BackBuffer, _bitmap.BackBufferStride);

        _drawable.Surface = _surface;
        _drawable.CanvasSize = new SKSize(width, height);

        InvalidateVisual();
        return _surface != null;
    }

    /// <summary>
    /// WPF's composition tick is the pacer for both modes, but a frame is only produced when the
    /// canvas asked for one (<c>Update()</c> → <c>IsDirty</c>) — the same gate the Net and OpenTK
    /// heads use. An idle tree costs nothing per tick.
    /// </summary>
    private void OnCompositionRendering(object sender, EventArgs e)
    {
        // minimized: the canvas stays dirty and draws when the window is back
        if (!_running || _window is { WindowState: WindowState.Minimized })
            return;

        if (!Canvas.CheckCanDraw() || !Canvas.CanDraw)
        {
            // nothing to draw for a while: stop the per-vsync composition until the canvas asks for a frame again
            if (!Canvas.IsDirty && ++_idleTicks > 30)
                AttachRendering(false);
            return;
        }

        _idleTicks = 0;

        // WPF can raise Rendering more than once for the same frame; only the first one is drawn.
        if (e is RenderingEventArgs args)
        {
            if (args.RenderingTime == _lastRenderingTime)
                return;
            _lastRenderingTime = args.RenderingTime;
        }

        var frameTime = FrameClock(e);

        if (_gpuView != null)
        {
            // CPU pre-rendering, as on the Android and Apple retained views: ANGLE start-up plus the
            // first GPU frame block this thread for a few hundred ms, so one software frame is shown
            // first (OnRender paints it under the still empty GL child) and the GPU starts on the
            // next tick. Costs one software raster at start-up, nothing per frame afterwards.
            if (!_gpuView.HasDrawn && !_prerenderAttempted && Super.IsPrerenderingEnabled)
            {
                _prerenderAttempted = true;
                if (DrawSoftwareFrame())
                {
                    InvalidateVisual();
                    Canvas.Update(); // the canvas is clean after that frame: ask for the GPU one
                    return;
                }
            }

            if (_gpuView.Update(frameTime) && _bitmap != null)
            {
                ReleaseSurface(); // the pre-rendered frame did its job
                InvalidateVisual();
            }
            else if (_gpuView.HasFailed)
            {
                DrawSoftwareFrame(frameTime);
            }

            return;
        }

        DrawSoftwareFrame(frameTime);
    }

    private bool _prerenderAttempted;
    private TimeSpan _lastRenderingTime = TimeSpan.MinValue;
    private long _clockFrameNanos;
    private long _clockWallNanos;
    private TimeSpan _clockRenderingTime;

    /// <summary>
    /// The frame timestamp animations advance by. WPF's composition tick lands a couple of ms early or
    /// late around the vsync while the frame is shown at the vsync itself, so sampling the wall clock at
    /// the tick puts that jitter into every animated position. The clock advances by the tick's
    /// <c>RenderingTime</c> step (the presentation time, one vsync per frame), bounded to the wall-clock
    /// step: WPF's estimate sometimes leaps a whole extra frame while the ticks keep their cadence, and
    /// an animation must not move two frames in one displayed frame. Real stalls are still followed
    /// because the wall clock moved too. Values stay comparable with <see cref="Super.GetCurrentTimeNanos"/>.
    /// </summary>
    private long FrameClock(EventArgs e)
    {
        var now = Super.GetCurrentTimeNanos();
        if (e is not RenderingEventArgs args || _clockFrameNanos == 0)
        {
            _clockFrameNanos = now;
            _clockWallNanos = now;
            if (e is RenderingEventArgs first)
                _clockRenderingTime = first.RenderingTime;
            return now;
        }

        const long slack = 4_000_000; // 4 ms either side of the wall-clock step
        var wallStep = now - _clockWallNanos;
        var renderStep = (args.RenderingTime - _clockRenderingTime).Ticks * 100;
        var step = Math.Clamp(renderStep, Math.Max(1, wallStep - slack), wallStep + slack);

        _clockWallNanos = now;
        _clockRenderingTime = args.RenderingTime;
        _clockFrameNanos += step;
        return _clockFrameNanos;
    }

    /// <summary>Paints one frame into the WriteableBitmap surface. False when there is no surface.</summary>
    private bool DrawSoftwareFrame(long frameTime = 0)
    {
        if (!EnsureSurface())
            return false;

        if (frameTime <= 0)
            frameTime = Super.GetCurrentTimeNanos();
        _drawable.SignalFrame(frameTime);

        // Points, not pixels: DrawnView derives RenderingScale from PhisicalWidth / WidthRequest,
        // so the DPI scale falls out of the difference between these two on its own.
        Canvas.WidthRequest = ActualWidth;
        Canvas.HeightRequest = ActualHeight;

        _bitmap.Lock();
        try
        {
            Canvas.RenderExternalSurface(_surface, new SKRect(0, 0, _pixelWidth, _pixelHeight), frameTime);
            _surface.Canvas.Flush();
            _bitmap.AddDirtyRect(new Int32Rect(0, 0, _pixelWidth, _pixelHeight));
        }
        finally
        {
            _bitmap.Unlock();
        }

        return true;
    }

    /// <inheritdoc/>
    protected override void OnRender(WpfDrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        if (_gpuView != null)
        {
            // The GL child is not hit-testable, so the host paints an invisible hit area of its own.
            drawingContext.DrawRectangle(Brushes.Transparent, null, new WpfRect(0, 0, ActualWidth, ActualHeight));

            // the pre-rendered software frame, until the first GPU frame covers it
            if (_bitmap != null)
                drawingContext.DrawImage(_bitmap, new WpfRect(0, 0, ActualWidth, ActualHeight));
        }
        else if (_bitmap != null)
            drawingContext.DrawImage(_bitmap, new WpfRect(0, 0, ActualWidth, ActualHeight));
    }

    #region Input

    private float ClientPixelWidth => (float)Math.Ceiling(ActualWidth * DpiScale);

    private float ClientPixelHeight => (float)Math.Ceiling(ActualHeight * DpiScale);

    private SKPoint ToCanvasPixels(WpfPoint position)
    {
        var scale = DpiScale;
        return new SKPoint((float)(position.X * scale), (float)(position.Y * scale));
    }

    /// <summary>
    /// Every mouse button presses, drags and taps — a control that only wants the primary button
    /// filters on <c>args.Event.Pointer.Button</c>. One button owns the pointer at a time: a second
    /// button pressed while the first is held is ignored until the first is released.
    /// </summary>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);

        if (_pointerDown || InputDisabled)
            return;

        _peer?.ClearVirtualFocus(); // the pointer takes over from keyboard navigation
        _keyboardNavigating = false;
        InvalidateFocusRing();
        Focus();
        CaptureMouse();
        _pointerDown = true;
        _pressedButton = e.ChangedButton;

        var point = ToCanvasPixels(e.GetPosition(this));
        Canvas.HandleDesktopPointerDown(point.X, point.Y, ClientPixelWidth, ClientPixelHeight,
            DescribePointer(e.ChangedButton, AppoMobi.Gestures.MouseButtonState.Pressed, e));
        e.Handled = KeepInput; // Enabled: a press no drawn control used still bubbles to WPF
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (InputDisabled)
            return;


        _lastPointer = e.GetPosition(this);
        var point = ToCanvasPixels(_lastPointer);
        var pointer = _pointerDown ? DescribePointer(_pressedButton, AppoMobi.Gestures.MouseButtonState.Pressed, e) : null;
        Canvas.HandleDesktopPointerMove(point.X, point.Y, _pointerDown, ClientPixelWidth, ClientPixelHeight, pointer);
    }

    /// <inheritdoc/>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Canvas.HandleDesktopPointerLeave(); // hover and pointer-over end when the mouse leaves the element
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);

        if (!_pointerDown || e.ChangedButton != _pressedButton)
            return;

        _pointerDown = false;
        ReleaseMouseCapture();

        var point = ToCanvasPixels(e.GetPosition(this));
        Canvas.HandleDesktopPointerUp(point.X, point.Y, ClientPixelWidth, ClientPixelHeight,
            DescribePointer(e.ChangedButton, AppoMobi.Gestures.MouseButtonState.Released, e));

        // A handled right-button release never becomes ContextMenuOpening; leave that one to WPF so
        // the right click still reaches SkiaControl.ContextMenu (see OnContextMenuOpening).
        e.Handled = KeepInput && e.ChangedButton != WpfMouseButton.Right;
    }

    /// <summary>The mouse was taken away while pressed (a message box, a window switch, a parent): the press ends, without a tap.</summary>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);

        if (!_pointerDown)
            return;

        _pointerDown = false;
        var point = ToCanvasPixels(e.GetPosition(this));
        Canvas.HandleDesktopPointerUp(point.X, point.Y, ClientPixelWidth, ClientPixelHeight,
            DescribePointer(_pressedButton, AppoMobi.Gestures.MouseButtonState.Released, e), true);
    }

    /// <summary>
    /// WPF button → gesture pointer. Button numbers follow the DOM convention the browser heads use
    /// (0 left, 1 middle, 2 right, 3/4 the side buttons), so app code filters the same way everywhere.
    /// </summary>
    private static PointerData DescribePointer(WpfMouseButton button, AppoMobi.Gestures.MouseButtonState state, MouseEventArgs e)
    {
        var (mapped, number) = button switch
        {
            WpfMouseButton.Left => (AppoMobi.Gestures.MouseButton.Left, 0),
            WpfMouseButton.Middle => (AppoMobi.Gestures.MouseButton.Middle, 1),
            WpfMouseButton.Right => (AppoMobi.Gestures.MouseButton.Right, 2),
            WpfMouseButton.XButton1 => (AppoMobi.Gestures.MouseButton.XButton1, 3),
            _ => (AppoMobi.Gestures.MouseButton.XButton2, 4),
        };

        var pressed = MouseButtons.None;
        if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed) pressed |= MouseButtons.Left;
        if (e.RightButton == System.Windows.Input.MouseButtonState.Pressed) pressed |= MouseButtons.Right;
        if (e.MiddleButton == System.Windows.Input.MouseButtonState.Pressed) pressed |= MouseButtons.Middle;
        if (e.XButton1 == System.Windows.Input.MouseButtonState.Pressed) pressed |= MouseButtons.XButton1;
        if (e.XButton2 == System.Windows.Input.MouseButtonState.Pressed) pressed |= MouseButtons.XButton2;

        return new PointerData
        {
            Button = mapped,
            ButtonNumber = number,
            State = state,
            PressedButtons = pressed,
            DeviceType = e.StylusDevice == null ? PointerDeviceType.Mouse
                : e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch ? PointerDeviceType.Touch
                : PointerDeviceType.Pen,
        };
    }

    #region Touch

    private static readonly PointerData TouchPointer = new() { DeviceType = PointerDeviceType.Touch, Button = AppoMobi.Gestures.MouseButton.Left };

    /// <summary>
    /// Touch is handled natively, one pointer per finger, so pinch and rotate reach the drawn tree.
    /// Handling TouchDown also stops WPF promoting the primary finger to mouse events.
    /// </summary>
    protected override void OnTouchDown(TouchEventArgs e)
    {
        base.OnTouchDown(e);
        if (InputDisabled)
            return;

        _peer?.ClearVirtualFocus();
        _keyboardNavigating = false;
        InvalidateFocusRing();
        Focus();
        CaptureTouch(e.TouchDevice);
        var point = ToCanvasPixels(e.GetTouchPoint(this).Position);
        Canvas.HandleTouchDown(e.TouchDevice.Id, point.X, point.Y, ClientPixelWidth, ClientPixelHeight, TouchPointer);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnTouchMove(TouchEventArgs e)
    {
        base.OnTouchMove(e);
        if (e.TouchDevice.Captured != this)
            return; // not taken at touch down: the parent's

        var point = ToCanvasPixels(e.GetTouchPoint(this).Position);
        Canvas.HandleTouchMove(e.TouchDevice.Id, point.X, point.Y, ClientPixelWidth, ClientPixelHeight, TouchPointer);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnTouchUp(TouchEventArgs e)
    {
        base.OnTouchUp(e);
        if (e.TouchDevice.Captured != this)
            return;

        var point = ToCanvasPixels(e.GetTouchPoint(this).Position);
        Canvas.HandleTouchUp(e.TouchDevice.Id, point.X, point.Y, ClientPixelWidth, ClientPixelHeight, false, TouchPointer);
        ReleaseTouchCapture(e.TouchDevice);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnLostTouchCapture(TouchEventArgs e)
    {
        base.OnLostTouchCapture(e);
        var point = ToCanvasPixels(e.GetTouchPoint(this).Position);
        Canvas.HandleTouchUp(e.TouchDevice.Id, point.X, point.Y, ClientPixelWidth, ClientPixelHeight, true, TouchPointer);
    }

    #endregion

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);

        if (InputDisabled)
            return;

        var point = ToCanvasPixels(e.GetPosition(this));
        Canvas.HandleDesktopWheel(point.X, point.Y, e.Delta, ClientPixelWidth, ClientPixelHeight);
        e.Handled = KeepInput; // an unused wheel goes on to a hosting ScrollViewer unless locked
    }

    private const int WM_MOUSEHWHEEL = 0x020E;
    private const int WM_MOVE = 0x0003, WM_SIZE = 0x0005, WM_NCLBUTTONDOWN = 0x00A1, WM_NCRBUTTONDOWN = 0x00A4, WM_ENTERSIZEMOVE = 0x0231;
    private HwndSource _hwndSource;

    /// <summary>
    /// WPF raises no event for the horizontal wheel (a tilting wheel, the sideways part of a two-finger touchpad
    /// swipe): it is read from the window's messages and passed on as a horizontal wheel event.
    /// </summary>
    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (DrawnView.IsWindowsThemeMessage(msg, lParam) && DrawnView.ReadWindowsSystemTheme() is { } theme)
            Canvas.SetSystemTheme(theme);

        // a press on the title bar or the frame, a move or a resize: menus and the tooltip close, as desktop menus do
        if (msg is WM_NCLBUTTONDOWN or WM_NCRBUTTONDOWN or WM_ENTERSIZEMOVE or WM_MOVE or WM_SIZE)
            Canvas.OnWindowMoved();

        if (msg != WM_MOUSEHWHEEL || InputDisabled || !IsVisible)
            return IntPtr.Zero;

        var screen = new WpfPoint((short)(lParam.ToInt64() & 0xFFFF), (short)((lParam.ToInt64() >> 16) & 0xFFFF));
        var local = PointFromScreen(screen);
        if (local.X < 0 || local.Y < 0 || local.X > ActualWidth || local.Y > ActualHeight)
            return IntPtr.Zero;

        // Windows reports it positive to the right; the wheel delta is positive toward the start (left)
        var delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
        var point = ToCanvasPixels(local);
        Canvas.HandleDesktopWheel(point.X, point.Y, -delta, ClientPixelWidth, ClientPixelHeight, true);
        handled = KeepInput;
        return IntPtr.Zero;
    }

    private void AttachWindowMessages(bool attach)
    {
        _hwndSource?.RemoveHook(OnWindowMessage);
        _hwndSource = attach ? PresentationSource.FromVisual(this) as HwndSource : null;
        _hwndSource?.AddHook(OnWindowMessage);
        if (attach && DrawnView.ReadWindowsSystemTheme() is { } theme)
            Canvas.SetSystemTheme(theme);
    }

    /// <summary>
    /// Right click, Shift+F10 and the Menu key all arrive here. The request is routed to
    /// <c>SkiaControl.ContextMenu</c> like a tap; when a control takes it the event is marked handled
    /// so no WPF ContextMenu set on this element (or an ancestor) opens on top of it.
    /// </summary>
    protected override void OnContextMenuOpening(WpfContextMenuEventArgs e)
    {
        base.OnContextMenuOpening(e);

        if (e.Handled)
            return;

        // Keyboard-triggered requests carry no position (-1): use where the pointer last was.
        var fromKeyboard = e.CursorLeft < 0 || e.CursorTop < 0;
        var position = fromKeyboard ? _lastPointer : Mouse.GetPosition(this);
        var point = ToCanvasPixels(position);
        PointerDeviceType? device = fromKeyboard
            ? null
            : Stylus.CurrentStylusDevice?.TabletDevice?.Type == TabletDeviceType.Touch ? PointerDeviceType.Touch
            : Stylus.CurrentStylusDevice != null ? PointerDeviceType.Pen
            : PointerDeviceType.Mouse;

        if (Canvas.HandleDesktopContextMenu(point.X, point.Y, ClientPixelWidth, ClientPixelHeight, device))
            e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        base.OnTextInput(e);

        var text = e.Text;
        if (string.IsNullOrEmpty(text) || text == "\r" || text == "\n" || text == "\t")
            return;

        // Ctrl+letter arrives as a control character: not a printable KeyChar, not editor text.
        if (text.Length == 1 && char.IsControl(text[0]))
            return;

        KeyboardManager.KeyboardChar(text);

        if (Canvas.FocusedChild is not SkiaEditor)
            return;

        Canvas.HandleDesktopTextInput(text);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        KeyboardManager.KeyboardReleased(KeyboardManager.MapKey(e.Key == Key.System ? e.SystemKey : e.Key));

        // Alt pressed and let go alone: Windows would enter the window's Alt menu mode and take the next arrows, Enter
        // and Escape for a native menu. The canvas keeps its keys, as on MAUI Windows (Alt alone is the app's, e.g. a
        // drawn menu bar); Alt+Space still opens the window's system menu.
        if (_altAlone && e.Key == Key.System && e.SystemKey is Key.LeftAlt or Key.RightAlt)
            e.Handled = true;
        _altAlone = false;
    }

    private bool _altAlone;

    /// <inheritdoc/>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

        _altAlone = e.Key == Key.System && e.SystemKey is Key.LeftAlt or Key.RightAlt;
        var mapped = KeyboardManager.MapKey(e.Key == Key.System ? e.SystemKey : e.Key);

        // Editing keys belong to a focused drawn editor only. Without one they stay with WPF, so
        // Tab keeps cycling focus through the window and arrows keep scrolling a host ScrollViewer.
        // The canvas navigation sees the key first, then KeyboardManager raises KeyDown, telling the app
        // whether navigation used it (IsKeyHandled), as on the other heads.
        if (Canvas.FocusedChild is not SkiaEditor editor)
        {
            if (HandleAccessibilityKey(e))
            {
                e.Handled = true;
                KeyboardManager.MarkKeyHandled(mapped);
            }
            if (!e.IsRepeat)
                KeyboardManager.KeyboardPressed(mapped);
            return;
        }

        if (!e.IsRepeat)
            KeyboardManager.KeyboardPressed(mapped);

        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        var ctrl = !alt && Keyboard.Modifiers.HasFlag(ModifierKeys.Control); // AltGr comes as Ctrl + Alt and types letters

        switch (e.Key)
        {
            case Key.Back: Canvas.DesktopEditorBackspace(); break;
            case Key.Delete: Canvas.DesktopEditorDelete(); break;
            case Key.Enter: Canvas.DesktopEditorEnter(alt, shift); break;
            case Key.Left: Canvas.DesktopEditorMoveCursor(-1, shift); break;
            case Key.Right: Canvas.DesktopEditorMoveCursor(1, shift); break;
            case Key.Up: if (!editor.StubMoveLine(-1, shift)) return; Canvas.Update(); break;
            case Key.Down: if (!editor.StubMoveLine(1, shift)) return; Canvas.Update(); break;
            case Key.Home: Canvas.DesktopEditorMoveToStart(shift); break;
            case Key.End: Canvas.DesktopEditorMoveToEnd(shift); break;
            case Key.A when ctrl: Canvas.DesktopEditorSelectAll(); break;
            case Key.C when ctrl: CopySelection(editor); break;
            case Key.X when ctrl: if (CopySelection(editor)) Canvas.DesktopEditorBackspace(); break;
            case Key.V when ctrl:
                if (GetClipboardText() is { Length: > 0, } pasted)
                    Canvas.HandleDesktopTextInput(pasted.Replace("\r\n", "\n"));
                break;
            case Key.Tab:
                // Tab leaves the field and moves on, Shift+Tab goes back, like a native text box: continue from
                // the field even when a click focused it; past either end WPF moves focus out of the element
                EnsurePeer()?.NotifyFocusChanged(editor);
                editor.OnAccessibilityFocused(false);
                if (!HandleAccessibilityKey(e))
                    return;
                break;
            default: return;
        }

        e.Handled = true;
    }

    private static bool CopySelection(SkiaEditor editor)
    {
        var selected = editor.GetSelectedText();
        if (string.IsNullOrEmpty(selected))
            return false;

        return SetClipboardText(selected);
    }

    // another program may hold the clipboard: WPF throws then
    private static bool SetClipboardText(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (System.Runtime.InteropServices.ExternalException e)
        {
            Super.Log(e);
            return false;
        }
    }

    private static string GetClipboardText()
    {
        try
        {
            return Clipboard.ContainsText() ? Clipboard.GetText() : null;
        }
        catch (System.Runtime.InteropServices.ExternalException e)
        {
            Super.Log(e);
            return null;
        }
    }

    #endregion
}
