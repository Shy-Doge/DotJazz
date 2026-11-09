using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using DotJazz.Blazor.Models;
using DotJazz.Blazor.Services;
using DotJazz.Core.Enums;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;

namespace DotJazz.Blazor.Pages;

/// <summary>
/// Code-behind for Home.razor. The Chevron RenderFragment deliberately stays
/// in Home.razor — Razor template literals only compile inside .razor files.
/// </summary>
public partial class Home
{
    // Route parameter for the catch-all @page "/{*path}" — Blazor requires a
    // matching [Parameter] for every route placeholder; the value itself is
    // irrelevant (the app is a single page).
    [Parameter] public string? Path { get; set; }

    private bool _connecting;
    private Effect _effect = Effect.Static;
    private string _hexColor = "#5b9dd9";

    // GIF modal state
    private bool _showGifModal;
    private string? _gifFileName;
    private long _gifSizeBytes;
    private byte[]? _gifData;   // file bytes captured during OnChange (see OnGifFileSelected)
    private string? _gifReadError;
    private string? _gifPreviewDataUri;

    // Remap modal state
    private bool _showRemapModal;
    private KeyDef? _remapTarget;
    private string _remapSearch = "";

    protected override void OnInitialized() => Session.Changed += OnSessionChanged;

    public void Dispose()
    {
        Session.Changed -= OnSessionChanged;
        _rgbDebounce?.Cancel();
        _saveDebounce?.Cancel();
    }

    private void OnSessionChanged() => InvokeAsync(StateHasChanged);

    // ---- Persisted settings (localStorage) ----
    // Restored on first render; every change handler below calls
    // ScheduleSave() so a page reload finds the studio exactly as left off.

    private readonly HashSet<string> _collapsed = new();
    private CancellationTokenSource? _saveDebounce;

    private bool Open(string id) => !_collapsed.Contains(id);

    private void ToggleSection(string id)
    {
        if (!_collapsed.Remove(id)) _collapsed.Add(id);
        ScheduleSave();
    }

    // ---- Theme ----
    // html.light flips the semantic CSS variables (see app.css). The class is
    // applied pre-paint by the bootstrap script in index.html; Blazor keeps it
    // in sync after load, import and toggle.
    private bool _light;

    private async Task ToggleTheme()
    {
        _light = !_light;
        await JS.InvokeVoidAsync("DotJazzTheme.setLight", _light);
        ScheduleSave();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        var s = await Settings.LoadAsync();
        if (s is not null)
        {
            ApplySnapshot(s);
            if (DateTime.TryParse(s.SavedAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t))
                _savedAt = t;
        }
        await JS.InvokeVoidAsync("DotJazzTheme.setLight", _light);
        StateHasChanged();
    }

    /// <summary>
    /// Push a snapshot into UI + session state. Shared by the startup restore
    /// and the settings import. Clamps/validates everything — the blob may
    /// come from an older version or a hand-edited file, and an out-of-range
    /// enum would render a slider with no thumb or send garbage on connect.
    /// Replaces (not merges) remaps and collapsed sections.
    /// </summary>
    private void ApplySnapshot(SettingsService.Snapshot s)
    {
        _effect = Enum.IsDefined((Effect)s.Effect) ? (Effect)s.Effect : Effect.Static;
        if (s.HexColor is { Length: 7 } hex && hex[0] == '#') _hexColor = hex;
        Session.Rgb.Speed = (Speed)Math.Clamp(s.Speed, 0, 5);
        Session.Rgb.Brightness = (Brightness)Math.Clamp(s.Brightness, 0, 5);
        Session.Rgb.Direction = s.Direction == 1 ? Direction.RightToLeft : Direction.LeftToRight;
        Session.ResponseLevel = (ResponseLevel)Math.Clamp(s.ResponseLevel, 1, 5);
        if (Enum.IsDefined((SleepTime)s.SleepTime)) Session.SleepTime = (SleepTime)s.SleepTime;
        Session.KeyRemaps.Clear();
        foreach (var (idx, code) in s.Remaps) Session.KeyRemaps[idx] = code;
        _collapsed.Clear();
        foreach (var id in s.Collapsed) _collapsed.Add(id);
        _light = s.Theme == "light";
    }

