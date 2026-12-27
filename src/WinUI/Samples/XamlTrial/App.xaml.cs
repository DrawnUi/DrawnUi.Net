using DrawnUi.Draw;
using Microsoft.UI.Xaml;
using Setter = DrawnUi.Draw.Setter;
using Style = DrawnUi.Draw.Style;

namespace XamlTrial;

/// <summary>Startup of the WinUI XAML trial.</summary>
public partial class App : Application
{
    private Window _window;

    /// <summary>Loads the WinUI resources.</summary>
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => TrialPage.Say("UNHANDLED " + e.Exception);
    }

    /// <inheritdoc/>
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            Super.UseDrawnUi()
                .ConfigureFonts(fonts => fonts.AddFont("fonts/OpenSans-Regular.ttf", "FontText"))
                .ConfigureStyles(styles => styles.AddStyle(new Style
                {
                    TargetType = typeof(SkiaLabel),
                    ApplyToDerivedTypes = true,
                    Setters = { new Setter { Property = SkiaLabel.FontFamilyProperty, Value = "FontText" } }
                }))
                .Build();

            _window = new MainWindow();
            _window.AppWindow.Show(false); // a trial run never takes the focus
        }
        catch (Exception e)
        {
            TrialPage.Say("STARTUP " + e);
            throw;
        }
    }
}
