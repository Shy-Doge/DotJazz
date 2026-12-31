namespace DotJazz.Core.Utils;

/// <summary>
/// In-memory shadow of the AK980's normal-layer key remap table.
///
/// The firmware stores 128 key slots (indices 0–127). Slot 0 is unused;
/// slots 1–123 correspond to physical keys identified by the key_index /
/// light_index field in rgb-keyboard.xml. Slots 124–127 are padding.
///
/// Each slot is 4 bytes: either a key assignment [page=0x02, mods,
/// HID_keycode, 0x00] or a macro trigger [page=0x06, slot, mode, count].
/// All-zero means "use default firmware behaviour" (no remap).
///
/// Protocol confirmed from USB captures:
///   slot_index   = key_index (from XML, == light_index)
///   batch_pos    = (key_index - 1) / 16    (0-based, relative within 8-packet window)
///   entry        = key_index % 16          (0-based entry within a 64-byte batch packet)
///   byte_offset  = entry * 4               (byte offset within the 64-byte batch packet)
/// </summary>
public sealed class KeyRemapTable
{
    // 128 slots × 4 bytes each
    private const int SlotCount  = 128;
    private const int SlotBytes  = 4;
    private const int TableBytes = SlotCount * SlotBytes; // 512

    private readonly byte[] _table = new byte[TableBytes];

    // ------------------------------------------------------------------ //
    //  Public API                                                          //
    // ------------------------------------------------------------------ //

    /// <summary>
    /// Remap <paramref name="keyIndex"/> to output <paramref name="hidKeycode"/>.
    /// Use <paramref name="hidKeycode"/> = 0 to clear an existing remap and
    /// restore the key's default firmware behaviour.
    /// </summary>
    /// <param name="keyIndex">
    ///   key_index from rgb-keyboard.xml (1–123). Must be a valid key index.
    /// </param>
    /// <param name="hidKeycode">
    ///   HID keyboard usage code (e.g. 0x1C = Y, 0x29 = ESC). 0 clears.
    /// </param>
    public void Set(int keyIndex, byte hidKeycode)
    {
        ValidateKeyIndex(keyIndex);
        int offset = keyIndex * SlotBytes;
        if (hidKeycode == 0)
        {
            // Clear — restore default
            _table[offset]     = 0x00;
            _table[offset + 1] = 0x00;
            _table[offset + 2] = 0x00;
            _table[offset + 3] = 0x00;
        }
        else
        {
            _table[offset]     = 0x02; // HID page: keyboard
            _table[offset + 1] = 0x00; // reserved
            _table[offset + 2] = hidKeycode;
            _table[offset + 3] = 0x00; // reserved
        }
    }

    /// <summary>
    /// Bind <paramref name="keyIndex"/> to a macro: the slot carries the
    /// keymap record [06 slot mode count] instead of a keycode. mode:
    /// 0 once, 1 repeat count times, 2 toggle, 3 while held
    /// (see MacroPlay).
    /// </summary>
    public void SetMacro(int keyIndex, byte slot, byte mode, byte count)
    {
        ValidateKeyIndex(keyIndex);
        int offset = keyIndex * SlotBytes;
        _table[offset]     = 0x06; // macro invocation
        _table[offset + 1] = slot;
        _table[offset + 2] = mode;
        _table[offset + 3] = count;
    }

    /// <summary>Clear all remaps, restoring every key to its default.</summary>
    public void Clear() => Array.Clear(_table, 0, TableBytes);

    /// <summary>All non-default slots as (key_index, raw record bytes):
    /// page 02 key (mods, code), page 06 macro (slot, mode, count).</summary>
    public IEnumerable<(int KeyIndex, byte Page, byte B1, byte B2, byte B3)> Entries()
    {
        for (int i = 1; i < SlotCount; i++)
        {
            int o = i * SlotBytes;
            if (_table[o] == 0 && _table[o + 1] == 0 && _table[o + 2] == 0 && _table[o + 3] == 0)
                continue;
            yield return (i, _table[o], _table[o + 1], _table[o + 2], _table[o + 3]);
        }
    }

    /// <summary>
    /// Build the 8 × 64-byte data packets that represent the current remap
    /// table, ready to be sent over HID.
    ///
    /// The shadow table slots map directly onto the packet window:
    ///   packet[batch_pos][entry * 4 .. entry * 4 + 3]
    ///     = _table[key_index * 4 .. key_index * 4 + 3]
    /// where batch_pos = (key_index - 1) / 16  and  entry = key_index % 16.
    ///
    /// Equivalently, packet[b] == _table[(b*16)*4 .. ((b+1)*16)*4 - 1],
    /// i.e. each 64-byte packet is just a direct slice of the shadow table
    /// (16 slots × 4 bytes = 64 bytes), offset by 0 because slot 0 (unused)
    /// lands in packet 0 entry 0, and entry 0's byte offset is 0.
    /// </summary>
    public byte[][] BuildPackets()
    {
        const int BatchCount  = 8;
        const int PacketBytes = 64; // 16 slots × 4 bytes

        var packets = new byte[BatchCount][];
        for (int b = 0; b < BatchCount; b++)
        {
            var pkt = new byte[PacketBytes];
            Buffer.BlockCopy(_table, b * PacketBytes, pkt, 0, PacketBytes);
            packets[b] = pkt;
        }
        return packets;
    }

    // ------------------------------------------------------------------ //
    //  Helpers                                                             //
    // ------------------------------------------------------------------ //

    private static void ValidateKeyIndex(int keyIndex)
    {
        // 0 is valid for the SinoWealth matrix (Esc = led 0); the AK980's
        // xml indices start at 1 but the table has 128 slots either way.
        if (keyIndex < 0 || keyIndex > 123)
            throw new ArgumentOutOfRangeException(nameof(keyIndex),
                $"key_index must be 0–123 (got {keyIndex}).");
    }
}