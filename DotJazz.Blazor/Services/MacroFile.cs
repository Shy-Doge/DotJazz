using System.Text.Json;
using DotJazz.Core.Utils;

namespace DotJazz.Blazor.Services;

/// <summary>
/// Standalone macro library file ("dotjazz.macros", v1) — a portable list
/// of macro slots, exported/imported as JSON.
///
/// The keyboard wire format carries steps only — no names — so this file
/// is the only way a macro leaves the machine it was written on WITH its
/// name. Steps use the wire vocabulary (kind B0 press / 30 release /
/// 90+10 mouse, HID codes, ms delays), so the format outlives any UI
/// shape. Import never overwrites: entries take their slot when it is
/// free, else the first free slot; macros the board cannot store, or
/// entries past the last free slot, are dropped and reported.
/// </summary>
public sealed class MacroFile
{
    public const string Magic = "dotjazz.macros";
    public const int SupportedVersion = 1;
    private const int MaxEntries = 100;   // the flash directory's size

    public string Type { get; set; } = Magic;
    public int Version { get; set; } = SupportedVersion;

    /// <summary>Index = macro slot, null = hole (preserves slot numbers on
    /// round-trip so an export re-imports into the same keys).</summary>
    public List<Entry?> Macros { get; set; } = new();

    public sealed class Entry
    {
        public string Name { get; set; } = "";
        public List<Step> Steps { get; set; } = new();
    }

    public sealed class Step
    {
        /// <summary>Wire kind byte: B0 key press, 30 key release,
        /// 90 mouse press, 10 mouse release.</summary>
        public int Kind { get; set; }

        /// <summary>HID usage (modifiers as E0–E7) or mouse bit (1/2/4).</summary>
        public int Code { get; set; }

        /// <summary>Pause after the step, ms (the board clamps to ≥ 10).</summary>
        public int Delay { get; set; }
    }

    public static MacroFile FromSlots(KeyboardMacro?[] slots) => new()
    {
        Macros =
        [
            .. slots.Select(m => m is null ? null : new Entry
            {
                Name = m.Name,
                Steps =
                [
                    .. m.Steps.Select(s => new Step
                    {
                        Kind = (int)s.Kind, Code = s.Code, Delay = s.DelayMs,
                    }),
                ],
            }),
        ],
    };

    /// <summary>Convert, index-aligned with <see cref="Macros"/>; invalid
    /// or empty entries come back as null so callers can count drops.</summary>
    public List<KeyboardMacro?> ToSlots() =>
    [
        .. Macros.Select(m =>
            m is null || m.Steps.Count == 0
            || !m.Steps.All(s => ToStep(s).IsValid())
                ? null
                : new KeyboardMacro(m.Name, [.. m.Steps.Select(ToStep)])),
    ];

    private static KeyboardMacroStep ToStep(Step s) =>
        new((MacroStepKind)s.Kind, (byte)s.Code, (ushort)Math.Clamp(s.Delay, 0, ushort.MaxValue));

    /// <summary>Indented — these files are meant to be readable.</summary>
    public static string ToJson(MacroFile file) =>
        JsonSerializer.Serialize(file, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>Parse an imported file; null when it isn't a macro
    /// library (a settings export, garbage, a wrong version).</summary>
    public static MacroFile? FromJson(string json)
    {
        try
        {
            var f = JsonSerializer.Deserialize<MacroFile>(json);
            return f is { Type: Magic, Version: SupportedVersion } && f.Macros.Count <= MaxEntries
                ? f : null;
        }
        catch { return null; }
    }

    /// <summary>Filenames for single-macro exports: lowercase slug of the
    /// name, falling back to the slot number.</summary>
    public static string Slugify(string name, int fallbackSlot)
    {
        var chars = name.Trim().ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : '-')
            .ToArray();
        var slug = new string(chars).Trim('-');
        while (slug.Contains("--")) slug = slug.Replace("--", "-");
        return slug.Length > 0 ? slug : $"m{fallbackSlot + 1}";
    }
}
