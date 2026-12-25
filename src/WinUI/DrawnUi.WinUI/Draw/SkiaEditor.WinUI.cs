using Windows.ApplicationModel.DataTransfer;

namespace DrawnUi.Draw;

public partial class SkiaEditor
{
    /// <summary>Copies the selected text to the Windows clipboard.</summary>
    public void CopySelection()
    {
        var text = GetSelectedText();
        if (!string.IsNullOrEmpty(text))
            Super.SetClipboardText?.Invoke(text);
    }

    /// <summary>Copies the selected text to the Windows clipboard and removes it.</summary>
    public void CutSelection()
    {
        CopySelection();
        DeleteSelection();
    }

    /// <summary>Types the clipboard's text at the caret, over the selection.</summary>
    public void PasteFromClipboard()
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                var content = Clipboard.GetContent();
                if (!content.Contains(StandardDataFormats.Text))
                    return;

                var text = await content.GetTextAsync();
                if (string.IsNullOrEmpty(text))
                    return;

                InsertAtCursor(text.Replace("\r\n", "\n"));
                SetFocusNative(true);
            }
            catch (Exception e)
            {
                Super.Log(e); // another app holds the clipboard
            }
        });
    }
}
