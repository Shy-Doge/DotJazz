namespace DotJazz.Blazor.Models;

public sealed class KeyDef
{
    public string Label { get; init; } = "";
    public string? Class { get; init; }
    public bool IsGap { get; init; }
    public bool IsNavGap { get; init; }

    /// <summary>
    /// key_index for KeyRemapTable.Set(keyIndex, hidCode), from
    /// rgb-keyboard.xml (AK980, see docs/rgb-keyboard-ak980.xml).
    /// Null = the key has no remappable index in the XML (e.g. Alt_R/Win_R,
    /// which the official layout file omits).
    /// </summary>
    public int? KeyIndex { get; init; }

    /// <summary>
    /// Standard HID keyboard usage code the key emits, from the XML's code
    /// attribute (drives the live key-press animation). Null for keys with
    /// no code in the XML / non-standard codes (Fn).
    /// </summary>
    public byte? HidCode { get; init; }

    public static KeyDef Gap() => new() { IsGap = true };
    public static KeyDef NavGap() => new() { IsNavGap = true };
}

/// <summary>
/// Universal full-size preview layout with AK980 remap indices transcribed
/// from the official rgb-keyboard.xml (key_index / row_col). Keys the XML
/// omits (Prt/Scr/Pau, Ins/End, Alt_R/Win_R) have no remappable index and
/// stay null; the remap modal says so when clicked.
/// </summary>
public static class KeyboardLayout
{
    public static readonly List<List<KeyDef>> Rows =
    [
        // Function row
        [
            new() { Label = "Esc", KeyIndex = 1, HidCode = 0x29 },
            KeyDef.Gap(),
            new() { Label = "F1", KeyIndex = 2, HidCode = 0x3a }, new() { Label = "F2", KeyIndex = 3, HidCode = 0x3b },
            new() { Label = "F3", KeyIndex = 4, HidCode = 0x3c }, new() { Label = "F4", KeyIndex = 5, HidCode = 0x3d },
            KeyDef.Gap(),
            new() { Label = "F5", KeyIndex = 6, HidCode = 0x3e }, new() { Label = "F6", KeyIndex = 7, HidCode = 0x3f },
            new() { Label = "F7", KeyIndex = 8, HidCode = 0x40 }, new() { Label = "F8", KeyIndex = 9, HidCode = 0x41 },
            KeyDef.Gap(),
            new() { Label = "F9", KeyIndex = 10, HidCode = 0x42 }, new() { Label = "F10", KeyIndex = 11, HidCode = 0x43 },
            new() { Label = "F11", KeyIndex = 12, HidCode = 0x44 }, new() { Label = "F12", KeyIndex = 13, HidCode = 0x45 },
            KeyDef.Gap(),
            new() { Label = "Prt", Class = "accent-nav small-legend" },
            new() { Label = "Scr", Class = "accent-nav small-legend" },
            new() { Label = "Pau", Class = "accent-nav small-legend" },
        ],

        // Number row
        [
            new() { Label = "`", KeyIndex = 19, HidCode = 0x35 }, new() { Label = "1", KeyIndex = 20, HidCode = 0x1e },
            new() { Label = "2", KeyIndex = 21, HidCode = 0x1f }, new() { Label = "3", KeyIndex = 22, HidCode = 0x20 },
            new() { Label = "4", KeyIndex = 23, HidCode = 0x21 }, new() { Label = "5", KeyIndex = 24, HidCode = 0x22 },
            new() { Label = "6", KeyIndex = 25, HidCode = 0x23 }, new() { Label = "7", KeyIndex = 26, HidCode = 0x24 },
            new() { Label = "8", KeyIndex = 27, HidCode = 0x25 }, new() { Label = "9", KeyIndex = 28, HidCode = 0x26 },
            new() { Label = "0", KeyIndex = 29, HidCode = 0x27 }, new() { Label = "-", KeyIndex = 30, HidCode = 0x2d },
            new() { Label = "=", KeyIndex = 31, HidCode = 0x2e },
            new() { Label = "Backspace", Class = "w-2 small-legend", KeyIndex = 103, HidCode = 0x2a },
            KeyDef.Gap(),
            new() { Label = "Ins", Class = "accent-nav small-legend" },
            new() { Label = "Home", Class = "accent-nav small-legend", KeyIndex = 117, HidCode = 0x4a },
            new() { Label = "PgUp", Class = "accent-nav small-legend", KeyIndex = 118, HidCode = 0x4b },
            KeyDef.Gap(),
            new() { Label = "Num", Class = "accent-nav small-legend", KeyIndex = 32, HidCode = 0x53 },
            new() { Label = "/", Class = "accent-nav", KeyIndex = 33, HidCode = 0x54 },
            new() { Label = "*", Class = "accent-nav", KeyIndex = 34, HidCode = 0x55 },
            new() { Label = "-", Class = "accent-nav", KeyIndex = 122, HidCode = 0x56 },
        ],

        // Tab row
        [
            new() { Label = "Tab", Class = "w-1_5 small-legend", KeyIndex = 37, HidCode = 0x2b },
            new() { Label = "Q", KeyIndex = 38, HidCode = 0x14 }, new() { Label = "W", KeyIndex = 39, HidCode = 0x1a },
            new() { Label = "E", KeyIndex = 40, HidCode = 0x08 }, new() { Label = "R", KeyIndex = 41, HidCode = 0x15 },
            new() { Label = "T", KeyIndex = 42, HidCode = 0x17 }, new() { Label = "Y", KeyIndex = 43, HidCode = 0x1c },
            new() { Label = "U", KeyIndex = 44, HidCode = 0x18 }, new() { Label = "I", KeyIndex = 45, HidCode = 0x0c },
            new() { Label = "O", KeyIndex = 46, HidCode = 0x12 }, new() { Label = "P", KeyIndex = 47, HidCode = 0x13 },
            new() { Label = "[", KeyIndex = 48, HidCode = 0x2f }, new() { Label = "]", KeyIndex = 49, HidCode = 0x30 },
            new() { Label = "\\", Class = "w-1_5", KeyIndex = 67, HidCode = 0x31 },
            KeyDef.Gap(),
            new() { Label = "Del", Class = "accent-nav small-legend", KeyIndex = 119, HidCode = 0x4c },
            new() { Label = "End", Class = "accent-nav small-legend" },
            new() { Label = "PgDn", Class = "accent-nav small-legend", KeyIndex = 121, HidCode = 0x4e },
            KeyDef.Gap(),
            new() { Label = "7", Class = "accent-nav", KeyIndex = 50, HidCode = 0x5f },
            new() { Label = "8", Class = "accent-nav", KeyIndex = 51, HidCode = 0x60 },
            new() { Label = "9", Class = "accent-nav", KeyIndex = 52, HidCode = 0x61 },
            new() { Label = "+", Class = "accent-nav h-2", KeyIndex = 123, HidCode = 0x57 },
        ],

        // Caps row
        [
            new() { Label = "Caps", Class = "w-1_75 small-legend", KeyIndex = 55, HidCode = 0x39 },
            new() { Label = "A", KeyIndex = 56, HidCode = 0x04 }, new() { Label = "S", KeyIndex = 57, HidCode = 0x16 },
            new() { Label = "D", KeyIndex = 58, HidCode = 0x07 }, new() { Label = "F", KeyIndex = 59, HidCode = 0x09 },
            new() { Label = "G", KeyIndex = 60, HidCode = 0x0a }, new() { Label = "H", KeyIndex = 61, HidCode = 0x0b },
            new() { Label = "J", KeyIndex = 62, HidCode = 0x0d }, new() { Label = "K", KeyIndex = 63, HidCode = 0x0e },
            new() { Label = "L", KeyIndex = 64, HidCode = 0x0f }, new() { Label = ";", KeyIndex = 65, HidCode = 0x33 },
            new() { Label = "'", KeyIndex = 66, HidCode = 0x34 },
            new() { Label = "Enter", Class = "w-2_25 small-legend", KeyIndex = 85, HidCode = 0x28 },
            KeyDef.Gap(),
            KeyDef.NavGap(),
            KeyDef.NavGap(),
            KeyDef.NavGap(),
            KeyDef.Gap(),
            new() { Label = "4", Class = "accent-nav", KeyIndex = 68, HidCode = 0x5c },
            new() { Label = "5", Class = "accent-nav", KeyIndex = 69, HidCode = 0x5d },
            new() { Label = "6", Class = "accent-nav", KeyIndex = 70, HidCode = 0x5e },
        ],

        // Shift row
        [
            new() { Label = "Shift", Class = "w-2_25 small-legend", KeyIndex = 73, HidCode = 0xe1 },
            new() { Label = "Z", KeyIndex = 74, HidCode = 0x1d }, new() { Label = "X", KeyIndex = 75, HidCode = 0x1b },
            new() { Label = "C", KeyIndex = 76, HidCode = 0x06 }, new() { Label = "V", KeyIndex = 77, HidCode = 0x19 },
            new() { Label = "B", KeyIndex = 78, HidCode = 0x05 }, new() { Label = "N", KeyIndex = 79, HidCode = 0x11 },
            new() { Label = "M", KeyIndex = 80, HidCode = 0x10 }, new() { Label = ",", KeyIndex = 81, HidCode = 0x36 },
            new() { Label = ".", KeyIndex = 82, HidCode = 0x37 }, new() { Label = "/", KeyIndex = 83, HidCode = 0x38 },
            new() { Label = "Shift", Class = "w-2_75 small-legend", KeyIndex = 84, HidCode = 0xe5 },
            KeyDef.Gap(),
            KeyDef.NavGap(),
            new() { Label = "↑", Class = "accent-nav", KeyIndex = 101, HidCode = 0x52 },
            KeyDef.NavGap(),
            KeyDef.Gap(),
            new() { Label = "1", Class = "accent-nav", KeyIndex = 86, HidCode = 0x59 },
            new() { Label = "2", Class = "accent-nav", KeyIndex = 87, HidCode = 0x5a },
            new() { Label = "3", Class = "accent-nav", KeyIndex = 88, HidCode = 0x5b },
            new() { Label = "Enter", Class = "accent-nav h-2 small-legend", KeyIndex = 106, HidCode = 0x58 },
        ],

        // Bottom row — Alt_R and Win_R exist physically but rgb-keyboard.xml
        // omits them (no key_index), so they stay non-remappable; their
        // standard HID codes are still set so the press animation works.
        [
            new() { Label = "Ctrl", Class = "w-1_25 small-legend", KeyIndex = 91, HidCode = 0xe0 },
            new() { Label = "Win", Class = "w-1_25 small-legend", KeyIndex = 92, HidCode = 0xe3 },
            new() { Label = "Alt", Class = "w-1_25 small-legend", KeyIndex = 93, HidCode = 0xe2 },
            new() { Label = "", Class = "w-6_25", KeyIndex = 94, HidCode = 0x2c },
            new() { Label = "Alt", Class = "w-1_25 small-legend", HidCode = 0xe6 },
            new() { Label = "Fn", Class = "w-1_25 small-legend", KeyIndex = 96 },   // 0xAF: non-standard, never in boot reports
            new() { Label = "Win", Class = "w-1_25 small-legend", HidCode = 0xe7 },
            new() { Label = "Ctrl", Class = "w-1_25 small-legend", KeyIndex = 98, HidCode = 0xe4 },
            KeyDef.Gap(),
            new() { Label = "←", Class = "accent-nav", KeyIndex = 99, HidCode = 0x50 },
            new() { Label = "↓", Class = "accent-nav", KeyIndex = 100, HidCode = 0x51 },
            new() { Label = "→", Class = "accent-nav", KeyIndex = 102, HidCode = 0x4f },
            KeyDef.Gap(),
            new() { Label = "0", Class = "w-2 accent-nav", KeyIndex = 104, HidCode = 0x62 },
            new() { Label = ".", Class = "accent-nav", KeyIndex = 105, HidCode = 0x63 },
        ],
    ];

    /// <summary>The HID usage code a remap key_index emits (the XML code
    /// attribute), or null for keys without one. The wireless remap frame
    /// restores a key's default by re-assigning it to this own code.</summary>
    public static byte? HidCodeFor(int keyIndex) =>
        Rows.SelectMany(r => r).FirstOrDefault(k => k.KeyIndex == keyIndex)?.HidCode;
}
