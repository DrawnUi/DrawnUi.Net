using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace DrawnUi.WinUI;

/// <summary>
/// Startup settings for the WinUI 3 head, the same <see cref="DrawnUiStartupSettings"/> a MAUI app passes to
/// <c>UseDrawnUi</c>.
/// </summary>
public static class DrawnUiBuilderExtensions
{
    /// <summary>
    /// Applies startup settings. <c>DesktopWindow</c> sizes the window that hosts the first
    /// <see cref="DrawnUiElement"/> (<c>IsFixedSize</c> = no resizing); <c>UseDesktopKeyboard</c> feeds every key
    /// pressed in that window to <see cref="KeyboardManager"/>, whatever has focus; <c>Logger</c> receives
    /// <c>Super.Log</c>; <c>Startup</c> runs once when the first element initializes DrawnUI.
    /// </summary>
    public static DrawnUiBuilder WithSettings(this DrawnUiBuilder builder, DrawnUiStartupSettings settings)
    {
        DrawnExtensions.StartupSettings = settings;
        WinUIStartup.Reset();
        return builder;
    }
}

/// <summary>Applies <see cref="DrawnExtensions.StartupSettings"/> at the moments the WinUI head reaches them.</summary>
internal static class WinUIStartup
{
    private static bool _startupRan;
    private static bool _windowApplied;

    public static void Reset()
    {
        _startupRan = false;
        _windowApplied = false;
    }

    public static void RunStartup()
    {
        if (_startupRan)
            return;

        _startupRan = true;
        DrawnExtensions.StartupSettings?.Startup?.Invoke(Super.Services);
    }

    /// <summary>Window size and window-level keyboard, once, for the window hosting the first element.</summary>
    public static void ApplyToWindow(AppWindow window, XamlRoot root)
    {
        if (_windowApplied)
            return;

        _windowApplied = true;
        var settings = DrawnExtensions.StartupSettings;
        if (settings?.DesktopWindow is { } size)
        {
            var scale = root.RasterizationScale;
            window.Resize(new Windows.Graphics.SizeInt32((int)Math.Round(size.Width * scale), (int)Math.Round(size.Height * scale)));
            if (size.IsFixedSize && window.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsResizable = false;
                presenter.IsMaximizable = false;
            }
        }

        if (settings?.UseDesktopKeyboard == true && root.Content is { } content)
            KeyboardManager.AttachToKeyboard(content);
    }
}
