using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Reports;

internal static class RemapKeyCommand 
{
    internal const byte CmdByte  = 0x11;
    internal const byte CmdByte9 = 0x09;

    /// <summary>
    /// Sends a full normal-layer key remap table to the keyboard.
    ///
    ///   1. START     [04 18 00 ×63]                             + ACK
    ///   2. CMD       [04 11 00 00 00 00 00 00 09 00 ×55]        + ACK
    ///                byte[8] = 0x09 — fixed starting absolute batch index
    ///   3. DATA ×8   8 × 64-byte packets, no 0x04 prefix, no ACK
    ///                Each packet covers 16 key slots (4 bytes each).
    ///                Slot layout: [page=0x02, 0x00, HID_keycode, 0x00]
    ///                All-zero slot = use firmware default (no remap).
    ///                Slot index mapping from rgb-keyboard.xml:
    ///                  batch_pos   = (key_index - 1) / 16
    ///                  entry       = key_index % 16
    ///                  byte_offset = entry * 4
    ///   4. TERMINATOR 64-byte zero packet with 0xAA 0x55 at bytes [62][63]
    ///   5. SAVE      [04 02 00 ×63]                             + ACK
    ///   6. FINISH    [04 F0 00 ×63]                             + ACK
    ///
    /// The firmware echoes the complete current remap table in every write,
    /// so <paramref name="table"/> must contain ALL remaps (not just the
    /// changed key). Use <see cref="KeyRemapTable"/> to manage the shadow.
    /// </summary>
    internal static byte[] BuildTerminator()
    {
        var buf = new byte[65];
        buf[63] = 0xAA;
        buf[64] = 0x55;
        return buf;
    }
}