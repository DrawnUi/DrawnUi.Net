using System.Windows;
using DrawnUi.Draw;
using DrawnUi.Wpf;

namespace DeparturesWpf;

/// <summary>The WPF app: starts DrawnUI, then the resources of the drawn screens, then the window.</summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Super.UseDrawnUi()
            .ConfigureFonts(fonts => fonts
                .AddFont("fonts/OpenSans-Regular.ttf", "FontText")
                .AddFont("fonts/OpenSans-Semibold.ttf", "FontTextTitle"))
            .Build();

        _ = new Departures.App();

        new MainWindow().Show();
    }
}
