using DrawnUi.Droid;

namespace DrawnUi.Views;

public partial class DrawnView
{
    /// <summary>The Android view hosting this canvas: drawn editors put their native text input into it, TalkBack reads its nodes.</summary>
    internal DrawnUiView? NativeHost { get; private set; }

    internal void AttachHost(DrawnUiView host)
    {
        NativeHost = host;
        WireAccessibility(host);
    }

    internal void DetachHost()
    {
        ReleaseAccessibility();
        NativeHost = null;
    }

    /// <summary>
    /// The canvas wants a frame and may draw it. A frame still being drawn does not count as busy here: the render thread
    /// takes the next request as soon as it is done, as on the MAUI Android head.
    /// </summary>
    internal bool WantsFrame => IsDirty && IsVisible && CanDraw && Super.EnableRendering
                                && !(UpdateLocks > 0 && StopDrawingWhenUpdateIsLocked);
}
