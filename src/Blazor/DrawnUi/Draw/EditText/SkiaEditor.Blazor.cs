using Microsoft.JSInterop;

namespace DrawnUi.Draw;

public partial class SkiaEditor : SkiaShape, ISkiaGestureListener
{
    private bool _isSubscribedToKeyboard;
    private int _stubSelectionStop = -1;
    // Active (moving) edge of a keyboard shift-selection. _stubSelectionStop is the fixed anchor;
    // this is the caret side that grows/shrinks. Tracked separately because CursorPosition is
    // pinned to the selection's LEFT edge (the overlay renders [CursorPosition, +SelectionLength]).
    private int _selectionMovingEdge = -1;

    public int NativeSelectionStart => CursorPosition;

    public void SetCursorPositionNative(int position, int stop = -1)
    {
        _stubSelectionStop = stop;
    }

    // No native text input here: keyboard type, password mode and IsSpellCheckEnabled
    // have no platform counterpart to apply.
    public void ApplyKeyboardType() { }

    public void DisposePlatform()
    {
        SubscribeToKeyboard(false);
    }

    public void SetFocusNative(bool focus)
    {
        // Guard against timer race: if the 50ms defocus task fires AFTER a refocus task
        // has already run, IsFocused will be true while focus=false — skip the unsubscribe.
        if (!focus && IsFocused) return;
        // and the other way round: a focus that arrives after the editor lost it again (Tab leaving the field puts the
        // page focus on its overlay element for a moment) must not leave it typing next to the field that has the focus
        if (focus && !IsFocused) return;
        SubscribeToKeyboard(focus);
        KeyboardManager.TextInputFocus(focus, AccessibilityId); // giving the focus back closes the on-screen keyboard

        // Take real DOM focus away from any external page text input (e.g. a Monaco code
        // editor sharing the page): a drawn editor has no DOM element, so without this the
        // browser keeps sending physical keys — Enter especially — to that input too.
        if (focus)
            KeyboardManager.BlurExternalTextInput();
    }

    public void UpdateNativePosition() { }

    private void SubscribeToKeyboard(bool subscribe)
    {
        if (subscribe == _isSubscribedToKeyboard)
            return;
        _isSubscribedToKeyboard = subscribe;
        if (subscribe)
        {
            KeyboardManager.KeyDown += OnKeyDown;
            KeyboardManager.KeyChar += OnKeyChar;
        }
        else
        {
            KeyboardManager.KeyDown -= OnKeyDown;
            KeyboardManager.KeyChar -= OnKeyChar;
        }
    }

    private void OnKeyDown(object? sender, InputKey key)
    {
        // a page element next to the canvas has the keyboard (an input, a button): its keys are not typing here
        if (KeyboardManager.IsKeyForOtherElement)
            return;

        var shift = KeyboardManager.IsShiftPressed;
        var alt = KeyboardManager.IsAltPressed;
        var ctrl = !alt && KeyboardManager.IsControlPressed; // AltGr comes as Ctrl + Alt and types letters

        switch (key)
        {
            case InputKey.Backspace:
                StubBackspace();
                break;
            case InputKey.Delete:
                StubDelete();
                break;
            case InputKey.Enter:
                StubPressEnter(alt, shift);
                break;
            case InputKey.ArrowLeft:
                StubArrow(false, shift);
                break;
            case InputKey.ArrowRight:
                StubArrow(true, shift);
                break;
            case InputKey.ArrowUp when IsMultiline:
                HandleVerticalArrow(true);
                break;
            case InputKey.ArrowDown when IsMultiline:
                HandleVerticalArrow(false);
                break;
            case InputKey.Home:
                StubMoveCursor(-CursorPosition, shift);
                break;
            case InputKey.End:
                StubMoveCursor((Text?.Length ?? 0) - CursorPosition, shift);
                break;
            case InputKey.KeyA when ctrl:
                StubSelectAll();
                break;
            case InputKey.KeyC when ctrl:
                CopySelection();
                break;
            case InputKey.KeyX when ctrl:
                CutSelection();
                break;
            case InputKey.KeyV when ctrl:
                PasteFromClipboard();
                break;
        }
    }

    private void OnKeyChar(object? sender, string ch)
    {
        if (KeyboardManager.IsKeyForOtherElement)
            return;

        StubTypeText(ch);
    }

    public void StubTypeText(string value)
    {
        if (string.IsNullOrEmpty(value))
            return;
        ReplaceSelection(value);
    }

    public void StubPressEnter(bool splitLine = false, bool shift = false)
    {
        if (IsMultiline)
        {
            if (!splitLine && !shift && ShouldSubmitOnEnter)
            {
                ExecuteSubmit(clearFocus: false);
                return;
            }

            ReplaceSelection(GetEditorBreakText(splitLine));
            return;
        }

        // single line: the on-screen keyboard's return key ends editing (the keyboard closes), as a native single-line
        // field does on phones; a physical keyboard's Enter keeps the focus
        ExecuteSubmit(clearFocus: KeyboardManager.SoftKeyboardInput);
    }

    public void StubBackspace(int count = 1)
    {
        if (count <= 0)
            return;

        if (HasSelection)
        {
            ReplaceSelection(string.Empty);
            return;
        }

        var text = Text ?? string.Empty;
        if (text.Length == 0)
            return;

        var remove = CodeUnitsBeforeCaret(text, CursorPosition, count);
        if (remove == 0)
            return;

        var start = CursorPosition - remove;
        Text = text.Remove(start, remove);
        CursorPosition = start;
        SelectionLength = 0;
    }

