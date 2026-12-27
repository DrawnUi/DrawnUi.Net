using Android.Runtime;

namespace EmptyCode;

/// <summary>
/// Starts DrawnUI once for the whole app.
/// </summary>
[Android.App.Application(Label = "DrawnApp", Icon = "@mipmap/appicon", Theme = "@style/AppTheme", AllowBackup = true, SupportsRtl = true)]
public class MainApplication : Android.App.Application
{
    public MainApplication(IntPtr handle, JniHandleOwnership ownership) : base(handle, ownership)
    {
    }

    public override void OnCreate()
    {
        base.OnCreate();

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
    }
}
