using Foundation;
using UIKit;

namespace EmptyCode;

/// <summary>
/// Starts DrawnUI; the window is opened by SceneDelegate.
/// </summary>
[Register("AppDelegate")]
public class AppDelegate : UIApplicationDelegate
{
    public override bool FinishedLaunching(UIApplication application, NSDictionary launchOptions)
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

        return true;
    }
}
