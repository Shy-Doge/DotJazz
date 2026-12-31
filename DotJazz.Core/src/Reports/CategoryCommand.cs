using DotJazz.Core.Enums;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Reports;

/// <summary>
/// Frame builders for the vendor's 2.4 G "category" protocol — the command
/// set the driver app uses when the device is on the radio (reversed from
/// DeviceDriver.exe: every frame goes through one helper, FUN_0044f5f0,
/// which sums the request bytes into buffer byte 32 and writes 33 bytes;
/// the keyboard answers echoing command bytes 1..3). It is entirely
/// separate from the wired 04-protocol: same settings, different frames,
/// and the reply must arrive on the 33-byte interface (see
/// Ak980Wireless.OpenAuxStreamAsync). The stream layer adds the checksum.
///
/// Known frame set (byte 0 = report ID 0, magic 55 AA = bytes 18/19):
///   05 01            status query (polled every 3 s)
///   05 10            RGB apply: 4=mode, 5..7=color, 12=colorful, 13=bri,
///                    14=speed, 15=direction (see BuildRgb)
///   05 10 <n>        light-mode combo (FUN_004349f0, byte 4 = +0x808)
///   07 10            system: byte 5 = 1, 9 = fn switch, 10 = sleep, 12 = response level
///   09 1C <idx>      macro table upload: 28-byte image chunks (see
///                    BuildMacroChunk; image format in MacroImageCommand)
///   0B 1C            per-key color table (16 bytes from byte 7)
///   0C 10            time sync (see BuildTimeSync)
///   0F               apply/commit — sent after settings, 2.4 G only
///   03/0d 04 <idx>   per-key assignment record (see BuildKeyAssign)
///   10/12 1C + idx   LCD image chunks (28 B each, terminator 10/12 10)
///   14 1C/18/10      GIF page chunks
///   20 01            battery
/// </summary>
internal static class CategoryCommand
{
    /// <summary>Frames carrying it: 05 01, 05 10, 07 10, 0C 10. Absent from
    /// 0F, 0B 1C and the battery query (verified live).</summary>
    private static void StampMagic(byte[] buf)
    {
        buf[18] = 0xAA;
        buf[19] = 0x55;
    }

    /// <summary>
    /// RGB apply (FUN_0042b240): byte 4 = effect code, bytes 5..7 = the
    /// 24-bit color_value (RGB byte order assumed from the wired payload —
    /// unverified), byte 12 = colorful flag, 13 = brightness, 14 = speed,
    /// 15 = direction, magic 55 AA at 18/19. Fields come from the driver's
    /// t_light_data row for the mode (SELECT * FROM t_light_data WHERE
    /// profile=1 AND mode=?); code 0 (LED off) sends no color. Omitting
    /// the color leaves the board dark — the firmware applies whatever
    /// RGB the frame carries.
    /// </summary>
    internal static byte[] BuildRgb(RgbConfig rgb)
    {
        var buf = new byte[65];
        buf[1] = 0x05;
        buf[2] = 0x10;
        var code = RgbConfig.GetEffectCode(rgb.Effect, CommunicationFormat.Standard) ?? 0x01;
        buf[4] = code;
        if (code != 0x14)   // 20 = LED off: vendor fills no parameters
        {
            if (!rgb.Color.IsRainbow)
            {
                buf[5] = rgb.Color.R;
                buf[6] = rgb.Color.G;
                buf[7] = rgb.Color.B;
            }
            else buf[12] = 0x01;   // colorful
            buf[13] = (byte)rgb.Brightness;
            buf[14] = (byte)(5 - (byte)rgb.Speed);   // wire scale, as on wired Standard
            buf[15] = (byte)rgb.Direction;
        }
        StampMagic(buf);
        return buf;
    }

    /// <summary>
    /// Clock sync (FUN_00423a10): byte 5 = LCD page selection + 1 (the
    /// studio has no page picker — page 1 like the vendor default),
    /// byte 6 = 0x5A marker, then year (offset 2000), month, day, hour,
    /// minute, second and byte 14 = day of week (0 = Sunday).
    /// </summary>
    internal static byte[] BuildTimeSync(DateTime now)
    {
        var buf = new byte[65];
        buf[1] = 0x0C;
        buf[2] = 0x10;
        buf[5] = 0x01;
        buf[6] = 0x5A;
        buf[7] = (byte)(now.Year % 100);
        buf[8] = (byte)now.Month;
        buf[9] = (byte)now.Day;
        buf[10] = (byte)now.Hour;
        buf[11] = (byte)now.Minute;
        buf[12] = (byte)now.Second;
        buf[14] = (byte)now.DayOfWeek;
        StampMagic(buf);
        return buf;
    }

