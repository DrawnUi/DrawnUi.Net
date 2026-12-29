using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace Add3dGallery;

/// <summary>The WinUI 3 host of the shared app (src/Shared/Samples/Add3dGallery.Shared): one canvas filling the window.</summary>
public partial class MainWindow : Window
{
    /// <summary>Creates the window and mounts the gallery. ADD3D_PERF=mobs (scroll, globe...) measures it, results in the console.</summary>
    public MainWindow()
    {
        InitializeComponent();

        // 980 x 820 points
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(980 * scale), (int)(820 * scale)));
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "icon.ico"));
        DarkTitleBar();

        var root = new GalleryRoot("Add3D addon to DrawnUI.NET for WinUI 3", "src/WinUI/Samples/Add3dGalleryWinUI");
        Drawn.Canvas.BackgroundColor = Theme.Page;
        Drawn.Canvas.Content = root;

        var perf = Environment.GetEnvironmentVariable("ADD3D_PERF");
        if (!string.IsNullOrEmpty(perf))
            PerfProbe.Start(root.Gallery, "perf=" + perf);
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    /// <summary>A dark title bar in the header's color (Windows 11; Windows 10 gets the dark mode only).</summary>
    private void DarkTitleBar()
    {
        var bar = AppWindow.TitleBar;
        bar.PreferredTheme = Microsoft.UI.Windowing.TitleBarTheme.Dark;
        if (!Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported())
            return;

        var c = Theme.Header;
        var color = Windows.UI.Color.FromArgb(255, (byte)(c.Red * 255), (byte)(c.Green * 255), (byte)(c.Blue * 255));
        bar.BackgroundColor = color;
        bar.InactiveBackgroundColor = color;
        bar.ButtonBackgroundColor = color;
        bar.ButtonInactiveBackgroundColor = color;
    }
}
