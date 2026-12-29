#if ANDROID || IOS || MACCATALYST || MACOS
using DrawnUi.Views;

namespace DrawnUi.Add3d;

/// <summary>
/// What the phone renderers ask the app framework for: the system view a canvas draws into, and the app's cache folder.
/// DRAWNUI_NET is set on the Android, iOS and Mac heads without MAUI.
/// </summary>
static class PlatformCanvas
{
    /// <summary>The Android, UIKit or AppKit view of this canvas; null while it has none.</summary>
    internal static object View(DrawnView canvas) =>
#if DRAWNUI_NET && ANDROID
        (canvas?.CanvasView as DrawnUi.Draw.SkiaViewAccelerated)?.View;
#elif DRAWNUI_NET
        canvas?.CanvasView;
#else
        (canvas?.CanvasView as Microsoft.Maui.Controls.View)?.Handler?.PlatformView;
#endif

#if IOS || MACCATALYST || MACOS

    /// <summary>The Metal device and queue this canvas draws with; false while it has none.</summary>
    internal static bool TryMetal(DrawnView canvas, out Metal.IMTLDevice device, out Metal.IMTLCommandQueue queue)
    {
#if MACOS
        var view = View(canvas) as DrawnUi.Draw.SkiaViewAccelerated;
#else
        var view = View(canvas) as DrawnUi.Views.SKMetalViewRetained;
#endif
        device = view?.Device;
        queue = view?.Queue;
        return device != null && queue != null;
    }

#endif

    /// <summary>The folder the system may empty when it needs room.</summary>
    internal static string CacheFolder =>
#if DRAWNUI_NET && ANDROID
        Android.App.Application.Context.CacheDir!.AbsolutePath;
#elif DRAWNUI_NET
        Foundation.NSSearchPath.GetDirectories(Foundation.NSSearchPathDirectory.CachesDirectory, Foundation.NSSearchPathDomain.User)[0];
#else
        Microsoft.Maui.Storage.FileSystem.Current.CacheDirectory;
#endif
}
#endif
