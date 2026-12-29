using Android.Content.PM;
using Android.OS;
using DrawnUi.Droid;

namespace Add3dGallery;

/// <summary>The native Android host of the shared app (src/Shared/Samples/Add3dGallery.Shared): one canvas filling the activity.</summary>
[Android.App.Activity(MainLauncher = true, Exported = true,
    WindowSoftInputMode = Android.Views.SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout
                           | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public class MainActivity : Android.App.Activity
{
    private DrawnUiView _view;

    /// <summary>Mounts the gallery. The string extra "perf" (mobs, scroll, globe...) measures it, results in the log.</summary>
    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        _view = new DrawnUiView(this); // first: it initializes DrawnUI
        _view.Canvas.BackgroundColor = Add3dGallery.Theme.Header;

        var root = new GalleryRoot("Add3D addon to DrawnUI.NET for Android", "src/Android/Samples/Add3dGalleryAndroid");
        _view.Content = root;
        _view.SafeAreaChanged += (_, _) =>
            root.Padding = new Thickness(Super.Screen.LeftInset, Super.Screen.TopInset, Super.Screen.RightInset, Super.Screen.BottomInset);

        SetContentView(_view);

        var perf = Intent?.GetStringExtra("perf");
        if (!string.IsNullOrEmpty(perf))
            PerfProbe.Start(root.Gallery, "perf=" + perf);
    }

    /// <inheritdoc/>
    protected override void OnDestroy()
    {
        base.OnDestroy();
        _view.Dispose();
    }
}
