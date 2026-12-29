using DrawnUi.Draw;
using Microsoft.UI.Xaml;

namespace DeparturesWinUI;

/// <summary>The WinUI app: starts DrawnUI, then the resources of the drawn screens, then the window.</summary>
public partial class App : Application
{
    Window _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => Super.Log(e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Super.UseDrawnUi()
            .ConfigureFonts(fonts => fonts
                .AddFont("fonts/OpenSans-Regular.ttf", "FontText")
                .AddFont("fonts/OpenSans-Semibold.ttf", "FontTextTitle"))
            .Build();

        _ = new Departures.App();

        _window = new MainWindow();
        _window.Activate();
    }
}
