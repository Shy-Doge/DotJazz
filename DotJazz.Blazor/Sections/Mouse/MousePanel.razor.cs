using DotJazz.Blazor.Models;
using DotJazz.Core.Enums;
using DotJazz.Core.Mice;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace DotJazz.Blazor.Sections;

/// <summary>
/// Mouse panel module: the ControlHub sections plus the button-remap and
/// macro-editor modals. Binds to Session.Mouse.Settings (the service updates
/// it in place, so a failed write snaps controls back on the next render);
/// local state is only dropdown open-ness and per-drag drafts. Home's deck
/// preview reaches MouseTip / DpiLabelFor / OnMouseButtonClicked /
/// OnActivateStage through a component ref.
/// </summary>
public partial class MousePanel : IDisposable
{
    protected override void OnInitialized()
    {
        Session.Changed += OnSessionChanged;
        _mouseRate = Session.Mouse?.Settings?.ReportRateHz ?? 0;
        // Macros are a lazy scan (five slot reads), but if the panel is already
        // open from before the connect, scan right away so the rows appear
        // instead of a stale scan button.
        if (Sections.IsOpen("mmacro") && Session.MouseMacros is null)
            _ = ScanMacrosAsync();
    }

    public void Dispose() => Session.Changed -= OnSessionChanged;

    private void OnSessionChanged() => InvokeAsync(() =>
    {
        // The rate dropdown mirrors the device (also after a Refresh re-read).
        _mouseRate = Session.Mouse?.Settings?.ReportRateHz ?? _mouseRate;
        StateHasChanged();
    });

    // ---- Mouse (ControlHub) ----
    // The panels bind almost entirely to Session.Mouse.Settings, which the
    // service updates in place on every successful write — so a failed write
    // snaps its control back on the next render with no extra bookkeeping.
    // The only local state is dropdown open-ness and per-drag drafts (sliders
    // commit on release; ControlHub writes are flash writes, one per change).

    private bool _rateMenuOpen;
    private int _mouseRate;
    private readonly Dictionary<int, int> _dpiDrag = [];   // stage -> DPI while dragging
    private int? _fxLevel, _fxSpeed;                       // DPI-light slider drafts

    private bool FxOn => Session.MouseFx.On;
    private int FxMode => Session.MouseFx.Mode;
    private int FxLevel => _fxLevel ?? Session.MouseFx.BrightnessLevel;
    private int FxSpeed => _fxSpeed ?? Session.MouseFx.Speed;

    // Vendor UI gating reproduced: Always On has no speed, Breathing ignores
    // brightness (it's swept by the animation), and Off disables both.
    private bool DpiLightDim(string which) => which switch
    {
        "brightness" => !FxOn || FxMode == 2,
        "speed" => !FxOn || FxMode == 1,
        _ => false,
    };

    // The DPI slider walks the sensor's encodable values (50-step up to the
    // first range cap, then coarser), so a drag can never land on a DPI the
    // firmware would silently round.
    private AjazzMouse? _dpiTableFor;
    private int[] _dpiTable = [];
    private int[] DpiTable(AjazzMouse m)
    {
        if (!ReferenceEquals(_dpiTableFor, m))
        {
            _dpiTableFor = m;
            _dpiTable = [.. m.BuildDpiStepTable()];
        }
        return _dpiTable;
    }

    private int DpiStepCount(AjazzMouse m) => DpiTable(m).Length;

    private int DpiSliderIndex(AjazzMouse m, int stage)
    {
        var steps = DpiTable(m);
        var dpi = _dpiDrag.TryGetValue(stage, out var drag)
            ? drag
            : m.Settings?.DpiStages.ElementAtOrDefault(stage)?.X ?? steps[0];
        return Math.Max(0, Array.IndexOf(steps, dpi));
    }

    public string DpiLabelFor(int stage, int saved)
        => _dpiDrag.TryGetValue(stage, out var drag) ? drag.ToString() : saved.ToString();

    private void OnDpiDrag(int stage, int pos)
        => _dpiDrag[stage] = ParseStep(pos, DpiTable(Session.Mouse!), 0);