    private void ScheduleSave()
    {
        _saveDebounce?.Cancel();
        var cts = _saveDebounce = new CancellationTokenSource();
        _ = SaveSoonAsync(cts);
    }

    private async Task SaveSoonAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(400, cts.Token);   // coalesce slider drags into one write
            if (await Settings.SaveAsync(BuildSnapshot()))
                _savedAt = DateTime.UtcNow;
        }
        catch (OperationCanceledException) { }
    }

    private SettingsService.Snapshot BuildSnapshot() => new()
    {
        Effect = (int)_effect,
        HexColor = _hexColor,
        Speed = (int)Session.Rgb.Speed,
        Brightness = (int)Session.Rgb.Brightness,
        Direction = (int)Session.Rgb.Direction,
        ResponseLevel = (int)Session.ResponseLevel,
        SleepTime = (int)Session.SleepTime,
        Remaps = new(Session.KeyRemaps),
        Collapsed = _collapsed.ToList(),
        Theme = _light ? "light" : "dark",
    };

    // ---- Settings modal ----
    private bool _showSettingsModal;
    private DateTime? _savedAt;
    private string? _importMessage;
    private bool _importOk;

    private async Task OpenSettingsModal()
    {
        _importMessage = null;
        // Re-show any banner warnings the user dismissed (index.html's
        // DotJazzCompat owns detection + the localStorage dismissal flags).
        try { _compat = await JS.InvokeAsync<CompatInfo>("DotJazzCompat.getState"); }
        catch { _compat = null; }
        _showSettingsModal = true;
    }

    private sealed record CompatInfo(bool Webhid, bool Linux, string? Browser,
                                     bool DismissedBrowser, bool DismissedLinux);
    private CompatInfo? _compat;

    private bool ShowCompatBrowser => _compat is { } c && !c.Webhid && c.DismissedBrowser;
    private bool ShowCompatLinux => _compat is { } c && c.Linux && c.DismissedLinux;

    private const string UdevRule = """
        SUBSYSTEM=="hidraw", ATTRS{idVendor}=="320f", MODE="0666"
        SUBSYSTEM=="hidraw", ATTRS{idVendor}=="0c45", MODE="0666"
        """;

    private bool _udevCopied;
    private async Task CopyUdevRule()
    {
        await JS.InvokeVoidAsync("DotJazzCompat.copy", UdevRule);
        _udevCopied = true;
        StateHasChanged();                 // render "Copied ✓" before the delay
        await Task.Delay(1500);
        _udevCopied = false;               // handler return re-renders "Copy"
    }

    private void CloseSettingsModal() => _showSettingsModal = false;

    private async Task ExportSettings()
    {
        // Indented so the file is human-readable/diffable.
        await JS.InvokeVoidAsync("DotJazzFiles.download",
            $"dotjazz-studio-{DateTime.Now:yyyyMMdd-HHmmss}.json",
            SettingsService.ToJson(BuildSnapshot()));
    }

    private async Task OnImportFileSelected(InputFileChangeEventArgs e)
    {
        _importMessage = null;
        SettingsService.Snapshot? snap = null;
        try
        {
            using var reader = new StreamReader(e.File.OpenReadStream(maxAllowedSize: 1024 * 1024));
            snap = SettingsService.FromJson(await reader.ReadToEndAsync());
        }
        catch (Exception ex)
        {
            _importOk = false;
            _importMessage = $"Could not read {e.File.Name}: {ex.Message}";
        }

        if (snap is null && _importMessage is null)
        {
            _importOk = false;
            _importMessage = "That file isn't a DotJazz settings export.";
        }
        else if (snap is not null)
        {
            ApplySnapshot(snap);
            await JS.InvokeVoidAsync("DotJazzTheme.setLight", _light);
            ScheduleSave();   // persist the imported state immediately
            _importOk = true;
            _importMessage = $"Imported {e.File.Name} — {snap.Remaps.Count} remap(s). " +
                             "Remaps go to the keyboard on the next connect.";
            StateHasChanged();
        }
    }

    private static string SavedAgoText(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        if (d.TotalSeconds < 10) return "just now";
        if (d.TotalSeconds < 60) return $"{(int)d.TotalSeconds}s ago";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} min ago";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours}h ago";
        return $"{(int)d.TotalDays}d ago";
    }

    // MUST stay synchronous up to the RequestAnyDeviceAsync call inside
    // Session.ConnectAsync — no awaited work before it or WebHID rejects
    // the permission prompt as not coming from a user gesture.
    private async Task OnConnectClick()
    {
        _connecting = true;
        await Session.ConnectAsync();
        _connecting = false;

        if (Session.IsConnected)
        {
            // Push the UI's current settings so the device matches what the
            // panel shows the moment you connect (previously nothing was sent
            // until you touched a control, so the keyboard kept whatever mode
            // it booted in while the UI claimed otherwise).
            if (RgbConfig.GetEffectCode(_effect, Session.Keyboard!.CommunicationFormat) is null)
                _effect = Effect.Static;
            SyncRgbFromUi();
            await Session.ApplyRgbAsync();
            // The keyboard forgets remaps on power cycle — re-push whatever
            // the browser had saved so the board matches the preview.
            if (Session.KeyRemaps.Count > 0)
                await Session.PushRemapsAsync();
        }
    }

    // Friendly labels for the effect picker. Entries the connected keyboard's
    // protocol can't encode (RgbConfig.GetEffectCode → null) are hidden —
    // e.g. Standard keyboards have no Wave/Reaction code, and sending them
    // used to write effect byte 0, which the keyboard silently ignores.
    private static readonly (string Label, Effect Effect)[] EffectChoices =
    [
        ("Static", Effect.Static),
        ("Ripple", Effect.Ripples),
        ("Rainbow", Effect.Spectrum),
        ("Wave", Effect.Wave),
        ("Breathing", Effect.Breath),
        ("Reactive (per key)", Effect.Reaction),
    ];

    private IEnumerable<(string Label, Effect Effect)> AvailableEffects
    {
        get
        {
            if (Session.Keyboard is not { } kb) return EffectChoices;
            return EffectChoices.Where(c => RgbConfig.GetEffectCode(c.Effect, kb.CommunicationFormat) is not null);
        }
    }

    // ---- Effect dropdown ----
    private bool _effectMenuOpen;

    private string CurrentEffectLabel =>
        EffectChoices.FirstOrDefault(c => c.Effect == _effect).Label ?? "Static";

    private void OnEffectDropdownKey(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") _effectMenuOpen = false;
    }

    private void OnEffectPicked(Effect effect)
    {
        _effectMenuOpen = false;
        if (effect == _effect) return;
        _effect = effect;
        SyncRgbFromUi();
        ScheduleSave();
        _ = Session.ApplyRgbAsync();
    }

    private void SyncRgbFromUi()
    {
        Session.Rgb.Effect = _effect;
        // Spectrum is the "rainbow" effect. Direct keyboards flag it via a
        // rainbow bit (Color.Rainbow → buf[13]); Standard keyboards have no
        // such bit and render the spectrum through the color bytes — sending
        // the picked hex there tints the whole effect, so send white.
        Session.Rgb.Color = _effect switch
        {
            Effect.Spectrum when Session.Keyboard?.CommunicationFormat == CommunicationFormat.Direct
                => Color.Rainbow,
            Effect.Spectrum => Color.White,
            _ => Color.Parse(_hexColor),
        };
    }

    // ---- On-keyboard preview ----
    // The .glow/.underglow layers read --key-color/--key-glow; feeding them
    // from the current selection makes the preview mirror what the device
    // shows. Effect classes add the CSS animations; speed maps to duration.

    private string EffectPreviewClass => Session.IsConnected
        ? _effect switch
        {
            Effect.Spectrum => "fx-spectrum",
            Effect.Breath   => "fx-breath",
            Effect.Wave     => "fx-wave",
            Effect.Ripples  => "fx-ripple",
            _               => "fx-static",
        }
        : "";

    private string EffectPreviewStyle
    {
        get
        {
            if (!Session.IsConnected) return "";
            var secs = 0.8 + (int)Session.Rgb.Speed * 0.9;           // 0.8s … 5.3s
            var color = _effect == Effect.Spectrum ? "" : $"--key-color:{_hexColor}; --key-glow-color:{KeyGlowRgba}; ";
            return $"{color}--key-glow:{Glow:F2}; --fx-speed:{secs:F1}s";
        }
    }

    // Per-key hue offset so the spectrum reads as ONE rainbow across the
    // board instead of an identical rainbow on every key. Based on the key's
    // physical x position (cumulative width units in the row) plus a small
    // per-row shift.
    private static double WidthUnits(KeyDef k)
    {
        if (k.Class is { } cls)
            foreach (var tok in cls.Split(' '))
                if (tok.StartsWith("w-") && double.TryParse(tok[2..].Replace('_', '.'), out var u))
                    return u;
        return 1;
    }

    private static double SpectrumHueDeg(List<KeyDef> row, int col, int rowIdx)
    {
        double x = 0;
        for (int j = 0; j < col; j++) x += WidthUnits(row[j]);
        return -(x * 24 + rowIdx * 12);   // ~20 units wide → ~1.3 spectra across the board
    }

    // Color input fires oninput dozens of times per drag. A full Blazor
    // re-render per event (120-key preview + :root accent + glow recomputes)
    // is what lagged, so the pump pushes the new color straight to the DOM
    // via JS at ~12fps and never re-renders; Blazor state still advances so
    // the next "real" render (device apply, effect switch…) stays consistent.
    private string _pendingHex = "";
    private bool _colorPumpRunning;

    private void OnColorChanged(ChangeEventArgs e)
    {
        _pendingHex = e.Value?.ToString() ?? _pendingHex;
        ScheduleSave();   // debounced; the pump settles _hexColor before the write
        if (_colorPumpRunning) return;
        _ = ColorPumpAsync();
    }

    private async Task ColorPumpAsync()
    {
        _colorPumpRunning = true;
        while (_pendingHex != _hexColor)
        {
            _hexColor = _pendingHex;
            Session.Rgb.Color = Color.Parse(_hexColor);
            ScheduleApplyRgb();
            try
            {
                await JS.InvokeVoidAsync("DotJazzTheme.apply",
                    ThemeAccent, ThemeAccentDim, _hexColor, KeyGlowRgba, _hexColor.ToUpperInvariant());
            }
            catch (JSException) { break; }   // circuit gone; a real render will resync
            await Task.Delay(80);
        }
        _colorPumpRunning = false;
    }

    // Preview glow strength: brightness 0…5 → 0.12…1.0 (5 = the hardware's
    // 100% step, one past the old "Highest").
    private double Glow => 0.12 + (int)Session.Rgb.Brightness * 0.176;

    // rgba() glow color for the key box/text-shadow, so CSS needs no
    // color-mix() per key when the accent changes.
    private string KeyGlowRgba => ToRgba(_hexColor, Glow);

    private static string ToRgba(string hex, double alpha)
    {
        try
        {
            var r = Convert.ToByte(hex.Substring(1, 2), 16);
            var g = Convert.ToByte(hex.Substring(3, 2), 16);
            var b = Convert.ToByte(hex.Substring(5, 2), 16);
            return $"rgba({r},{g},{b},{alpha:F2})";
        }
        catch { return "transparent"; }
    }

    private void OnSpeedChanged(ChangeEventArgs e)
    {
        // Slider reads left→right as slow→fast; the Speed enum counts the
        // other way (Fastest = 0).
        Session.Rgb.Speed = (Speed)(5 - int.Parse(e.Value?.ToString() ?? "2"));
        ScheduleApplyRgb();
        ScheduleSave();
    }

    private void OnBrightnessChanged(ChangeEventArgs e)
    {
        Session.Rgb.Brightness = (Brightness)int.Parse(e.Value?.ToString() ?? "4");
        ScheduleApplyRgb();
        ScheduleSave();
    }

    // Each ApplyRgbAsync is a full BEGIN→CMD→DATA→SAVE protocol session;
    // firing one per oninput tick while dragging a slider floods the device
    // and it drops most packets (brightness appeared to "only work
    // sometimes"). Coalesce a burst of input into a single command.
    private CancellationTokenSource? _rgbDebounce;

    private void ScheduleApplyRgb()
    {
        _rgbDebounce?.Cancel();
        var cts = _rgbDebounce = new CancellationTokenSource();
        _ = DebounceApplyRgbAsync(cts);
    }

    private async Task DebounceApplyRgbAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(250, cts.Token);
            await Session.ApplyRgbAsync();
        }
        catch (OperationCanceledException) { }
    }

    private void SetDirection(Direction dir)
    {
        Session.Rgb.Direction = dir;
        ScheduleSave();
        _ = Session.ApplyRgbAsync();
    }

    private void OnResponseLevelChanged(ChangeEventArgs e)
    {
        Session.ResponseLevel = (ResponseLevel)int.Parse(e.Value?.ToString() ?? "3");
        ScheduleSave();
        _ = Session.ApplyResponseLevelAsync();
    }

    private static readonly SleepTime[] SleepSteps = [SleepTime.Never, SleepTime.OneMinute, SleepTime.FiveMinutes, SleepTime.ThirtyMinutes];

    private void OnSleepChanged(ChangeEventArgs e)
    {
        var idx = int.Parse(e.Value?.ToString() ?? "0");
        Session.SleepTime = SleepSteps[idx];
        ScheduleSave();
        _ = Session.ApplyResponseLevelAsync();
    }

    private static int SleepTimeIndex(SleepTime t) => Array.IndexOf(SleepSteps, t) is var i and >= 0 ? i : 0;
    private static string SleepTimeLabel(SleepTime t) => t switch
    {
        SleepTime.Never => "Never",
        SleepTime.OneMinute => "1 min",
        SleepTime.FiveMinutes => "5 min",
        SleepTime.ThirtyMinutes => "30 min",
        _ => "Never",
    };

    private static int Pct(int value, int min, int max) => max == min ? 0 : (int)(100.0 * (value - min) / (max - min));

    private static string ResponseLevelHint(int level) => level switch
    {
        1 => "Fastest (2-3ms)",
        2 => "Fast (5-6ms)",
        3 => "Medium (10-12ms)",
        4 => "Slow (13-14ms)",
        5 => "Slowest (17-18ms)",
        _ => "",
    };

    // ---- Theme accent ----
    // Brand red while disconnected; the selected effect color once connected.
    private const string BrandRed = "#e10600";
    private string ThemeAccent =>
        Session.IsConnected && _effect != Effect.Spectrum ? _hexColor : BrandRed;
    private string ThemeAccentDim => ScaleHex(ThemeAccent, 0.45);

    private static string ScaleHex(string hex, double f)
    {
        try
        {
            var r = (byte)(Convert.ToByte(hex.Substring(1, 2), 16) * f);
            var g = (byte)(Convert.ToByte(hex.Substring(3, 2), 16) * f);
            var b = (byte)(Convert.ToByte(hex.Substring(5, 2), 16) * f);
            return $"#{r:x2}{g:x2}{b:x2}";
        }
        catch { return hex; }
    }

    // ---- GIF modal ----
    private void OpenGifModal()
    {
        _gifFileName = null;
        _gifData = null;
        _gifReadError = null;
        _gifPreviewDataUri = null;
        _showGifModal = true;
    }

    private void CloseGifModal()
    {
        if (Session.GifUploadProgress is not null) return; // don't allow closing mid-upload
        _showGifModal = false;
    }

    private async Task OnGifFileSelected(InputFileChangeEventArgs e)
    {
        // Read the bytes FIRST. Blazor keeps the JS file registry on the
        // <InputFile> element itself, and setting _gifFileName re-renders the
        // modal, unmounting that element — any OpenReadStream after that hits
        // a null element ("_blazorFilesById of null").
        byte[]? data = null;
        _gifReadError = null;
        try
        {
            await using var stream = e.File.OpenReadStream(maxAllowedSize: 20 * 1024 * 1024);
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            data = ms.ToArray();
        }
        catch (Exception ex)
        {
            _gifReadError = $"Could not read {e.File.Name}: {ex.Message}";
            Console.Error.WriteLine($"GIF read failed: {ex}");
        }

        _gifData = data;
        _gifFileName = data is null ? null : e.File.Name;   // keep dropzone for retry on failure
        _gifSizeBytes = e.File.Size;
        _gifPreviewDataUri = data is null ? null : $"data:image/gif;base64,{Convert.ToBase64String(data)}";
    }

    private async Task ConfirmGifUpload()
    {
        if (_gifData is null || _gifFileName is null) return;
        await Session.UploadGifAsync(new MemoryStream(_gifData), _gifFileName);
        if (Session.LastError is null)
            _showGifModal = false;
    }

    // Hover tooltip for the preview: key name, plus "→ X" when remapped.
    private string KeyTooltip(KeyDef key)
    {
        var name = string.IsNullOrEmpty(key.Label) ? "Space" : key.Label;
        if (key.KeyIndex is not int idx) return name;
        if (Session.KeyRemaps.TryGetValue(idx, out var code))
        {
            var target = HidKeycodes.All.FirstOrDefault(k => k.Code == code).Name
                         ?? $"0x{code:x2}";
            return $"{name} → {target}";
        }
        return name;
    }

    // Cap label for the remap modal (Space renders with an empty Label).
    private static string CapLabel(KeyDef key) =>
        string.IsNullOrEmpty(key.Label) ? "Space" : key.Label;

    // Current remap target name for the modal's right-hand cap, or null.
    private string? CurrentRemapTargetName =>
        _remapTarget?.KeyIndex is int idx && Session.KeyRemaps.TryGetValue(idx, out var code)
            ? HidKeycodes.All.FirstOrDefault(k => k.Code == code).Name ?? $"0x{code:x2}"
            : null;

    // ---- Remap modal ----
    private void OnKeyClicked(KeyDef key)
    {
        _effectMenuOpen = false;   // board clicks are outside the sidebar backdrop
        if (!Session.IsConnected) return;
        _remapTarget = key;
        _remapSearch = "";
        _showRemapModal = true;
    }

    private void CloseRemapModal() => _showRemapModal = false;

    private IEnumerable<(string Name, byte Code)> FilteredKeycodes()
    {
        if (string.IsNullOrWhiteSpace(_remapSearch)) return HidKeycodes.All;
        return HidKeycodes.All.Where(k => k.Name.Contains(_remapSearch, StringComparison.OrdinalIgnoreCase));
    }

    private async Task OnKeycodeSelected(byte code)
    {
        if (_remapTarget?.KeyIndex is int idx)
            await Session.SetKeyRemapAsync(idx, code);
        _showRemapModal = false;
        ScheduleSave();
    }

    private async Task ClearCurrentRemap()
    {
        if (_remapTarget?.KeyIndex is int idx)
            await Session.SetKeyRemapAsync(idx, null);   // null = drop entry, push table
        _showRemapModal = false;
        ScheduleSave();
    }

    private async Task ClearAllRemaps()
    {
        await Session.ClearAllRemapsAsync();
        ScheduleSave();
    }

    // ---- Clock sync ----
    private bool _syncingClock;

    private async Task OnSyncClockClick()
    {
        _syncingClock = true;
        await Session.SyncClockAsync();
        _syncingClock = false;
    }
}
