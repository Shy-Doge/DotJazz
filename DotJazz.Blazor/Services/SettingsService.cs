using System.Text.Json;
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
        public Dictionary<int, byte> Remaps { get; set; } = new();
        public List<string> Collapsed { get; set; } = new();

        /// <summary>"dark" (default) or "light".</summary>
        public string Theme { get; set; } = "dark";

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
            return json is null ? null : JsonSerializer.Deserialize<Snapshot>(json);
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

    /// <summary>Parse an imported file; null when it isn't a settings blob.</summary>
    public static Snapshot? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<Snapshot>(json); }
        catch { return null; }
    }
}
