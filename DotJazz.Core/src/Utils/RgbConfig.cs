using Tomlyn.Model;

namespace DotJazz.Core.Utils;

public enum Brightness : byte
{
    Lowest = 0,
    Low = 1,
    Medium = 2,
    High = 3,
    Highest = 4,
    Full = 5,
}

public enum Speed : byte
{
    Fastest = 0,
    Fast = 1,
    Medium = 2,
    Slow = 3,
    Slower = 4,
    Slowest = 5,
}

public enum Direction : byte
{
    LeftToRight = 0,
    RightToLeft = 1,
}

public enum Effect
{
    Static,
    // AK820
    Corrugated, Cloud, Serpentine, Spectrum, Breath, Reaction, Ripples,
    Traverse, Stars, Flowers, Roll, Wave, Cartoon, Rain, Scan, Surmount, Speed,
    // AK35i / F75Max
    Glittering, Falling, Colourful, Outward, Scrolling, Rolling, Rotating,
    Explode, Launch, Flowing, Pulsating, Tilt, Shuttle,
    // AK980
    // Spectrum, Breath, Ripples, Glittering, Falling, Colourful, Outward, Scrolling,
    // Rolling, Rotating, Explode, Launch, Flowing, Pulsating

    // Confirmed against the vendor effect list, which turns out to be ordered by
    // wire code: 1 Static … 19 Shuttle, 20 LED Off. SingleOn/SingleOff fill the
    // Standard gaps at 2 and 3 — dark board with one key lighting on press and
    // fading out, and its inverse. LED Off is a real blank mode, not brightness 0.
    SingleOn, SingleOff, LedOff,
    // Direct (AK820) skips code 6. No vendor list for that family, so it stays a
    // probe; the number in the name is the wire code.
    Test6,

    // SinoWealth "010C" family (AULA F99 etc.) — names from the vendor's own
    // effect table (KB.ini LedOpt → text.xml). Codes in GetEffectCode.
    FlashAway,     // vendor "Flash_away": press-flash spreading along a row
    RetroSnake,    // vendor "Retro_snake"
    NeonStream,    // vendor "Neon_stream"
    Windmill,      // vendor "Rotating windmill"
    Waterfall,     // vendor "Colorful waterfall"
    Blossoming,    // vendor "Blossoming"
    SelfDefine,    // vendor "Self-define": one colour per key (see PerKey)
}

/// <summary>Parsed color: either an RGB triplet or "rainbow".</summary>
public readonly struct Color : IEquatable<Color>
{
    public bool IsRainbow { get; }
    public byte R { get; }
    public byte G { get; }
    public byte B { get; }

    public static Color White => new(255, 255, 255);
    public static Color Rainbow => new(true);

    private Color(bool rainbow) { IsRainbow = rainbow; }
    public Color(byte r, byte g, byte b) { R = r; G = g; B = b; }

    public static Color Parse(string s)
    {
        if (s.Equals("rainbow", StringComparison.OrdinalIgnoreCase))
            return Rainbow;

        if (s.StartsWith('#') && s.Length == 7)
        {
            var r = Convert.ToByte(s[1..3], 16);
            var g = Convert.ToByte(s[3..5], 16);
            var b = Convert.ToByte(s[5..7], 16);
            return new Color(r, g, b);
        }
        throw new FormatException($"Invalid color string: {s}");
    }

    public bool Equals(Color other) => IsRainbow == other.IsRainbow && R == other.R && G == other.G && B == other.B;
    public override bool Equals(object? obj) => obj is Color c && Equals(c);
    public override int GetHashCode() => HashCode.Combine(IsRainbow, R, G, B);
}

/// <summary>Full RGB configuration for one keyboard.</summary>
public sealed class RgbConfig : IEquatable<RgbConfig>
{
    public Color Color { get; set; } = Color.White;
    public Effect Effect { get; set; } = Effect.Static;
    public Speed Speed { get; set; } = Speed.Medium;
    public Brightness Brightness { get; set; } = Brightness.Highest;
    public Direction Direction { get; set; } = Direction.LeftToRight;

    /// <summary>
    /// SinoWealth self-define: the 384-byte three-plane colour block
    /// (SinoWealthCommand.BuildPerKeyPlane) for Effect.SelfDefine. RgbConfig
    /// stays the single carrier into SendSinoRgbAsync; equality ignores it
    /// (the studio re-sends the paint on every click anyway).
    /// </summary>
    public byte[]? PerKey { get; set; }

    public static RgbConfig FromToml(TomlTable table)
    {
        var cfg = new RgbConfig();

        if (table.TryGetValue("color", out var color))
            cfg.Color = Color.Parse(color!.ToString()!);

        if (table.TryGetValue("effect", out var effect))
            cfg.Effect = ParseEnum<Effect>(effect!.ToString()!);

        if (table.TryGetValue("speed", out var speed))
            cfg.Speed = ParseEnum<Speed>(speed!.ToString()!);

        if (table.TryGetValue("brightness", out var brightness))
            cfg.Brightness = ParseEnum<Brightness>(brightness!.ToString()!);

        if (table.TryGetValue("direction", out var direction))
            cfg.Direction = ParseEnum<Direction>(direction!.ToString()!);

        return cfg;
    }

    private static T ParseEnum<T>(string s) where T : struct, Enum
    {
        // convert snake_case → PascalCase
        var pascal = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(
            s.Replace('_', ' ')).Replace(" ", "");
        return Enum.Parse<T>(pascal, ignoreCase: true);
    }

