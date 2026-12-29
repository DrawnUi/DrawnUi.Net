using DrawnUi.Apple;

namespace DrawnUi.Views;

public partial class DrawnView
{
    /// <summary>The UIKit view hosting this canvas: drawn editors put their native text input into it, VoiceOver reads its elements.</summary>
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
}
