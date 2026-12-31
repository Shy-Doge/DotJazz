using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using System.Reflection;
using DotJazz.Blazor.Models;
using DotJazz.Blazor.Sections;
using DotJazz.Blazor.Services;
using DotJazz.Blazor.Shared;
using DotJazz.Core.Enums;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Mice;
using DotJazz.Core.Utils;

namespace DotJazz.Blazor.Pages;

/// <summary>
/// Code-behind for Home.razor. The repeated UI shapes (sections, modals,
/// pickers, sliders, previews) live in components under Shared/ — this file
/// keeps device-facing state and handlers.
/// </summary>
public partial class Home
{
    // Route parameter for the catch-all @page "/{*path}" — Blazor requires a
    // matching [Parameter] for every route placeholder; the value itself is
    // irrelevant (the app is a single page).
    [Parameter] public string? Path { get; set; }

    private bool _connecting;

    // Remap modal state
    private bool _showRemapModal;
    private KeyDef? _remapTarget;
    private string _remapSearch = "";

    protected override void OnInitialized()
    {
        Session.Changed += OnSessionChanged;
        Session.DeviceRemapStateDirty += ScheduleSave;   // pushed-key map persists too
        Sections.Changed += ScheduleSave;   // collapse state persists with the settings
    }

    public void Dispose()
    {
        Session.Changed -= OnSessionChanged;
        Session.DeviceRemapStateDirty -= ScheduleSave;
        Sections.Changed -= ScheduleSave;
        _saveDebounce?.Cancel();
        _idleRef?.Dispose();
    }

    private void OnSessionChanged() => InvokeAsync(StateHasChanged);

    // ---- Persisted settings (localStorage) ----
    // Restored on first render; every change handler below calls
    // ScheduleSave() so a page reload finds the studio exactly as left off.

    // Open/closed lives in SectionState (shared with the extracted modules);
    // these two remain for the markup of the sections still in this page.
    private CancellationTokenSource? _saveDebounce;
    private bool Open(string id) => Sections.IsOpen(id);
    private void ToggleSection(string id) => Sections.Toggle(id);

    // ---- Theme ----
    // html.light flips the semantic CSS variables (see app.css). The class is
    // applied pre-paint by the bootstrap script in index.html; Blazor keeps it
    // in sync after load, import and toggle.
    private bool _light;

    // ---- Background ----
    // Cosmetic only: DotJazzBg (index.html) owns the layers and the koi sim,
    // Blazor just pushes the persisted choice and keeps the blob in step —
    // same arrangement as the theme above.
    private string _bg = "koi";
    private int _fish = 5;
    private string _motion = "auto";

    private static readonly (string Label, string Value)[] Backdrops =
        [("Koi pond", "koi"), ("Grid", "grid"), ("Off", "off")];

    private static readonly (string Label, string Value)[] MotionModes =
        [("Auto", "auto"), ("Full", "full"), ("Reduced", "reduced")];

    private async Task SetBackground(string bg)
    {
        _bg = bg;
        await JS.InvokeVoidAsync("DotJazzBg.set", bg);
        await ArmIdleWatcher();
        // Leaving koi while idle-zened: nothing will ever wake it, so the
        // watcher's exit has to come with the watcher.
        if (_zenAuto) { _zen = _zenAuto = false; await ApplyView(); }
        ScheduleSave();
    }

    private async Task SetFish(int n)
    {
        _fish = Math.Clamp(n, 2, 14);
        await JS.InvokeVoidAsync("DotJazzBg.setDensity", _fish);
        ScheduleSave();
    }

    // "auto" defers to prefers-reduced-motion (js/pond.js owns that logic);
    // full/reduced are the manual hammers.
    private async Task SetMotion(string m)
    {
        _motion = m is "full" or "reduced" ? m : "auto";
        await JS.InvokeVoidAsync("DotJazzBg.setMotion", _motion);
        ScheduleSave();
    }

