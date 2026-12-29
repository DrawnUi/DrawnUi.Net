using DrawnUi.WinUI;

namespace DrawnUi.Views;

public partial class DrawnView
{
    /// <summary>The WinUI element hosting this canvas: drawn editors put their native text input into it.</summary>
    internal DrawnUiElement? NativeHost { get; set; }

    internal bool HandleEditorA11yTabOut(SkiaEditor editor, bool forward) =>
        NativeHost?.TabOutOfEditor(editor, forward) ?? false;
}

public partial class Canvas
{
    // the host sizes the canvas, never its content: the window surface is made at the new size before the first draw
    internal bool IsPageSizedCanvas => true;
}
