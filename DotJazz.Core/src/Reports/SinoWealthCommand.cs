using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Reports;

/// <summary>
/// Block layouts for the SinoWealth "010C" family (AULA F99 etc.) — the
/// contents are identical over the cable and the radio, only the framing
/// differs (SinoWiredProtocol / SinoRadioProtocol).
///
/// Config (128 B): the live settings. Offsets verified from the vendor
/// binary and captures:
///   0x03 debounce 0-4 (→ 1-5 ms)      0x09 per-key (self-define) flag
///   0x0A effect id (0 off, 0x15 self-define)
///   0x0B colour group (20 + n)         0x18 sleep, 30-second units
///   0x3A+2(n-1) effect n: brightness 0-4, bit 7 reverses (effects 11/15/16)
///   0x3B+2(n-1) effect n: speed 0-4 in the high nibble, palette slot 0-6
///       or 7 = "colourful" (random hue) in the low nibble
///   0x7E..0x7F trailer 5A A5
/// Everything not owned by us is written back exactly as read.
///
/// Palette (512 B): seven RGB colours per effect; effect n, slot s lives at
/// 21n + 3s. Trailer 5A A5 at 0x1FA.
///
/// Matrix (512 B/layer): four-byte records indexed by the light/matrix
/// number (KB.ini's [KEY] last column), 5A A5 at 0x1FE. Record types:
///   00 mods key2 key1  key (all zero DISABLES the key — not "default"!)
///   03 mode count id   macro: mode 1 = play count times, 2 = while held,
///                      4 = until a key is pressed; id = directory index
///   02 00 hi lo        consumer usage; 07 00 00 xx specials; 0D nn 00 00 Fn
/// Defaulting a key means writing its identity record [00 00 00 own-code],
/// so the cleared-keys list (each key's own HID code) matters here.
///
/// Macros (≤ 4096 B): directory of u16LE (address, size) pairs — one entry
/// per slot, contiguous bodies, addresses counted from the directory start.
/// Entry 0's address field doubles as the directory length, so the block is
/// self-describing (a zero first byte = empty). Each macro: name-length
/// byte, UTF-16LE name (≤ 30 chars), then 4-byte events
///   release&lt;&lt;7 | type&lt;&lt;4 | delay&gt;&gt;16, delay_hi, delay_lo, code
/// with types 1 key / 2 mouse button / 3 moveX / 4 moveY / 5 wheel and the
/// delay (ms) counted AFTER the event. The driver hands out at most 32
/// macro buffer ids ("no buffer id to assign" at 0x20), so 32 slots max.
/// </summary>
internal static class SinoWealthCommand
{
    internal const int ConfigSize   = 128;
    internal const int PaletteSize  = 512;
    internal const int MatrixSize   = 512;
    internal const int PerKeySize   = 384;   // three 126-byte planes, trailer at 0x17E
    internal const int PerKeyLeds   = 126;
    internal const int MacroMaxSize = 4096;
    internal const int MacroRadioBlock = 512;
    internal const int MaxMacros    = 32;

    internal const byte TrailerLo = 0x5A;
    internal const byte TrailerHi = 0xA5;

    private const int CfgEffect        = 0x0A;
    private const int CfgPerKey        = 0x09;
    private const int CfgEffectsBase   = 0x3A;
    private const int CfgTrailer       = 0x7E;
    private const int PaletteTrailer   = 0x1FA;
    private const int MatrixTrailer    = 0x1FE;
    private const int Colorful         = 7;

    // System fields (docs/sino-protocol.md). Debounce and sleep are
    // binary-derived AND cross-checked on a real F87 Pro; the ‡ ones are
    // binary-derived only — never yet seen change behaviour on hardware.
    internal const int CfgDebounce    = 0x03;   // 0–4 → 1–5 ms
    internal const int CfgWinLock     = 0x0F;   // ‡ nonzero = Win key locked
    internal const int CfgSleep       = 0x18;   // 30-second units, 0 = never
    internal const int CfgSystemMode  = 0x1B;   // ‡ 0 Win 1 Android 2 Mac 3 iOS
    internal const int CfgResetFlag   = 0x38;   // ‡ write FF FF → factory reset
    internal const int CfgPerKeyBrightness = 0x75; // ‡ self-define brightness 0–4 (colour group 0)

    /// <summary>Vendor effects that ignore the colour byte (fixed-rainbow ones).</summary>
    private static bool UsesColor(byte effectId)
        => effectId is not (3 or 15 or 16);

    private static bool Reversible(byte effectId)
        => effectId is 11 or 15 or 16;

