using K = Miko.Platform.MikoKey;

namespace Miko.Windowing;

// Translate physical keys independently of the text supplied by the system input method.
internal static class KeyMap
{
    internal static K Windows(int vk, int scan) => vk switch
    {
        8 => K.Backspace, 9 => K.Tab, 13 => K.Enter,
        16 => scan == 0x36 ? K.ShiftRight : K.ShiftLeft,
        17 => scan >= 256 ? K.ControlRight : K.ControlLeft,
        18 => scan >= 256 ? K.AltRight : K.AltLeft,
        19 => K.Pause, 20 => K.CapsLock, 27 => K.Escape, 32 => K.Space,
        33 => K.PageUp, 34 => K.PageDown, 35 => K.End, 36 => K.Home,
        37 => K.Left, 38 => K.Up, 39 => K.Right, 40 => K.Down,
        44 => K.PrintScreen, 45 => K.Insert, 46 => K.Delete,
        >= '0' and <= '9' => K.D0 + (vk - '0'),
        >= 'A' and <= 'Z' => K.A + (vk - 'A'),
        91 => K.MetaLeft, 92 => K.MetaRight, 93 => K.Menu,
        >= 96 and <= 105 => K.Keypad0 + (vk - 96),
        106 => K.KeypadMultiply, 107 => K.KeypadAdd, 109 => K.KeypadSubtract,
        110 => K.KeypadDecimal, 111 => K.KeypadDivide,
        >= 112 and <= 123 => K.F1 + (vk - 112),
        144 => K.NumLock, 145 => K.ScrollLock,
        186 => K.Semicolon, 187 => K.Equal, 188 => K.Comma, 189 => K.Minus,
        190 => K.Period, 191 => K.Slash, 192 => K.Grave, 219 => K.LeftBracket,
        220 => K.Backslash, 221 => K.RightBracket, 222 => K.Apostrophe, _ => K.Unknown
    };

    internal static K X11(int symbol) => symbol switch
    {
        >= 'a' and <= 'z' => K.A + (symbol - 'a'),
        >= 'A' and <= 'Z' => K.A + (symbol - 'A'),
        >= '0' and <= '9' => K.D0 + (symbol - '0'),
        ' ' => K.Space, '-' => K.Minus, '=' => K.Equal, '[' => K.LeftBracket,
        ']' => K.RightBracket, 92 => K.Backslash, ';' => K.Semicolon, 39 => K.Apostrophe,
        ',' => K.Comma, '.' => K.Period, '/' => K.Slash, 96 => K.Grave,
        0xff08 => K.Backspace, 0xff09 or 0xfe20 => K.Tab, 0xff0d or 0xff8d => K.Enter,
        0xff13 => K.Pause, 0xff14 => K.ScrollLock, 0xff1b => K.Escape,
        0xff50 => K.Home, 0xff51 => K.Left, 0xff52 => K.Up, 0xff53 => K.Right,
        0xff54 => K.Down, 0xff55 => K.PageUp, 0xff56 => K.PageDown, 0xff57 => K.End,
        0xff61 => K.PrintScreen, 0xff63 => K.Insert, 0xff67 => K.Menu, 0xff7f => K.NumLock,
        0xff9e => K.Keypad0, 0xff9c => K.Keypad1, 0xff99 => K.Keypad2, 0xff9b => K.Keypad3,
        0xff96 => K.Keypad4, 0xff9d => K.Keypad5, 0xff98 => K.Keypad6, 0xff95 => K.Keypad7,
        0xff97 => K.Keypad8, 0xff9a => K.Keypad9, 0xff9f or 0xffae => K.KeypadDecimal,
        0xffaa => K.KeypadMultiply, 0xffab => K.KeypadAdd, 0xffad => K.KeypadSubtract,
        0xffaf => K.KeypadDivide, >= 0xffb0 and <= 0xffb9 => K.Keypad0 + (symbol - 0xffb0),
        >= 0xffbe and <= 0xffc9 => K.F1 + (symbol - 0xffbe),
        0xffe1 => K.ShiftLeft, 0xffe2 => K.ShiftRight, 0xffe3 => K.ControlLeft,
        0xffe4 => K.ControlRight, 0xffe5 => K.CapsLock, 0xffe9 => K.AltLeft,
        0xffea or 0xfe03 => K.AltRight, 0xffeb => K.MetaLeft, 0xffec => K.MetaRight,
        0xffff => K.Delete, _ => K.Unknown
    };

    internal static K Mac(int code) => code switch
    {
        0 => K.A, 1 => K.S, 2 => K.D, 3 => K.F, 4 => K.H, 5 => K.G, 6 => K.Z,
        7 => K.X, 8 => K.C, 9 => K.V, 11 => K.B, 12 => K.Q, 13 => K.W, 14 => K.E,
        15 => K.R, 16 => K.Y, 17 => K.T, 18 => K.D1, 19 => K.D2, 20 => K.D3,
        21 => K.D4, 22 => K.D6, 23 => K.D5, 24 => K.Equal, 25 => K.D9, 26 => K.D7,
        27 => K.Minus, 28 => K.D8, 29 => K.D0, 30 => K.RightBracket, 31 => K.O,
        32 => K.U, 33 => K.LeftBracket, 34 => K.I, 35 => K.P, 36 or 76 => K.Enter,
        37 => K.L, 38 => K.J, 39 => K.Apostrophe, 40 => K.K, 41 => K.Semicolon,
        42 => K.Backslash, 43 => K.Comma, 44 => K.Slash, 45 => K.N, 46 => K.M,
        47 => K.Period, 48 => K.Tab, 49 => K.Space, 50 => K.Grave, 51 => K.Backspace,
        53 => K.Escape, 54 => K.MetaRight, 55 => K.MetaLeft, 56 => K.ShiftLeft,
        57 => K.CapsLock, 58 => K.AltLeft, 59 => K.ControlLeft, 60 => K.ShiftRight,
        61 => K.AltRight, 62 => K.ControlRight, 65 => K.KeypadDecimal, 67 => K.KeypadMultiply,
        69 => K.KeypadAdd, 71 => K.NumLock, 75 => K.KeypadDivide, 78 => K.KeypadSubtract,
        >= 82 and <= 89 => K.Keypad0 + (code - 82), 91 => K.Keypad8, 92 => K.Keypad9,
        96 => K.F5, 97 => K.F6, 98 => K.F7, 99 => K.F3, 100 => K.F8, 101 => K.F9,
        103 => K.F11, 109 => K.F10, 111 => K.F12, 114 => K.Insert, 115 => K.Home,
        116 => K.PageUp, 117 => K.Delete, 118 => K.F4, 119 => K.End, 120 => K.F2,
        121 => K.PageDown, 122 => K.F1, 123 => K.Left, 124 => K.Right, 125 => K.Down,
        126 => K.Up, _ => K.Unknown
    };
}
