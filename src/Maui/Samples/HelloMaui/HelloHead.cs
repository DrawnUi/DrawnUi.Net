using DrawnUi.Controls;

namespace Hello;

/// <summary>What the shared Hello pages (Hello.Shared) need from this head: its name, the notes that describe its input
/// and accessibility, its shell and the window's minimized state.</summary>
public static class HelloHead
{
    public const string Title = "DrawnUI for MAUI";

    public const string AccessibilityNote = "MAUI Windows: every node is a virtual UI Automation peer under the canvas (role, name, help text, toggle state, live regions); Narrator reads and activates them. Other MAUI platforms keep the snapshot without publishing it yet.";

    public const string EditorNote = "The focused drawn editor is backed by a hidden native text control (TextBox / EditText / UITextView): the soft keyboard, IME composition, selection keys and the system clipboard come from the platform, the text and caret are drawn.";

    /// <summary>The app shell, for pages built without one (ShapesPage's toast).</summary>
    public static SkiaShell Shell => HelloMaui.HelloShell.Instance;

    /// <summary>The FontEmoji fallback face is registered (Text page): Windows only, see MauiProgram.</summary>
#if WINDOWS
    public const bool HasEmojiFont = true;
#else
    public const bool HasEmojiFont = false;
#endif

    public static void OpenUrl(string url) => _ = Launcher.OpenAsync(url);

    public const string KeyboardNote = "KeyboardManager is fed by the MAUI window's key events on Windows and MacCatalyst (DrawnUiStartupSettings.UseDesktopKeyboard): shortcuts, game input. Press letters, arrows, modifiers or function keys.";

    /// <summary>Raised when the window is stopped / hidden (true) or resumed (false).</summary>
    public static event Action<bool> MinimizedChanged;

    public static void SetMinimized(bool minimized) => MinimizedChanged?.Invoke(minimized);
}
