using System.Reflection;
using CoreGraphics;
using DrawnUi.Apple;
using DrawnUi.Draw;
using DrawnUi.Views;
using Foundation;
using Hello;
using SkiaSharp;
using UIKit;

namespace HelloIos;

/// <summary>One window whose whole content is a drawn canvas.</summary>
[Register("SceneDelegate")]
public class SceneDelegate : UIResponder, IUIWindowSceneDelegate
{
    /// <summary>The app's window.</summary>
    [Export("window")]
    public UIWindow Window { get; set; }

    /// <summary>Creates the window with the drawn demo in it.</summary>
    [Export("scene:willConnectToSession:options:")]
    public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is not UIWindowScene windowScene)
            return;

        var view = new DrawnUiView(); // first: it initializes DrawnUI
        view.Canvas.BackgroundColor = HelloRoot.Background;

        var shell = HelloRoot.CreateShell();
        HelloHead.Attach(shell);
        var root = HelloRoot.Build(shell, HelloHead.Title,
            () => $"{typeof(DrawnUiView).Assembly.GetName().Name} {VersionOf(typeof(DrawnUiView))} · SkiaSharp {VersionOf(typeof(SKCanvas))}");
        view.Content = root;

        // the menu bar starts under the status bar; the bottom belongs to the pages
        view.SafeAreaChanged += (_, _) =>
            root.Padding = new Thickness(Super.Screen.LeftInset, Super.Screen.TopInset, Super.Screen.RightInset, 0);

        Window = new UIWindow(windowScene)
        {
            BackgroundColor = UIColor.FromRGB(0x21, 0x25, 0x29),
            RootViewController = new CanvasController(view),
        };
        Window.MakeKeyAndVisible();

#if HELLO_MACCATALYST

        windowScene.Title = HelloHead.Title;
        if (windowScene.SizeRestrictions is { } limits)
            limits.MinimumSize = new CGSize(360, 480);
        if (OperatingSystem.IsMacCatalystVersionAtLeast(16))
            windowScene.RequestGeometryUpdate(new UIWindowSceneGeometryPreferencesMac(new CGRect(200, 100, 980, 820)), null);

#endif

        _ = WarmUpAsync(shell);
    }

    // The Images page photo, warmed once the first screen is up; HELLO_NAV=<route> opens that page (dev)
    private static async Task WarmUpAsync(SkiaShell shell)
    {
        await Task.Delay(1000);
        _ = Task.Run(() => SkiaImageManager.Instance.PreloadImages(new List<string> { "images/baboon.jpg" }));
        var route = Environment.GetEnvironmentVariable("HELLO_NAV");
        if (!string.IsNullOrWhiteSpace(route))
            await shell.GoToAsync(route);
    }

    private static string VersionOf(Type type)
    {
        var version = type.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                      ?? type.Assembly.GetName().Version?.ToString() ?? "?";
        var plus = version.IndexOf('+');
        return plus > 0 ? version[..plus] : version;
    }

    private sealed class CanvasController : UIViewController
    {
        public CanvasController(UIView view)
        {
            View = view;
        }

        public override UIStatusBarStyle PreferredStatusBarStyle() => UIStatusBarStyle.LightContent;
    }
}
