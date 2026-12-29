using DotJazz.Core.Enums;
using DotJazz.Core.Utils;
using Tomlyn;
using Tomlyn.Model;

namespace DotJazz.Core;

public sealed class DebugConfig
{
    public string LogLevel { get; set; } = "Debug";
    public bool LogUsbDevices { get; set; } = false;
}

public sealed class HacksConfig
{
    public int DelaySecs { get; set; } = 0;
}

public sealed class KeyboardConfig
{
    public RgbConfig Rgb { get; set; } = new();

    /// <summary>
    /// Key response level. Null means "don't touch" — the keyboard keeps whatever
    /// level it was last set to.
    /// </summary>
    public ResponseLevel? ResponseLevel { get; set; } = null;
    public SleepTime? SleepTime { get; set; } = null;

    /// <summary>
    /// Per-key remaps. Maps key_index (from rgb-keyboard.xml) → HID keycode to output.
    /// Empty means no remaps — all keys behave as default.
    /// </summary>
    public Dictionary<int, byte> KeyRemaps { get; set; } = [];
}

public sealed class AppConfig
{
    /// <summary>Maps keyboard ID (ulong) → per-keyboard configuration.</summary>
    public Dictionary<ulong, KeyboardConfig> Keyboards { get; set; } = [];

    /// <summary>Maps mouse ID (ulong) → per-mouse configuration.</summary>
    public Dictionary<ulong, MouseConfig> Mice { get; set; } = [];

    public DebugConfig Debug { get; set; } = new();
    public HacksConfig Hacks { get; set; } = new();

    public static AppConfig ParseToml(string tomlText)
    {
        var config = new AppConfig();
        var model = Toml.ToModel(tomlText);

        if (model.TryGetValue("keyboards", out var kbObj) && kbObj is TomlTable kbTable)
        {
            foreach (var (key, val) in kbTable)
            {
                if (!ulong.TryParse(key, out var id)) continue;
                if (val is not TomlTable kbToml) continue;

                var kbConfig = new KeyboardConfig
                {
                    Rgb           = RgbConfig.FromToml(kbToml),
                    ResponseLevel = ParseResponseLevel(kbToml),
                    SleepTime     = ParseSleepTime(kbToml),
                    KeyRemaps     = ParseKeyRemaps(kbToml),
                };
                config.Keyboards[id] = kbConfig;
            }
        }

        if (model.TryGetValue("mice", out var miceObj) && miceObj is TomlTable miceTable)
        {
            foreach (var (key, val) in miceTable)
            {
                if (!ulong.TryParse(key, out var id)) continue;
                if (val is not TomlTable mouseToml) continue;
                config.Mice[id] = MouseConfig.FromToml(mouseToml);
            }
        }

        if (model.TryGetValue("debug", out var dbgObj) && dbgObj is TomlTable dbgTable)
        {
            if (dbgTable.TryGetValue("log_level", out var ll))
                config.Debug.LogLevel = ll?.ToString() ?? "Debug";
            if (dbgTable.TryGetValue("log_usb_devices", out var lud))
                config.Debug.LogUsbDevices = lud is bool b && b;
        }

        if (model.TryGetValue("hacks", out var hacksObj) && hacksObj is TomlTable hacksTable)
        {
            if (hacksTable.TryGetValue("delay_secs", out var ds) && ds is long dsLong)
                config.Hacks.DelaySecs = (int)dsLong;
        }

        return config;
    }

    private static ResponseLevel? ParseResponseLevel(TomlTable kbToml)
    {
        if (!kbToml.TryGetValue("response_level", out var raw)) return null;
        return raw switch
        {
            long n when n is >= 1 and <= 5 => (ResponseLevel)(byte)n,
            _ => null,
        };
    }

    private static SleepTime? ParseSleepTime(TomlTable kbToml)
    {
        if (!kbToml.TryGetValue("sleep_time", out var raw)) return null;
        return raw switch
        {
            string s => s.ToLowerInvariant() switch
            {
                "never" or "off" => SleepTime.Never,
                "1m" or "1min"   => SleepTime.OneMinute,
                "5m" or "5min"   => SleepTime.FiveMinutes,
                "30m" or "30min" => SleepTime.ThirtyMinutes,
                _ => null,
            },
            long n => n switch
            {
                0 => SleepTime.Never,
                1 => SleepTime.OneMinute,
                2 => SleepTime.FiveMinutes,
                3 => SleepTime.ThirtyMinutes,
                _ => null,
            },
            _ => null,
        };
    }

    /// <summary>
    /// Parses the [keyboards.ID.remap] sub-table.
    /// Each entry is:  key_index = "0xHH"  or  key_index = 0xHH (integer)
    /// Both decimal and hex strings are accepted.
    /// key_index must be 1–123. Invalid entries are silently skipped.
    /// </summary>
    private static Dictionary<int, byte> ParseKeyRemaps(TomlTable kbToml)
    {
        var result = new Dictionary<int, byte>();

        if (!kbToml.TryGetValue("remap", out var remapObj) || remapObj is not TomlTable remapTable)
            return result;

        foreach (var (keyStr, val) in remapTable)
        {
            if (!int.TryParse(keyStr, out var keyIndex) || keyIndex < 1 || keyIndex > 123)
                continue;

            byte? code = val switch
            {
                string s when s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    && byte.TryParse(s[2..], System.Globalization.NumberStyles.HexNumber, null, out var hb)
                    => hb,
                string s when byte.TryParse(s, out var db) => db,
                long n when n is >= 0 and <= 255 => (byte)n,
                _ => null,
            };

            if (code is null) continue;
            result[keyIndex] = code.Value;
        }

        return result;
    }
}