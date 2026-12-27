namespace DrawnUi.Draw;

// What the files shared with the MAUI Android head take from MAUI itself, under the same names.

/// <summary>The app context.</summary>
internal static class Platform
{
    public static Android.Content.Context AppContext => Android.App.Application.Context;
}

internal static class JavaObjectExtensions
{
    /// <summary>The Java object is gone: null, or its handle is released.</summary>
    public static bool IsNullOrDisposed(this Java.Lang.Object? javaObject) =>
        javaObject == null || javaObject.Handle == IntPtr.Zero;
}
