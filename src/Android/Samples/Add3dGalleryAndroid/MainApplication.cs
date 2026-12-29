using System.Globalization;
using Android.Runtime;

namespace Add3dGallery;

/// <summary>Startup: the font aliases the shared pages ask for.</summary>
[Android.App.Application(Label = "DrawnUI 3D", Icon = "@mipmap/appicon", Theme = "@style/GalleryTheme", AllowBackup = true, SupportsRtl = true)]
public class MainApplication : Android.App.Application
{
    public MainApplication(IntPtr handle, JniHandleOwnership ownership) : base(handle, ownership)
    {
    }

    /// <inheritdoc/>
    public override void OnCreate()
    {
        base.OnCreate();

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
    }
}