    public void StubDelete(int count = 1)
    {
        if (count <= 0)
            return;

        if (HasSelection)
        {
            ReplaceSelection(string.Empty);
            return;
        }

        var text = Text ?? string.Empty;
        if (text.Length == 0 || CursorPosition >= text.Length)
            return;

        var remove = CodeUnitsAfterCaret(text, CursorPosition, count);
        if (remove == 0)
            return;
        Text = text.Remove(CursorPosition, remove);
        SelectionLength = 0;
    }

    public void StubMoveCursor(int delta, bool extendSelection = false)
    {
        var textLength = Text?.Length ?? 0;

        if (extendSelection)
        {
            // Anchor stays put; only the moving edge follows the arrow. Re-seed both when there is
            // no live selection (including after a shift-select collapsed back onto the anchor).
            if (!HasSelection)
            {
                _stubSelectionStop = CursorPosition;
                _selectionMovingEdge = CursorPosition;
            }

            _selectionMovingEdge = Math.Clamp(_selectionMovingEdge + delta, 0, textLength);
            SelectionLength = Math.Abs(_selectionMovingEdge - _stubSelectionStop);
            CursorPosition = Math.Min(_selectionMovingEdge, _stubSelectionStop);
            return;
        }

        // Plain arrow with a live selection collapses to the edge in the move direction.
        if (HasSelection)
            CursorPosition = delta < 0 ? CursorPosition : CursorPosition + SelectionLength;
        else
            CursorPosition = Math.Clamp(CursorPosition + delta, 0, textLength);

        SelectionLength = 0;
        _stubSelectionStop = -1;
        _selectionMovingEdge = -1;
    }

    /// <summary>
    /// Left / Right arrow. On a line with right-to-left text the caret moves visually (<see cref="VisualArrowTarget"/>)
    /// and a plain arrow collapses a selection to its left or right edge on screen; elsewhere one step in text order.
    /// </summary>
    public void StubArrow(bool right, bool extendSelection = false)
    {
        if (!extendSelection && HasSelection)
        {
            var edge = SelectionEdgeByX(CursorPosition, CursorPosition + SelectionLength, right);
            if (edge < 0)
            {
                StubMoveCursor(right ? 1 : -1);
                return;
            }
            CursorPosition = edge;
            SelectionLength = 0;
            _stubSelectionStop = -1;
            _selectionMovingEdge = -1;
            return;
        }

        var from = extendSelection && HasSelection && _selectionMovingEdge >= 0 ? _selectionMovingEdge : CursorPosition;
        var target = VisualArrowTarget(from, right);
        if (target < 0)
            StubMoveCursor(right ? 1 : -1, extendSelection);
        else if (target != from)
            StubMoveCursor(target - from, extendSelection);
    }

    public void StubSelectRange(int start, int length)
    {
        var textLength = Text?.Length ?? 0;
        var normalizedStart = Math.Clamp(start, 0, textLength);
        var normalizedLength = Math.Clamp(length, 0, textLength - normalizedStart);
        CursorPosition = normalizedStart;
        SelectionLength = normalizedLength;
        _stubSelectionStop = normalizedStart;
        _selectionMovingEdge = normalizedStart + normalizedLength;
    }

    public void StubSelectAll()
    {
        StubSelectRange(0, Text?.Length ?? 0);
    }

    partial void SeedKeyboardSelection(int anchor, int movingEdge)
    {
        _stubSelectionStop = anchor;
        _selectionMovingEdge = movingEdge;
    }

    private bool HasSelection => SelectionLength > 0;

    public void CopySelection()
    {
        var text = GetSelectedText();
        if (string.IsNullOrEmpty(text)) return;
        _ = CopyToClipboardAsync(text);
    }

    public void PasteFromClipboard()
    {
        _ = PasteFromClipboardAsync();
    }

    private async Task CopyToClipboardAsync(string text)
    {
        try
        {
            var js = Super.Services?.GetService(typeof(IJSRuntime)) as IJSRuntime;
            if (js != null)
                await js.InvokeVoidAsync("navigator.clipboard.writeText", text);
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine($"[SkiaEditor] CopyToClipboard: {e.Message}");
        }
    }

    private async Task PasteFromClipboardAsync()
    {
        try
        {
            var js = Super.Services?.GetService(typeof(IJSRuntime)) as IJSRuntime;
            if (js != null)
            {
                var text = await js.InvokeAsync<string>("navigator.clipboard.readText");
                if (!string.IsNullOrEmpty(text))
                {
                    InsertAtCursor(text);
                }
            }
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine($"[SkiaEditor] PasteFromClipboard: {e.Message}");
        }
    }

    private void ReplaceSelection(string insertedText)
    {
        var text = Text ?? string.Empty;
        var selectionStart = Math.Clamp(CursorPosition, 0, text.Length);
        var selectionLength = Math.Clamp(SelectionLength, 0, text.Length - selectionStart);
        var normalized = NormalizeEditorInput(insertedText);

        Text = text.Remove(selectionStart, selectionLength).Insert(selectionStart, normalized);
        CursorPosition = selectionStart + normalized.Length;
        SelectionLength = 0;
        _stubSelectionStop = -1;
    }
}
