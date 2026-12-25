using DrawnUi.WinUI;
using Microsoft.UI.Xaml;
using Setter = DrawnUi.Draw.Setter;
using Style = DrawnUi.Draw.Style;

namespace MapsDemo;

/// <summary>Startup: the font aliases the shared page asks for, keys from the whole window.</summary>
public partial class App : Application
{
    private Window _window;

    /// <summary>Loads the WinUI resources.</summary>
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => Super.Log(e.Exception);
    }

    /// <inheritdoc/>
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Super.UseDrawnUi()
            .ConfigureFonts(fonts => fonts
                .AddFont("fonts/OpenSans-Regular.ttf", "FontText")
                .AddFont("fonts/OpenSans-Semibold.ttf", "FontTextTitle")
                .AddFont("fonts/DMSerifDisplay-Regular.ttf", "FontDisplay"))
            // Labels without a FontFamily draw in FontText.
            .ConfigureStyles(styles => styles.AddStyle(new Style
            {
                ApplyToDerivedTypes = true,
                TargetType = typeof(SkiaLabel),
                Setters =
                {
                    new Setter
                    {
                        Property = SkiaLabel.FontFamilyProperty,
                        Value = "FontText",
                    },
                },
            }))
            .WithSettings(new DrawnUiStartupSettings
            {
                UseDesktopKeyboard = true,
            })
            .Build();
        SkiaLabel.DefaultAccessibilityRole = Aria.RoleText;

        _window = new MainWindow();
        _window.Activate();
    }
}
