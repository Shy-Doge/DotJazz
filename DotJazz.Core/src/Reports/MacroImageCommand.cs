using DotJazz.Core.Utils;

namespace DotJazz.Core.Reports;

/// <summary>
/// The keyboard's whole macro table as one flash image. The vendor builds
/// the identical image for both transports (wired Macro.cs / radio
/// FUN_0042dc10) — only the block size and framing differ: the cable wraps
/// 64-byte pages in a 04 19 begin + 04 15 <page count> session, the radio
/// sends 28-byte chunks as 09 1C <index> category frames.
///
/// Image layout:
///
///   byte 0     directory — 100 × u32: LE16 record offset + 2 zero bytes;
///              FFFFFFFF marks a slot without steps below the last used
///              one; zeros follow the last used slot (the loop stops
///              there — trailing empties are not stored).
///   byte 400   one block per used slot, packed back to back:
///              [event count LE16][6 × 00], then per step a pair of
///              4-byte events: [00 00 code kind] and
///              [delay_lo delay_hi 00 50]. kind: B0 key press, 30 key
///              release, 90 mouse press, 10 mouse release (mouse codes
///              01 L / 02 R / 04 M). Delays are the pause AFTER the
///              event, clamped to ≥ 10 ms.
///   padding    zeros so the image ends on whole blocks — always leaving
///              at least one block after the data (one when it ends
///              exactly on a boundary, otherwise the partial block plus
///              one), with the AA 55 trailer as the last two bytes: the
///              firmware reads to the trailer and stops.
///
/// Caps: the radio buffer holds 0xE00 image bytes; the wired firmware
/// accepts (steps + slots) × 8 ≤ 0xA8C of macro memory.
/// </summary>
internal static class MacroImageCommand
{
    internal const int MaxMacros = 100;
    internal const int RadioBlockSize = 28;
    internal const int WiredBlockSize = 64;
    internal const int MinDelayMs = 10;

    private const int DirectoryBytes = MaxMacros * 4;
    private const int RadioImageMax = 0xE00;     // FUN_0042dc10's buffer
    private const int WiredBudgetBytes = 0xA8C;  // vendor memory limit

    /// <summary>
    /// Encode every slot (index = macro slot, null/empty = hole).
    /// Returns the padded image plus the length of the real data — the
    /// radio's last chunk declares only those bytes.
    /// </summary>
    internal static (byte[] Bytes, int DataLength) Build(IReadOnlyList<KeyboardMacro?> macros, int blockSize)
    {
        if (macros.Count > MaxMacros)
            throw new ArgumentException($"The macro table holds at most {MaxMacros} slots.");

        int last = -1, stepsTotal = 0, usedSlots = 0;
        for (int i = 0; i < macros.Count; i++)
            if (macros[i] is { IsEmpty: false } m)
            {
                last = i;
                stepsTotal += m.Steps.Count;
                usedSlots++;
            }

        if (blockSize == WiredBlockSize && (stepsTotal + usedSlots) * 8 > WiredBudgetBytes)
            throw new ArgumentException("Macros do not fit the keyboard's macro memory — delete some steps.");

        var dir = new byte[DirectoryBytes];
        using var ms = new MemoryStream();
        for (int i = 0; i <= last; i++)
        {
            int entry = i * 4;
            if (macros[i] is not { IsEmpty: false } macro)
            {
                dir[entry] = dir[entry + 1] = dir[entry + 2] = dir[entry + 3] = 0xFF;
                continue;
            }
            int offset = DirectoryBytes + (int)ms.Length;
            dir[entry] = (byte)offset;
            dir[entry + 1] = (byte)(offset >> 8);

            ushort events = (ushort)(macro.Steps.Count * 2);
            ms.WriteByte((byte)events);
            ms.WriteByte((byte)(events >> 8));
            ms.Write(new byte[6]);
            foreach (var s in macro.Steps)
            {
                CheckStep(s);
                ushort delay = Math.Max(s.DelayMs, (ushort)MinDelayMs);
                ms.Write([0, 0, s.Code, (byte)s.Kind]);
                ms.Write([(byte)delay, (byte)(delay >> 8), 0, 0x50]);
            }
        }

        int len = DirectoryBytes + (int)ms.Length;
        int blocks = len / blockSize + (len % blockSize == 0 ? 1 : 2);
        var image = new byte[blocks * blockSize];
        Buffer.BlockCopy(dir, 0, image, 0, DirectoryBytes);
        ms.GetBuffer().AsSpan(0, (int)ms.Length).CopyTo(image.AsSpan(DirectoryBytes));
        image[^2] = 0xAA;
        image[^1] = 0x55;

        if (blockSize == RadioBlockSize && image.Length > RadioImageMax)
            throw new ArgumentException("Macros do not fit the radio upload buffer — delete some steps.");
        return (image, len);
    }

    private static void CheckStep(KeyboardMacroStep s)
    {
        // Fn (0xAF) cannot be replayed; mouse buttons travel as bits.
        var ok = s.IsMouse
            ? s.Code is 0x01 or 0x02 or 0x04
            : s.Code >= 0x04 && s.Code != 0xAF;
        if (!ok)
            throw new ArgumentException($"Macro step code 0x{s.Code:x2} cannot be stored on the keyboard.");
    }
}
