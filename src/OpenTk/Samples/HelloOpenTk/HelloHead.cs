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
    public const string Title = "DrawnUI.NET for OpenTK";

    public const string AccessibilityNote = "OpenTK head: every node is published to UI Automation on Windows and to AT-SPI on Linux (role, name, help text, value, live regions), so Narrator and Orca read it. Tab, the arrow keys in groups, Enter and Space work as on the other desktop heads.";

    public const string EditorNote = "The OpenTK window forwards keys to the focused drawn editor: Left / Right, Shift+Left / Right select, Home / End, Backspace / Delete, Enter, Ctrl+A; Tab types four spaces; text arrives through GLFW character input.";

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

    /// <summary>Closes the app window (set by Program).</summary>
    public static Action CloseWindow { get; set; }

    public static void Exit() => CloseWindow?.Invoke();

    public static void OpenPopup(SkiaControl content) => _ = Shell.OpenPopupAsync(content);

    public static void ClosePopup() => _ = Shell.ClosePopupAsync();

    public static int PopupsCount => Shell.PopupsCount;

    /// <summary>The FontEmoji fallback face is registered (Text page).</summary>
    public const bool HasEmojiFont = true;

    public static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    public const string KeyboardNote = "KeyboardManager is fed by the app window (its OpenTK key and text events, as UseDesktopKeyboard does on MAUI desktop and WPF): shortcuts, game input, drawn editors. Press letters, arrows, modifiers or function keys.";

    /// <summary>Raised when the window is minimized (true) or shown again (false).</summary>
    public static event Action<bool> MinimizedChanged;

    public static void SetMinimized(bool minimized) => MinimizedChanged?.Invoke(minimized);
}
