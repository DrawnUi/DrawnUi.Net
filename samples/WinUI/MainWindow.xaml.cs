using System.Runtime.InteropServices;
using Departures;
using Microsoft.UI.Xaml;

namespace DeparturesWinUI;

/// <summary>A normal WinUI page: native controls on the left, the drawn screen on the right, one view model for both.</summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // 1000 x 680 points
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(1000 * scale), (int)(680 * scale)));
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "icon.ico"));
        AppWindow.TitleBar.PreferredTheme = Microsoft.UI.Windowing.TitleBarTheme.UseDefaultAppMode;

        Drawn.DataContext = Model;
        Drawn.Content = new BoardScreen();
    }

    public Board Model { get; } = new();

    public Departure Second => Model.Items[1];

    void AddClicked(object sender, RoutedEventArgs e) => Model.AddNext();

    [DllImport("user32.dll")]
    static extern uint GetDpiForWindow(IntPtr hwnd);
}
