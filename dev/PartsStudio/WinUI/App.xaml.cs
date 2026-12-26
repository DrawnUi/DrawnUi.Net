using DrawnUi;
using DrawnUi.WinUI;
using DrawnUi.Draw;
using Microsoft.UI.Xaml;

namespace PartsStudio;

public partial class App : Application
{
    StudioWindow? window;
    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Super.UseDrawnUi().Build();
        window = new StudioWindow();
        window.Activate();
        window.Start(Environment.GetCommandLineArgs().Contains("--check"));
    }
}
