using System.Globalization;
using AppKit;
using CoreGraphics;
using DrawnUi.MacOS;
using Foundation;
using ObjCRuntime;

namespace Add3dGallery;

internal static class Program
{
    private static void Main(string[] args)
    {
        NSApplication.Init();
        NSApplication.SharedApplication.ActivationPolicy = NSApplicationActivationPolicy.Regular;
        NSApplication.SharedApplication.Delegate = new AppDelegate();
        NSApplication.Main(args);
    }
}

/// <summary>The native macOS host of the shared app (src/Shared/Samples/Add3dGallery.Shared): one canvas filling the window.</summary>
[Register("AppDelegate")]
public class AppDelegate : NSApplicationDelegate
{
    private NSWindow _window;

    /// <inheritdoc/>
    public override bool ApplicationShouldTerminateAfterLastWindowClosed(NSApplication sender) => true;

    /// <summary>Mounts the gallery. ADD3D_PERF=mobs (scroll, globe...) measures it, results in the console.</summary>
    public override void DidFinishLaunching(NSNotification notification)
    {
        BuildMenu();

        // Prices and numbers read the same on every machine ("$1,190", "0.5").
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        Super.UseDrawnUi()
            .ConfigureFonts(fonts => fonts
                .AddFont("fonts/OpenSans-Regular.ttf", "FontText")
                .AddFont("fonts/OpenSans-Semibold.ttf", "FontTextTitle"))
            // Labels without a FontFamily draw in FontText.
            .ConfigureStyles(styles => styles.AddStyle(new Style
            {
                ApplyToDerivedTypes = true,
                TargetType = typeof(SkiaLabel),
                Setters =
                {
                    new Setter
                    {
                        Property = SkiaLabel.FontFamilyProperty,
                        Value = "FontText",
                    },
                },
            }))
            .Build();

        var view = new DrawnUiView();
        view.Canvas.BackgroundColor = Theme.Page;
        var root = new GalleryRoot("DrawnUI.NET for macOS", "src/MacOS/Samples/Add3dGalleryMacOS");
        view.Content = root;

        _window = new NSWindow(new CGRect(200, 100, 980, 820),
            NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Miniaturizable | NSWindowStyle.Resizable, NSBackingStore.Buffered, false)
        {
            Title = "DrawnUI 3D Demo (macOS)",
            ContentMinSize = new CGSize(360, 480),
            ContentView = view,
        };
        _window.ReleaseWhenClosed(false);
        _window.MakeKeyAndOrderFront(this);
        if (Environment.GetEnvironmentVariable("DRAWNUI_NO_ACTIVATE") != "1")
            NSApplication.SharedApplication.Activate();

        var perf = Environment.GetEnvironmentVariable("ADD3D_PERF");
        if (!string.IsNullOrEmpty(perf))
            PerfProbe.Start(root.Gallery, "perf=" + perf);
    }

    private static void BuildMenu()
    {
        var bar = new NSMenu();

        NSMenu Add(string title)
        {
            var item = new NSMenuItem();
            bar.AddItem(item);
            return item.Submenu = new NSMenu(title);
        }

        var app = Add("DrawnUI 3D");
        app.AddItem(new NSMenuItem("Quit DrawnUI 3D", new Selector("terminate:"), "q"));

        // Cmd+C and the others reach the sign-up form's text fields through this menu
        var edit = Add("Edit");
        edit.AddItem(new NSMenuItem("Cut", new Selector("cut:"), "x"));
        edit.AddItem(new NSMenuItem("Copy", new Selector("copy:"), "c"));
        edit.AddItem(new NSMenuItem("Paste", new Selector("paste:"), "v"));
        edit.AddItem(new NSMenuItem("Select All", new Selector("selectAll:"), "a"));

        NSApplication.SharedApplication.MainMenu = bar;
    }
}
