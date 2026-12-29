using System.Globalization;
using AppKit;
using CoreGraphics;
using DrawnUi.Draw;
using DrawnUi.MacOS;
using DrawnUi.Views;
using Foundation;
using Hello;
using ObjCRuntime;
using SkiaSharp;

namespace HelloMacOS;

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

[Register("AppDelegate")]
public class AppDelegate : NSApplicationDelegate
{
    private NSWindow _window;

    public override bool ApplicationShouldTerminateAfterLastWindowClosed(NSApplication sender) => true;

    public override void DidFinishLaunching(NSNotification notification)
    {
        BuildMenu();

        // Numbers in captions read the same on every machine ("0.005", never "0,005").
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        Super.UseDrawnUi().ConfigureFonts(fonts => fonts
            .AddFont("fonts/OpenSans-Regular.ttf", "FontText")
            .AddFont("fonts/OpenSans-Semibold.ttf", "FontText", FontWeight.SemiBold)
            .AddFont("fonts/OpenSans-Semibold.ttf", "FontTextBold")
            .AddFont("fonts/Orbitron-Regular.ttf", "FontGame")
            .AddFont("fonts/NotoSansMathSymbols-Subset.ttf", "FontSymbols")
            .AddFont("fonts/NotoSansSymbols2-Subset.ttf", "FontSymbols2"))
            .ConfigureStyles(styles => styles
                .AddStyle(new Style
                {
                    TargetType = typeof(SkiaLabel),
                    ApplyToDerivedTypes = true,
                    Setters = { new Setter { Property = SkiaLabel.FontFamilyProperty, Value = "FontText" } },
                })
                .AddStyle(new Style
                {
                    TargetType = typeof(SkiaButton),
                    ApplyToDerivedTypes = true,
                    Setters = { new Setter { Property = SkiaButton.FontFamilyProperty, Value = "FontText" } },
                }))
            .Build();

        // Every label is read as text, every button is a button, as in the React demo.
        SkiaLabel.DefaultAccessibilityRole = DrawnUi.Models.Aria.RoleText;
        SkiaButton.DefaultAccessibilityRole = DrawnUi.Models.Aria.RoleButton;

        var view = new DrawnUiView();
        view.Canvas.BackgroundColor = HelloRoot.Background;
        var shell = HelloRoot.CreateShell();
        HelloHead.Attach(shell);
        view.Content = HelloRoot.Build(shell, HelloHead.Title,
            () => $"DrawnUi.MacOS (prototype) · SkiaSharp {typeof(SKCanvas).Assembly.GetName().Version}");

        _window = new NSWindow(new CGRect(200, 100, 980, 792),
            NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Miniaturizable | NSWindowStyle.Resizable, NSBackingStore.Buffered, false)
        {
            Title = HelloHead.Title,
            ContentMinSize = new CGSize(360, 480),
            ContentView = view,
            ReleasedWhenClosed = false,
        };
        _window.MakeKeyAndOrderFront(this);
        if (Environment.GetEnvironmentVariable("DRAWNUI_NO_ACTIVATE") != "1")
            NSApplication.SharedApplication.Activate();
        _ = Navigate(shell);
    }

    private static async Task Navigate(SkiaShell shell)
    {
        await Task.Delay(1000);
        var route = Environment.GetEnvironmentVariable("HELLO_NAV");
        if (!string.IsNullOrWhiteSpace(route))
            await shell.GoToAsync(route);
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

        var app = Add("DrawnUI");
        app.AddItem(new NSMenuItem("Quit DrawnUI.NET macOS", new Selector("terminate:"), "q"));
        var edit = Add("Edit");
        edit.AddItem(new NSMenuItem("Cut", new Selector("cut:"), "x"));
        edit.AddItem(new NSMenuItem("Copy", new Selector("copy:"), "c"));
        edit.AddItem(new NSMenuItem("Paste", new Selector("paste:"), "v"));
        edit.AddItem(new NSMenuItem("Select All", new Selector("selectAll:"), "a"));
        var window = Add("Window");
        window.AddItem(new NSMenuItem("Enter Full Screen", new Selector("toggleFullScreen:"), "f")
        { KeyEquivalentModifierMask = NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask });
        NSApplication.SharedApplication.MainMenu = bar;
        NSApplication.SharedApplication.WindowsMenu = window;
    }
}
