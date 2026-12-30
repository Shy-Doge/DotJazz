using DotJazz.Core.Enums;
using DotJazz.Core.Mice;
using DotJazz.Core.Utils;

namespace DotJazz.Blazor.Services;

// Mouse operations (one wire action each, like the vendor app). Each returns
// the service's LastError state; the mouse setters update Mouse.Settings in
// place on success, so the UI can trust it.
public sealed partial class StudioSession
{
    public async Task ApplyReportRateAsync(int hz)
        => await RunMouseAsync(m => m.SetReportRateAsync(hz));

    public async Task ApplyActiveDpiStageAsync(int stage)
        => await RunMouseAsync(m => m.SetActiveDpiStageAsync(stage));

    public async Task ApplyDpiStageAsync(int stage, int dpi)
        => await RunMouseAsync(m => m.SetDpiStageAsync(stage, dpi));

    public async Task ApplyDpiColorAsync(int stage, string hex)
        => await RunMouseAsync(m => m.SetDpiColorAsync(stage, Color.Parse(hex)));

    public async Task ApplyDpiLightOnAsync(bool on)
        => await RunMouseAsync(m => m.SetDpiLightOnAsync(on));

    public async Task ApplyDpiLightModeAsync(byte mode)
        => await RunMouseAsync(m => m.SetDpiLightModeAsync(mode));

    public async Task ApplyDpiLightBrightnessAsync(int level)
        => await RunMouseAsync(m => m.SetDpiLightBrightnessAsync(level));

    public async Task ApplyDpiLightSpeedAsync(int speed)
        => await RunMouseAsync(m => m.SetDpiLightSpeedAsync(speed));

    public async Task ApplyMaxDpiStagesAsync(int count)
        => await RunMouseAsync(m => m.SetMaxDpiStagesAsync(count));

    public async Task ApplyLodAsync(int code)
        => await RunMouseAsync(m => m.SetLodAsync(code));

    public async Task ApplyDebounceAsync(int ms)
        => await RunMouseAsync(m => m.SetDebounceAsync(ms));

    public async Task ApplyMotionSyncAsync(bool on)
        => await RunMouseAsync(m => m.SetMotionSyncAsync(on));

    public async Task ApplyAngleSnapAsync(bool on)
        => await RunMouseAsync(m => m.SetAngleSnapAsync(on));

    public async Task ApplyRippleAsync(bool on)
        => await RunMouseAsync(m => m.SetRippleAsync(on));

    public async Task ApplySensorModeAsync(int mode)
        => await RunMouseAsync(m => m.SetSensorModeAsync(mode));

    public async Task ApplySleepTimeAsync(int code)
        => await RunMouseAsync(m => m.SetSleepTimeAsync(code));

    public async Task ApplyKeyFunctionAsync(int index, byte type, int param)
        => await RunMouseAsync(m => m.SetKeyFunctionAsync(index, new MouseKeyFunction(type, param)));

    /// <summary>Restore all five button mappings to factory defaults (macro
    /// slots keep their recordings). The escape hatch for the keep-a-left-
    /// click rule — mirrors the keyboard's Clear-all-remaps.</summary>
    public async Task ClearKeyFunctionsAsync()
        => await RunMouseAsync(m => m.ClearKeyFunctionsAsync());

    public async Task ApplyLongRangeAsync(bool on)
    {
        var ok = await RunMouseAsync(m => m.SetLongRangeAsync(on));
        if (ok) MouseLongRange = on;
    }

    /// <summary>Change the dongle status-LED mode, keeping its current colors.</summary>
    public async Task ApplyDongleRgbModeAsync(byte mode)
    {
        await RunMouseAsync(async m =>
        {
            var current = MouseDongleRgb ?? await m.ReadDongleRgbAsync()
                ?? new DongleRgbState(mode, new Color(0, 0, 0), new Color(0, 0, 0), new Color(0, 0, 0));
            var next = current with { Mode = mode };
            if (!await m.SetDongleRgbAsync(next)) return false;
            MouseDongleRgb = next;
            return true;
        });
    }

