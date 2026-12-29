using DrawnUi.MacOS;

namespace DrawnUi.Views;

public partial class DrawnView
{
    /// <summary>The AppKit view hosting this canvas.</summary>
    internal DrawnUiView? NativeHost { get; set; }
}