    /// <summary>Write all RGB fields into a 65-byte HID buffer for the given keyboard kind.</summary>
    public void WriteToKeyboardFormat(Keyboards.CommunicationFormat format, byte[] buf)
    {
        WriteColor(format, buf);
        WriteEffect(format, buf);
        WriteBrightness(format, buf);
        WriteSpeed(format, buf);
        WriteDirection(format, buf);
    }

    private void WriteColor(Keyboards.CommunicationFormat format, byte[] buf)
    {
        if (format == Keyboards.CommunicationFormat.Direct)
        {
            if (Color.IsRainbow) buf[13] = 0x01;
            else { buf[14] = Color.R; buf[15] = Color.G; buf[16] = Color.B; }
        }
        else
        {
            // Standard (AK980 wired): the vendor's own RGB page builder
            // (Ghidra FUN_0042b0a0, from t_light_data) writes the DB's
            // `colorful` column at report byte 9 — the hue animation every
            // effect understands ("RGB color" in the vendor picker: Rolling
            // + colorful = rainbow left→right). The RGB triple rides along
            // (the vendor sends the row's colour_value) but the board
            // ignores it while the flag is set.
            if (Color.IsRainbow) buf[9] = 0x01;
            buf[2] = Color.R; buf[3] = Color.G; buf[4] = Color.B;
        }
    }

    private void WriteEffect(Keyboards.CommunicationFormat format, byte[] buf)
    {
        if (GetEffectCode(Effect, format) is byte v)
            buf[format == Keyboards.CommunicationFormat.Direct ? 9 : 1] = v;
    }

    /// <summary>
    /// Wire code for an effect on the given protocol, or null when the format
    /// can't encode it (the UI uses this to hide unsupported effect choices).
    /// </summary>
    public static byte? GetEffectCode(Effect effect, Keyboards.CommunicationFormat format)
    {
        if (format == Keyboards.CommunicationFormat.Direct)
            return effect switch
            {
                Effect.Static => 5, Effect.Corrugated => 1, Effect.Cloud => 2,
                Effect.Serpentine => 3, Effect.Spectrum => 4, Effect.Breath => 5,
                Effect.Reaction => 7, Effect.Ripples => 8, Effect.Traverse => 9,
                Effect.Stars => 10, Effect.Flowers => 11, Effect.Roll => 12,
                Effect.Wave => 13, Effect.Cartoon => 14, Effect.Rain => 15,
                Effect.Scan => 16, Effect.Surmount => 17, Effect.Speed => 18,
                Effect.Test6 => 6,
                _ => null,
            };

        // SinoWealth "010C" family — hardware effect ids from the vendor
        // config (KB.ini LedOpt + text.xml names). The F99's firmware lacks
        // ids 6/9/14/18 (KB.ini LedMask 0x22120), so they stay unlisted here.
        // "Wave" reappears as the family's Sine wave, "Spectrum" as its
        // hardware Rainbow; Static/Breath/Ripples/Stars/Reaction/Rain keep
        // their meaning. Code 0 is the real LED-off mode.
        if (format == Keyboards.CommunicationFormat.SinoWealth)
            return effect switch
            {
                Effect.LedOff      => 0,
                Effect.Static      => 1,   // Fixed_on
                Effect.Breath      => 2,   // Respire
                Effect.Spectrum    => 3,   // Rainbow
                Effect.FlashAway   => 4,   // Flash_away
                Effect.Rain        => 5,   // Raindrops
                Effect.Ripples     => 7,   // Ripples_shining
                Effect.Stars       => 8,   // Stars_twinkle
                Effect.RetroSnake  => 10,  // Retro_snake
                Effect.NeonStream  => 11,  // Neon_stream
                Effect.Reaction    => 12,  // Reaction
                Effect.Wave        => 13,  // Sine_wave
                Effect.Windmill    => 15,  // Rotating windmill
                Effect.Waterfall   => 16,  // Colorful waterfall
                Effect.Blossoming  => 17,  // Blossoming
                Effect.SelfDefine  => 0x15, // 21: per-key colours (config 09=1 + the block)
                _ => null,
            };

        return effect switch
        {
            Effect.Static => 1, Effect.SingleOn => 2, Effect.SingleOff => 3,
            Effect.Glittering => 4, Effect.Falling => 5,
            Effect.Colourful => 6, Effect.Breath => 7, Effect.Spectrum => 8,
            Effect.Outward => 9, Effect.Scrolling => 10, Effect.Rolling => 11,
            Effect.Rotating => 12, Effect.Explode => 13, Effect.Launch => 14,
            Effect.Ripples => 15, Effect.Flowing => 16, Effect.Pulsating => 17,
            Effect.Tilt => 18, Effect.Shuttle => 19, Effect.LedOff => 20,
            _ => null,
        };
    }

    private void WriteBrightness(Keyboards.CommunicationFormat format, byte[] buf)
    {
        buf[10] = (byte)Brightness;
    }

    private void WriteSpeed(Keyboards.CommunicationFormat format, byte[] buf)
    {
        if (format == Keyboards.CommunicationFormat.Direct)
            buf[11] = (byte)Speed;
        else
            buf[11] = (byte)(5 - (byte)Speed);
    }

    private void WriteDirection(Keyboards.CommunicationFormat format, byte[] buf)
    {
        buf[12] = (byte)Direction;
    }

    public bool Equals(RgbConfig? other) =>
        other is not null &&
        Color.Equals(other.Color) && Effect == other.Effect &&
        Speed == other.Speed && Brightness == other.Brightness &&
        Direction == other.Direction;

    public override bool Equals(object? obj) => Equals(obj as RgbConfig);
    public override int GetHashCode() => HashCode.Combine(Color, Effect, Speed, Brightness, Direction);
}