    private async Task OnDpiCommit(int stage, int pos)
    {
        var m = Session.Mouse;
        _dpiDrag.Remove(stage);
        if (m?.Settings is null) return;
        var dpi = ParseStep(pos, DpiTable(m), m.Settings.DpiStages[stage].X);
        if (dpi != m.Settings.DpiStages[stage].X)
            await Session.ApplyDpiStageAsync(stage, dpi);
    }

    private static int ParseStep(int pos, int[] steps, int fallback)
        => pos >= 0 && pos < steps.Length ? steps[pos] : fallback;

    public async Task OnActivateStage(int stage)
    {
        if (Session.Mouse?.Settings is { } s && s.ActiveDpiStage == stage) return;
        await Session.ApplyActiveDpiStageAsync(stage);
    }

    private async Task OnDpiColorAsync(int stage, ChangeEventArgs e)
    {
        if (e.Value?.ToString() is string hex && hex.Length == 7)
            await Session.ApplyDpiColorAsync(stage, hex);
    }

    private static IEnumerable<int> AvailableReportRates(AjazzMouse m)
        => m.SupportedReportRates.Where(hz => hz <= m.ConnectionMaxReportRate);

    private static IEnumerable<(string Label, int Hz)> RateChoices(AjazzMouse m)
        => AvailableReportRates(m).Select(hz => ($"{hz} Hz", hz));

    // Polling-rate ceiling and link kind for the hint under the picker.
    private static int ConnMaxHz(AjazzMouse m) => m.ConnectionMaxReportRate;
    private static string ConnKind(AjazzMouse m) => m.ConnectionType.IsWired() ? "wired" : "2.4 GHz";
    private static string ConnLabel(AjazzMouse m) => m.ConnectionType.IsWired()
        ? $"USB wired · up to {ConnMaxHz(m)} Hz"
        : $"2.4 GHz dongle · up to {ConnMaxHz(m)} Hz";

    private async Task OnRatePickedAsync(int hz)
    {
        _rateMenuOpen = false;
        if (Session.Mouse?.Settings is { } s && s.ReportRateHz == hz) return;
        await Session.ApplyReportRateAsync(hz);   // Changed-event re-render shows device truth
    }

    // Mode picker for the DPI light field. Selecting Off (0) mirrors the
    // device-off state; the vendor's own gating is in DpiLightDim.
    private static readonly (string Label, int Mode)[] DpiLightModes =
        [("Off", 0), ("Always On", 1), ("Breathing", 2)];

    private async Task OnDpiLightModeAsync(int mode)
    {
        if (mode == 0)
        {
            if (!FxOn) return;
            await Session.ApplyDpiLightOnAsync(false);
        }
        else
        {
            if (FxOn && FxMode == mode) return;
            await Session.ApplyDpiLightModeAsync((byte)mode);
        }
    }

    private void OnFxLevelInput(int v) => _fxLevel = Math.Clamp(v, 1, 10);

    private void OnFxSpeedInput(int v) => _fxSpeed = Math.Clamp(v, 1, 5);

    private async Task OnDpiLightBrightnessAsync(int level)
    {
        _fxLevel = null;
        if (level != Session.MouseFx.BrightnessLevel)
            await Session.ApplyDpiLightBrightnessAsync(level);
    }

    private async Task OnDpiLightSpeedAsync(int speed)
    {
        _fxSpeed = null;
        if (speed != Session.MouseFx.Speed)
            await Session.ApplyDpiLightSpeedAsync(speed);
    }

    private async Task OnRefreshMouse() => await Session.RefreshMouseAsync();

    // ---- Mouse sensor / advanced / remap / profiles ----

    // Gear-count picker walks the model's stage range (2..MaxDpiStages).
    private static IEnumerable<(string Label, int Count)> GearChoices(AjazzMouse m)
        => Enumerable.Range(2, m.MaxDpiStages - 1).Select(n => (n.ToString(), n));

    private static readonly (string Label, int Mode)[] SensorModes = [("LP", 0), ("HP", 1)];

    private static readonly (string Label, bool On)[] LongRangeModes = [("Off", false), ("On", true)];

    private static readonly (string Label, int Mode)[] ReceiverModes =
        [("Report rate", 1), ("Battery", 2), ("Warning only", 3)];

