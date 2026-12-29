using System.Runtime.InteropServices;
using Foundation;
using ObjCRuntime;

namespace DrawnUi.Views;

/// <summary>
/// Tells a canvas on Mac Catalyst whether its window is in front: UIKit does not say it, so AppKit's own notifications are read.
/// </summary>
internal sealed class MacWindowFocus : IDisposable
{
    private readonly NSObject _active;
    private readonly NSObject _inactive;

    /// <summary>Watches until disposed; holds the canvas weakly.</summary>
    public MacWindowFocus(DrawnView canvas)
    {
        var weak = new WeakReference<DrawnView>(canvas);
        _active = NSNotificationCenter.DefaultCenter.AddObserver(new NSString("NSWindowDidBecomeKeyNotification"), _ => Tell(weak, true));
        _inactive = NSNotificationCenter.DefaultCenter.AddObserver(new NSString("NSWindowDidResignKeyNotification"), _ => Tell(weak, false));

        // a window opened behind another app is told neither
        var app = Send(Class.GetHandle("NSApplication"), Selector.GetHandle("sharedApplication"));
        if (app != IntPtr.Zero)
            canvas.SetWindowActive(Send(app, Selector.GetHandle("keyWindow")) != IntPtr.Zero);
    }

    /// <summary>Stops watching.</summary>
    public void Dispose()
    {
        NSNotificationCenter.DefaultCenter.RemoveObserver(_active);
        NSNotificationCenter.DefaultCenter.RemoveObserver(_inactive);
    }

    private static void Tell(WeakReference<DrawnView> weak, bool active)
    {
        if (!weak.TryGetTarget(out var canvas) || canvas.IsDisposed)
            return;

        if (active)
            canvas.OnWindowActivated();
        else
            canvas.OnWindowDeactivated(); // open menus close
    }

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
}
