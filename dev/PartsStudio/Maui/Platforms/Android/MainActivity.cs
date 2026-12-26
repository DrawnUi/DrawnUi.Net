using Android.App;
using Android.Content.PM;

namespace PartsStudio;

[Activity(Theme = "@style/Maui.SplashTheme",
    Name = "org.drawnui.partscheck.MainActivity", MainLauncher = true,
    // opening the app again returns to its window and page instead of building new ones
    LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
}
