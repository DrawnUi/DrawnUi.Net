using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Activity;

namespace HelloMaui;

[Activity(Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Android 16 no longer calls OnBackPressed: Back arrives at the dispatcher, on older versions too.
        // Added after base.OnCreate, so it runs before the callback MAUI adds there.
        OnBackPressedDispatcher.AddCallback(this, new ShellBack(this));
    }

    /// <summary>Hardware / gesture back goes through the drawn shell first, then to MAUI and the system.</summary>
    private sealed class ShellBack : OnBackPressedCallback
    {
        private readonly MainActivity _activity;

        public ShellBack(MainActivity activity) : base(true)
        {
            _activity = activity;
        }

        public override void HandleOnBackPressed()
        {
            if (HelloShell.Instance?.Canvas is { HasPopupWindows: true } canvas)
            {
                canvas.ClosePopupWindows(); // an open menu closes first, the page stays
                return;
            }

            if (HelloShell.Instance?.GoBack(true) == true)
                return;

            Enabled = false; // the shell has nothing to go back from: pass the press on
            _activity.OnBackPressedDispatcher.OnBackPressed();
            Enabled = true;
        }
    }
}
