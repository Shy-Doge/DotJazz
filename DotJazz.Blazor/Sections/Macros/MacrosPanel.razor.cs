using DotJazz.Blazor.Models;
using DotJazz.Blazor.Services;
using DotJazz.Core.Enums;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Mice;
using DotJazz.Core.Utils;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace DotJazz.Blazor.Sections;

/// <summary>
/// Keyboard macros module: the M1–M10 flash-table list, the dotjazz.macros
/// file round-trip, and the slot editor. Draft steps/record state are local;
/// the slots themselves live on the session (SettingsService persists them),
/// and OnChanged asks Home's debounced save after anything worth keeping.
/// </summary>
public partial class MacrosPanel : IDisposable
{
    /// <summary>Raised after a settings-relevant change; Home wires ScheduleSave.</summary>
    [Parameter] public Action? OnChanged { get; set; }

    protected override void OnInitialized() => Session.Changed += OnSessionChanged;

    public void Dispose() => Session.Changed -= OnSessionChanged;

    private void OnSessionChanged() => InvokeAsync(StateHasChanged);

    // ---- Keyboard macros (AK980 flash table) ----
    // Shadow editor: the board can't read macros back, so the slots live
    // in the session (+ browser settings) and every save re-streams the
    // whole table. Names are labels only — the wire carries steps alone.

    private bool _showKbMacroEditor;
    private int _kbMacroSlot;
    private string _kbMacroName = "";
    private List<KeyboardMacroStep> _kbMacroSteps = [];
    private bool _kbMacroRecording;
    private bool _kbMacroBusy;

    private void OpenKbMacroEditor(int slot)
    {
        _kbMacroSlot = slot;
        var m = Session.KeyboardMacros[slot];
        _kbMacroName = m?.Name ?? "";
        _kbMacroSteps = m is not null ? [.. m.Steps] : [];
        _showKbMacroEditor = true;
    }

    private void CloseKbMacroEditor()
    {
        _showKbMacroEditor = false;
        if (_kbMacroRecording) _ = StopKbMacroRecordAsync();
    }

    private async Task ToggleKbMacroRecordAsync()
    {
        if (!_kbMacroRecording)
        {
            await JS.InvokeVoidAsync("DotJazzMacroRec.start");
            _kbMacroRecording = true;
        }
        else await StopKbMacroRecordAsync();
    }

    // The recorder emits the mouse wire model: KeyType 0 = modifier BIT
    // (1…128), 1 = HID usage, 7 = app menu (unreplayable). Keyboard macro
    // steps are plain HID codes, so modifier bits become E0–E7.
    private async Task StopKbMacroRecordAsync()
    {
        var steps = await JS.InvokeAsync<List<MouseMacroStep>>("DotJazzMacroRec.stop");
        _kbMacroRecording = false;
        foreach (var s in steps)
        {
            if (s.KeyType == 7) continue;
            var code = s.KeyType == 0
                ? (byte)(0xE0 + System.Numerics.BitOperations.TrailingZeroCount(s.Value))
                : (byte)s.Value;
            _kbMacroSteps.Add(new KeyboardMacroStep(
                s.Press ? MacroStepKind.KeyDown : MacroStepKind.KeyUp, code, s.DelayAfterMs));
        }
    }

    private void InsertKbMacroMouse(byte bit)
    {
        _kbMacroSteps.Add(new KeyboardMacroStep(MacroStepKind.MouseDown, bit, 0));
        _kbMacroSteps.Add(new KeyboardMacroStep(MacroStepKind.MouseUp, bit, 0));
    }

    // Editor rows for the shared MacroSteps component.
    private List<MacroStepRow> KbStepRows() =>
        [.. _kbMacroSteps.Select(s => new MacroStepRow(
            s.Kind is MacroStepKind.KeyDown or MacroStepKind.MouseDown, KbStepLabel(s), s.DelayMs))];

    private void RemoveKbMacroStep(int idx)
    {
        if (idx >= 0 && idx < _kbMacroSteps.Count) _kbMacroSteps.RemoveAt(idx);
    }

    private void SetKbMacroStepDelay(int idx, int ms)
    {
        if (idx >= 0 && idx < _kbMacroSteps.Count)
            _kbMacroSteps[idx] = _kbMacroSteps[idx] with { DelayMs = (ushort)Math.Clamp(ms, 0, 65535) };
    }

    private static string KbStepLabel(KeyboardMacroStep s) => s.IsMouse
        ? s.Code switch
        {
            0x01 => "L Button", 0x02 => "R Button", 0x04 => "M Button",
            _ => $"Mouse 0x{s.Code:x}",
        }
        : HidKeycodes.All.FirstOrDefault(k => k.Code == s.Code).Name ?? $"0x{s.Code:x2}";

