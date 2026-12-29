namespace DrawnUi;

/// <summary>Where the files that ship with the app lie, on the heads that read them from disk.</summary>
internal static class AppFiles
{
    /// <summary>
    /// The output folder on the desktop heads. On Apple systems the resources of the bundle: the app itself on iOS,
    /// Contents/Resources inside it on a Mac, where the program lies in another folder.
    /// </summary>
    public static string Directory { get; } =
#if DRAWNUI_IOS || DRAWNUI_MACOS
        Foundation.NSBundle.MainBundle.ResourcePath;
#else
        AppContext.BaseDirectory;
#endif
}