    /// <summary>
    /// System settings page (FUN_00414290): byte 5 = apply marker,
    /// bytes 6..8 = the vendor's System-page checkboxes (disable Alt+Tab,
    /// Alt+F4, Win), byte 9 = fn_switch (0 momentary / 1 toggle), byte 10 =
    /// sleep time, byte 12 = key response time, magic 55 AA at 18/19. The
    /// checkboxes ride this frame unchanged — the vendor fills them from
    /// three GetCheck() calls in the same builder.
    /// </summary>
    internal static byte[] BuildSystem(
        ResponseLevel level, SleepTime sleep,
        bool disableAltTab = false, bool disableAltF4 = false,
        bool disableWin = false, bool fnToggle = false)
    {
        var buf = new byte[65];
        buf[1] = 0x07;
        buf[2] = 0x10;
        buf[5] = 0x01;
        buf[6] = (byte)(disableAltTab ? 1 : 0);
        buf[7] = (byte)(disableAltF4  ? 1 : 0);
        buf[8] = (byte)(disableWin    ? 1 : 0);
        buf[9] = (byte)(fnToggle      ? 1 : 0);
        buf[10] = (byte)sleep;
        buf[12] = (byte)level;
        StampMagic(buf);
        return buf;
    }

    /// <summary>
    /// Per-key assignment (FUN_00418f80 + FUN_00417ff0): one frame writes
    /// one key's record. byte 3 = light_index of the physical key (== the
    /// key_index used by the wired slot table), bytes 4..7 = the very same
    /// 4-byte record the wired keymap table stores: type 02 key
    /// (5 = modifier bits, 6 = target HID code), type 06 macro
    /// (5 = slot, 6 = play mode, 7 = repeat count). Restoring a key's
    /// default is NOT a zero frame: the vendor re-assigns the key to its
    /// OWN hid code (identity = no remap). The layer tab picks the
    /// category: normal 0x03, Fn 0x0d. No magic on this frame.
    /// </summary>
    internal static byte[] BuildKeyAssign(int lightIndex, byte type, byte b5, byte b6, byte b7)
    {
        var buf = new byte[65];
        buf[1] = 0x03;
        buf[2] = 0x04;
        buf[3] = (byte)lightIndex;
        buf[4] = type;
        buf[5] = b5;
        buf[6] = b6;
        buf[7] = b7;
        // Key targets that are modifiers travel as modifier bits in byte 5
        // with the code byte cleared (FUN_00417ff0 type 02; `(char*)param_2
        // + 1` writes byte 5, `param_2 + 1` as undefined2* writes byte 6).
        // Sending the bit in byte 6 instead makes the board type the key
        // that usage denotes — RAlt's bit 0x40 is F7.
        if (type == 0x02 && b6 >= 0xE0 && b6 <= 0xE7)
        {
            buf[5] = (byte)(b5 | (1 << (b6 - 0xE0)));
            buf[6] = 0;
        }
        return buf;
    }

    /// <summary>
    /// Macro table upload (FUN_0042dc10): the flash image sliced into
    /// 28-byte chunks. byte 2 = 0x1C for a full chunk or the number of
    /// data bytes the FINAL chunk carries (0 when the data ends on a
    /// boundary — the padded block with the AA 55 trailer rides along
    /// anyway), byte 3 = chunk index, bytes 4..31 = image slice.
    /// </summary>
    internal static byte[] BuildMacroChunk(int chunkIndex, int dataBytes, ReadOnlySpan<byte> data)
    {
        var buf = new byte[65];
        buf[1] = 0x09;
        buf[2] = (byte)dataBytes;
        buf[3] = (byte)chunkIndex;
        data.CopyTo(buf.AsSpan(4));
        return buf;
    }

    /// <summary>Commit (FUN_00434fd0 mode-2 branch): all-zero frame with
    /// category 0x0F. The 2.4 G firmware stages settings from each command
    /// frame and writes them to flash on this one — the wireless stand-in
    /// for the wired 04 02 SAVE / 04 F0 FINISH pair.</summary>
    internal static byte[] BuildCommit()
    {
        var buf = new byte[65];
        buf[1] = 0x0F;
        return buf;
    }
}