    /// <summary>Switch active profile; every profile has its own config image, so re-read after.</summary>
    public async Task SwitchProfileAsync(int profile)
    {
        var ok = await RunMouseAsync(async m =>
        {
            if (!await m.SetProfileAsync(profile)) return false;
            await m.ReadConfigAsync();
            MouseProfile = profile;
            return true;
        });
        _mouseMacros = null;   // macro slots are per profile — re-read on next open
        _ = ok;   // RunMouseAsync already surfaced errors via LastError
    }

    /// <summary>Factory reset, then full re-handshake (the firmware re-initialises).</summary>
    public async Task RestoreFactoryAsync()
    {
        if (Mouse is null) return;
        try
        {
            await _commandLock.WaitAsync();
            try
            {
                if (!await Mouse.RestoreFactoryAsync())
                {
                    LastError = "The mouse didn't acknowledge the factory reset.";
                    return;
                }
                LastError = null;
            }
            finally { _commandLock.Release(); }
        }
        catch (Exception ex) { LastError = ex.Message; return; }

        await Task.Delay(1500);          // give the firmware time to restore + reboot
        await ReadMouseStateAsync();
        NotifyChanged();
    }

    private async Task<bool> RunMouseAsync(Func<AjazzMouse, Task<bool>> op)
    {
        if (Mouse is null) return false;
        bool ok = false;
        try
        {
            await _commandLock.WaitAsync();
            try
            {
                ok = await op(Mouse);
                LastError = ok ? null : "The mouse didn't acknowledge that change.";
            }
            finally { _commandLock.Release(); }
        }
        catch (Exception ex) { LastError = ex.Message; }
        NotifyChanged();
        return ok;
    }

    /// <summary>Serialised mouse op returning a value (macro reads); null/None on failure.</summary>
    private async Task<T?> RunMouseAsync<T>(Func<AjazzMouse, Task<T?>> op) where T : class
    {
        if (Mouse is null) return null;
        try
        {
            await _commandLock.WaitAsync();
            try { return await op(Mouse); }
            finally { _commandLock.Release(); }
        }
        catch (Exception ex) { LastError = ex.Message; Console.WriteLine($"[StudioSession] mouse op failed: {ex}"); return null; }
    }

    // ── Macros (per-button; loaded on demand when the remap modal opens) ──

    private MouseMacro?[]? _mouseMacros;

    /// <summary>Per-button macros (index 0 L … 4 fwd), or null until first loaded.</summary>
    public IReadOnlyList<MouseMacro?>? MouseMacros => _mouseMacros;

    /// <summary>Read all five button macro slots once. Call from the UI thread;
    /// a disconnect mid-read leaves the cache null so the next open retries.</summary>
    public async Task EnsureMouseMacrosLoadedAsync()
    {
        if (_mouseMacros is not null || Mouse is null) return;
        var list = new MouseMacro?[5];
        bool ok = true;
        for (int b = 0; b < 5; b++)
        {
            var m = await RunMouseAsync(mm => mm.ReadMacroAsync(b));
            if (m is null) { ok = false; break; }
            list[b] = m;
        }
        if (ok) _mouseMacros = list;
        NotifyChanged();
    }

    /// <summary>Write a button's macro + binding and refresh the cached copy.</summary>
    public async Task<bool> SaveMouseMacroAsync(int button, MouseMacro macro)
    {
        bool ok = await RunMouseAsync(mm => mm.SetMacroAsync(button, macro));
        if (ok && _mouseMacros is not null) _mouseMacros[button] = macro;
        return ok;
    }

    /// <summary>Erase a button's macro + binding and mark the cache dirty.</summary>
    public async Task<bool> ClearMouseMacroAsync(int button)
    {
        bool ok = await RunMouseAsync(mm => mm.ClearMacroAsync(button));
        if (ok && _mouseMacros is not null) _mouseMacros[button] = null;
        return ok;
    }

    /// <summary>True if any button currently binds a macro (drives the roadmap hints).</summary>
    public bool MouseHasMacros => _mouseMacros is { } ms && ms.Any(m => m is { IsEmpty: false });
}
