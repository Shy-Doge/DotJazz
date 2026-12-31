namespace DotJazz.Core.Enums;

[Flags]
public enum KeyboardFeatures : long
{
    None = 0,
    Rgb = 0b1,
    TimeSync = 0b10,
    GifUpload = 0b100,
    ResponseLevel = 1 << 3,
    SleepTimer = 1 << 4,
    KeyRemap = 1 << 5,
    Battery = 1 << 6,
    Macros = 1 << 7,
    /// <summary>Debounce step (SinoWealth config byte 0x03, 0–4 → 1–5 ms).</summary>
    Debounce = 1 << 8,
    /// <summary>Fn layer momentary-vs-toggle (AK980 system frame).</summary>
    FnSwitch = 1 << 9,
    /// <summary>OS-shortcut guards: disable Win / Alt+Tab / Alt+F4
    /// (AK980 system frame, vendor checkboxes).</summary>
    SystemToggles = 1 << 10,
    /// <summary>Host-OS selection Windows/Android/Mac/iOS (SinoWealth
    /// config 0x1B — binary-derived, unconfirmed on hardware).</summary>
    SystemMode = 1 << 11,
    /// <summary>Windows-key lock (SinoWealth config 0x0F — binary-derived,
    /// unconfirmed on hardware).</summary>
    WinLock = 1 << 12,
    /// <summary>Factory reset (SinoWealth config 0x38/0x39 = FF FF —
    /// binary-derived, unconfirmed on hardware).</summary>
    FactoryReset = 1 << 13,
}
