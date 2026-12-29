using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace EmptyCode;

/// <summary>
/// The whole app: one window hosting one drawing surface.
/// </summary>
public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "icon.ico"));
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(480 * scale), (int)(800 * scale)));

        Drawn.Canvas.BackgroundColor = Color.Parse("#0B0E14");
        Drawn.Content = MainPage.CreateContent();

        Closed += (_, _) => Drawn.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
