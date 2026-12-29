namespace Hello;

/// <summary>What the shared Hello pages (Hello.Shared) need from this head: its name, the notes that describe its input
/// and accessibility, and the page's hidden state.</summary>
public static class HelloHead
{
    public const string Title = "DrawnUI.NET for WebAssembly";

    /// <summary>The library package the menu's version line names.</summary>
    public const string LibraryName = "DrawnUi.Web";

    /// <summary>The platform name in search titles ("Shapes, gradients and shadows in .NET WebAssembly").</summary>
    public const string SeoName = ".NET WebAssembly";

    /// <summary>The first word of each page's address on the site (wasm-pong-game).</summary>
    public const string AddressPrefix = "wasm";

    public const string AccessibilityNote = "Pure WebAssembly head: every node is an invisible element over the canvas (role, name, hint, value, live regions), so screen readers read it as a web page. Tab, the arrow keys in groups, Enter and Space work as on the desktop heads.";

    public const string EditorNote = "The page forwards keys to the focused drawn editor: Left / Right, Shift+Left / Right select, Home / End, Backspace / Delete, Enter, Ctrl+A; on phones a tap on the field opens the system keyboard.";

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

    /// <summary>A browser page: File has no Save screenshot and no Exit (drawnui-hello-app rule 12).</summary>
    public const bool CanSaveScreenshot = false;

    public const bool CanExit = false;

    public static void Exit() { }

    public static void OpenPopup(SkiaControl content) => _ = Shell.OpenPopupAsync(content);

    public static void ClosePopup() => _ = Shell.ClosePopupAsync();

    public static int PopupsCount => Shell.PopupsCount;

    /// <summary>The FontEmoji fallback face is registered (Text page).</summary>
    public const bool HasEmojiFont = true;

    /// <summary>In a new browser tab.</summary>
    public static void OpenUrl(string url) => Super.OpenLink(url);

    public const string KeyboardNote = "KeyboardManager is fed by the page's key events: shortcuts, game input, drawn editors. Press letters, arrows, modifiers or function keys.";

    /// <summary>Raised when the page is hidden (true) or shown again (false).</summary>
    public static event Action<bool> MinimizedChanged;

    public static void SetMinimized(bool minimized) => MinimizedChanged?.Invoke(minimized);
}
