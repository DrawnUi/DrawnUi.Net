using Android.App;
using Android.Content.PM;

namespace Add3dGallery;

[Activity(Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    // opening the app again returns to its window and page instead of building new ones
    LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Android.OS.Bundle savedInstanceState)
    {
        // a PerfProbe run asked with: adb shell am start -n com.appomobi.add3dgallery/<activity> --es perf globechip
        MainPage.PerfRequest = Intent?.GetStringExtra("perf") ?? MainPage.PerfRequest;
        // measuring switches of the 3D renderer (DRAWNUI_3D_DEBUG), as the desktop heads read them
        if (Intent?.GetStringExtra("debug") is { } debug)
            System.Environment.SetEnvironmentVariable("DRAWNUI_3D_DEBUG", debug);
        base.OnCreate(savedInstanceState);
    }
}
