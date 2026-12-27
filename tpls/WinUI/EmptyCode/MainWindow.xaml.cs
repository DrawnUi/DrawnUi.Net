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

        Drawn.Canvas.BackgroundColor = Color.Parse("#0B0E14");
        Drawn.Content = MainPage.CreateContent();

        Closed += (_, _) => Drawn.Dispose();
    }
}
