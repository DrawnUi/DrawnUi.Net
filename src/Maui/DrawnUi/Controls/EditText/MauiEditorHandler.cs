using Microsoft.Maui.Handlers;

namespace DrawnUi.Controls;

public partial class MauiEditorHandler : EditorHandler
{
    /// <inheritdoc />
    public override void UpdateValue(string property)
    {
        base.UpdateValue(property);

#if ONPLATFORM

        // the keyboard mapping resets the native single-line state too
        if (property is nameof(MauiEditor.MaxLines) or nameof(Editor.Keyboard))
            ApplyMaxLines();

#endif

    }

}