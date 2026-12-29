using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.Versioning;
using DrawnUi.Draw;
using DrawnUi.Views;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using SkiaSharp;
using OpenTkMouseButton = OpenTK.Windowing.GraphicsLibraryFramework.MouseButton;

namespace DrawnUi.OpenTk;

public class DrawnUiWindow : GameWindow
{
    private int _windowThreadId;
    private readonly ConcurrentQueue<Action> _mainThreadActions = new();
    private readonly Canvas _canvas;
    private GRContext? _grContext;
    private GRBackendRenderTarget? _renderTarget;
    private SKSurface? _surface;
    private GpuDrawable? _drawable;
    private FramePacing? _pacing;

    private bool _firstFrameDone;

    // WndProc subclass hook — kept alive to prevent GC collection
    private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wParam, nint lParam);
    private WndProcDelegate? _wndProcDelegate;
    private nint _oldWndProc;
    private nint _hwnd;
    private WindowsUiaProvider? _uiaProvider;
    private LinuxAtSpiProvider? _atSpiProvider;

    // Constant: render every VSync frame (games).
    // Dynamic:  render only when dirty, sleep via GLFW between frames (apps).
    private UpdateModeType UpdateMode => _canvas.UpdateMode;

    /// <summary>
    /// The DrawnUiWindow that is open, the last one loaded: development tools such as the DrawnUI Designer agent find
    /// the app's canvas through it. Null before the window loaded and after it closed.
    /// </summary>
    public static DrawnUiWindow? Current { get; private set; }

    // A field so that a test never touches the real clipboard.
    private static Action<DrawnUiWindow, string> _writeClipboard = static (window, text) => window.ClipboardString = text;

    /// <summary>
    /// The canvas this window draws.
    /// </summary>
    public Canvas Canvas => _canvas;

    public DrawnUiWindow(GameWindowSettings gameSettings, NativeWindowSettings nativeSettings, Canvas canvas)
        : base(gameSettings, HideUntilCentered(nativeSettings))
    {
        // GLFW keeps this hint for the whole process: windows the app opens itself get their usual context
        if (IsAngle)
            GLFW.WindowHint(WindowHintContextApi.ContextCreationApi, ContextApi.NativeContextApi);

        _canvas = canvas;
        _gestures = new DesktopGestureHandler(canvas);
    }

    /// <summary>
    /// The GPU backend the window asks for, read when the first window is made. <see cref="GpuBackend.Auto"/>: ANGLE
    /// (OpenGL ES 3 on Direct3D 11) on Windows when it works there, otherwise the desktop OpenGL driver; desktop OpenGL
    /// on other systems. A request that cannot be met falls back to desktop OpenGL. Overridden by the environment
    /// variable DRAWNUI_GL=angle|opengl. The backend in use is <see cref="ActualBackend"/>.
    /// </summary>
    public static GpuBackend Backend { get; set; } = GpuBackend.Auto;

    /// <summary>The backend this process draws with, set when the first window is made.</summary>
    public static GpuBackend ActualBackend { get; private set; } = GpuBackend.OpenGL;

    private static bool IsAngle => ActualBackend == GpuBackend.Angle;

    private static NativeWindowSettings HideUntilCentered(NativeWindowSettings s)
    {
        s.StartVisible = false;

        var requested = Environment.GetEnvironmentVariable("DRAWNUI_GL")?.ToLowerInvariant() switch
        {
            "angle" => GpuBackend.Angle,
            "opengl" or "native" => GpuBackend.OpenGL,
            _ => Backend,
        };

        if (requested != GpuBackend.OpenGL && OperatingSystem.IsWindows() && AngleWorks())
        {
            // GLFW makes the context through EGL; ANGLE draws it with Direct3D 11
            GLFW.InitHint(InitHintANGLEPlatformType.ANGLEPlatformType, ANGLEPlatformType.D3D11);
            GLFW.WindowHint(WindowHintContextApi.ContextCreationApi, ContextApi.EglContextApi);
            s.API = ContextAPI.OpenGLES;
            s.APIVersion = new Version(3, 0);
            s.Profile = ContextProfile.Any;
            s.Flags &= ~ContextFlags.ForwardCompatible;
            ActualBackend = GpuBackend.Angle;
        }
        else
        {
            if (requested == GpuBackend.Angle)
                Super.Log("[OpenTK] ANGLE not available, desktop OpenGL instead");
            ActualBackend = GpuBackend.OpenGL;
        }
        return s;
    }

    /// <summary>libEGL / libGLESv2 next to the app load and their EGL display initializes (Direct3D 11 is there).</summary>
    private static unsafe bool AngleWorks()
    {
        var dir = AppContext.BaseDirectory;
        if (!File.Exists(Path.Combine(dir, "libGLESv2.dll"))
            || !System.Runtime.InteropServices.NativeLibrary.TryLoad(Path.Combine(dir, "libEGL.dll"), out var egl))
            return false;
        try
        {
            var getDisplay = (delegate* unmanaged<nint, nint>)System.Runtime.InteropServices.NativeLibrary.GetExport(egl, "eglGetDisplay");
            var initialize = (delegate* unmanaged<nint, int*, int*, uint>)System.Runtime.InteropServices.NativeLibrary.GetExport(egl, "eglInitialize");
            var terminate = (delegate* unmanaged<nint, uint>)System.Runtime.InteropServices.NativeLibrary.GetExport(egl, "eglTerminate");
            var display = getDisplay(0);
            int major, minor;
            if (display == 0 || initialize(display, &major, &minor) == 0)
                return false;
            terminate(display);
            return true;
        }
        catch (Exception e)
        {
            Super.Log($"[OpenTK] ANGLE: {e.Message}");
            return false;
        }
    }

    protected override void OnLoad()
    {
        base.OnLoad();

        Super.Init();

        // Copy of a selected SkiaLabel text goes to the system clipboard (GLFW, window thread).
        // The callback outlives this window: it writes through the open one and holds none.
        Super.SetClipboardText ??= static text => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (Current is { } window)
                _writeClipboard(window, text);
        });
        // Super.SetFullscreen: the window over its monitor and back (F11 / Escape do the same)
        Super.FullscreenHost = on => MainThread.BeginInvokeOnMainThread(() =>
        {
            WindowState = on ? WindowState.Fullscreen : WindowState.Normal;
            Super.ReportFullscreen(WindowState == WindowState.Fullscreen);
        });

        _windowThreadId = Environment.CurrentManagedThreadId;
        Current = this;
        MainThread.Configure(
            action => _mainThreadActions.Enqueue(action),
            () => Environment.CurrentManagedThreadId == _windowThreadId);

        GL.ClearColor(0.07f, 0.08f, 0.11f, 1f);

        var glInterface = IsAngle
            ? GRGlInterface.CreateGles(name => GLFW.GetProcAddress(name))
            : GRGlInterface.Create();
        _grContext = GRContext.CreateGl(glInterface);
        Super.Log($"[OpenTK] {GL.GetString(StringName.Version)}");

        _drawable = new GpuDrawable { GRContext = _grContext };
        _canvas.ConnectDesktopDrawable(_drawable);

        // GLFW gives whole hertz, 59 for a 59.95 Hz panel: frames paced 16.95 ms apart would fall behind the display,
        // so on Windows the compositor's exact rate is used
        double refreshRate = GetPrimaryMonitorRefreshRate();
        if (OperatingSystem.IsWindows() && WindowChrome.TryGetRefreshRate(out var exact))
            refreshRate = exact;
        Super.MaxFps = (int)Math.Round(refreshRate);

        if (UpdateMode == UpdateModeType.Constant)
        {
            // VSync paces the frames; where the driver ignores it (WSLg's software GL) the window paces them itself.
            VSync = VSyncMode.On;
            _pacing = new FramePacing(refreshRate, alwaysOn: false);
            Super.EnsureFrameLoopStarted(); // Super.OnFrame ticks every frame, as on every head
        }
        else
        {
            // Event-driven: wake the GLFW loop from the DrawnUI software timer, frames one refresh apart.
            VSync = VSyncMode.Off;
            _pacing = new FramePacing(refreshRate, alwaysOn: true);
            Super.EnsureFrameLoopStarted();
            Super.OnFrame += OnSuperFrame;
        }

        // The window's size is in points: on a scaled display (125 %) it gets the monitor's scale, and the canvas draws at
        // that scale (the window is still hidden, so it never shows at the unscaled size).
        ApplyContentScale(ReadContentScale());
        unsafe
        {
            _contentScaleCallback = OnContentScaleChanged;
            GLFW.SetWindowContentScaleCallback(WindowPtr, _contentScaleCallback);
        }

        RecreateSurface(FramebufferSize.X, FramebufferSize.Y);
        PositionWindow();

        if (OperatingSystem.IsWindows())
        {
            unsafe
            {
                _hwnd = GLFW.GetWin32Window(WindowPtr);
                if (_hwnd != IntPtr.Zero)
                {
                    WindowChrome.AddFullscreenMenuItem(_hwnd);
                    _wndProcDelegate = WndProcHook;
                    _oldWndProc = WindowChrome.SetWindowLongPtr(_hwnd, -4,
                        Marshal.GetFunctionPointerForDelegate(_wndProcDelegate));
                    ConfigureWindowChrome(_hwnd);
                    if (DrawnView.ReadWindowsSystemTheme() is { } theme)
                        _canvas.SetSystemTheme(theme);
                    _uiaProvider = new WindowsUiaProvider(
                        _hwnd, _canvas.AccessibilityManager, () => (float)_canvas.RenderingScale);
                    _canvas.AccessibilityManager.FocusChanged += node => _uiaProvider.NotifyFocusChanged(node);

                    // tooltips open in a layered popup window, so they can go past the window edge
                    var hwnd = _hwnd;
                    _canvas.TooltipHost = new Win32TooltipHost(() => hwnd, () => WindowRootProvider.GetClientScreenOrigin(hwnd),
                        MainThread.BeginInvokeOnMainThread);

                    // menus and dropdowns too, the mouse over them coming back into the canvas
                    var popupPressed = false;
                    _canvas.PopupWindowHost = new Win32PopupHost(() => hwnd, () => WindowRootProvider.GetClientScreenOrigin(hwnd),
                        MainThread.BeginInvokeOnMainThread,
                        (kind, at, wheel) =>
                        {
                            float w = ClientSize.X, h = ClientSize.Y;
                            switch (kind)
                            {
                                case PopupPointerKind.Move: _canvas.HandleDesktopPointerMove(at.X, at.Y, popupPressed, w, h); break;
                                case PopupPointerKind.Down: popupPressed = true; _canvas.HandleDesktopPointerDown(at.X, at.Y, w, h); break;
                                case PopupPointerKind.Up: popupPressed = false; _canvas.HandleDesktopPointerUp(at.X, at.Y, w, h); break;
                                case PopupPointerKind.Wheel: _canvas.HandleDesktopWheel(at.X, at.Y, (int)wheel, w, h); break;
                            }
                        });
                }
            }
        }

        if (OperatingSystem.IsLinux())
        {
            // Orca: the snapshot on the AT-SPI bus, once assistive technology turns it on
            _atSpiProvider = new LinuxAtSpiProvider(_canvas.AccessibilityManager, () => (float)_canvas.RenderingScale, () => Title);
            UpdateAtSpiWindow();
            _atSpiProvider.SetActive(IsFocused);
            _atSpiProvider.Start();
        }
    }

    /// <summary>
    /// The display scale the window draws at: points to pixels, 1.25 on a 125 % Windows display. The window's size is
    /// set in points and follows this scale, also when the window moves to a monitor with another scale.
    /// </summary>
    public float ContentScale { get; private set; } = 1f;

    // kept alive while the window lives: GLFW holds only the function pointer
    private GLFWCallbacks.WindowContentScaleCallback? _contentScaleCallback;

    private unsafe float ReadContentScale()
    {
        // macOS: the window is sized in points and its framebuffer in pixels, their ratio is the scale it draws at
        if (OperatingSystem.IsMacOS() && ClientSize.X > 0 && FramebufferSize.X > 0)
            return FramebufferSize.X / (float)ClientSize.X;
        GLFW.GetWindowContentScale(WindowPtr, out var x, out var y);
        return x > 0 && float.IsFinite(x) ? x : 1f;
    }

    // Window coordinates (points on macOS) to framebuffer pixels, the canvas's units; the same on Windows and Linux.
    private OpenTK.Mathematics.Vector2 ToPixels(OpenTK.Mathematics.Vector2 position) =>
        ClientSize.X > 0 && ClientSize.Y > 0
            ? new OpenTK.Mathematics.Vector2(position.X * FramebufferSize.X / ClientSize.X, position.Y * FramebufferSize.Y / ClientSize.Y)
            : position;

    private unsafe void OnContentScaleChanged(Window* window, float x, float y)
    {
        if (x > 0 && float.IsFinite(x))
            ApplyContentScale(ReadContentScale());
    }

    // the window keeps its size in points: its pixels change by the ratio of the scales
    private void ApplyContentScale(float scale)
    {
        if (Math.Abs(scale - ContentScale) < 0.001f)
            return;
        var ratio = scale / ContentScale;
        ContentScale = scale;
        Super.Screen.Density = scale;
        // ponytail: min / max window sizes stay in pixels; scale them here if an app sets them
        // macOS sizes the window in points already: only its framebuffer follows the scale
        if (WindowState == WindowState.Normal && !OperatingSystem.IsMacOS())
            ClientSize = new Vector2i((int)Math.Round(ClientSize.X * ratio), (int)Math.Round(ClientSize.Y * ratio));
        _canvas.Repaint();
    }

    // the client area on screen, for the extents a screen reader asks for
    private void UpdateAtSpiWindow()
    {
        if (OperatingSystem.IsLinux())
            _atSpiProvider?.UpdateWindow(ClientLocation.X, ClientLocation.Y, ClientSize.X, ClientSize.Y);
    }

    protected override void OnMove(WindowPositionEventArgs e)
    {
        base.OnMove(e);
        UpdateAtSpiWindow();
        _canvas?.OnWindowMoved(); // menus and the tooltip in windows of their own close, as desktop menus do
    }

    protected override void OnFocusedChanged(FocusedChangedEventArgs e)
    {
        base.OnFocusedChanged(e);
        // OpenTK's own constructor reports the focus already, before ours has set the canvas
        if (_canvas == null)
            return;
        if (!e.IsFocused)
            _canvas.OnWindowDeactivated(); // popups and tooltips close with the window's focus
        else
            _canvas.OnWindowActivated(); // a focused editor shows its caret again
        if (OperatingSystem.IsLinux())
            _atSpiProvider?.SetActive(e.IsFocused);
    }

    /// <summary>
    /// Called at startup, by default will call CenterOnScreen()
    /// </summary>
    public virtual void PositionWindow()
    {
        CenterOnScreen();
    }

    /// <summary>
    /// Override to apply custom DWM title bar / border colors on Windows.
    /// Use <see cref="WindowChrome"/> helpers. Never called on non-Windows platforms.
    /// </summary>
    [SupportedOSPlatform("windows")]
    protected virtual void ConfigureWindowChrome(IntPtr hwnd) { }

    [SupportedOSPlatform("windows")]
    private nint WndProcHook(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == WindowChrome.WM_SYSCOMMAND && wParam == WindowChrome.ID_TOGGLE_FULLSCREEN)
        {
            ToggleFullscreen();
            return 0;
        }

        if (DrawnView.IsWindowsThemeMessage((int)msg, lParam) && DrawnView.ReadWindowsSystemTheme() is { } theme)
            _canvas.SetSystemTheme(theme);

        // a press on the title bar or the frame: menus and the tooltip close, as desktop menus do (a move closes them in OnMove)
        if (msg is 0x00A1 /* WM_NCLBUTTONDOWN */ or 0x00A4 /* WM_NCRBUTTONDOWN */)
            _canvas?.OnWindowMoved();

        if (_uiaProvider != null)
        {
            var uiaResult = _uiaProvider.HandleMessage(msg, wParam, lParam);
            if (uiaResult != 0) return uiaResult;
        }

        return WindowChrome.CallWindowProc(_oldWndProc, hwnd, msg, wParam, lParam);
    }

    // Called from DrawnUI background timer thread — wake the GLFW event loop.
    private void OnSuperFrame(object? sender, EventArgs e) => GLFW.PostEmptyEvent();

    protected override void OnResize(ResizeEventArgs e)
    {
        base.OnResize(e);
        Super.ReportFullscreen(WindowState == WindowState.Fullscreen); // F11, Escape, the system
        GL.Viewport(0, 0, FramebufferSize.X, FramebufferSize.Y);
        RecreateSurface(FramebufferSize.X, FramebufferSize.Y);
        UpdateAtSpiWindow();
        _canvas?.OnWindowMoved();

        // Linux (X11/Wayland) has no modal size loop: the render loop keeps running during a resize
        // and picks up the Repaint from RecreateSurface, so an extra (vsync-blocking) frame here would only add lag.
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            RenderDuringModalLoop();
    }

    // macOS: the framebuffer changes alone when the window moves between a Retina and a normal display
    protected override void OnFramebufferResize(FramebufferResizeEventArgs e)
    {
        base.OnFramebufferResize(e);
        if (_renderTarget != null && (_renderTarget.Width != e.Width || _renderTarget.Height != e.Height))
        {
            if (OperatingSystem.IsMacOS())
                ApplyContentScale(ReadContentScale());
            RecreateSurface(e.Width, e.Height);
        }
    }

    protected override void OnRefresh()
    {
        base.OnRefresh();
        RenderDuringModalLoop();
    }

    /// <summary>
    /// Refresh = the OS asks for the window content (expose, uncover, restore). In <see cref="UpdateModeType.Dynamic"/>
    /// a clean canvas would not redraw on its own, and an X11 window without a compositor would stay damaged.
    /// While the user drags a window edge (Windows, macOS) the OS runs its own modal loop and
    /// <see cref="OnRenderFrame"/> does not run until the mouse is released; GLFW still delivers
    /// resize and refresh callbacks from inside that loop, so draw the frame right there.
    /// </summary>
    private void RenderDuringModalLoop()
    {
        if (!_firstFrameDone || _grContext == null || _surface == null || _drawable == null || ClientSize.X <= 0 || ClientSize.Y <= 0)
            return;

        RenderDrawnUi();
    }

    protected override void OnRenderFrame(FrameEventArgs args)
    {
        base.OnRenderFrame(args);

        DrainMainThreadActions();

        if (_grContext == null || _surface == null || _drawable == null || ClientSize.X <= 0 || ClientSize.Y <= 0)
        {
            // nothing can be drawn (minimized: the client area is 0 x 0): sleep until an event or the DrawnUI timer
            // wakes the loop, as for a clean canvas, instead of returning straight into the next pass
            GLFW.WaitEventsTimeout(1.0 / Super.MaxFps);
            return;
        }

        if (UpdateMode != UpdateModeType.Constant && _canvas.WasRendered && !_canvas.IsDirty)
        {
            // nothing to draw: sleep until an event or the DrawnUI timer wakes the loop
            GLFW.WaitEventsTimeout(1.0 / Super.MaxFps);
            return;
        }

        // Constant: every frame, VSync keeps the pace unless the driver ignores it. Dynamic: frames one refresh
        // apart. Either way a paced frame waits for its slot on the refresh grid.
        if (_pacing?.Hold(Stopwatch.GetTimestamp()) is { } due)
        {
            GLFW.WaitEventsTimeout(Math.Max(0, due - Stopwatch.GetTimestamp()) / (double)Stopwatch.Frequency);
            return;
        }

        RenderDrawnUi();
    }

    protected virtual void RenderDrawnUi()
    {
        // a paced frame: animations step with its slot on the refresh grid, not with the moment the wake-up came
        var slot = _pacing?.Frame(Stopwatch.GetTimestamp());
        var frameTime = slot is { } ticks ? (long)(1_000_000_000.0 * ticks / Stopwatch.Frequency) : GetFrameTimestampNanos();
        var pixels = FramebufferSize;
        _drawable!.CanvasSize = new SKSize(pixels.X, pixels.Y);
        _drawable.SignalFrame(frameTime);

        // Restore GL state Skia left dirty from the previous frame's overlay rendering.
        GL.Viewport(0, 0, pixels.X, pixels.Y);
        GL.Disable(EnableCap.StencilTest);
        GL.DepthMask(true);
        GL.ColorMask(true, true, true, true);

        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit | ClearBufferMask.StencilBufferBit);

        RenderScene();
        _grContext?.ResetContext();

        // the canvas in points: its rendering scale is the display's
        _canvas.WidthRequest = pixels.X / ContentScale;
        _canvas.HeightRequest = pixels.Y / ContentScale;
        _canvas.RenderExternalSurface(_surface!, new SKRect(0, 0, pixels.X, pixels.Y), frameTime);

        _surface!.Canvas.Flush();
        _grContext!.Flush();

        SwapBuffers();

        if (!_firstFrameDone)
        {
            _firstFrameDone = true;
            IsVisible = true;
        }
    }

    /// <summary>
    /// Override to render a 3D/GL scene before the DrawnUI overlay.
    /// Called after GL.Clear and before DrawnUI renders. GRContext is reset automatically after this returns.
    /// Call GL.Finish() at the end of your implementation.
    /// </summary>
    protected virtual void RenderScene() { }

    // Every mouse button reaches the canvas with its PointerData; see DesktopGestureHandler.
    private readonly DesktopGestureHandler _gestures;

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (_surface == null) return;
        _gestures.OnMouseDown(e, ToPixels(MousePosition), FramebufferSize, MouseState);
    }

    protected override void OnMouseMove(MouseMoveEventArgs e)
    {
        base.OnMouseMove(e);
        if (_surface == null) return;
        _gestures.OnMouseMove(e, ToPixels(MousePosition), MouseState.IsAnyButtonDown, FramebufferSize, MouseState);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_surface == null) return;
        _gestures.OnMouseUp(e, ToPixels(MousePosition), FramebufferSize, MouseState);
    }

    protected override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_surface == null) return;
        _gestures.OnMouseLeave();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_surface == null) return;
        _gestures.OnMouseWheel(e, ToPixels(MousePosition), FramebufferSize);
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        var value = e.AsString;
        if (string.IsNullOrEmpty(value) || value == "\r" || value == "\n" || value == "\t") return;
        _canvas.HandleDesktopTextInput(value);
    }

    protected override void OnKeyDown(KeyboardKeyEventArgs e)
    {
        base.OnKeyDown(e);
        var shift = KeyboardState.IsKeyDown(Keys.LeftShift) || KeyboardState.IsKeyDown(Keys.RightShift);
        var alt = KeyboardState.IsKeyDown(Keys.LeftAlt) || KeyboardState.IsKeyDown(Keys.RightAlt);
        // AltGr comes as Ctrl + Alt and types letters
        var ctrl = !alt && (KeyboardState.IsKeyDown(Keys.LeftControl) || KeyboardState.IsKeyDown(Keys.RightControl));
        switch (e.Key)
        {
            case Keys.F11: ToggleFullscreen(); return;
            case Keys.Escape when WindowState == WindowState.Fullscreen:
                ToggleFullscreen(); return;
            case Keys.Menu:
            case Keys.F10 when shift:
                _gestures.OnContextMenuKey(FramebufferSize); return;
        }

        // Keyboard navigation, the rules of the other desktop heads (DrawnView.HandleKeyboardNavigation): Tab / Shift+Tab
        // walk the Tab stops, also out of a drawn editor (no tab characters). Enter / Space / Escape / arrows / Home / End /
        // PageUp / PageDown go to the node in keyboard focus while the keyboard is in use, so a game's keys stay its own.
        if (e.Key == Keys.Tab)
        {
            if (_canvas.FocusedChild is SkiaEditor editor)
                _canvas.AccessibilityManager.NotifyFocused(editor); // continue from the field, also when a click focused it
            _canvas.HandleKeyboardNavigation(InputKey.Tab, shift);
            return;
        }

        // with nothing in keyboard focus only the arrows can start navigation (when the app asked for it, or from a list
        // item that was scrolled away)
        if (_canvas.FocusedChild is not SkiaEditor && OpenTkKeyMapper.Map(e.Key) is { } key
            && (_canvas.HasNoKeyboardFocus || _canvas.KeyboardFocusNode != null)
            && _canvas.HandleKeyboardNavigation(key, shift))
            return;

        switch (e.Key)
        {
            case Keys.Backspace: _canvas.DesktopEditorBackspace(); break;
            case Keys.Delete: _canvas.DesktopEditorDelete(); break;
            case Keys.Enter: _canvas.DesktopEditorEnter(alt, shift); break;
            case Keys.Left: _canvas.DesktopEditorMoveCursor(-1, shift); break;
            case Keys.Right: _canvas.DesktopEditorMoveCursor(1, shift); break;
            case Keys.Home: _canvas.DesktopEditorMoveToStart(shift); break;
            case Keys.End: _canvas.DesktopEditorMoveToEnd(shift); break;
            // this window feeds no KeyboardManager, so a selectable label gets its copy keys here
            case Keys.A when ctrl && _canvas.FocusedChild is SkiaLabel { AccessibilityTextSelectable: true } label:
                label.SelectAll(); break;
            case Keys.C when ctrl && _canvas.FocusedChild is SkiaLabel { AccessibilityTextSelectable: true } label:
                label.CopySelection(); break;
            case Keys.A when ctrl: _canvas.DesktopEditorSelectAll(); break;
        }
    }

    public void ToggleFullscreen()
    {
        WindowState = WindowState == WindowState.Fullscreen
            ? WindowState.Normal
            : WindowState.Fullscreen;
        Super.ReportFullscreen(WindowState == WindowState.Fullscreen);
    }

    protected override void OnUnload()
    {
        if (UpdateMode != UpdateModeType.Constant)
            Super.OnFrame -= OnSuperFrame;
        Super.FullscreenHost = null;

        if (OperatingSystem.IsWindows() && _oldWndProc != 0)
        {
            WindowChrome.SetWindowLongPtr(_hwnd, -4, _oldWndProc);
            _uiaProvider?.Dispose();
            _uiaProvider = null;
        }

        if (OperatingSystem.IsLinux())
        {
            _atSpiProvider?.Dispose();
            _atSpiProvider = null;
        }

        // Children release GPU resources synchronously on this window's GL thread.
        if (!Context.IsCurrent)
            MakeCurrent();
        try
        {
            _canvas.Dispose();
        }
        finally
        {
            MainThread.Reset();
            if (Current == this)
                Current = null;
            _surface?.Dispose();
            _renderTarget?.Dispose();
            _grContext?.Dispose();
        }
        base.OnUnload();
    }

    private void RecreateSurface(int width, int height)
    {
        if (_grContext == null || _drawable == null || width <= 0 || height <= 0)
            return;

        _surface?.Dispose();
        _surface = null;
        _renderTarget?.Dispose();
        _renderTarget = null;

        // the window's own framebuffer: Skia leaves the last offscreen target it drew (a GPU cache) bound, and a
        // surface made on that one draws every later frame off screen while the window keeps the old picture
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        _grContext.ResetContext();
        GL.GetInteger(GetPName.FramebufferBinding, out var framebuffer);
        GL.GetInteger(GetPName.Samples, out var samples);

        var maxSamples = _grContext.GetMaxSurfaceSampleCount(SKColorType.Rgba8888);
        if (samples > maxSamples) samples = maxSamples;

        var framebufferInfo = new GRGlFramebufferInfo((uint)framebuffer, SKColorType.Rgba8888.ToGlSizedFormat());
        _renderTarget = new GRBackendRenderTarget(width, height, samples, 8, framebufferInfo);
        _surface = SKSurface.Create(_grContext, _renderTarget, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888);

        _drawable.Surface = _surface;
        _drawable.CanvasSize = new SKSize(width, height);
        _canvas.Repaint();
    }

    private void DrainMainThreadActions()
    {
        while (_mainThreadActions.TryDequeue(out var action))
            action();
    }

    private static long GetFrameTimestampNanos() => Super.GetCurrentTimeNanos();

    private unsafe void CenterOnScreen()
    {
        try
        {
            var monitor = GLFW.GetPrimaryMonitor();
            if (monitor == null) return;
            var mode = GLFW.GetVideoMode(monitor);
            if (mode == null) return;
            Location = new Vector2i(
                (mode->Width  - ClientSize.X) / 2,
                (mode->Height - ClientSize.Y) / 2);
        }
        catch { }
    }

    private static unsafe int GetPrimaryMonitorRefreshRate()
    {
        try
        {
            var monitor = GLFW.GetPrimaryMonitor();
            if (monitor != null)
            {
                var mode = GLFW.GetVideoMode(monitor);
                if (mode != null && mode->RefreshRate > 0)
                    return mode->RefreshRate;
            }
        }
        catch { }
        return 60;
    }
}