    private async Task ToggleTheme()
    {
        _light = !_light;
        await JS.InvokeVoidAsync("DotJazzTheme.setLight", _light);
        ScheduleSave();
    }

    // ---- View chrome ----
    // CRT overlay and zen (backdrop-only) mode: both are just classes on
    // <html> (DotJazzView in index.html applies them; the boot script does
    // the same pre-paint from the saved blob). The eye button in the brand
    // cluster toggles zen, the settings modal toggles CRT.
    //
    // Zen has two doors in. The button is manual and persists. The other is
    // the idle watcher: while a koi pond shows, a minute without mouse or
    // keyboard slides the studio away on its own — and the next bit of
    // activity (OnWake) slides it back. Auto zen never persists; a snapshot
    // that stored "hidden" after an idle would boot into a UI the user never
    // asked to hide.
    private bool _crt;
    private bool _zen;
    private bool _zenAuto;
    private DotNetObjectReference<Home>? _idleRef;

    private ValueTask ApplyView() =>
        JS.InvokeVoidAsync("DotJazzView.set", _crt, _zen, _zenAuto);

    private async Task ToggleZen()
    {
        _zen = !_zen;
        _zenAuto = false;   // a human touched the door
        await ApplyView();
        ScheduleSave();
    }

    private async Task SetCrt(bool on)
    {
        _crt = on;
        await ApplyView();
        ScheduleSave();
    }

    [JSInvokable]
    public Task OnIdle() => InvokeAsync(async () =>
    {
        if (_zen) return;
        _zen = _zenAuto = true;
        await ApplyView();
        StateHasChanged();
    });

