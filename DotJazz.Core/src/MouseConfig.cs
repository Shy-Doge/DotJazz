using DotJazz.Core.Utils;
using Tomlyn.Model;

namespace DotJazz.Core;

/// <summary>Mouse LED config — every field optional; null = don't touch.</summary>
public sealed class MouseLightConfig
{
    public bool? On { get; set; }
    public int? Mode { get; set; }
    public Color? Color { get; set; }
    public int? Speed { get; set; }        // 0..9
    public int? Brightness { get; set; }   // 0..9
}

/// <summary>Per-mouse settings from a [mice.&lt;id&gt;] table.</summary>
public sealed class MouseConfig
{
    public int? ReportRate { get; set; }            // Hz: 125..8000 (model/connection capped)
    public int? ActiveDpiStage { get; set; }        // 0-based stage index
    public List<int>? DpiStages { get; set; }       // DPI value per stage
    public List<Color>? DpiColors { get; set; }     // indicator color per stage
    public MouseLightConfig Light { get; set; } = new();

    public static MouseConfig FromToml(TomlTable table)
    {
        var cfg = new MouseConfig();

        if (table.TryGetValue("report_rate", out var rr) && rr is long rrLong)
            cfg.ReportRate = (int)rrLong;

        if (table.TryGetValue("active_dpi_stage", out var ad) && ad is long adLong)
            cfg.ActiveDpiStage = (int)adLong;

        if (table.TryGetValue("dpi_stages", out var ds) && ds is TomlArray dsArr)
            cfg.DpiStages = dsArr.OfType<long>().Select(v => (int)v).ToList();

        if (table.TryGetValue("dpi_colors", out var dc) && dc is TomlArray dcArr)
            cfg.DpiColors = dcArr.Select(v => Color.Parse(v!.ToString()!)).ToList();

        if (table.TryGetValue("light", out var lightObj) && lightObj is TomlTable lightTable)
        {
            var l = cfg.Light;
            if (lightTable.TryGetValue("on", out var on) && on is bool b) l.On = b;
            if (lightTable.TryGetValue("mode", out var mode) && mode is long ml) l.Mode = (int)ByteRange("light.mode", ml, 255);
            if (lightTable.TryGetValue("color", out var color)) l.Color = Color.Parse(color!.ToString()!);
            if (lightTable.TryGetValue("speed", out var speed) && speed is long sl) l.Speed = (int)ByteRange("light.speed", sl, 9);
            if (lightTable.TryGetValue("brightness", out var bright) && bright is long bl) l.Brightness = (int)ByteRange("light.brightness", bl, 9);
        }

        return cfg;
    }

    /// <summary>
    /// The light fields land in single flash bytes (MouseTask.Project casts
    /// them). Out-of-range values would silently wrap — reject them at parse
    /// time instead, where the error is reported with the field's name.
    /// </summary>
    private static long ByteRange(string name, long value, long max)
        => value >= 0 && value <= max
            ? value
            : throw new FormatException($"{name} must be 0..{max}, got {value}");
}
