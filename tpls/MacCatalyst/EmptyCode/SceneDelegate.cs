using CoreGraphics;
using Foundation;
using UIKit;

namespace EmptyCode;

/// <summary>
/// The whole app: one window hosting one drawing surface.
/// </summary>
[Register("SceneDelegate")]
public class SceneDelegate : UIResponder, IUIWindowSceneDelegate
{
    [Export("window")]
    public UIWindow Window { get; set; }

    [Export("scene:willConnectToSession:options:")]
    public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is not UIWindowScene windowScene)
            return;

        var drawn = new DrawnUiView();
        drawn.Canvas.BackgroundColor = Color.Parse("#0B0E14");
        drawn.Content = MainPage.CreateContent();

        Window = new UIWindow(windowScene)
        {
            BackgroundColor = UIColor.FromRGB(0x0B, 0x0E, 0x14),
            RootViewController = new UIViewController
            {
                View = drawn,
            },
        };
        Window.MakeKeyAndVisible();

        windowScene.Title = "DrawnApp";
        if (OperatingSystem.IsMacCatalystVersionAtLeast(16))
            windowScene.RequestGeometryUpdate(new UIWindowSceneGeometryPreferencesMac(new CGRect(200, 100, 480, 800)), null);
    }
}
