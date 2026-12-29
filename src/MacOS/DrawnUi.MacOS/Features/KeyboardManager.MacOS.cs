namespace DrawnUi.Draw;

public partial class KeyboardManager
{
    /// <summary>Maps a macOS virtual key code (<c>NSEvent.KeyCode</c>, the place on the keyboard) to the shared key code.</summary>
    public static InputKey MapKey(ushort code) => code switch
    {
        0 => InputKey.KeyA, 11 => InputKey.KeyB, 8 => InputKey.KeyC, 2 => InputKey.KeyD, 14 => InputKey.KeyE, 3 => InputKey.KeyF,
        5 => InputKey.KeyG, 4 => InputKey.KeyH, 34 => InputKey.KeyI, 38 => InputKey.KeyJ, 40 => InputKey.KeyK, 37 => InputKey.KeyL,
        46 => InputKey.KeyM, 45 => InputKey.KeyN, 31 => InputKey.KeyO, 35 => InputKey.KeyP, 12 => InputKey.KeyQ, 15 => InputKey.KeyR,
        1 => InputKey.KeyS, 17 => InputKey.KeyT, 32 => InputKey.KeyU, 9 => InputKey.KeyV, 13 => InputKey.KeyW, 7 => InputKey.KeyX,
        16 => InputKey.KeyY, 6 => InputKey.KeyZ,
        29 => InputKey.Digit0, 18 => InputKey.Digit0 + 1, 19 => InputKey.Digit0 + 2, 20 => InputKey.Digit0 + 3, 21 => InputKey.Digit0 + 4,
        23 => InputKey.Digit0 + 5, 22 => InputKey.Digit0 + 6, 26 => InputKey.Digit0 + 7, 28 => InputKey.Digit0 + 8, 25 => InputKey.Digit0 + 9,
        >= 82 and <= 89 => InputKey.Numpad0 + (code - 82), 91 => InputKey.Numpad0 + 8, 92 => InputKey.Numpad0 + 9,
        65 => InputKey.NumpadDecimal, 67 => InputKey.NumpadMultiply, 69 => InputKey.NumpadAdd, 75 => InputKey.NumpadDivide,
        78 => InputKey.NumpadSubtract, 71 => InputKey.NumLock,
        122 => InputKey.F1, 120 => InputKey.F1 + 1, 99 => InputKey.F1 + 2, 118 => InputKey.F1 + 3, 96 => InputKey.F1 + 4,
        97 => InputKey.F1 + 5, 98 => InputKey.F1 + 6, 100 => InputKey.F1 + 7, 101 => InputKey.F1 + 8, 109 => InputKey.F1 + 9,
        103 => InputKey.F1 + 10, 111 => InputKey.F1 + 11,
        49 => InputKey.Space, 36 or 76 => InputKey.Enter, 48 => InputKey.Tab, 51 => InputKey.Backspace, 117 => InputKey.Delete,
        53 => InputKey.Escape, 123 => InputKey.ArrowLeft, 124 => InputKey.ArrowRight, 125 => InputKey.ArrowDown, 126 => InputKey.ArrowUp,
        115 => InputKey.Home, 119 => InputKey.End, 116 => InputKey.PageUp, 121 => InputKey.PageDown, 110 => InputKey.ContextMenu,
        56 => InputKey.ShiftLeft, 60 => InputKey.ShiftRight, 59 => InputKey.ControlLeft, 62 => InputKey.ControlRight,
        58 => InputKey.AltLeft, 61 => InputKey.AltRight, 55 => InputKey.MetaLeft, 54 => InputKey.MetaRight, 57 => InputKey.CapsLock,
        24 => InputKey.Equal, 27 => InputKey.Minus, 50 => InputKey.Backquote, 43 => InputKey.Comma, 47 => InputKey.Period,
        44 => InputKey.Slash, 33 => InputKey.BracketLeft, 30 => InputKey.BracketRight, 42 => InputKey.Backslash,
        41 => InputKey.Semicolon, 39 => InputKey.Quote, 10 => InputKey.IntBackslash,
        _ => InputKey.Unknown,
    };
}