    private static readonly (string Label, int Profile)[] ProfileModes =
        [("1", 0), ("2", 1), ("3", 2), ("4", 3)];

    // 3950-sensor LOD table (vendor locale LODOptions."3950" — the code is the
    // raw flash value, NOT a linear mm step). Other vendors' mice would key off
    // their own sensor string; there is only one model class today.
    private static IReadOnlyList<(string Label, int Code)> LodChoices()
        => [("0.7 mm", 3), ("1 mm", 1), ("2 mm", 2)];

    // Vendor LightOffTimeOptions: raw sleep codes → labels.
    private static readonly (int Code, string Label)[] MouseSleepTable =
    [
        (1, "10 s"), (3, "30 s"), (6, "1 min"), (12, "2 min"),
        (30, "5 min"), (60, "10 min"), (90, "15 min"),
    ];

    private static IEnumerable<(string Label, int Code)> MouseSleepChoices(int current)
        => (MouseSleepTable.Any(o => o.Code == current)
            ? MouseSleepTable
            : [.. MouseSleepTable, ((int)current, $"Custom ({current})")])
            .Select(o => (o.Label, o.Code));

    private static readonly string[] MapButtonNames =
        ["Left Button", "Right Button", "Middle Button", "Back Button", "Forward Button"];

    // Actions the firmware executes entirely on-device — everything from the
    // vendor's System/Special tree that needs no editor. FireKey, ShortcutKey
    // and Macro have their own dialogs upstream and are still on our roadmap.
    private static readonly (string Group, string Label, MouseKeyFunction Fn)[] RemapActions =
    [
        ("", "Disable", new(MouseKeyType.Disable, 0)),
        ("Mouse buttons", "Left Button", new(MouseKeyType.MouseKey, 0x0100)),
        ("Mouse buttons", "Right Button", new(MouseKeyType.MouseKey, 0x0200)),
        ("Mouse buttons", "Middle Button", new(MouseKeyType.MouseKey, 0x0400)),
        ("Mouse buttons", "Back Button", new(MouseKeyType.MouseKey, 0x0800)),
        ("Mouse buttons", "Forward Button", new(MouseKeyType.MouseKey, 0x1000)),
        ("Wheel", "Wheel Left", new(MouseKeyType.TiltRoll, 0x0100)),
        ("Wheel", "Wheel Right", new(MouseKeyType.TiltRoll, 0x0200)),
        ("DPI", "DPI Cycle", new(MouseKeyType.DpiSwitch, 0x0100)),
        ("DPI", "DPI +", new(MouseKeyType.DpiSwitch, 0x0200)),
        ("DPI", "DPI −", new(MouseKeyType.DpiSwitch, 0x0300)),
        ("DPI", "DPI Lock…", new(MouseKeyType.DpiLock, 800)),
        ("System", "Switch Report Rate", new(MouseKeyType.ReportRateSwitch, 0)),
        ("System", "Switch Profile", new(MouseKeyType.ProfileSwitch, 0)),
    ];

    private static readonly int[] DpiLockValues =
        [100, 200, 300, 400, 500, 600, 700, 800, 900, 1000, 1100, 1200];

    // Picking happens in the modal (deck click or sidebar row) — one flow,
    // the same the keyboard caps use.
    private bool _showMouseMapModal;
    private int _mouseMapBtn;
    private bool _mouseMapLockSub;
    private bool _mouseMapMacroTab;            // actions (false) / run macro (true)
    private string _mouseMapSearch = "";

    // Same picker shape as the keyboard's Remap Key modal (Home.razor).
    private static readonly (string Label, bool Macro)[] RemapTabs =
        [("Action", false), ("Run macro", true)];

    // Preview tooltip: "Back Button" factory, "Back Button → DPI Cycle" when remapped.
    public string MouseTip(int btn)
    {
        var fn = CurrentMap(btn);
        return IsDefaultMap(btn, fn) ? MapButtonNames[btn] : $"{MapButtonNames[btn]} → {MapLabel(fn)}";
    }

    private static bool IsDefaultMap(int btn, MouseKeyFunction f)
        => f.Type == MouseKeyType.MouseKey && f.Param == 0x0100 << btn;

