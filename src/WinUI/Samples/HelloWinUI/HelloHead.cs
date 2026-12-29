// the shared pages name these types plainly; on MAUI they come from MAUI's own global usings
global using Color = DrawnUi.Color;
global using MainThread = DrawnUi.MainThread;
global using Command = System.Windows.Input.Command;
using System.Diagnostics;
using DrawnUi.Draw;

namespace Hello;

/// <summary>What the shared Hello pages (Hello.Shared) need from this head: its name, the notes that describe its input
/// and accessibility, and the window's minimized state.</summary>
public static class HelloHead
{
    public const string Title = "DrawnUI.NET for WinUI 3";

    public const string AccessibilityNote = "WinUI 3 head: every node is a UI Automation peer under the canvas pane (role, name, help text, Invoke / Toggle patterns, live regions). Tab / Shift+Tab walk the interactive nodes with a focus ring, Enter or Space activates, Escape leaves.";

    public const string EditorNote = "A focused drawn editor types through a hidden native text box, so Windows input methods, the touch keyboard, dead keys and the emoji panel work, with the usual keys: arrows, Shift+arrows select, Home / End, Ctrl+A / C / X / V (system clipboard); Tab and Shift+Tab leave the field.";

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

    /// <summary>A desktop window: File shows Save screenshot (PNG to Pictures\DrawnUI) and Exit.</summary>
    public const bool CanSaveScreenshot = true;

    public const bool CanExit = true;

    public static void Exit() => Microsoft.UI.Xaml.Application.Current?.Exit();

    public static void OpenPopup(SkiaControl content) => _ = Shell.OpenPopupAsync(content);

    public static void ClosePopup() => _ = Shell.ClosePopupAsync();

    public static int PopupsCount => Shell.PopupsCount;

    /// <summary>The FontEmoji fallback face is registered (Text page).</summary>
    public const bool HasEmojiFont = true;

    public static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    public const string KeyboardNote = "KeyboardManager is fed by the window (UseDesktopKeyboard in the startup settings, as on MAUI desktop) and by a focused DrawnUiElement: shortcuts, game input, drawn editors. Press letters, arrows, modifiers or function keys.";

    /// <summary>Raised when the window is minimized (true) or shown again (false).</summary>
    public static event Action<bool> MinimizedChanged;

    public static void SetMinimized(bool minimized) => MinimizedChanged?.Invoke(minimized);
}
