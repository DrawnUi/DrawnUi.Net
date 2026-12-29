using AppKit;
using CoreGraphics;
using Foundation;
using ObjCRuntime;

namespace EmptyCode;

/// <summary>
/// The whole app: one window hosting one drawing surface.
/// </summary>
[Register("AppDelegate")]
public class AppDelegate : NSApplicationDelegate
{
    private NSWindow _window;

    public override bool ApplicationShouldTerminateAfterLastWindowClosed(NSApplication sender) => true;

    public override void DidFinishLaunching(NSNotification notification)
    {
        BuildMenu();

        Super.UseDrawnUi()
            .ConfigureFonts(fonts =>
            {
                // Same aliases the DrawnUI Fiddle registers, so exported snippets
                // find the fonts they were written against.
                fonts.AddFont("OpenSans-Regular.ttf", "FontText");
                fonts.AddFont("OpenSans-Semibold.ttf", "FontTextTitle");
            })
            .Build();

        // The keyboard and screen readers reach every button and read every label.
        SkiaButton.DefaultAccessibilityRole = DrawnUi.Models.Aria.RoleButton;
        SkiaLabel.DefaultAccessibilityRole = DrawnUi.Models.Aria.RoleText;

        var drawn = new DrawnUiView();
        drawn.Canvas.BackgroundColor = Color.Parse("#0B0E14");
        drawn.Content = MainPage.CreateContent();

        _window = new NSWindow(new CGRect(200, 100, 480, 800),
            NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Miniaturizable | NSWindowStyle.Resizable,
            NSBackingStore.Buffered, false)
        {
            Title = "DrawnApp",
            ContentView = drawn,
        };
        _window.ReleaseWhenClosed(false);
        _window.MakeKeyAndOrderFront(this);
        NSApplication.SharedApplication.Activate();
    }

    /// <summary>
    /// A Mac app brings its own menu: without it Cmd+Q, Cmd+C and Cmd+V do nothing.
    /// </summary>
    private static void BuildMenu()
    {
        var bar = new NSMenu();

        var app = new NSMenu("DrawnApp");
        app.AddItem(new NSMenuItem("Quit DrawnApp", new Selector("terminate:"), "q"));
        bar.AddItem(new NSMenuItem { Submenu = app });

        var edit = new NSMenu("Edit");
        edit.AddItem(new NSMenuItem("Cut", new Selector("cut:"), "x"));
        edit.AddItem(new NSMenuItem("Copy", new Selector("copy:"), "c"));
        edit.AddItem(new NSMenuItem("Paste", new Selector("paste:"), "v"));
        edit.AddItem(new NSMenuItem("Select All", new Selector("selectAll:"), "a"));
        bar.AddItem(new NSMenuItem { Submenu = edit });

        NSApplication.SharedApplication.MainMenu = bar;
    }
}
