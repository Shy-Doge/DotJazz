namespace DotJazz.Core.Utils;

/// <summary>
/// Keyboard macro model — the AK980's on-board macro table.
///
/// Macros live on the keyboard as one flash image (a directory of record
/// offsets + packed event blocks, see MacroImageCommand). There is no
/// read-back: the studio shadows what it wrote, like the key remap table.
/// Names are studio-local — the wire has none (the vendor keeps them in
/// its own config database), so they only survive via browser settings.
///
/// A macro is triggered through a keymap slot: the same 4-byte table
/// entry remaps use carries [06 slot mode count] instead of
/// [02 mods code 00] — see KeyRemapTable.SetMacro.
/// </summary>
public enum MacroStepKind : byte
{
    KeyDown = 0xB0,
    KeyUp = 0x30,
    MouseDown = 0x90,
    MouseUp = 0x10,
}

/// <summary>
/// One macro step: press or release a key (HID usage, modifiers as
/// E0–E7) or a mouse button (bit 01 L / 02 R / 04 M), then wait
/// DelayMs. The wire clamps pauses up to a 10 ms minimum.
/// </summary>
public readonly record struct KeyboardMacroStep(MacroStepKind Kind, byte Code, ushort DelayMs)
{
    public bool IsMouse => Kind is MacroStepKind.MouseDown or MacroStepKind.MouseUp;

    /// <summary>Wire validity: Fn (0xAF) cannot be replayed, and mouse
    /// buttons travel as bits 01 L / 02 R / 04 M.</summary>
    public bool IsValid() => IsMouse
        ? Code is 0x01 or 0x02 or 0x04
        : Code >= 0x04 && Code != 0xAF;
}

/// <summary>A macro slot's content. Name is display-only (never sent).</summary>
public sealed record KeyboardMacro(string Name, IReadOnlyList<KeyboardMacroStep> Steps)
{
    public bool IsEmpty => Steps.Count == 0;
}

/// <summary>How a bound key replays a macro (keymap entry byte 6).</summary>
public enum MacroPlay : byte
{
    /// <summary>Play once per key press.</summary>
    Once = 0,
    /// <summary>Play Count times (1–255) per press.</summary>
    Repeat = 1,
    /// <summary>Press starts the loop, a second press stops it.</summary>
    Toggle = 2,
    /// <summary>Loops while the key is held.</summary>
    WhileHeld = 3,
}
