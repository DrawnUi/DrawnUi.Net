using System.Globalization;
using DrawnUi.WinUI;
using Microsoft.UI.Xaml;
using Setter = DrawnUi.Draw.Setter;
using Style = DrawnUi.Draw.Style;

namespace Add3dGallery;

/// <summary>Startup: the font aliases the shared pages ask for, keys from the whole window.</summary>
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
        // Prices and numbers read the same on every machine ("$1,190", "0.5").
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        Super.UseDrawnUi()
            .ConfigureFonts(fonts => fonts
                .AddFont("fonts/OpenSans-Regular.ttf", "FontText")
                .AddFont("fonts/OpenSans-Semibold.ttf", "FontTextTitle"))
            // Labels without a FontFamily draw in FontText.
            .ConfigureStyles(styles => styles.AddStyle(new Style
            {
                ApplyToDerivedTypes = true,
                TargetType = typeof(SkiaLabel),
                Setters = { new Setter { Property = SkiaLabel.FontFamilyProperty, Value = "FontText" } },
            }))
            // keys pressed anywhere in the window reach KeyboardManager (the boss fight, the form)
            .WithSettings(new DrawnUiStartupSettings { UseDesktopKeyboard = true })
            .Build();

        _window = new MainWindow();
        _window.Activate();
    }
}
