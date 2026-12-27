using DrawnUi.Draw;
using Microsoft.UI.Xaml;
using Setter = DrawnUi.Draw.Setter;
using Style = DrawnUi.Draw.Style;

namespace WinUiTests;

/// <summary>Startup of the WinUI tests.</summary>
public partial class App : Application
{
    private Window _window;

    /// <summary>Loads the WinUI resources.</summary>
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => Tests.Crash(e.Exception);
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

            var window = new MainWindow();
            _window = window;
            window.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-20000, -20000, 900, 700));
            window.AppWindow.IsShownInSwitchers = false;
            window.AppWindow.Show(false); // a test run never takes the focus
            _ = Tests.Run(window.Host);
        }
        catch (Exception e)
        {
            Tests.Crash(e);
        }
    }
}
