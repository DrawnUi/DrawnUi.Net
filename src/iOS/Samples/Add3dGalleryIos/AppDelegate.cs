using System.Globalization;
using Foundation;
using UIKit;

namespace Add3dGallery;

/// <summary>Startup: the font aliases the shared pages ask for.</summary>
[Register("AppDelegate")]
public class AppDelegate : UIApplicationDelegate
{
    /// <inheritdoc/>
    public override bool FinishedLaunching(UIApplication application, NSDictionary launchOptions)
    {
        // Prices and numbers read the same on every phone ("$1,190", "0.5").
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
                Setters =
                {
                    new Setter
                    {
                        Property = SkiaLabel.FontFamilyProperty,
                        Value = "FontText",
                    },
                },
            }))
            .Build();

        return true;
    }
}