    public void OnMouseButtonClicked(int btn)
    {
        if (Session.Mouse is not { } m || !m.Features.HasFlag(MouseFeatures.Remap)) return;
        _mouseMapBtn = btn;
        _mouseMapLockSub = false;
        _mouseMapMacroTab = false;
        _mouseMapSearch = "";
        _showMouseMapModal = true;
        // The Run-macro tab reads the cached slots; kick the one-time flash
        // scan here so switching tabs needs no waiting of its own (no-op
        // once loaded; NotifyChanged re-renders the panel when it lands).
        _ = Session.EnsureMouseMacrosLoadedAsync();
        // Deck clicks arrive through a component ref from Home (the preview
        // lives in the stage, the modal here). Blazor only re-renders the
        // handler's own component, and MousePanel has no parameters to mark
        // it dirty — so the popup must ask for its own render. Sidebar-row
        // clicks re-render anyway; the extra schedule coalesces away.
        StateHasChanged();
    }

    private void CloseMouseMapModal() => _showMouseMapModal = false;

    // Panel-level escape hatch (the keyboard's Clear-all-remaps twin): puts
    // every button back on its factory key, so a mouse whose only left click
    // sits on an awkward button is never stuck.
    private async Task ClearAllMouseMapsAsync() => await Session.ClearKeyFunctionsAsync();

    // The Macros panel scans its five slots on first expand (~1 s of flash
    // reads) so connecting never waits on them.
    private async Task OnMacrosToggled()
    {
        Sections.Toggle("mmacro");
        if (Sections.IsOpen("mmacro") && Session.MouseMacros is null) await ScanMacrosAsync();
    }

    private async Task ScanMacrosAsync()
    {
        if (_macroBusy) return;
        _macroBusy = true;
        await Session.EnsureMouseMacrosLoadedAsync();
        _macroBusy = false;
    }

    private IEnumerable<(string Group, string Label, MouseKeyFunction Fn)> FilteredMouseActions()
    {
        var acts = RemapActions.AsEnumerable();
        // Vendor rule: the left button can't be disabled. Everything else is
        // free — losing the last Left Button mapping is fine, and "Clear all
        // remaps" restores factory if the mouse ends up clickless.
        if (_mouseMapBtn == 0) acts = acts.Where(a => a.Fn.Type != MouseKeyType.Disable);
        if (!string.IsNullOrWhiteSpace(_mouseMapSearch))
            acts = acts.Where(a => a.Label.Contains(_mouseMapSearch, StringComparison.OrdinalIgnoreCase));
        return acts;
    }

    private async Task OnMouseActionPicked(MouseKeyFunction fn)
    {
        if (fn.Type == MouseKeyType.DpiLock) { _mouseMapLockSub = true; return; }   // value grid
        var cur = CurrentMap(_mouseMapBtn);
        _showMouseMapModal = false;
        if (SameMap(cur, fn)) return;
        await Session.ApplyKeyFunctionAsync(_mouseMapBtn, fn.Type, fn.Param);
    }

    // Run-macro tab: bind the button to the macro already stored in its own
    // slot — the exact wire shape the editor's save writes (type 6,
    // param = button << 8 | loop), just without re-writing the steps.
    private Task AssignSlotMacroAsync()
    {
        int loop = Session.MouseMacros?[_mouseMapBtn]?.Loop ?? MouseMacro.LoopUntilReleased;
        return OnMouseActionPicked(
            new MouseKeyFunction(MouseKeyType.Macro, (ushort)((_mouseMapBtn << 8) | (loop & 0xFF))));
    }

    private async Task OnMouseLockPicked(int dpi)
    {
        var cur = CurrentMap(_mouseMapBtn);
        _showMouseMapModal = false;
        if (cur.Type == MouseKeyType.DpiLock && cur.Param == dpi) return;
        await Session.ApplyKeyFunctionAsync(_mouseMapBtn, MouseKeyType.DpiLock, dpi);
    }

    private async Task ClearMouseMapAsync()
    {
        var btn = _mouseMapBtn;
        _showMouseMapModal = false;
        await Session.ApplyKeyFunctionAsync(btn, MouseKeyType.MouseKey, 0x0100 << btn);
    }

