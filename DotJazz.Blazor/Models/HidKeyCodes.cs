namespace DotJazz.Blazor.Models;

/// <summary>
/// USB HID Usage Tables, Keyboard/Keypad page (0x07) — the byte values
/// KeyRemapTable.Set(keyIndex, hidCode) expects for `hidCode`. This is the
/// standard spec table, not device-specific, so it doesn't depend on any
/// Ajazz-specific file.
/// </summary>
public static class HidKeycodes
{
    public static readonly (string Name, byte Code)[] All =
    [
        ("A", 0x04), ("B", 0x05), ("C", 0x06), ("D", 0x07), ("E", 0x08), ("F", 0x09),
        ("G", 0x0A), ("H", 0x0B), ("I", 0x0C), ("J", 0x0D), ("K", 0x0E), ("L", 0x0F),
        ("M", 0x10), ("N", 0x11), ("O", 0x12), ("P", 0x13), ("Q", 0x14), ("R", 0x15),
        ("S", 0x16), ("T", 0x17), ("U", 0x18), ("V", 0x19), ("W", 0x1A), ("X", 0x1B),
        ("Y", 0x1C), ("Z", 0x1D),
        ("1", 0x1E), ("2", 0x1F), ("3", 0x20), ("4", 0x21), ("5", 0x22),
        ("6", 0x23), ("7", 0x24), ("8", 0x25), ("9", 0x26), ("0", 0x27),
        ("Enter", 0x28), ("Escape", 0x29), ("Backspace", 0x2A), ("Tab", 0x2B), ("Space", 0x2C),
        ("- _", 0x2D), ("= +", 0x2E), ("[ {", 0x2F), ("] }", 0x30), ("\\ |", 0x31),
        ("; :", 0x33), ("' \"", 0x34), ("` ~", 0x35), (", <", 0x36), (". >", 0x37), ("/ ?", 0x38),
        ("Caps Lock", 0x39),
        ("F1", 0x3A), ("F2", 0x3B), ("F3", 0x3C), ("F4", 0x3D), ("F5", 0x3E), ("F6", 0x3F),
        ("F7", 0x40), ("F8", 0x41), ("F9", 0x42), ("F10", 0x43), ("F11", 0x44), ("F12", 0x45),
        ("Print Screen", 0x46), ("Scroll Lock", 0x47), ("Pause", 0x48),
        ("Insert", 0x49), ("Home", 0x4A), ("Page Up", 0x4B), ("Delete", 0x4C), ("End", 0x4D), ("Page Down", 0x4E),
        ("Right Arrow", 0x4F), ("Left Arrow", 0x50), ("Down Arrow", 0x51), ("Up Arrow", 0x52),
        ("Num Lock", 0x53), ("Keypad /", 0x54), ("Keypad *", 0x55), ("Keypad -", 0x56), ("Keypad +", 0x57),
        ("Keypad Enter", 0x58),
        ("Keypad 1", 0x59), ("Keypad 2", 0x5A), ("Keypad 3", 0x5B), ("Keypad 4", 0x5C), ("Keypad 5", 0x5D),
        ("Keypad 6", 0x5E), ("Keypad 7", 0x5F), ("Keypad 8", 0x60), ("Keypad 9", 0x61), ("Keypad 0", 0x62),
        ("Keypad .", 0x63),
        ("Application (Menu)", 0x65),
        ("Left Ctrl", 0xE0), ("Left Shift", 0xE1), ("Left Alt", 0xE2), ("Left GUI (Win)", 0xE3),
        ("Right Ctrl", 0xE4), ("Right Shift", 0xE5), ("Right Alt", 0xE6), ("Right GUI (Win)", 0xE7),

        // Common "disabled" sentinel some vendor tools use — remove if your
        // firmware uses a different convention for "no output".
        ("(Disabled)", 0x00),
    ];
}