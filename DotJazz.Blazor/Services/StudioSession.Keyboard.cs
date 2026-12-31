using DotJazz.Core.Enums;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;
using DotJazz.Blazor.Models;

namespace DotJazz.Blazor.Services;

// Keyboard device commands: RGB, response level, clock, remaps, macros and
// GIF upload. Writes that fail roll the in-memory state back to what the
// device actually holds — before that, a failed push left the UI (and the
// persisted settings snapshot) showing a state the board never accepted.
public sealed partial class StudioSession
{
    /// <summary>Push the current Rgb settings to the keyboard.</summary>
    public async Task ApplyRgbAsync()
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.Rgb)) return;
        await _commandLock.WaitAsync();
        try
        {
            await KeyboardCommands.For(Keyboard).SendRgbAsync(Rgb);
            LastError = null;
        }
        catch (Exception ex) { LastError = ex.Message; }
        finally { _commandLock.Release(); }
        NotifyChanged();
    }

    // ---- Debounced RGB apply ----
    // Each ApplyRgbAsync is a full BEGIN→CMD→DATA→SAVE session; firing one per
    // oninput tick while dragging a slider floods the device and it drops most
    // packets. Coalesce a burst of input into a single command.
    private CancellationTokenSource? _rgbDebounce;

    public void ScheduleApplyRgb()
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
            await ApplyRgbAsync();
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// Push every System-panel setting the connected keyboard supports, in
    /// as few writes as its protocol allows: the AK980 transports carry
    /// level+sleep+toggles+fn in one system frame; SinoWealth keyboards
    /// patch all owned system fields into one config-block write.
    /// </summary>
    public async Task ApplySystemAsync()
    {
        if (Keyboard is not { } kb) return;
        var f = kb.Features;
        if (!f.HasFlag(KeyboardFeatures.ResponseLevel) && !f.HasFlag(KeyboardFeatures.SleepTimer)
            && !f.HasFlag(KeyboardFeatures.Debounce)) return;
        await _commandLock.WaitAsync();
        try
        {
            if (f.HasFlag(KeyboardFeatures.ResponseLevel))
                await KeyboardCommands.For(kb).SendResponseLevelAsync(
                    ResponseLevel, SleepTime, DisableAltTab, DisableAltF4, DisableWin, FnToggle);
            else if (kb is SinoWealthKeyboard sino)
            {
                // One config read-modify-write for the whole system page.
                await sino.WriteSystemSettingsAsync(
                    SleepTime, DebounceStep, SystemMode, WinLock);
            }
            LastError = null;
        }
        catch (Exception ex) { LastError = ex.Message; }
        finally { _commandLock.Release(); }
        NotifyChanged();
    }

    /// <summary>SinoWealth factory reset (‡ unverified wire effect — the UI
    /// carries a confirm step before calling this).</summary>
    public async Task FactoryResetAsync()
    {
        if (Keyboard is not SinoWealthKeyboard { Features: var f } sino
            || !f.HasFlag(KeyboardFeatures.FactoryReset)) return;
        await _commandLock.WaitAsync();
        try
        {
            await sino.FactoryResetAsync();
            LastError = null;
        }
        catch (Exception ex) { LastError = ex.Message; }
        finally { _commandLock.Release(); }
        NotifyChanged();
    }

    /// <summary>
    /// Self-define colours live on the board — read them back after a
    /// connect so painting starts from the truth. Best effort: a sleeping
    /// board keeps the persisted picture.
    /// </summary>
    public async Task SyncSelfDefineFromDeviceAsync()
    {
        if (Keyboard is not SinoWealthKeyboard sino) return;
        try
        {
            await _commandLock.WaitAsync();
            Dictionary<int, int> colors;
            try { colors = await sino.ReadSelfDefineColorsAsync(); }
            finally { _commandLock.Release(); }

            SelfDefineColors.Clear();
            foreach (var (led, rgb) in colors) SelfDefineColors[led] = rgb;
            SyncRgbFromDraft();
            NotifyChanged();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Studio] Self-define sync skipped: {ex.Message}");
        }
    }

    /// <summary>
    /// SinoWealth keeps its system settings in the config block, so the
    /// board — not the persisted profile — is the source of truth: read it
    /// back after a connect (Fn shortcuts change these behind our back).
    /// Best effort: a sleeping board keeps the persisted values.
    /// </summary>
    public async Task SyncSystemStateFromDeviceAsync()
    {
        if (Keyboard is not SinoWealthKeyboard { Features: var f } sino
            || !f.HasFlag(KeyboardFeatures.Debounce)) return;
        try
        {
            await _commandLock.WaitAsync();
            SinoWealthKeyboard.SystemState state;
            try { state = await sino.ReadSystemStateAsync(); }
            finally { _commandLock.Release(); }

            SleepTime = state.Sleep;
            DebounceStep = state.Debounce;
            SystemMode = state.Mode;
            WinLock = state.WinLocked;
            NotifyChanged();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Studio] System state sync skipped: {ex.Message}");
        }
    }

    /// <summary>Push the host clock to the keyboard's on-board RTC on demand.</summary>
    public async Task SyncClockAsync()
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.TimeSync)) return;
        await _commandLock.WaitAsync();
        try
        {
            await KeyboardCommands.For(Keyboard).SendTimeSyncAsync(DateTime.Now);
            LastError = null;
        }
        catch (Exception ex) { LastError = ex.Message; }
        finally { _commandLock.Release(); }
        NotifyChanged();
    }

    /// <summary>
    /// Set (or clear, if hidCode is null) the remap for one physical key and
    /// push the WHOLE table to the device — SendKeyRemapAsync always sends
    /// every entry, there's no incremental update on the wire. A failed push
    /// restores this key's previous entry so the tables mirror the board.
    /// </summary>
    public async Task SetKeyRemapAsync(int keyIndex, byte? hidCode)
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.KeyRemap)) return;

        var prevRemap = KeyRemaps.TryGetValue(keyIndex, out var pr) ? (byte?)pr : null;
        var hadBind = KeyMacroBinds.TryGetValue(keyIndex, out var prevBind);

        List<(int KeyIndex, byte OwnCode)>? cleared = null;
        bool had = KeyRemaps.Remove(keyIndex) | KeyMacroBinds.Remove(keyIndex);
        if (hidCode is null)
        {
            if (had && OwnCodeFor(keyIndex) is byte own)
                cleared = [(keyIndex, own)];
        }
        else
            KeyRemaps[keyIndex] = hidCode.Value;

        if (!await PushRemapsAsync(cleared))
        {
            KeyRemaps.Remove(keyIndex);
            KeyMacroBinds.Remove(keyIndex);
            if (prevRemap is not null) KeyRemaps[keyIndex] = prevRemap.Value;
            if (hadBind) KeyMacroBinds[keyIndex] = prevBind;
            NotifyChanged();
        }
    }

    /// <summary>Bind a key to a macro slot (keymap record [06 slot mode
    /// count]) and push the table — replaces any keycode remap on it. A
    /// failed push restores whatever this key was mapped to before.</summary>
    public async Task BindKeyToMacroAsync(int keyIndex, int slot, MacroPlay play, int count)
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.KeyRemap)) return;
        var prevRemap = KeyRemaps.TryGetValue(keyIndex, out var pr) ? (byte?)pr : null;
        var hadBind = KeyMacroBinds.TryGetValue(keyIndex, out var prevBind);

        KeyRemaps.Remove(keyIndex);
        KeyMacroBinds[keyIndex] = (slot, play, play == MacroPlay.Repeat ? Math.Clamp(count, 1, 255) : 0);
        if (!await PushRemapsAsync())
        {
            KeyMacroBinds.Remove(keyIndex);
            if (prevRemap is not null) KeyRemaps[keyIndex] = prevRemap.Value;
            if (hadBind) KeyMacroBinds[keyIndex] = prevBind;
            NotifyChanged();
        }
    }

    /// <summary>
    /// Push the current in-memory remap table to the device. Returns false
    /// (with LastError set) when the board didn't confirm — callers roll back
    /// whatever they changed first.
    /// </summary>
    /// <summary>The HID code a key_index emits by default — restored to
    /// CLEAR a remap (the radio re-assigns the key to its own code, so a
    /// clear that cannot name the code cannot be sent). Resolved against
    /// the ACTIVE deck: the F99's numbering differs from the AK980's, so
    /// index 45 means J there and I here.</summary>
    private byte? OwnCodeFor(int keyIndex) =>
        PreviewRows.SelectMany(r => r).FirstOrDefault(k => k.KeyIndex == keyIndex)?.HidCode;

    public async Task<bool> PushRemapsAsync(IReadOnlyCollection<(int KeyIndex, byte OwnCode)>? cleared = null)
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.KeyRemap)) return false;
        try
        {
            var table = new KeyRemapTable();
            foreach (var (idx, code) in KeyRemaps)
                table.Set(idx, code);
            foreach (var (idx, (slot, play, count)) in KeyMacroBinds)
                table.SetMacro(idx, (byte)slot, (byte)play, (byte)count);

            await _commandLock.WaitAsync();
            try { await KeyboardCommands.For(Keyboard).SendKeyRemapAsync(table, cleared); }
            finally { _commandLock.Release(); }
            LastError = null;
            // Remember what the board holds now: keys that leave the tables
            // later must be restored by name on the next push (radio/Sino).
            _deviceRemapKeys.Clear();
            _deviceRemapKeys.UnionWith(KeyRemaps.Keys);
            _deviceRemapKeys.UnionWith(KeyMacroBinds.Keys);
            _storedDeviceRemapKeys[DeviceKey(Keyboard)] = [.. _deviceRemapKeys.OrderBy(k => k)];
            DeviceRemapStateDirty?.Invoke();
            NotifyChanged();
            return true;
        }
        catch (Exception ex) { LastError = ex.Message; NotifyChanged(); return false; }
    }

    /// <summary>
    /// Re-push the remap table after a (re)connect. Always sends when the
    /// board supports remaps — including an EMPTY table: a settings import
    /// that removed every remap must clear the board's stale mappings, not
    /// skip the push. Keys that were on the board but left the tables are
    /// restored by name (the radio and SinoWealth update per key; the wired
    /// full-table dump says everything on its own).
    /// </summary>
    public async Task PushRemapsOnConnectAsync()
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.KeyRemap)) return;
        // A page reload wipes _deviceRemapKeys; the persisted per-device map
        // is the only record of what the board was holding before the reload.
        if (_storedDeviceRemapKeys.TryGetValue(DeviceKey(Keyboard), out var stored))
        {
            _deviceRemapKeys.Clear();
            _deviceRemapKeys.UnionWith(stored);
        }
        var current = KeyRemaps.Keys.Concat(KeyMacroBinds.Keys).ToHashSet();
        var cleared = _deviceRemapKeys
            .Where(k => !current.Contains(k))
            .Select(k => (k, OwnCodeFor(k)))
            .Where(x => x.Item2 is not null)
            .Select(x => (x.k, x.Item2!.Value))
            .ToList();
        await PushRemapsAsync(cleared);
    }

    public async Task ClearAllRemapsAsync()
    {
        if (Keyboard is null) return;
        // The radio updates keys one at a time and restores a key by
        // re-assigning it to its own hid code, so clearing must name them.
        var cleared = KeyRemaps.Keys.Concat(KeyMacroBinds.Keys)
            .Distinct()
            .Select(k => (k, OwnCodeFor(k)))
            .Where(x => x.Item2 is not null)
            .Select(x => (x.k, x.Item2!.Value))
            .ToList();
        var prevRemaps = new Dictionary<int, byte>(KeyRemaps);
        var prevBinds = new Dictionary<int, (int Slot, MacroPlay Play, int Count)>(KeyMacroBinds);
        KeyRemaps.Clear();
        KeyMacroBinds.Clear();
        if (!await PushRemapsAsync(cleared))
        {
            foreach (var (k, v) in prevRemaps) KeyRemaps[k] = v;
            foreach (var (k, v) in prevBinds) KeyMacroBinds[k] = v;
            NotifyChanged();
        }
    }

    // ── Keyboard macros (AK980 flash macro table) ─────────────────────────
    //
    // Every save re-streams the WHOLE table: the wire has no incremental
    // macro write (04 19 erases the stored set before the pages arrive;
    // the radio re-sends all chunks). Recording a slot with no steps
    // deletes it; keys bound to a deleted macro are freed.

    /// <summary>Define or replace one macro slot and stream the table. A
    /// failed stream restores the slot's previous content.</summary>
    public async Task<bool> SetKeyboardMacroAsync(int slot, string name, IReadOnlyList<KeyboardMacroStep> steps)
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.Macros)) return false;
        var prev = KeyboardMacros[slot];
        KeyboardMacros[slot] = steps.Count == 0 ? null : new KeyboardMacro(name, [.. steps]);
        if (await PushMacrosAsync()) return true;
        KeyboardMacros[slot] = prev;
        NotifyChanged();
        return false;
    }

    /// <summary>Empty one slot; keys bound to it go back to default. Rolls
    /// back the slot and the freed bindings when the board doesn't confirm.</summary>
    public async Task<bool> ClearKeyboardMacroAsync(int slot)
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.Macros)) return false;
        var prevSlot = KeyboardMacros[slot];
        List<(int KeyIndex, byte OwnCode)>? freed = null;
        var keys = KeyMacroBinds.Where(b => b.Value.Slot == slot).Select(b => b.Key).ToList();
        var prevBinds = keys.ToDictionary(k => k, k => KeyMacroBinds[k]);
        KeyboardMacros[slot] = null;
        foreach (var k in keys)
        {
            KeyMacroBinds.Remove(k);
            if (OwnCodeFor(k) is byte own)
                (freed ??= []).Add((k, own));
        }
        if (!await PushMacrosAsync())
        {
            KeyboardMacros[slot] = prevSlot;
            foreach (var (k, v) in prevBinds) KeyMacroBinds[k] = v;
            NotifyChanged();
            return false;
        }
        if (!await PushRemapsAsync(freed))
        {
            // The macro is gone from the board but the freed keys never got
            // their default back — show them as still bound (they are).
            foreach (var (k, v) in prevBinds) KeyMacroBinds[k] = v;
            NotifyChanged();
            return false;
        }
        return true;
    }

    public async Task<bool> PushMacrosAsync()
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.Macros)) return false;
        try
        {
            await _commandLock.WaitAsync();
            try { await KeyboardCommands.For(Keyboard).SendMacrosAsync(KeyboardMacros); }
            finally { _commandLock.Release(); }
            LastError = null;
            NotifyChanged();
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            NotifyChanged();
            return false;
        }
    }

    /// <summary>
    /// Converts a browser-supplied GIF and streams it to the keyboard's screen.
    /// Conversion yields between frames (FrameConversion.ConvertToFramesAsync):
    /// WASM has no worker pool to move CPU work off the UI thread, so the
    /// yields are what keep the page painting and the progress bar moving.
    /// The stream is copied into memory first because ImageSharp needs random
    /// access and the browser file stream is forward-only.
    /// </summary>
    public async Task UploadGifAsync(Stream gifStream, string fileName, CancellationToken ct = default)
    {
        if (Keyboard is null || Keyboard.Screen is null)
        {
            LastError = "No screen on this keyboard.";
            NotifyChanged();
            return;
        }

        GifUploadProgress = 0;
        GifUploadPhase = "Converting…";
        GifUploadNotice = null;
        NotifyChanged();

        try
        {
            using var buffer = new MemoryStream();
            await gifStream.CopyToAsync(buffer, ct);
            buffer.Position = 0;

            var screen = Keyboard.Screen;
            // Conversion (decode + resize + RGB565) is the slow part on WASM;
            // report per frame over the first 30% of the bar, throttled so the
            // UI isn't re-rendered 140 times.
            double lastUi = -1;
            var convProgress = new Progress<double>(p =>
            {
                if (p < 1 && p - lastUi < 0.05) return;
                lastUi = p;
                GifUploadProgress = p * 0.3;
                NotifyChanged();
            });
            var frames = await FrameConversion.ConvertToFramesAsync(buffer, screen, convProgress, ct,
                srcFrames => GifUploadNotice =
                    $"This file has {srcFrames} frames — the screen holds {screen.MaxGifFrames}, so it was trimmed.");
            NotifyChanged();

            GifUploadPhase = "Transferring…";
            GifUploadProgress = 0.3;
            NotifyChanged();

            // Per-chunk device progress over the last 70%.
            var progress = new Progress<double>(p =>
            {
                GifUploadProgress = 0.3 + p * 0.7;
                NotifyChanged();
            });

            await _commandLock.WaitAsync(ct);
            try { await KeyboardCommands.For(Keyboard).SendGifAsync(frames, ct, progress); }
            finally { _commandLock.Release(); }
            GifUploadProgress = 1;
            LastError = null;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
        finally
        {
            GifUploadProgress = null;
            GifUploadPhase = null;
            NotifyChanged();
        }
    }
}