    [JSInvokable]
    public Task OnWake() => InvokeAsync(async () =>
    {
        if (!_zen || !_zenAuto) return;   // manual zen ignores activity
        _zen = _zenAuto = false;
        await ApplyView();
        StateHasChanged();
    });

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        var s = await Settings.LoadAsync();
        if (s is not null)
        {
            ApplySnapshot(s);
            // The pushed-key map describes the HARDWARE, not preferences:
            // only the locally stored settings may seed it. An import keeps
            // whatever this browser already knows about the connected board
            // (imported files routinely lack the map, and their entries
            // would speak for a keyboard on somebody else's desk).
            Session.RestoreDeviceRemapKeys(s.DeviceRemapKeys);
            if (DateTime.TryParse(s.SavedAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t))
                _savedAt = t;
        }
        await JS.InvokeVoidAsync("DotJazzTheme.setLight", _light);
        await JS.InvokeVoidAsync("DotJazzBg.set", _bg);
        await JS.InvokeVoidAsync("DotJazzBg.setDensity", _fish);
        await JS.InvokeVoidAsync("DotJazzBg.setMotion", _motion);
        _idleRef = DotNetObjectReference.Create(this);
        await ArmIdleWatcher();
        await ApplyView();
        StateHasChanged();
    }

    /// <summary>The idle watcher exists for the pond only — grid/off users
    /// never asked for a screensaver.</summary>
    private ValueTask ArmIdleWatcher() =>
        JS.InvokeVoidAsync("DotJazzView.setIdle", _idleRef, _bg == "koi");

    /// <summary>
    /// Push a snapshot into UI + session state. Shared by the startup restore
    /// and the settings import. Clamps/validates everything — the blob may
    /// come from an older version or a hand-edited file, and an out-of-range
    /// enum would render a slider with no thumb or send garbage on connect.
    /// Replaces (not merges) remaps and collapsed sections.
    /// </summary>
    private void ApplySnapshot(SettingsService.Snapshot s)
    {
        Session.DraftEffect = Enum.IsDefined((Effect)s.Effect) ? (Effect)s.Effect : Effect.Static;
        if (s.HexColor is { Length: 7 } hex && hex[0] == '#') Session.DraftHex = hex;
        Session.Rgb.Speed = (Speed)Math.Clamp(s.Speed, 0, 5);
        Session.Rgb.Brightness = (Brightness)Math.Clamp(s.Brightness, 0, 5);
        Session.Rgb.Direction = s.Direction == 1 ? Direction.RightToLeft : Direction.LeftToRight;
        Session.ResponseLevel = (ResponseLevel)Math.Clamp(s.ResponseLevel, 1, 5);
        if (Enum.IsDefined((SleepTime)s.SleepTime)) Session.SleepTime = (SleepTime)s.SleepTime;
        Session.DebounceStep = Math.Clamp(s.DebounceStep, 0, 4);
        Session.FnToggle = s.FnToggle;
        Session.DisableWin = s.DisableWin;
        Session.DisableAltTab = s.DisableAltTab;
        Session.DisableAltF4 = s.DisableAltF4;
        if (Enum.IsDefined((SystemMode)s.SystemMode)) Session.SystemMode = (SystemMode)s.SystemMode;
        Session.WinLock = s.WinLock;
        Session.DraftRainbow = s.Rainbow;
        Session.SelfDefineColors.Clear();
        foreach (var (led, rgb) in s.SelfDefine) Session.SelfDefineColors[led] = rgb;
        Session.SyncRgbFromDraft();
        Session.KeyRemaps.Clear();
        foreach (var (idx, code) in s.Remaps) Session.KeyRemaps[idx] = code;
        for (int i = 0; i < StudioSession.KeyboardMacroSlots; i++)
            Session.KeyboardMacros[i] = i < s.Macros.Count ? s.Macros[i] : null;
        Session.KeyMacroBinds.Clear();
        foreach (var (idx, b) in s.MacroBinds)
            if (b.Slot is >= 0 and < StudioSession.KeyboardMacroSlots &&
                Enum.IsDefined((MacroPlay)b.Play))
                Session.KeyMacroBinds[idx] = (b.Slot, (MacroPlay)b.Play, Math.Clamp(b.Count, 1, 255));
        Sections.Replace(s.Collapsed);
        _light = s.Theme == "light";
        _bg = s.Background is "grid" or "koi" or "off" ? s.Background : "koi";
        _fish = Math.Clamp(s.FishCount, 2, 14);
        _motion = s.Motion is "full" or "reduced" ? s.Motion : "auto";
        _crt = s.Crt;
        _zen = s.HideUI;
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
        Effect = (int)Session.DraftEffect,
        HexColor = Session.DraftHex,
        Speed = (int)Session.Rgb.Speed,
        Brightness = (int)Session.Rgb.Brightness,
        Direction = (int)Session.Rgb.Direction,
        ResponseLevel = (int)Session.ResponseLevel,
        SleepTime = (int)Session.SleepTime,
        DebounceStep = Session.DebounceStep,
        FnToggle = Session.FnToggle,
        DisableWin = Session.DisableWin,
        DisableAltTab = Session.DisableAltTab,
        DisableAltF4 = Session.DisableAltF4,
        SystemMode = (int)Session.SystemMode,
        WinLock = Session.WinLock,
        Rainbow = Session.DraftRainbow,
        SelfDefine = new Dictionary<int, int>(Session.SelfDefineColors),
        Remaps = new(Session.KeyRemaps),
        Macros = [.. Session.KeyboardMacros],
        MacroBinds = Session.KeyMacroBinds.ToDictionary(
            kv => kv.Key,
            kv => new SettingsService.Snapshot.MacroBindDto
            { Slot = kv.Value.Slot, Play = (int)kv.Value.Play, Count = kv.Value.Count }),
        Collapsed = Sections.Collapsed,
        Theme = _light ? "light" : "dark",
        Background = _bg,
        FishCount = _fish,
        Motion = _motion,
        Crt = _crt,
        HideUI = _zen && !_zenAuto,
        DeviceRemapKeys = Session.CaptureDeviceRemapKeys(),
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

    // Generated from the registries (KeyboardRegistry/MouseRegistry vendor
    // ids via UdevRules) — new models need no edit here. The static
    // pre-paint banner in index.html keeps its own copy; the console host
    // warns when the two drift apart (UdevRules.CheckStaticBanner).
    private static string UdevRule => UdevRules.Text();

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
            await JS.InvokeVoidAsync("DotJazzBg.set", _bg);
            await JS.InvokeVoidAsync("DotJazzBg.setDensity", _fish);
            await JS.InvokeVoidAsync("DotJazzBg.setMotion", _motion);
            await ArmIdleWatcher();
            await ApplyView();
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

        if (Session.Keyboard is not null)
        {
            // Push the UI's current settings so the device matches what the
            // panel shows the moment you connect (previously nothing was sent
            // until you touched a control, so the keyboard kept whatever mode
            // it booted in while the UI claimed otherwise).
            if (RgbConfig.GetEffectCode(Session.DraftEffect, Session.Keyboard.CommunicationFormat) is null)
                Session.DraftEffect = Effect.Static;
            Session.SyncRgbFromDraft();
            await Session.ApplyRgbAsync();
            // The keyboard forgets remaps on power cycle — re-push whatever
            // the browser had saved so the board matches the preview. Push
            // unconditionally: an imported settings set can have REMOVED all
            // remaps/macros, and the board's stale entries must go then too
            // (PushRemapsOnConnectAsync restores keys that fell out of the
            // tables by name, for the per-key radio/SinoWealth protocols).
            if (Session.Keyboard.Features.HasFlag(KeyboardFeatures.KeyRemap))
                await Session.PushRemapsOnConnectAsync();
            if (Session.Keyboard.Features.HasFlag(KeyboardFeatures.Macros))
                await Session.PushMacrosAsync();
        }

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
    // Preview highlight: key carries a remap or a macro binding.
    private bool KeyIsRemapped(KeyDef k) =>
        k.KeyIndex is int i && (Session.KeyRemaps.ContainsKey(i) || Session.KeyMacroBinds.ContainsKey(i));

    // Hover tooltip for the preview: key name, plus "→ X" when remapped.
    private string KeyTooltip(KeyDef key)
    {
        var name = string.IsNullOrEmpty(key.Label) ? "Space" : key.Label;
        if (key.KeyIndex is not int idx) return name;
        if (Session.KeyMacroBinds.TryGetValue(idx, out var mb))
            return $"{name} → {(Session.KeyboardMacros[mb.Slot] is { } m && m.Name.Length > 0 ? m.Name : $"M{mb.Slot + 1}")}";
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
    private string? CurrentRemapTargetName
    {
        get
        {
            if (_remapTarget?.KeyIndex is not int idx) return null;
            if (Session.KeyMacroBinds.TryGetValue(idx, out var mb))
                return Session.KeyboardMacros[mb.Slot] is { } m && m.Name.Length > 0
                    ? $"M{mb.Slot + 1} · {m.Name}"
                    : $"M{mb.Slot + 1}";
            return Session.KeyRemaps.TryGetValue(idx, out var code)
                ? HidKeycodes.All.FirstOrDefault(k => k.Code == code).Name ?? $"0x{code:x2}"
                : null;
        }
    }

    // ---- Remap modal ----
    // Self-define preview: each key carries its painted colour inline (the
    // nearest --key-color wins over the deck default); unpainted keys show
    // dark — off is a state the board really has.
    private string? SelfDefineKeyStyle(KeyDef key)
    {
        if (Session.DraftEffect != Effect.SelfDefine || key.KeyIndex is not int led) return null;
        if (Session.SelfDefineColors.TryGetValue(led, out var rgb))
        {
            var hex = $"#{rgb:x6}";
            return $";--key-color:{hex};--key-glow-color:{StudioSession.ToRgba(hex, Session.Glow)}";
        }
        return ";--key-color:#0c0d10;--key-glow-color:rgba(0,0,0,0)";
    }

    private void OnKeyClicked(KeyDef key)
    {
        Session.EffectMenuOpen = false;   // board clicks are outside the sidebar backdrop
        if (!Session.IsConnected) return;

        // Self-define turns the deck into the paint canvas: a click lays the
        // picker colour on that key (black = off). No remap modal.
        if (Session.DraftEffect == Effect.SelfDefine && key.KeyIndex is int led)
        {
            Session.PaintSelfDefineKey(led, Session.PickedRgb);
            return;
        }

        _remapTarget = key;
        _remapSearch = "";
        if (key.KeyIndex is int idx && Session.KeyMacroBinds.TryGetValue(idx, out var mb))
        {
            _remapMacroTab = true;
            _remapMacroSel = mb.Slot;
            _remapMacroPlay = mb.Play;
            _remapMacroCount = Math.Max(1, mb.Count);
        }
        else
        {
            _remapMacroTab = false;
            _remapMacroSel = null;
        }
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

    // ---- Macro binding inside the remap modal ----
    // The keymap record for a macro is [06 slot mode count] — same table
    // and frame as key remaps (wired 0x11 dump / radio 03 04), so binding
    // rides the existing table push. Play mode is chosen here (per key),
    // NOT in the macro editor: the board stores it in the key slot.

    private bool _remapMacroTab;                  // keycodes (false) / macros (true)
    private static readonly (string Label, bool Macros)[] RemapTabs =
        [("Key", false), ("Run macro", true)];
    private int? _remapMacroSel;                  // slot shown selected
    private MacroPlay _remapMacroPlay = MacroPlay.Once;
    private int _remapMacroCount = 1;

    private static readonly (string Label, MacroPlay Play)[] MacroPlays =
    [
        ("Once", MacroPlay.Once),
        ("Repeat", MacroPlay.Repeat),
        ("Toggle", MacroPlay.Toggle),
        ("While held", MacroPlay.WhileHeld),
    ];

    private async Task OnMacroBindSelectedAsync(int slot)
    {
        if (_remapTarget?.KeyIndex is int idx)
            await Session.BindKeyToMacroAsync(idx, slot, _remapMacroPlay, _remapMacroCount);
        _showRemapModal = false;
        ScheduleSave();
    }



    // The mouse panel module owns the ControlHub sections, the remap modal and
    // the macro editor; the deck preview reaches them through this ref (null
    // only before the module's first render, when there is no mouse to show).
    private MousePanel? _mousePanel;
    private string MouseTip(int btn) => _mousePanel?.MouseTip(btn) ?? "";
    private string DpiLabelFor(int stage, int saved) => _mousePanel?.DpiLabelFor(stage, saved) ?? saved.ToString();
    private void OnMouseButtonClicked(int btn) => _mousePanel?.OnMouseButtonClicked(btn);
    private Task OnActivateStage(int stage) => _mousePanel?.OnActivateStage(stage) ?? Task.CompletedTask;

    // ---- Mouse preview (deck SVG) ----
    // --dpi-color feeds the LED strip; the mode class picks the animation
    // (breathing pulses, always-on is steady, off is dark). Speed maps to the
    // breathing period. The strip stays flat — no glow — like the real slot.

    private string MouseFxClass => Session.Mouse?.Settings is { DpiEffect.On: true, DpiEffect.Mode: 2 }
        ? "dpi-breath"
        : Session.Mouse?.Settings is { DpiEffect.On: true } ? "dpi-solid" : "";

    private string MouseFxStyle
    {
        get
        {
            if (Session.Mouse?.Settings is not { } s || s.DpiStages.Length == 0)
                return "--dpi-color:transparent";
            var color = Format.Hex(s.DpiStages[Math.Clamp(s.ActiveDpiStage, 0, s.DpiStages.Length - 1)].Color);
            // Light off on the device = nothing lit on the preview. No dash, no glow.
            if (!s.DpiEffect.On) return "--dpi-color:transparent";
            var dur = 4.4 - s.DpiEffect.Speed * 0.62;                               // 3.8s … 1.3s
            return $"--dpi-color:{color}; --dpi-dur:{dur:F1}s";
        }
    }
}
