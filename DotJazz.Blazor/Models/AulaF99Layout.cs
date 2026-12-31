namespace DotJazz.Blazor.Models;

/// <summary>
/// The AULA F99 deck — geometry, labels and numbering transcribed from the
/// OEM driver's own key table (Dev/kb/KB.ini [KEY]: pixel boxes on the
/// vendor keyboard image + the LED index every SinoWealth block speaks).
/// KeyIndex here is that LED number: it indexes the per-key colour planes
/// AND the key-matrix remap slots (docs/sino-protocol.md) — the F99's
/// numbering differs from the AK980's, so the F99 must not share the
/// generic deck's indices. HidCode is decoded from KB.ini's Windows VK
/// (drives the live key-press animation); the FN key and the OEM's EU
/// extra key have no HID identity and stay null.
/// </summary>
public static class AulaF99Layout
{
    public static readonly List<List<KeyDef>> Rows =
    [

        // Function row — the F99 parks Del/Home/End/PgUp/PgDn right of F12
        [
            new() { Label = "Esc", KeyIndex = 0, HidCode = 0x29, },
            KeyDef.Gap(),
            new() { Label = "F1", KeyIndex = 6, HidCode = 0x3a, },
            new() { Label = "F2", KeyIndex = 12, HidCode = 0x3b, },
            new() { Label = "F3", KeyIndex = 18, HidCode = 0x3c, },
            new() { Label = "F4", KeyIndex = 24, HidCode = 0x3d, },
            KeyDef.Gap(),
            new() { Label = "F5", KeyIndex = 30, HidCode = 0x3e, },
            new() { Label = "F6", KeyIndex = 36, HidCode = 0x3f, },
            new() { Label = "F7", KeyIndex = 42, HidCode = 0x40, },
            new() { Label = "F8", KeyIndex = 48, HidCode = 0x41, },
            KeyDef.Gap(),
            new() { Label = "F9", KeyIndex = 54, HidCode = 0x42, },
            new() { Label = "F10", KeyIndex = 60, HidCode = 0x43, },
            new() { Label = "F11", KeyIndex = 66, HidCode = 0x44, },
            new() { Label = "F12", KeyIndex = 72, HidCode = 0x45, },
            KeyDef.Gap(),
            new() { Label = "Del", Class = "accent-nav small-legend", KeyIndex = 78, HidCode = 0x4c, },
            KeyDef.Gap(),
            new() { Label = "Home", Class = "accent-nav", KeyIndex = 90, HidCode = 0x4a, },
            new() { Label = "End", Class = "accent-nav", KeyIndex = 96, HidCode = 0x4d, },
            new() { Label = "PgUp", Class = "accent-nav", KeyIndex = 102, HidCode = 0x4b, },
            new() { Label = "PgDn", Class = "accent-nav", KeyIndex = 108, HidCode = 0x4e, },
        ],

        // Number row + numpad header
        [
            new() { Label = "`", KeyIndex = 1, HidCode = 0x35, },
            new() { Label = "1", KeyIndex = 7, HidCode = 0x1e, },
            new() { Label = "2", KeyIndex = 13, HidCode = 0x1f, },
            new() { Label = "3", KeyIndex = 19, HidCode = 0x20, },
            new() { Label = "4", KeyIndex = 25, HidCode = 0x21, },
            new() { Label = "5", KeyIndex = 31, HidCode = 0x22, },
            new() { Label = "6", KeyIndex = 37, HidCode = 0x23, },
            new() { Label = "7", KeyIndex = 43, HidCode = 0x24, },
            new() { Label = "8", KeyIndex = 49, HidCode = 0x25, },
            new() { Label = "9", KeyIndex = 55, HidCode = 0x26, },
            new() { Label = "0", KeyIndex = 61, HidCode = 0x27, },
            new() { Label = "-", KeyIndex = 67, HidCode = 0x2d, },
            new() { Label = "=", KeyIndex = 73, HidCode = 0x2e, },
            new() { Label = "Bksp", Class = "w-2 small-legend", KeyIndex = 79, HidCode = 0x2a, },
            KeyDef.Gap(),
            new() { Label = "Num", Class = "accent-nav small-legend", KeyIndex = 91, HidCode = 0x53, },
            new() { Label = "/", Class = "accent-nav", KeyIndex = 97, HidCode = 0x54, },
            new() { Label = "*", Class = "accent-nav", KeyIndex = 103, HidCode = 0x55, },
            new() { Label = "-", Class = "accent-nav", KeyIndex = 109, HidCode = 0x56, },
        ],

        // Tab row + Num 7 8 9 and the tall +
        [
            new() { Label = "Tab", Class = "w-1_5", KeyIndex = 2, HidCode = 0x2b, },
            new() { Label = "Q", KeyIndex = 8, HidCode = 0x14, },
            new() { Label = "W", KeyIndex = 14, HidCode = 0x1a, },
            new() { Label = "E", KeyIndex = 20, HidCode = 0x08, },
            new() { Label = "R", KeyIndex = 26, HidCode = 0x15, },
            new() { Label = "T", KeyIndex = 32, HidCode = 0x17, },
            new() { Label = "Y", KeyIndex = 38, HidCode = 0x1c, },
            new() { Label = "U", KeyIndex = 44, HidCode = 0x18, },
            new() { Label = "I", KeyIndex = 50, HidCode = 0x0c, },
            new() { Label = "O", KeyIndex = 56, HidCode = 0x12, },
            new() { Label = "P", KeyIndex = 62, HidCode = 0x13, },
            new() { Label = "[", KeyIndex = 68, HidCode = 0x2f, },
            new() { Label = "]", KeyIndex = 74, HidCode = 0x30, },
            new() { Label = "Enter", Class = "w-1_5 small-legend", KeyIndex = 81, HidCode = 0x28, },
            KeyDef.Gap(),
            new() { Label = "Num7", Class = "accent-nav", KeyIndex = 92, HidCode = 0x66, },
            new() { Label = "Num8", Class = "accent-nav", KeyIndex = 98, HidCode = 0x67, },
            new() { Label = "Num9", Class = "accent-nav", KeyIndex = 104, HidCode = 0x68, },
            new() { Label = "+", Class = "accent-nav h-2", KeyIndex = 110, HidCode = 0x57, },
        ],

        // Caps row + Num 4 5 6
        [
            new() { Label = "Caps", Class = "w-1_75 small-legend", KeyIndex = 3, HidCode = 0x39, },
            new() { Label = "A", KeyIndex = 9, HidCode = 0x04, },
            new() { Label = "S", KeyIndex = 15, HidCode = 0x16, },
            new() { Label = "D", KeyIndex = 21, HidCode = 0x07, },
            new() { Label = "F", KeyIndex = 27, HidCode = 0x09, },
            new() { Label = "G", KeyIndex = 33, HidCode = 0x0a, },
            new() { Label = "H", KeyIndex = 39, HidCode = 0x0b, },
            new() { Label = "J", KeyIndex = 45, HidCode = 0x0d, },
            new() { Label = "K", KeyIndex = 51, HidCode = 0x0e, },
            new() { Label = "L", KeyIndex = 57, HidCode = 0x0f, },
            new() { Label = ";", KeyIndex = 63, HidCode = 0x33, },
            new() { Label = "'", KeyIndex = 69, HidCode = 0x34, },
            new() { Label = "\\", KeyIndex = 80, HidCode = 0x31, },
            KeyDef.Gap(), KeyDef.Gap(),
            new() { Label = "Num4", Class = "accent-nav", KeyIndex = 93, HidCode = 0x63, },
            new() { Label = "Num5", Class = "accent-nav", KeyIndex = 99, HidCode = 0x64, },
            new() { Label = "Num6", Class = "accent-nav", KeyIndex = 105, HidCode = 0x65, },
            KeyDef.NavGap(),   // under the tall +
        ],

        // Shift row + Up + Num 1 2 3
        [
            new() { Label = "Shift", Class = "w-1_25 small-legend", KeyIndex = 4, HidCode = 0xe1, },
            new() { Label = "><", KeyIndex = 76, },
            new() { Label = "Z", KeyIndex = 10, HidCode = 0x1d, },
            new() { Label = "X", KeyIndex = 16, HidCode = 0x1b, },
            new() { Label = "C", KeyIndex = 22, HidCode = 0x06, },
            new() { Label = "V", KeyIndex = 28, HidCode = 0x19, },
            new() { Label = "B", KeyIndex = 34, HidCode = 0x05, },
            new() { Label = "N", KeyIndex = 40, HidCode = 0x11, },
            new() { Label = "M", KeyIndex = 46, HidCode = 0x10, },
            new() { Label = ",", KeyIndex = 52, HidCode = 0x36, },
            new() { Label = ".", KeyIndex = 58, HidCode = 0x37, },
            new() { Label = "/", KeyIndex = 64, HidCode = 0x38, },
            new() { Label = "Shift", Class = "w-1_75 small-legend", KeyIndex = 82, HidCode = 0xe5, },
            KeyDef.Gap(),
            new() { Label = "↑", Class = "accent-nav", KeyIndex = 88, HidCode = 0x52, },
            KeyDef.Gap(),
            new() { Label = "Num1", Class = "accent-nav", KeyIndex = 94, HidCode = 0x60, },
            new() { Label = "Num2", Class = "accent-nav", KeyIndex = 100, HidCode = 0x61, },
            new() { Label = "Num3", Class = "accent-nav", KeyIndex = 106, HidCode = 0x62, },
            new() { Label = "Enter", Class = "h-2 small-legend", KeyIndex = 112, HidCode = 0x58, },
        ],

        // Ctrl row + arrows + Num 0 . Enter
        [
            new() { Label = "Ctrl", Class = "w-1_25 small-legend", KeyIndex = 5, HidCode = 0xe0, },
            new() { Label = "LWin", Class = "w-1_25", KeyIndex = 11, HidCode = 0xe3, },
            new() { Label = "Alt", Class = "w-1_25 small-legend", KeyIndex = 17, HidCode = 0xe2, },
            new() { Label = "Space", Class = "w-6_25 small-legend", KeyIndex = 35, HidCode = 0x2c, },
            new() { Label = "RAlt", KeyIndex = 53, HidCode = 0xe6, },
            new() { Label = "FN", KeyIndex = 59, },
            new() { Label = "RCtrl", KeyIndex = 65, HidCode = 0xe4, },
            KeyDef.Gap(),
            new() { Label = "←", Class = "accent-nav", KeyIndex = 83, HidCode = 0x50, },
            new() { Label = "↓", Class = "accent-nav", KeyIndex = 89, HidCode = 0x51, },
            new() { Label = "→", Class = "accent-nav", KeyIndex = 95, HidCode = 0x4f, },
            KeyDef.Gap(),
            new() { Label = "Num0", Class = "accent-nav", KeyIndex = 101, HidCode = 0x5f, },
            new() { Label = ".", Class = "accent-nav", KeyIndex = 107, HidCode = 0x67, },
            KeyDef.NavGap(),   // under the tall Num Enter
        ],
    ];
}
