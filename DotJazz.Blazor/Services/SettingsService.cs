using System.Text.Json;
using DotJazz.Core.Utils;
using Microsoft.JSInterop;

namespace DotJazz.Blazor.Services;

/// <summary>
/// Persists the studio UI state to the browser's localStorage so a page
/// reload restores effect, color, speed, brightness, direction, response
/// level, sleep timer, key remaps and which sidebar sections are collapsed.
/// Plain localStorage (not ProtectedLocalStorage) keeps the blob inspectable
/// in DevTools — nothing in it is sensitive.
/// </summary>
public sealed class SettingsService
{
    private const string Key = "dotjazz.studio.settings";

    /// <summary>JSON shape on disk. Enums as ints so renames don't break old blobs.</summary>
    public sealed class Snapshot
    {
        public int Effect { get; set; }
        // Matches Home's default selection. Kept in step so a blob written by an older
        // build, or one with the field missing, restores the same colour the UI shows.
        public string HexColor { get; set; } = "#e10600";
        public int Speed { get; set; }
        public int Brightness { get; set; }
        public int Direction { get; set; }
        public int ResponseLevel { get; set; } = 1;
        public int SleepTime { get; set; }
        // System-tab extras (see StudioSession). Old blobs without these
        // fields simply restore the defaults.
        public int DebounceStep { get; set; } = 1;
        public bool FnToggle { get; set; }
        public bool DisableWin { get; set; }
        public bool DisableAltTab { get; set; }
        public bool DisableAltF4 { get; set; }
        public int SystemMode { get; set; }
        public bool WinLock { get; set; }
        // RGB draft extras: the Rainbow swatch and the self-define paint
        // (led → packed 0xRRGGBB). The board re-syncs the paint on connect;
        // the blob just makes the picker show it meanwhile.
        public bool Rainbow { get; set; }
        public Dictionary<int, int> SelfDefine { get; set; } = [];
        public Dictionary<int, byte> Remaps { get; set; } = new();

        /// <summary>Keyboard macro slots (index = slot 0..9, null = empty).
        /// Names are display-only on the wire, so this list is the only
        /// place they exist. Serialized shape of KeyboardMacro.</summary>
        public List<KeyboardMacro?> Macros { get; set; } = new();

        /// <summary>key_index -> macro trigger; see MacroBinds.</summary>
        public Dictionary<int, MacroBindDto> MacroBinds { get; set; } = new();

        /// <summary>"vid:pid" -> the key indices the studio last pushed to that
        /// keyboard's remap table. Survives a page reload so the next connect
        /// can name the keys that dropped out of the tables and restore them
        /// on the board (radio/Sino update per key; they keep old mappings
        /// until told otherwise). Safe to lose — the cost is one stale key,
        /// and Clear all remaps recovers.</summary>
        public Dictionary<string, List<int>> DeviceRemapKeys { get; set; } = new();

        public sealed class MacroBindDto
        {
            public int Slot { get; set; }
            public int Play { get; set; }
            public int Count { get; set; }
        }

        public List<string> Collapsed { get; set; } = new();

        /// <summary>"dark" (default) or "light".</summary>
        public string Theme { get; set; } = "dark";

        /// <summary>Studio backdrop: "koi" (the default ASCII koi pond),
        /// "grid" (the old "+" wash) or "off". index.html's boot script reads
        /// this field by the same strings — keep the two in step.</summary>
        public string Background { get; set; } = "koi";

        /// <summary>Koi count for the pond backdrop (DotJazzBg.setDensity,
        /// clamped 2–14 there as well).</summary>
        public int FishCount { get; set; } = 5;

        /// <summary>CRT overlay (scanlines + vignette + flicker) over the
        /// whole app — a class on &lt;html&gt;, applied pre-paint by the boot
        /// script in index.html like the theme and background.</summary>
        public bool Crt { get; set; }

        /// <summary>Zen mode: the interface is hidden and only the backdrop
        /// remains. The eye button (fixed top-left while zen) and Esc bring
        /// it back; the boot script restores the hidden state pre-paint.</summary>
        public bool HideUI { get; set; }

        /// <summary>Pond motion: "auto" (default; follow the OS
        /// prefers-reduced-motion), "full" or "reduced". The pond script in
        /// js/pond.js reads this field by the same strings — keep them in
        /// step. Manual override because some browsers (Chromium on Linux)
        /// never forward the desktop's reduce-animations toggle.</summary>
        public string Motion { get; set; } = "auto";

        /// <summary>UTC round-trip ("O") stamp of the last save; shown in the
        /// settings modal and carried through export files.</summary>
        public string? SavedAt { get; set; }
    }

    private readonly IJSRuntime _js;

    public SettingsService(IJSRuntime js) => _js = js;

    public async Task<Snapshot?> LoadAsync()
    {
        try
        {
            var json = await _js.InvokeAsync<string?>("localStorage.getItem", Key);
            return json is null ? null : FromJson(json);
        }
        catch
        {
            // Storage disabled (private mode), quota errors, or a blob from an
            // incompatible old version — defaults are fine, don't brick the UI.
            return null;
        }
    }

    public async Task<bool> SaveAsync(Snapshot snapshot)
    {
        snapshot.SavedAt = DateTime.UtcNow.ToString("O");
        try
        {
            await _js.InvokeVoidAsync("localStorage.setItem", Key, JsonSerializer.Serialize(snapshot));
            return true;
        }
        catch
        {
            // Same story as LoadAsync — losing persistence must not break the session.
            return false;
        }
    }

    /// <summary>Serialize a snapshot for export (indented — these files are meant to be readable).</summary>
    public static string ToJson(Snapshot snapshot) =>
        JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>
    /// Parse an imported file (or a stored blob); null when it isn't a
    /// settings blob. Everything is normalized before it escapes: an explicit
    /// JSON null overrides the property defaults (collections become null,
    /// macro entries can arrive with null Name/Steps), and the consumers —
    /// ApplySnapshot, every remap/macro push — iterate those without
    /// re-checking, so a malformed file would otherwise throw partway through
    /// with the UI state already half-replaced.
    /// </summary>
    public static Snapshot? FromJson(string json)
    {
        Snapshot? s;
        try { s = JsonSerializer.Deserialize<Snapshot>(json); }
        catch { return null; }
        if (s is null) return null;

        s.Remaps ??= new();
        s.Macros ??= new();
        s.MacroBinds ??= new();
        s.Collapsed ??= new();
        s.DeviceRemapKeys ??= new();
        if (s.Background is not ("grid" or "koi" or "off")) s.Background = "koi";
        if (s.Motion is not ("auto" or "full" or "reduced")) s.Motion = "auto";
        s.FishCount = Math.Clamp(s.FishCount, 2, 14);
        foreach (var (k, v) in s.DeviceRemapKeys.ToList())
            if (v is null) s.DeviceRemapKeys[k] = new();
        for (int i = 0; i < s.Macros.Count; i++)
            if (s.Macros[i] is { } m)
                s.Macros[i] = m with
                {
                    Name = m.Name ?? "",
                    Steps = m.Steps ?? Array.Empty<KeyboardMacroStep>(),
                };
        return s;
    }
}