    /// <summary>
    /// Apply an RGBConfig onto live config + palette blocks (read first —
    /// everything we don't own is preserved).
    /// </summary>
    internal static void ApplyRgb(byte[] config, byte[] palette, RgbConfig rgb)
    {
        if (config.Length < ConfigSize || palette.Length < PaletteSize)
            throw new ArgumentException("Config/palette blocks too short — bad read.");

        byte id = RgbConfig.GetEffectCode(rgb.Effect, CommunicationFormat.SinoWealth)
            ?? throw new NotSupportedException($"Effect {rgb.Effect} has no code on this keyboard.");

        config[CfgEffect] = id;
        config[CfgPerKey] = id == 0x15 ? (byte)1 : (byte)0;
        if (id == 0) return;   // LED off: per-effect params stay as they are

        // Brightness: the family exposes five steps (0 %..100 %); the repo's
        // "full" sixth step collapses onto the top one.
        byte bri = (byte)Math.Min((int)rgb.Brightness, 4);
        // Self-define has its own brightness byte ‡ (config 0x75, colour group 0)
        // — the per-effect pair below exists too but the firmware reads this one.
        if (id == 0x15) config[CfgPerKeyBrightness] = bri;
        if (Reversible(id) && rgb.Direction == Direction.RightToLeft)
            bri |= 0x80;

        int at = CfgEffectsBase + 2 * (id - 1);
        config[at] = bri;

        byte speed = (byte)(4 - Math.Min((int)rgb.Speed, 4));   // family scale: 4 = fastest
        byte slot = (byte)(config[at + 1] & 0x07);
        if (UsesColor(id))
        {
            if (rgb.Color.IsRainbow)
            {
                slot = Colorful;    // random hue per key
            }
            else
            {
                slot = 0;
                int p = 21 * id;    // palette row of this effect, slot 0
                palette[p]     = rgb.Color.R;
                palette[p + 1] = rgb.Color.G;
                palette[p + 2] = rgb.Color.B;
            }
        }
        config[at + 1] = (byte)((speed << 4) | slot);
    }

    /// <summary>
    /// Patch a freshly-read layer-0 matrix with the remap table. Table
    /// records [02 00 code 00] become [00 00 00 code] (byte 3 = the key's
    /// output usage), macro triggers [06 slot mode count] become
    /// [03 mode count id]. Cleared keys get their identity record back.
    /// Untouched slots keep whatever the board returned.
    /// </summary>
    internal static void ApplyRemaps(
        byte[] layer,
        KeyRemapTable table,
        IReadOnlyCollection<(int KeyIndex, byte OwnCode)>? cleared)
    {
        if (layer.Length < MatrixSize)
            throw new ArgumentException("Matrix layer too short — bad read.", nameof(layer));

        foreach (var (keyIndex, page, b1, b2, b3) in table.Entries())
        {
            int o = keyIndex * 4;
            if (o + 3 >= MatrixSize) continue;   // slot 127 sits on the trailer — leave it
            if (page == 0x02)      // key assignment
            {
                // b1 = modifiers (the repo table never sets them), b2 = HID code.
                layer[o] = 0x00;
                layer[o + 1] = b1;
                layer[o + 2] = 0x00;
                layer[o + 3] = b2;
            }
            else if (page == 0x06) // macro trigger: [06 slot mode count]
            {
                var (mode, count) = b2 switch
                {
                    (byte)MacroPlay.Repeat    => (1, b3),
                    (byte)MacroPlay.WhileHeld => (2, (byte)0),
                    // The family has no toggle mode — play once per press.
                    _                         => (1, (byte)0),
                };
                layer[o] = 0x03;
                layer[o + 1] = (byte)mode;
                layer[o + 2] = (byte)count;
                layer[o + 3] = b1;   // directory index = macro slot
            }
        }

        foreach (var (keyIndex, ownCode) in cleared ?? Array.Empty<(int, byte)>())
        {
            int o = keyIndex * 4;
            if (o + 3 >= MatrixSize) continue;
            layer[o] = 0x00;
            layer[o + 1] = 0x00;
            layer[o + 2] = 0x00;
            layer[o + 3] = ownCode;  // identity = factory behaviour
        }

        // The board may never have sent these bytes: a hardware-verified
        // matrix read declares 36 of 37 packets and omits the unused end
        // WITH its trailer — we write the full 512 back, so seal it.
        layer[MatrixTrailer] = TrailerLo;
        layer[MatrixTrailer + 1] = TrailerHi;
    }

    /// <summary>
    /// Encode the whole macro table (index = directory slot; null/empty
    /// slots emit an empty body so the ids stay aligned with the matrix
    /// triggers). Result is padded to whole 512-byte radio blocks; the
    /// wired write may use any length, padding is harmless.
    /// </summary>
    internal static byte[] BuildMacroImage(IReadOnlyList<KeyboardMacro?> macros)
    {
        if (macros.Count > MaxMacros)
            throw new ArgumentException($"The keyboard stores at most {MaxMacros} macros.");

        int last = -1;
        for (int i = 0; i < macros.Count; i++)
            if (macros[i] is { IsEmpty: false }) last = i;

        if (last < 0)
            return new byte[MacroRadioBlock];   // empty table = one zero block

        var bodies = new List<byte[]>();
        for (int i = 0; i <= last; i++)
            bodies.Add(EncodeMacro(macros[i]));

        int directory = bodies.Count * 4;
        int total = directory + bodies.Sum(b => b.Length);
        if (total > MacroMaxSize)
            throw new ArgumentException(
                $"Macros need {total} bytes, the keyboard holds {MacroMaxSize}.");

        var image = new byte[(total + MacroRadioBlock - 1) / MacroRadioBlock * MacroRadioBlock];
        int at = directory;
        for (int i = 0; i < bodies.Count; i++)
        {
            image[i * 4]     = (byte)at;
            image[i * 4 + 1] = (byte)(at >> 8);
            image[i * 4 + 2] = (byte)bodies[i].Length;
            image[i * 4 + 3] = (byte)(bodies[i].Length >> 8);
            bodies[i].CopyTo(image, at);
            at += bodies[i].Length;
        }
        return image;
    }

