using Foundation;
using Microsoft.Extensions.Logging;
using UIKit;

namespace DrawnUi.Draw;

public partial class Super
{
    /// <summary>
    /// Opens <paramref name="link"/> in the browser, or in the app registered for its scheme. An empty link does nothing.
    /// </summary>
    public static void OpenLink(string link)
    {
        if (string.IsNullOrEmpty(link))
            return;

        var url = NSUrl.FromString(link);
        if (url == null)
        {
            Log($"Not a link: {link}", LogLevel.Error);
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
            UIApplication.SharedApplication.OpenUrl(url, new UIApplicationOpenUrlOptions(), null));
    }

    internal static void StartKeyboardTracking() => TrackKeyboard();

    // The hosting DrawnUiView draws every frame itself on its display link, so its Metal view never runs a clock of its own.
    internal static void RegisterMetalView(SKMetalViewRetained view)
    {
        view.Paused = true;
        view.EnableSetNeedsDisplay = false;
    }

    internal static void UnregisterMetalView(SKMetalViewRetained view)
    {
    }
}
