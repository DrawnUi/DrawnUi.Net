using Microsoft.UI.Xaml;

namespace EmptyCode;

/// <summary>
/// Starts DrawnUI, then opens the window.
/// </summary>
public partial class App : Application
{
    private Window _window;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Super.UseDrawnUi()
            .ConfigureFonts(fonts =>
            {
                // Same aliases the DrawnUI Fiddle registers, so exported snippets
                // find the fonts they were written against.
                fonts.AddFont("OpenSans-Regular.ttf", "FontText");
                fonts.AddFont("OpenSans-Semibold.ttf", "FontTextTitle");
            })
            .Build();

        // The keyboard and screen readers reach every button and read every label.
        SkiaButton.DefaultAccessibilityRole = DrawnUi.Models.Aria.RoleButton;
        SkiaLabel.DefaultAccessibilityRole = DrawnUi.Models.Aria.RoleText;

        _window = new MainWindow();
        _window.Activate();
    }
}
