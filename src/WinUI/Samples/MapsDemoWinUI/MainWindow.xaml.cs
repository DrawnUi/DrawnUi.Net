using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace MapsDemo;

/// <summary>The WinUI 3 host of the shared app (src/Shared/Samples/MapsDemo.Shared): one canvas filling the window.</summary>
public partial class MainWindow : Window
{
    /// <summary>Creates the window and mounts the page.</summary>
    public MainWindow()
    {
        InitializeComponent();

        // 1280 x 860 points
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(1280 * scale), (int)(860 * scale)));
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "icon.ico"));

        Drawn.Canvas.BackgroundColor = Look.Now.Page;
        Drawn.Content = new MapPage("DrawnUiMapsDemo/1.0 (+https://drawnui.net)");
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