    private async Task SaveKbMacroAsync()
    {
        if (_kbMacroBusy || _kbMacroRecording || _kbMacroSteps.Count == 0) return;
        _kbMacroBusy = true;
        var ok = await Session.SetKeyboardMacroAsync(_kbMacroSlot, _kbMacroName.Trim(), _kbMacroSteps);
        _kbMacroBusy = false;
        if (ok) { _showKbMacroEditor = false; OnChanged?.Invoke(); }
    }

    private async Task DeleteKbMacroAsync()
    {
        if (_kbMacroBusy || _kbMacroRecording) return;
        _kbMacroBusy = true;
        var ok = await Session.ClearKeyboardMacroAsync(_kbMacroSlot);
        _kbMacroBusy = false;
        if (ok) { _showKbMacroEditor = false; OnChanged?.Invoke(); }
    }

    // ---- Macro library file ("dotjazz.macros") ----
    // Names never travel on the wire, so a file is the only way a macro —
    // with its name — leaves the machine it was written on. Import never
    // overwrites: an entry takes its own slot when free, else the first
    // free one; macros the board can't store (Fn, bogus mouse bits) and
    // entries past the last free slot are dropped and counted.

    private string? _macroIoMessage;
    private bool _macroIoOk;

    private async Task ExportMacrosAsync() =>
        await JS.InvokeVoidAsync("DotJazzFiles.download",
            $"dotjazz-macros-{DateTime.Now:yyyyMMdd-HHmmss}.json",
            MacroFile.ToJson(MacroFile.FromSlots(Session.KeyboardMacros)));

    /// <summary>Export the editor's current draft (saved or not) as a
    /// one-macro file, filed under its original slot.</summary>
    private async Task ExportKbMacroAsync()
    {
        if (_kbMacroSteps.Count == 0) return;
        var slots = new KeyboardMacro?[StudioSession.KeyboardMacroSlots];
        slots[_kbMacroSlot] = new KeyboardMacro(_kbMacroName.Trim(), _kbMacroSteps);
        await JS.InvokeVoidAsync("DotJazzFiles.download",
            $"dotjazz-macro-{MacroFile.Slugify(_kbMacroName, _kbMacroSlot)}.json",
            MacroFile.ToJson(MacroFile.FromSlots(slots)));
    }

    private async Task OnMacrosImportSelected(InputFileChangeEventArgs e)
    {
        _macroIoMessage = null;
        MacroFile? file = null;
        try
        {
            using var reader = new StreamReader(e.File.OpenReadStream(maxAllowedSize: 256 * 1024));
            file = MacroFile.FromJson(await reader.ReadToEndAsync());
        }
        catch (Exception ex)
        {
            _macroIoOk = false;
            _macroIoMessage = $"Could not read {e.File.Name}: {ex.Message}";
        }

        if (file is null && _macroIoMessage is null)
        {
            _macroIoOk = false;
            _macroIoMessage = "That file isn't a DotJazz macro export.";
        }
        else if (file is not null)
        {
            var (placed, dropped) = PlaceImportedMacros(file);
            _macroIoOk = placed > 0;
            _macroIoMessage = placed > 0
                ? $"Imported {placed} macro(s)" + (dropped > 0 ? $" — {dropped} dropped (no free slot or not storeable)." : ".")
                : "Nothing imported — no valid macro or no free slot.";
            if (placed > 0)
            {
                OnChanged?.Invoke();
                if (Session.IsConnected) await Session.PushMacrosAsync();
            }
        }
        StateHasChanged();
    }

    private (int Placed, int Dropped) PlaceImportedMacros(MacroFile file)
    {
        int placed = 0, dropped = 0;
        var entries = file.ToSlots();
        for (int i = 0; i < entries.Count; i++)
        {
            if (file.Macros[i] is null) continue;      // hole in the file
            if (entries[i] is not { } m) { dropped++; continue; }
            int slot = i < Session.KeyboardMacros.Length && Session.KeyboardMacros[i] is null
                ? i : FreeKbMacroSlot();
            if (slot < 0) { dropped++; continue; }
            Session.KeyboardMacros[slot] =
                m with { Name = MouseMacroCodec.TrimToBytes(m.Name.Trim(), 30) };
            placed++;
        }
        return (placed, dropped);
    }

    private int FreeKbMacroSlot()
    {
        for (int i = 0; i < Session.KeyboardMacros.Length; i++)
            if (Session.KeyboardMacros[i] is null) return i;
        return -1;
    }
}