    // An unwritten KeyFunction region means factory defaults: L/R/M/back/fwd.
    private MouseKeyFunction CurrentMap(int btn)
    {
        var funcs = Session.Mouse?.Settings?.KeyFunctions;
        return funcs is not null && btn < funcs.Length
            ? funcs[btn]
            : new MouseKeyFunction(MouseKeyType.MouseKey, 0x0100 << btn);
    }

    // The DPI-Lock row matches on type alone (its value is picked in a submenu);
    // every other action distinguishes by parameter.
    private static bool SameMap(MouseKeyFunction a, MouseKeyFunction b)
        => a.Type == b.Type && (a.Type == MouseKeyType.DpiLock || a.Param == b.Param);

    private string MapLabel(MouseKeyFunction f) => f.Type switch
    {
        MouseKeyType.Disable => "Disable",
        MouseKeyType.MouseKey => f.Param switch
        {
            0x0100 => "Left Button", 0x0200 => "Right Button", 0x0400 => "Middle Button",
            0x0800 => "Back Button", 0x1000 => "Forward Button",
            _ => $"Mouse key 0x{f.Param:x4}",
        },
        MouseKeyType.DpiSwitch => f.Param switch
        {
            0x0100 => "DPI Cycle", 0x0200 => "DPI +", 0x0300 => "DPI −",
            _ => "DPI Switch",
        },
        MouseKeyType.TiltRoll => f.Param switch { 0x0100 => "Wheel Left", 0x0200 => "Wheel Right", _ => "Wheel Tilt" },
        MouseKeyType.FireKey => "Fire key",
        MouseKeyType.ShortcutKey => $"Shortcut 0x{f.Param:x4}",
        // Macro param = button index << 8 | loop; the recording itself is the
        // button's own slot — so the label is that slot's name, once loaded.
        MouseKeyType.Macro => MacroDisplayName(f.Param >> 8),
        MouseKeyType.ReportRateSwitch => "Switch Report Rate",
        MouseKeyType.LightSwitch => "Switch Light",
        MouseKeyType.ProfileSwitch => "Switch Profile",
        MouseKeyType.DpiLock => $"DPI Lock {f.Param}",
        MouseKeyType.WheelRoll => "Wheel Scroll",
        _ => $"Action {f.Type}/0x{f.Param:x4}",
    };

    // ---- Mouse macros (per-button recording, editor modal) ----

    private string MacroDisplayName(int button)
    {
        var m = button is >= 0 and < 5 ? Session.MouseMacros?[button] : null;
        return m is { IsEmpty: false } mm
            ? (string.IsNullOrEmpty(mm.Name) ? "Macro" : $"Macro “{mm.Name}”")
            : "Macro";
    }

    // Loop-mode picker entries. 254/255/253 are the wire specials; the last
    // one ("Fixed count") parks on 0 and reveals a 1..250 counter — the same
    // split the vendor's dropdown makes (cycleTimes 253..255 vs a count).
    private static readonly (string Label, int Loop)[] MacroLoops =
    [
        ("Loop until released", MouseMacro.LoopUntilReleased),
        ("Loop until any key", MouseMacro.LoopUntilAny),
        ("Loop until pressed again", MouseMacro.LoopUntilPressed),
        ("Fixed count", 0),
    ];

    // Mouse-button quick-inserts — the vendor's InsertEventOptions list:
    // type 4 with the button bit, inserted as a press+release pair.
    private static readonly (string Label, ushort Bit)[] MacroMouseKeys =
    [("Left", 0x01), ("Right", 0x02), ("Middle", 0x04), ("Back", 0x08), ("Forward", 0x10)];

    private bool _showMacroEditor;
    private int _macroBtn;
    private string _macroName = "";
    private int _macroLoop = MouseMacro.LoopUntilReleased;   // 0 = fixed count via _macroCount
    private int _macroCount = 1;
    private List<MouseMacroStep> _macroSteps = [];
    private bool _macroRecording;
    private bool _macroBusy;

