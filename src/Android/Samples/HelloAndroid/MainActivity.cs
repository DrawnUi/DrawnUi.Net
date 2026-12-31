using System.Reflection;
using Android.Content.PM;
using Android.OS;
using DrawnUi.Draw;
using DrawnUi.Droid;
using DrawnUi.Views;
using Hello;
using SkiaSharp;

namespace HelloAndroid;

/// <summary>One activity whose whole content is a drawn canvas.</summary>
[Android.App.Activity(MainLauncher = true, Exported = true,
    WindowSoftInputMode = Android.Views.SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout
                           | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public class MainActivity : Android.App.Activity
{
    private DrawnUiView _view;
    private SkiaShell _shell;

    /// <inheritdoc/>
    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        _view = new DrawnUiView(this); // first: it initializes DrawnUI
        _view.Canvas.BackgroundColor = HelloRoot.Background;

        _shell = HelloRoot.CreateShell();
        HelloHead.Attach(_shell);
        var root = HelloRoot.Build(_shell, HelloHead.Title,
            () => $"DrawnUi.Android {VersionOf(typeof(DrawnUiView))} · SkiaSharp {VersionOf(typeof(SKCanvas))}");
        _view.Content = root;

        // the menu bar starts under the status bar; the bottom belongs to the pages
        _view.SafeAreaChanged += (_, _) =>
            root.Padding = new Thickness(Super.Screen.LeftInset, Super.Screen.TopInset, Super.Screen.RightInset, 0);

        SetContentView(_view);

        _ = WarmUpAsync(_shell, Intent?.GetStringExtra("nav"));
    }

    // The Images page photo, warmed once the first screen is up; the string extra "nav" opens that page (dev)
    private static async Task WarmUpAsync(SkiaShell shell, string route)
    {
        await Task.Delay(1000);
        _ = Task.Run(() => SkiaImageManager.Instance.PreloadImages(new List<string> { "images/baboon.jpg" }));
        if (!string.IsNullOrWhiteSpace(route))
            await shell.GoToAsync(route);
    }

    /// <summary>Back closes the shell's popup, dialog or page first, then leaves the app.</summary>
#pragma warning disable CA1422, CS0672, CS0618 // the manifest keeps Back coming here on Android 16 too

    public override void OnBackPressed()
    {
        if (_view.Canvas.HasPopupWindows)
            _view.Canvas.ClosePopupWindows(); // an open menu closes first, the page stays
        else if (_shell.CanGoBack)
            _ = _shell.GoBackAsync();
        else
            base.OnBackPressed();
    }

#pragma warning restore CA1422, CS0672, CS0618

    /// <inheritdoc/>
    protected override void OnDestroy()
    {
        base.OnDestroy();
        _view.Dispose();
    }

    private static string VersionOf(Type type)
    {
        var version = type.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                      ?? type.Assembly.GetName().Version?.ToString() ?? "?";
        var plus = version.IndexOf('+');
        return plus > 0 ? version[..plus] : version;
    }
}
