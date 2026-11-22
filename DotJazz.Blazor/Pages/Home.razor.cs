using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using System.Reflection;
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
    // Brand red, not the template blue this started as: the accent now follows the
    // selection even while disconnected, so this is also the colour a first-time visitor
    // sees across the whole UI.
    private string _hexColor = BrandRed;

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

    // Every effect either protocol family can encode. Entries the connected
    // keyboard's protocol can't write (RgbConfig.GetEffectCode → null) are
    // hidden — e.g. Standard keyboards have no Wave/Reaction code, and sending
    // them used to write effect byte 0, which the keyboard silently ignores.
    //
    // Protocol is the only filter we can honour. Firmware is the remaining
    // unknown: a board may lack an effect its protocol encodes (the AK980 has
    // no Tilt/Shuttle), and nothing on the wire reports it, so the panel states
    // that instead of pretending the list is per-model.
    //
    // Labels are the vendor's own, taken from the official effect list — which
    // runs in wire-code order, so the Standard block below is that list verbatim.
    private static readonly (string Label, Effect Effect)[] EffectChoices =
    [
        // Standard family: AK980, AK980 Wireless, AK35i, F75 Max
        ("Static", Effect.Static),
        ("SingleOn", Effect.SingleOn),
        ("SingleOff", Effect.SingleOff),
        ("Glittering", Effect.Glittering),
        ("Falling", Effect.Falling),
        ("Colourful", Effect.Colourful),
        ("Breath", Effect.Breath),
        ("Spectrum", Effect.Spectrum),
        ("Outward", Effect.Outward),
        ("Scrolling", Effect.Scrolling),
        ("Rolling", Effect.Rolling),
        ("Rotating", Effect.Rotating),
        ("Explode", Effect.Explode),
        ("Launch", Effect.Launch),
        ("Ripples", Effect.Ripples),
        ("Flowing", Effect.Flowing),
        ("Pulsating", Effect.Pulsating),
        ("Tilt", Effect.Tilt),
        ("Shuttle", Effect.Shuttle),
        ("LED Off", Effect.LedOff),

        // Direct family: AK820. No vendor list found for this family, so these
        // keep the names derived from the captures.
        ("Corrugated", Effect.Corrugated),
        ("Cloud", Effect.Cloud),
        ("Serpentine", Effect.Serpentine),
        ("Reactive (per key)", Effect.Reaction),
        ("Traverse", Effect.Traverse),
        ("Stars", Effect.Stars),
        ("Flowers", Effect.Flowers),
        ("Roll", Effect.Roll),
        ("Wave", Effect.Wave),
        ("Cartoon", Effect.Cartoon),
        ("Rain", Effect.Rain),
        ("Scan", Effect.Scan),
        ("Surmount", Effect.Surmount),
        ("Speed", Effect.Speed),
        ("TEST6", Effect.Test6),
    ];

    // Filtered by protocol, then ordered by the wire code so the dropdown walks
    // the connected keyboard's own effect table — which is the sequence its
    // vendor software and manual use. OrderBy is stable, so Static and Breath
    // (both code 5 on Direct) keep the order they are declared in above.
    private IEnumerable<(string Label, Effect Effect)> AvailableEffects
    {
        get
        {
            if (Session.Keyboard is not { } kb) return EffectChoices;
            return EffectChoices
                .Select(c => (c.Label, c.Effect, Code: RgbConfig.GetEffectCode(c.Effect, kb.CommunicationFormat)))
                .Where(c => c.Code is not null)
                .OrderBy(c => c.Code)
                .Select(c => (c.Label, c.Effect));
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
        //
        // Colourful is the same case: the firmware picks a hue per key, so a picked
        // hex would only tint the confetti. It is Standard-only (no Direct code), so
        // it needs no rainbow-bit arm and goes out white for the same reason.
        Session.Rgb.Color = _effect switch
        {
            Effect.Spectrum when Session.Keyboard?.CommunicationFormat == CommunicationFormat.Direct
                => Color.Rainbow,
            Effect.Spectrum or Effect.Colourful => Color.White,
            _ => Color.Parse(_hexColor),
        };
    }

    // Effects the picked colour does not apply to. Spectrum is a rainbow, Colourful
    // chooses a random hue per key (see the fx-colourful rules in app.css), and LED Off
    // has no light at all. They hide the colour field, keep the brand accent, and are not
    // fed --key-color in the preview. One property so the three cannot drift apart.
    private bool HasPickedColor => _effect is not (Effect.Spectrum or Effect.Colourful or Effect.LedOff);

    // ---- On-keyboard preview ----
    // The .glow/.underglow layers read --key-color/--key-glow; feeding them
    // from the current selection makes the preview mirror what the device
    // shows. Effect classes add the CSS animations; speed maps to duration.

    private string EffectPreviewClass => Session.IsConnected
        ? _effect switch
        {
            Effect.Spectrum  => "fx-spectrum",
            Effect.Breath    => "fx-breath",
            Effect.Wave      => "fx-wave",
            Effect.Ripples   => "fx-ripple",
            Effect.SingleOn  => "fx-single-on",
            Effect.SingleOff => "fx-single-off",
            Effect.Glittering => "fx-glitter",
            Effect.Falling    => "fx-falling",
            Effect.Colourful  => "fx-colourful",
            Effect.Outward    => "fx-outward",
            Effect.Scrolling  => "fx-scrolling",
            Effect.Rolling    => "fx-rolling",
            Effect.Rotating   => "fx-rotating",
            Effect.Explode    => "fx-explode",
            Effect.Launch     => "fx-launch",
            Effect.Flowing    => "fx-flowing",
            Effect.Pulsating  => "fx-pulsating",
            Effect.Tilt       => "fx-tilt",
            Effect.Shuttle    => "fx-shuttle",
            _               => "fx-static",
        }
        : "";

    // The sweep direction the keyboard was told to use. Directional effects run
    // their phase gradient backwards under it; radial ones ignore it.
    private string DirectionClass =>
        Session.IsConnected && Session.Rgb.Direction == Direction.RightToLeft ? "fx-rev" : "";

    private string EffectPreviewStyle
    {
        get
        {
            if (!Session.IsConnected) return "";
            // LED Off: no colour and no halo. Leaving --key-color unset makes the
            // legends fall back to plain ink, which is what the board shows.
            if (_effect == Effect.LedOff) return "--key-glow:0";
            var step = (int)Session.Rgb.Speed;
            var secs = 0.8 + step * 0.9;                              // 0.8s … 5.3s
            var color = HasPickedColor ? $"--key-color:{_hexColor}; --key-glow-color:{KeyGlowRgba}; " : "";
            // --fx-step carries the raw slider index alongside the derived base. The
            // base suits looping effects, but a press-triggered one like Ripples has a
            // much narrower natural range (its ring crawled at 5.3s), so it maps the
            // index itself rather than reverse-engineering this formula.
            return $"{color}--key-glow:{Glow:F2}; --fx-speed:{secs:F1}s; --fx-step:{step}";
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

    // Widest row, in key units — used to place the board's centre.
    private static readonly double BoardWidthUnits =
        KeyboardLayout.Rows.Select(r => r.Sum(WidthUnits)).DefaultIfEmpty(1).Max();

    // Stable per-key 0…1. Rain and glitter need randomness that survives a
    // re-render, otherwise every colour change re-shuffles the board.
    private static double KeyJitter(int row, int col)
    {
        int h = (row * 73856093) ^ (col * 19349663);
        h = (h ^ (h >> 13)) * 1274126177;
        return ((h ^ (h >> 16)) & 0xFFFF) / (double)0xFFFF;
    }

    // Per-key animation inputs, emitted once as custom properties so CSS can
    // place an effect anywhere on the board.
    //
    // Position cannot be derived in CSS: .krow's children mix .kgap divs, hidden
    // nav spacers, .key-slot wrappers and bare .key divs, so an element's child
    // index has no relation to its column — and a tall key inside .key-slot is
    // only ever that slot's first child, so it never matched at all.
    //
    //   --fx-hue  phase for a rainbow spread, from x plus a small per-row shift.
    //             Spectrum deliberately ignores it — there the whole board is one
    //             colour at a time. Kept for the spread-colour effects (Colourful)
    //             still to come.
    //   --fx-x    cumulative width units from the left edge. Ripples uses this and
    //             --fx-y directly as its ring's coordinate space: JS copies the
    //             pressed key's own pair onto #keyboard, so the distance is
    //             consistent no matter what the units mean.
    //   --fx-y    row index. One row is unit+gap of travel and one --fx-x step is
    //             too (widths plus their gaps), so the two axes are the same scale
    //             and the ring comes out round.
    //   --fx-d    distance from the board centre, in units. Nothing reads it, and a
    //             radial effect is exactly where this space breaks: gaps are not
    //             counted, so a 4-key numpad row accumulates four widths while the
    //             20-key row above it accumulates twenty, and the same --fx-d lands at
    //             very different physical distances. Outward measures real geometry.
    //   --fx-r    stable 0…1 jitter
    //
    // All unitless except the hue; CSS multiplies them into delays. Note these are
    // width units with no gaps counted, so they are a consistent space for measuring
    // *between* keys, but not a physical x: rows with different key counts put the
    // same --fx-x at different places on the deck. Falling needs the real thing and
    // measures it with getBoundingClientRect.
    private static string KeyFxStyle(List<KeyDef> row, int col, int rowIdx)
    {
        double x = 0;
        for (int j = 0; j < col; j++) x += WidthUnits(row[j]);

        double dx = x + WidthUnits(row[col]) / 2 - BoardWidthUnits / 2;
        double dy = rowIdx - (KeyboardLayout.Rows.Count - 1) / 2.0;
        double hue = -(x * 24 + rowIdx * 12);   // ~20 units wide → ~1.3 spectra across the board

        return FormattableString.Invariant(
            $"--fx-hue:{hue:F0}deg;--fx-x:{x:F2};--fx-y:{rowIdx};--fx-d:{Math.Sqrt(dx * dx + dy * dy):F2};--fx-r:{KeyJitter(rowIdx, col):F3}");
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
    // The selected effect colour, always. This used to fall back to brand red while
    // disconnected, which read as a bug: the accent, the favicon and the background wash
    // all read --steel, so a colour restored from the last session drove the picker but
    // none of them, and they only snapped in once a device was attached. The selection is
    // the selection whether or not a keyboard is plugged in.
    // Effects with no single colour (Spectrum, Colourful) or no light at all (LED Off)
    // stay brand red — see HasPickedColor.
    private const string BrandRed = "#e10600";
    private string ThemeAccent => HasPickedColor ? _hexColor : BrandRed;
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

    // ---- Build stamp ----
    // Which commit the running build came from. The SDK already appends the git
    // revision to AssemblyInformationalVersion (IncludeSourceRevisionInInformational-
    // Version, on by default), so there is nothing to generate: no version file that
    // can drift from the code, no request to GitHub, and it stays honest on Pages
    // because the assemblies are content-hashed — a new build is always a new file.
    private static readonly string BuildSha = ReadBuildSha();

    private static string ReadBuildSha()
    {
        var info = typeof(Home).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var plus = info.IndexOf('+');
        if (plus < 0) return "";                    // built from a tarball: no git to name
        var sha = info[(plus + 1)..];
        return sha.Length > 7 ? sha[..7] : sha;
    }

    // The repo's own address, shared by the header icon and the commit badge so they
    // cannot drift. Written out rather than derived from the page URL: deriving only
    // works on a *.github.io site, and both links should be right on localhost and on a
    // custom domain too.
    private const string RepoUrl = "https://github.com/Shy-Doge/DotJazz";
    private string CommitUrl => $"{RepoUrl}/commit/{BuildSha}";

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
            Console.Error.WriteLine($"Image read failed: {ex}");
        }

        _gifData = data;
        _gifFileName = data is null ? null : e.File.Name;   // keep dropzone for retry on failure
        _gifSizeBytes = e.File.Size;
        _gifPreviewDataUri = data is null ? null : $"data:{ImageMime(data)};base64,{Convert.ToBase64String(data)}";
    }

    // The preview is a data: URI, so it needs the real type — hardcoding
    // image/gif (as this used to) leaves PNG/JPEG/WebP picks blank. Sniffed from
    // the magic bytes rather than e.File.ContentType, which browsers report as
    // empty for extensions they don't recognise.
    private static string ImageMime(byte[] data) => data switch
    {
        [0x89, 0x50, 0x4E, 0x47, ..] => "image/png",
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x47, 0x49, 0x46, ..] => "image/gif",
        [0x42, 0x4D, ..] => "image/bmp",
        [0x52, 0x49, 0x46, 0x46, .., 0x57, 0x45, 0x42, 0x50] => "image/webp",
        _ => "image/png",
    };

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
