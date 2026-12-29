// the shared pages name these types plainly; on MAUI they come from MAUI's own global usings
global using Color = DrawnUi.Color;
global using MainThread = DrawnUi.MainThread;
global using Command = System.Windows.Input.Command;
using DrawnUi.Draw;

namespace Hello;

/// <summary>What the shared Hello pages (Hello.Shared) need from this head: its name, the notes that describe its input
/// and accessibility, and the window's minimized state.</summary>
public static class HelloHead
{
    public const string Title = "DrawnUI.NET for Mac Catalyst";

    public const string AccessibilityNote = "Mac head: Tab and Shift+Tab walk the controls, the arrow keys move inside a group, Enter and Space activate. VoiceOver reads every node: role, name, hint, value.";

    public const string EditorNote = "A focused drawn editor types through a hidden native text view, so input methods, dictation, the emoji panel and the Edit menu work.";

    /// <summary>The app shell, for pages built without one (ShapesPage's toast).</summary>
    public static SkiaShell Shell { get; private set; }

    /// <summary>Connects the shared pages and the app menu bar to the app shell.</summary>
    public static void Attach(SkiaShell shell)
    {
        Shell = shell;
        shell.RouteChanged += (_, route) => RouteChanged?.Invoke(route);
    }

    /// <summary>The shown screen's route changed ("" = root).</summary>
    public static event Action<string> RouteChanged;

    /// <summary>Shows a screen from the root, as picking it from the catalog does.</summary>
    public static async Task GoToAsync(string route)
    {
        await Shell.PopToRootAsync();
        await Shell.GoToAsync(route);
    }

    /// <summary>Back to the catalog.</summary>
    public static Task GoHomeAsync() => Shell.PopToRootAsync();

    public static void Toast(string text) => Shell.ShowToast(text, 4000);

    /// <summary>A desktop window: File offers Save screenshot and Exit.</summary>
    public const bool CanSaveScreenshot = true;

    public const bool CanExit = true;

    /// <summary>Quits the app, as Cmd+Q does.</summary>
    public static void Exit() =>
        UIKit.UIApplication.SharedApplication.PerformSelector(new ObjCRuntime.Selector("terminateWithSuccess"), null, 0);

    public static void OpenPopup(SkiaControl content) => _ = Shell.OpenPopupAsync(content);

    public static void ClosePopup() => _ = Shell.ClosePopupAsync();

    public static int PopupsCount => Shell.PopupsCount;

    /// <summary>The FontEmoji fallback face is registered (Text page).</summary>
    public const bool HasEmojiFont = false;

    public static void OpenUrl(string url) => Super.OpenLink(url);

    public const string KeyboardNote = "Window-level keys, while no text field has the caret. Cmd+C and Cmd+A come through the Edit menu.";

    /// <summary>Raised when the window is minimized (true) or shown again (false).</summary>
    public static event Action<bool> MinimizedChanged;

    public static void SetMinimized(bool minimized) => MinimizedChanged?.Invoke(minimized);
}
