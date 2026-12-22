using System.Windows;
using DrawnUi.Draw;

namespace DrawnUi.Wpf;

/// <summary>
/// <see cref="Super.SetFullscreen"/> for the app's first window: borderless over its monitor (no frame, maximized
/// over the taskbar), then back to its own style, size and place. A window restored by the user or the system
/// (Win+Down) leaves fullscreen and is reported.
/// </summary>
internal static class WpfFullscreen
{
    static Window _window;
    static bool _on;
    static bool _applying;
    static WindowStyle _style;
    static ResizeMode _resize;
    static WindowState _state;

    public static void Attach(Window window)
    {
        if (_window != null)
            return;

        _window = window;
        Super.FullscreenHost = on => window.Dispatcher.BeginInvoke(() => Set(on));
        window.StateChanged += (_, _) =>
        {
            if (_on && !_applying && window.WindowState != WindowState.Maximized)
                Set(false);
        };
        window.Closed += (_, _) =>
        {
            if (_window == window)
            {
                _window = null;
                Super.FullscreenHost = null;
            }
        };
    }

    static void Set(bool on)
    {
        var window = _window;
        if (window == null)
            return;

        if (on != _on)
        {
            _on = on;
            _applying = true;
            if (on)
            {
                _style = window.WindowStyle;
                _resize = window.ResizeMode;
                _state = window.WindowState;
                window.WindowStyle = WindowStyle.None;
                window.ResizeMode = ResizeMode.NoResize;
                // maximizing a frameless window covers the taskbar only when it maximizes after losing the frame
                if (window.WindowState == WindowState.Maximized)
                    window.WindowState = WindowState.Normal;
                window.WindowState = WindowState.Maximized;
            }
            else
            {
                window.WindowStyle = _style;
                window.ResizeMode = _resize;
                // a window maximized before keeps its maximized place, now inside the taskbar again
                window.WindowState = WindowState.Normal;
                if (_state == WindowState.Maximized)
                    window.WindowState = WindowState.Maximized;
            }
            _applying = false;
        }

        Super.ReportFullscreen(_on);
    }
}