    private static byte[] EncodeMacro(KeyboardMacro? macro)
    {
        if (macro is null || macro.IsEmpty)
            return new byte[1];   // name length 0, no events

        var name = macro.Name.Length > 30 ? macro.Name[..30] : macro.Name;
        var body = new byte[1 + name.Length * 2 + macro.Steps.Count * 4];
        body[0] = (byte)(name.Length * 2);
        for (int i = 0; i < name.Length; i++)
        {
            ushort c = name[i];
            body[1 + i * 2] = (byte)c;
            body[2 + i * 2] = (byte)(c >> 8);
        }

        int at = 1 + name.Length * 2;
        foreach (var s in macro.Steps)
        {
            if (!s.IsValid())
                throw new ArgumentException($"Macro step code 0x{s.Code:x2} cannot be stored on the keyboard.");
            byte type = (byte)(s.IsMouse ? 2 : 1);
            bool release = s.Kind is MacroStepKind.KeyUp or MacroStepKind.MouseUp;
            int delay = Math.Min((int)s.DelayMs, 0xFFFFF);
            body[at]     = (byte)((release ? 0x80 : 0) | (type << 4) | (delay >> 16));
            body[at + 1] = (byte)(delay >> 8);
            body[at + 2] = (byte)delay;
            body[at + 3] = s.Code;
            at += 4;
        }
        return body;
    }

    /// <summary>Sanity: trailer present where the family puts it.</summary>
    internal static bool ConfigLooksValid(byte[] cfg)
        => cfg.Length >= ConfigSize
           && cfg[CfgTrailer] == TrailerLo && cfg[CfgTrailer + 1] == TrailerHi
           && cfg[CfgEffect] <= 0x15;

    internal static void SealConfig(byte[] cfg)
    {
        cfg[CfgTrailer] = TrailerLo;
        cfg[CfgTrailer + 1] = TrailerHi;
    }

    internal static void SealPalette(byte[] palette)
    {
        palette[PaletteTrailer] = TrailerLo;
        palette[PaletteTrailer + 1] = TrailerHi;
    }

    // ── Per-key colours (self-define) ──────────────────────────────────────
    //
    // Three planes of 126 bytes — red at 0x000, green at 0x07E, blue at
    // 0x0FC — indexed by the key's matrix number (KB.ini's K# led index,
    // the same numbering as the key matrix). Board shows the planes when
    // config effect = 0x15 and the 0x09 flag is set. A real board answers
    // reads 27-packets-short: the unused end and the trailer are simply
    // left out, so reads arrive zero-tailed and writes re-seal.

    private const int PerKeyGreen   = 0x07E;
    private const int PerKeyBlue    = 0x0FC;
    private const int PerKeyTrailer = 0x17E;

    /// <summary>led → packed 0xRRGGBB (absent = off) into a fresh block.</summary>
    internal static byte[] BuildPerKeyPlane(IReadOnlyDictionary<int, int> colors)
    {
        var block = new byte[PerKeySize];
        foreach (var (led, rgb) in colors)
        {
            if (led is < 0 or >= PerKeyLeds) continue;
            block[led] = (byte)(rgb >> 16);
            block[PerKeyGreen + led] = (byte)(rgb >> 8);
            block[PerKeyBlue + led] = (byte)rgb;
        }
        SealPerKey(block);
        return block;
    }

    /// <summary>Block → led → packed 0xRRGGBB, black keys skipped.</summary>
    internal static Dictionary<int, int> ParsePerKeyPlane(byte[] block)
    {
        var colors = new Dictionary<int, int>();
        if (block.Length < PerKeyBlue + PerKeyLeds)
            throw new ArgumentException("Per-key block too short — bad read.");
        for (int led = 0; led < PerKeyLeds; led++)
        {
            int r = block[led], g = block[PerKeyGreen + led], b = block[PerKeyBlue + led];
            if ((r | g | b) != 0) colors[led] = (r << 16) | (g << 8) | b;
        }
        return colors;
    }

    internal static void SealPerKey(byte[] block)
    {
        block[PerKeyTrailer] = TrailerLo;
        block[PerKeyTrailer + 1] = TrailerHi;
    }
}