    private async Task OpenMacroEditorAsync(int btn)
    {
        if (_macroBusy) return;
        _macroBusy = true;                       // the slot read takes ~0.2 s
        await Session.EnsureMouseMacrosLoadedAsync();
        _macroBusy = false;
        _macroBtn = btn;
        var existing = Session.MouseMacros?[btn];
        _macroName = existing?.Name ?? "";
        _macroSteps = existing is { IsEmpty: false } m ? [.. m.Steps] : [];
        var lp = existing?.Loop ?? MouseMacro.LoopUntilReleased;
        if (lp is MouseMacro.LoopUntilPressed or MouseMacro.LoopUntilReleased or MouseMacro.LoopUntilAny)
            _macroLoop = lp;
        else
        {
            _macroLoop = 0;
            _macroCount = Math.Clamp(lp == 0 ? 1 : lp, 1, 250);
        }
        _showMacroEditor = true;
    }

    private void CloseMacroEditor()
    {
        _showMacroEditor = false;
        if (_macroRecording) _ = StopMacroRecordAsync();
    }

    private async Task ToggleMacroRecordAsync()
    {
        if (!_macroRecording)
        {
            await JS.InvokeVoidAsync("DotJazzMacroRec.start");
            _macroRecording = true;
        }
        else await StopMacroRecordAsync();
    }

    private async Task StopMacroRecordAsync()
    {
        var steps = await JS.InvokeAsync<List<MouseMacroStep>>("DotJazzMacroRec.stop");
        _macroRecording = false;
        foreach (var s in steps)
        {
            if (_macroSteps.Count >= MouseMacroCodec.MaxSteps) break;   // vendor cap, 70
            _macroSteps.Add(s);
        }
    }

    private void InsertMacroMouse(ushort bit)
    {
        if (_macroSteps.Count + 2 > MouseMacroCodec.MaxSteps) return;
        _macroSteps.Add(new MouseMacroStep(true, 4, bit, 0));
        _macroSteps.Add(new MouseMacroStep(false, 4, bit, 0));
    }

    // Editor rows for the shared MacroSteps component.
    private List<MacroStepRow> MouseStepRows() =>
        [.. _macroSteps.Select(s =>
            new MacroStepRow(s.Press, MouseMacroKeys.Label(s.KeyType, s.Value), s.DelayAfterMs))];

    private void RemoveMacroStep(int idx)
    {
        if (idx >= 0 && idx < _macroSteps.Count) _macroSteps.RemoveAt(idx);
    }

    private void SetMacroStepDelay(int idx, int ms)
    {
        if (idx >= 0 && idx < _macroSteps.Count)
            _macroSteps[idx] = _macroSteps[idx] with { DelayAfterMs = (ushort)Math.Clamp(ms, 0, 65535) };
    }

    private async Task SaveMacroAsync()
    {
        if (_macroBusy || _macroRecording || _macroSteps.Count == 0) return;
        _macroBusy = true;
        var macro = new MouseMacro(
            MouseMacroCodec.TrimToBytes(_macroName.Trim(), MouseMacroCodec.MaxNameBytes),
            _macroLoop == 0 ? Math.Clamp(_macroCount, 1, 250) : _macroLoop,
            [.. _macroSteps]);
        var ok = await Session.SaveMouseMacroAsync(_macroBtn, macro);
        _macroBusy = false;
        if (ok) { _showMacroEditor = false; _showMouseMapModal = false; }
    }

    private async Task DeleteMacroAsync()
    {
        if (_macroBusy || _macroRecording) return;
        _macroBusy = true;
        var ok = await Session.ClearMouseMacroAsync(_macroBtn);   // zeroes slot, restores default key
        _macroBusy = false;
        if (ok) { _showMacroEditor = false; _showMouseMapModal = false; }
    }

    private bool _confirmFactory;
    private bool _factoryBusy;

    private async Task OnFactoryResetAsync()
    {
        if (_factoryBusy) return;
        if (!_confirmFactory)
        {
            _confirmFactory = true;
            _ = FactoryConfirmExpireAsync();
            return;
        }
        _confirmFactory = false;
        _factoryBusy = true;
        await Session.RestoreFactoryAsync();
        _factoryBusy = false;
    }

    private async Task FactoryConfirmExpireAsync()
    {
        await Task.Delay(3000);
        if (_confirmFactory)
        {
            _confirmFactory = false;
            await InvokeAsync(StateHasChanged);
        }
    }
}
