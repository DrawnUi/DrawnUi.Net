using DrawnUi.Controls;

namespace Hello;

/// <summary>What the shared Hello pages (Hello.Shared) need from this head: its name, the notes that describe its input
/// and accessibility, its shell and the window's minimized state.</summary>
public static class HelloHead
{
    /// <summary>The framework and the platform the app runs on.</summary>
    public const string Title = "DrawnUI for .NET MAUI on " + Platform;

#if ANDROID

    private const string Platform = "Android";

#elif MACCATALYST

    private const string Platform = "Mac";

#elif IOS

    private const string Platform = "iOS";

#else

    private const string Platform = "Windows";

#endif

    public const string AccessibilityNote = "MAUI Windows: every node is a virtual UI Automation peer under the canvas (role, name, help text, toggle state, live regions); Narrator reads and activates them. Other MAUI platforms keep the snapshot without publishing it yet.";

    public const string EditorNote = "The focused drawn editor is backed by a hidden native text control (TextBox / EditText / UITextView): the soft keyboard, IME composition, selection keys and the system clipboard come from the platform, the text and caret are drawn.";

    /// <summary>The app shell, for pages built without one (ShapesPage's toast).</summary>
    public static SkiaShell Shell { get; private set; }

    /// <summary>Connects the shared pages and the app menu bar to the app shell.</summary>
    public static void Attach(SkiaShell shell)
    {
        Shell = shell;
        // "///root/images" -> "images", the root screen -> ""
        shell.RouteChanged += (_, _) =>
        {
            var last = shell.CurrentRouteAuto.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
            RouteChanged?.Invoke(last == "root" ? "" : last);
        };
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

    /// <summary>Desktop windows (Windows, Mac): File shows Save screenshot (PNG to Pictures\DrawnUI) and Exit; phones have neither.</summary>
#if WINDOWS || MACCATALYST
    public const bool CanSaveScreenshot = true;

    public const bool CanExit = true;
#else
    public const bool CanSaveScreenshot = false;

    public const bool CanExit = false;
#endif

    public static void Exit() => Application.Current?.Quit();

    public static void OpenPopup(SkiaControl content) => _ = Shell.OpenPopupAsync(content);

    public static void ClosePopup() => _ = Shell.ClosePopupAsync(true);

    public static int PopupsCount => Shell.Popups.NavigationStack.Count;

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
