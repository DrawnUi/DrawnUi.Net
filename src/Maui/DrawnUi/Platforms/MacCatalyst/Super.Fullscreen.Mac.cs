using System.Runtime.InteropServices;
using Foundation;
using ObjCRuntime;

namespace DrawnUi.Draw
{
    public partial class Super
    {
        const string ObjC = "/usr/lib/libobjc.dylib";

        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        static extern IntPtr MsgSendPtr(IntPtr receiver, IntPtr selector);

        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        static extern nuint MsgSendUInt(IntPtr receiver, IntPtr selector);

        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        static extern void MsgSendVoidPtr(IntPtr receiver, IntPtr selector, IntPtr arg);

        // NSWindowStyleMaskFullScreen
        const nuint StyleMaskFullScreen = 1 << 14;

        /// <summary>The app's NSWindow (Mac Catalyst has no public AppKit API for it).</summary>
        static IntPtr MacMainWindow()
        {
            var app = MsgSendPtr(Class.GetHandle("NSApplication"), Selector.GetHandle("sharedApplication"));
            if (app == IntPtr.Zero)
                return IntPtr.Zero;
            var window = MsgSendPtr(app, Selector.GetHandle("mainWindow"));
            return window != IntPtr.Zero ? window : MsgSendPtr(app, Selector.GetHandle("keyWindow"));
        }

        static bool MacIsFullscreen(IntPtr window) =>
            window != IntPtr.Zero && (MsgSendUInt(window, Selector.GetHandle("styleMask")) & StyleMaskFullScreen) != 0;

        /// <summary>
        /// <see cref="SetFullscreen"/> on Mac Catalyst: the window's own full screen (its own Space, as the green
        /// button), and back. The green button, the View menu and Ctrl+Cmd+F are reported too (Esc does not leave a
        /// full-screen Space on macOS).
        /// </summary>
        internal static void AttachFullscreen()
        {
            FullscreenHost = on => MainThread.BeginInvokeOnMainThread(() =>
            {
                var window = MacMainWindow();
                if (window == IntPtr.Zero)
                    return;
                if (MacIsFullscreen(window) != on)
                    MsgSendVoidPtr(window, Selector.GetHandle("toggleFullScreen:"), IntPtr.Zero);
                else
                    ReportFullscreen(on);
            });

            NSNotificationCenter.DefaultCenter.AddObserver(new NSString("NSWindowDidEnterFullScreenNotification"), null, null,
                _ => ReportFullscreen(true));
            NSNotificationCenter.DefaultCenter.AddObserver(new NSString("NSWindowDidExitFullScreenNotification"), null, null,
                _ => ReportFullscreen(false));
        }
    }
}
