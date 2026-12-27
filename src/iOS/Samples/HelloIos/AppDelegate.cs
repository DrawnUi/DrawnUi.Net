using System.Globalization;
using DrawnUi.Draw;
using Foundation;
using UIKit;

namespace HelloIos;

/// <summary>Startup, the same shape as on the other DrawnUI heads: Super.UseDrawnUi()...Build(), then the window.</summary>
[Register("AppDelegate")]
public class AppDelegate : UIApplicationDelegate
{
    /// <inheritdoc/>
    public override bool FinishedLaunching(UIApplication application, NSDictionary launchOptions)
    {
        // Numbers in captions read the same on every phone ("0.005", never "0,005").
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        Super.UseDrawnUi()
            .ConfigureFonts(fonts => fonts
                .AddFont("fonts/OpenSans-Regular.ttf", "FontText")
                .AddFont("fonts/OpenSans-Semibold.ttf", "FontText", DrawnUi.Draw.FontWeight.SemiBold)
                .AddFont("fonts/OpenSans-Semibold.ttf", "FontTextBold")
                .AddFont("fonts/Orbitron-Regular.ttf", "FontGame")
                .AddFont("fonts/NotoSansMathSymbols-Subset.ttf", "FontSymbols")
                .AddFont("fonts/NotoSansSymbols2-Subset.ttf", "FontSymbols2"))
            // Without this every control that leaves FontFamily empty draws in Skia's built-in face,
            // on this head as on the others. A SkiaLabel style does not reach button captions,
            // because SkiaButton pushes its own FontFamily onto its label — so style buttons too.
            .ConfigureStyles(styles => styles
                .AddStyle(new Style
                {
                    TargetType = typeof(SkiaLabel),
                    ApplyToDerivedTypes = true,
                    Setters = { new Setter { Property = SkiaLabel.FontFamilyProperty, Value = "FontText" } },
                })
                .AddStyle(new Style
                {
                    TargetType = typeof(SkiaButton),
                    ApplyToDerivedTypes = true,
                    Setters = { new Setter { Property = SkiaButton.FontFamilyProperty, Value = "FontText" } },
                }))
            .Build();

        // Every label is read as text, every button is a button, as in the React demo.
        SkiaLabel.DefaultAccessibilityRole = DrawnUi.Models.Aria.RoleText;
        SkiaButton.DefaultAccessibilityRole = DrawnUi.Models.Aria.RoleButton;
        return true;
    }
}
