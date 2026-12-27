using Android.Content.PM;
using Android.OS;

namespace EmptyCode;

/// <summary>
/// The whole app: one activity hosting one drawing surface.
/// </summary>
[Android.App.Activity(MainLauncher = true, Exported = true,
    WindowSoftInputMode = Android.Views.SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout
                           | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public class MainActivity : Android.App.Activity
{
    private DrawnUiView _drawn;

    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        _drawn = new DrawnUiView(this)
        {
            Gestures = GesturesMode.Lock,
        };
        _drawn.Canvas.BackgroundColor = Color.Parse("#0B0E14");
        _drawn.Content = MainPage.CreateContent();
        SetContentView(_drawn);
    }

    protected override void OnDestroy()
    {
        base.OnDestroy();
        _drawn.Dispose();
    }
}
