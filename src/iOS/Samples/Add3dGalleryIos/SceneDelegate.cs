using CoreGraphics;
using DrawnUi.Apple;
using Foundation;
using UIKit;

namespace Add3dGallery;

/// <summary>The iOS and Mac Catalyst host of the shared app (src/Shared/Samples/Add3dGallery.Shared): one canvas filling the window.</summary>
[Register("SceneDelegate")]
public class SceneDelegate : UIResponder, IUIWindowSceneDelegate
{
    /// <summary>The app's window.</summary>
    [Export("window")]
    public UIWindow Window { get; set; }

    /// <summary>Mounts the gallery. ADD3D_PERF=mobs (scroll, globe...) measures it, results in the console.</summary>
    [Export("scene:willConnectToSession:options:")]
    public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is not UIWindowScene windowScene)
            return;

        var view = new DrawnUiView(); // first: it initializes DrawnUI
        view.Canvas.BackgroundColor = Theme.Header;

#if MACCATALYST

        var root = new GalleryRoot("DrawnUI.NET for Mac Catalyst", "src/MacCatalyst/Samples/Add3dGalleryMacCatalyst");

#else

        var root = new GalleryRoot("DrawnUI.NET for iOS", "src/iOS/Samples/Add3dGalleryIos");

#endif

        view.Content = root;
        view.SafeAreaChanged += (_, _) =>
            root.Padding = new Thickness(Super.Screen.LeftInset, Super.Screen.TopInset, Super.Screen.RightInset, Super.Screen.BottomInset);

        Window = new UIWindow(windowScene)
        {
            BackgroundColor = UIColor.FromRGB(0x13, 0x15, 0x20),
            RootViewController = new CanvasController(view),
        };
        Window.MakeKeyAndVisible();

#if MACCATALYST

        windowScene.Title = "DrawnUI 3D Demo (Mac Catalyst)";
        if (windowScene.SizeRestrictions is { } limits)
            limits.MinimumSize = new CGSize(360, 480);
        windowScene.RequestGeometryUpdate(new UIWindowSceneGeometryPreferencesMac(new CGRect(200, 100, 980, 820)), null);

#endif

        var perf = Environment.GetEnvironmentVariable("ADD3D_PERF");
        if (!string.IsNullOrEmpty(perf))
            PerfProbe.Start(root.Gallery, "perf=" + perf);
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
