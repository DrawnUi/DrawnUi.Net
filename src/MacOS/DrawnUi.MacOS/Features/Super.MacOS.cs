using AppKit;
using AppoMobi.Gestures;
using DrawnUi.Wpf;
using Foundation;

namespace DrawnUi.Draw;

public partial class Super
{
    private static bool _macInitialized;
    private static ThermalStateService? _thermalService;

    internal static void InitMacOS()
    {
        if (_macInitialized)
            return;

        _macInitialized = true;
        MainThread.Configure(action => NSRunLoop.Main.BeginInvokeOnMainThread(action), () => NSThread.IsMain);
        Services ??= new AppPackageServices(AppFiles.Directory);
        SetClipboardText = text => MainThread.BeginInvokeOnMainThread(() =>
        {
            NSPasteboard.GeneralPasteboard.ClearContents();
            NSPasteboard.GeneralPasteboard.SetStringForType(text, NSPasteboard.NSPasteboardTypeString);
        });
        Init();
        var screen = NSScreen.MainScreen;
        SetScreen(screen);
        NSNotificationCenter.DefaultCenter.AddObserver(NSApplication.DidBecomeActiveNotification, _ => OnWentForeground());
        NSNotificationCenter.DefaultCenter.AddObserver(NSApplication.DidHideNotification, _ => OnWentBackground());
        _thermalService = new ThermalStateService();
        OnThermalStateChanged(_thermalService.CurrentState);
        _thermalService.StateChanged += OnThermalStateChanged;
        DrawnExtensions.StartupSettings?.Startup?.Invoke(Services);
    }

    internal static void SetScreen(NSScreen? screen)
    {
        if (screen == null)
            return;

        Screen.Density = screen.BackingScaleFactor;
        Screen.WidthDip = screen.Frame.Width;
        Screen.HeightDip = screen.Frame.Height;
        TouchEffect.Density = (float)screen.BackingScaleFactor;
        RefreshRate = screen.MaximumFramesPerSecond;
    }
}
