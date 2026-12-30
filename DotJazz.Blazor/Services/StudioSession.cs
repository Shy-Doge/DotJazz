using DotJazz.Core.Enums;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Mice;
using DotJazz.Core.Protocols;
using DotJazz.Core.Utils;
using DotJazz.Blazor.Models;
using DotJazz.WebHid;

namespace DotJazz.Blazor.Services;

/// <summary>
/// Single-device session for the Studio UI. Holds the currently connected
/// keyboard OR mouse (the picker decides which by matching registries),
/// plus the state the UI edits, and pushes changes to the device.
///
/// This intentionally does NOT read/write config.toml — the UI itself is the
/// config editor now. KeyboardTask/MouseTask/AppConfig stay as-is for the
/// console app.
/// </summary>
public sealed class StudioSession : IAsyncDisposable
{
    private readonly WebHidDeviceEnumerator _enumerator;

    // Serializes every command sent to the device. Each Apply*/Set*/Upload*
    // call does its own multi-step wire protocol (BEGIN/CMD/DATA/END for
    // keyboards, transact+flash chunks for mice) — without this lock, two
    // calls firing close together (e.g. dragging a slider, or clicking Effect
    // right after Speed) interleave their writes/reads on the same HID stream
    // and corrupt each other, which is why effects were only "sometimes"
    // applying.
    private readonly SemaphoreSlim _commandLock = new(1, 1);

    public StudioSession(WebHidDeviceEnumerator enumerator)
    {
        _enumerator = enumerator;
    }

    public AjazzKeyboard? Keyboard { get; private set; }
    public AjazzMouse? Mouse { get; private set; }
    public bool IsConnected => Keyboard is not null || Mouse is not null;
    public string StatusText => IsConnected ? "CONNECTED" : "DISCONNECTED";

    // Webapp default: the hardware's 100% brightness step (the shared
    // RgbConfig default stays "Highest" so the CLI semantics don't change).
    public RgbConfig Rgb { get; } = new() { Brightness = Brightness.Full };
    public ResponseLevel ResponseLevel { get; set; } = ResponseLevel.Level1;
    public SleepTime SleepTime { get; set; } = SleepTime.OneMinute;

    /// <summary>Battery percent (1..100) for wireless keyboards that report
    /// it; null until the first successful read (and after disconnect).</summary>
    public int? KeyboardBattery { get; private set; }

    /// <summary>key_index (1-123, per rgb-keyboard.xml) -> HID keycode.</summary>
    public Dictionary<int, byte> KeyRemaps { get; } = new();

    /// <summary>key_index -> macro trigger (keymap record [06 slot mode
    /// count]). A key runs a macro OR outputs a keycode — binding one
    /// clears the other.</summary>
    public Dictionary<int, (int Slot, MacroPlay Play, int Count)> KeyMacroBinds { get; } = new();

    /// <summary>Macro slots the AK980 panel offers (the flash directory
    /// holds 100; Fn+digit conventions make 10 the natural UI count).</summary>
    public const int KeyboardMacroSlots = 10;

    /// <summary>The keyboard macro table shadow (index = slot). The board
    /// has no macro read-back, so this copy is authoritative — persisted
    /// in browser settings and re-pushed on connect, like KeyRemaps.</summary>
    public KeyboardMacro?[] KeyboardMacros { get; } = new KeyboardMacro?[KeyboardMacroSlots];

    public string? LastError { get; private set; }

    /// <summary>0-1 while a GIF upload is in flight; null when idle.</summary>
    public double? GifUploadProgress { get; private set; }

    /// <summary>"Converting…" / "Transferring…" while an upload runs, else null.</summary>
    public string? GifUploadPhase { get; private set; }

    // ── Mouse state (populated while Mouse is set) ────────────────────────

    /// <summary>True when the dongle answered but the mouse itself is asleep —
    /// the vendor app's "wireless device offline, wake it up" case.</summary>
    public bool MouseAsleep { get; private set; }
    public MouseBattery? MouseBattery { get; private set; }

    /// <summary>Active on-device profile (Configuration N, 0-based; cmd 14).</summary>
    public int? MouseProfile { get; private set; }

    /// <summary>Long-distance (anti-interference) mode state (cmd 23).</summary>
    public bool? MouseLongRange { get; private set; }

    /// <summary>8K-dongle status LED state (cmd 21).</summary>
    public DongleRgbState? MouseDongleRgb { get; private set; }
    public string? MouseFirmwareVersion { get; private set; }
    public string? MouseDongleVersion { get; private set; }

    /// <summary>The DPI effect light state the UI binds to — a safe default
    /// until a mouse with a decoded config image is connected.</summary>
    public MouseDpiEffect MouseFx => Mouse?.Settings?.DpiEffect ?? new MouseDpiEffect(false, 1, 5, 3);

    /// <summary>Fired after any state change the UI should re-render for.</summary>
    public event Action? Changed;
    private void NotifyChanged() => Changed?.Invoke();

    /// <summary>
    /// Call this directly from the Connect button's @onclick — no awaits
    /// before it runs, so the browser still considers it a user gesture.
    /// </summary>
    public async Task ConnectAsync()
    {
        LastError = null;
        try
        {
            if (!await _enumerator.IsSupportedAsync())
            {
                LastError = "WebHID isn't supported in this browser. Try Chrome or Edge.";
                NotifyChanged();
                return;
            }

            var picked = await _enumerator.RequestAnyDeviceAsync();
            if (picked.Count == 0)
            {
                LastError = "No device selected.";
                NotifyChanged();
                return;
            }

            // Reconnecting replaces the device — close any previous streams so
            // we don't leak open handles (each leaked handle confuses the
            // firmware's protocol state machine). Must happen after
            // RequestAnyDeviceAsync: any await before it kills the
            // user-gesture context WebHID needs for the permission prompt.
            await CloseDevicesAsync();

            AjazzKeyboard? keyboard = null;
            foreach (var candidate in picked)
            {
                keyboard = await KeyboardRegistry.TryOpenAsync(candidate, _enumerator);
                if (keyboard is not null) break;
            }

            AjazzMouse? mouse = null;
            if (keyboard is null)
            {
                foreach (var candidate in picked)
                {
                    mouse = await MouseRegistry.TryOpenAsync(candidate);
                    if (mouse is not null) break;
                }
            }

            if (keyboard is null && mouse is null)
            {
                var name = picked[0].ProductName;
                LastError = $"'{name}' isn't a supported Ajazz keyboard or Attack Shark mouse.";
                NotifyChanged();
                return;
            }

            Keyboard = keyboard;
            Mouse = mouse;
            // NOTE: KeyRemaps intentionally survives reconnects — the browser
            // persists them (SettingsService) and OnConnectClick re-pushes the
            // table, so a keyboard power cycle doesn't lose the user's work.

            if (keyboard is not null && keyboard.Features.HasFlag(KeyboardFeatures.TimeSync))
            {
                try
                {
                    await _commandLock.WaitAsync();
                    try { await KeyboardCommands.For(keyboard).SendTimeSyncAsync(DateTime.Now); }
                    finally { _commandLock.Release(); }
                }
                catch { /* non-fatal — keyboard still usable without a time sync */ }
            }

            if (mouse is not null)
            {
                await ReadMouseStateAsync();
                StartNotifyPump();
            }
            else if (keyboard is not null && keyboard.Features.HasFlag(KeyboardFeatures.Battery))
            {
                // Keyboard side's only background read is the 15 s battery poll.
                StartNotifyPump();
            }

            NotifyChanged();
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            NotifyChanged();
        }
    }

    /// <summary>
    /// Handshake + all device reads for a freshly opened mouse. Each read is
    /// individually tolerant: a sleeping wireless mouse answers the dongle
    /// handshake but nothing that needs the mouse itself (battery, versions,
    /// flash), exactly like the vendor app's offline dialog.
    /// </summary>
    private async Task ReadMouseStateAsync()
    {
        var mouse = Mouse!;
        MouseAsleep = false;
        MouseBattery = null;
        MouseFirmwareVersion = null;
        MouseDongleVersion = null;
        MouseProfile = null;
        MouseLongRange = null;
        MouseDongleRgb = null;

        try
        {
            if (!await mouse.ConnectAsync())
            {
                LastError = "Mouse handshake failed — is the vendor hub or another tab still holding the device?";
                return;
            }
        }
        catch (Exception ex) { LastError = ex.Message; return; }

        try
        {
            await _commandLock.WaitAsync();
            try
            {
                var online = await mouse.IsOnlineAsync();
                if (!online && !mouse.ConnectionType.IsWired())
                {
                    MouseAsleep = true;   // dongle fine, mouse dormant — wake it and refresh
                    return;
                }

                if (mouse.Features.HasFlag(MouseFeatures.Battery))
                    MouseBattery = await mouse.ReadBatteryAsync();
                if (mouse.Features.HasFlag(MouseFeatures.Version))
                    MouseFirmwareVersion = await mouse.ReadVersionAsync();
                if (mouse.Features.HasFlag(MouseFeatures.DongleInfo))
                    MouseDongleVersion = await mouse.ReadDongleVersionAsync();
                if (mouse.Features.HasFlag(MouseFeatures.Dpi))
                {
                    if (await mouse.ReadConfigAsync())
                        LastError = null;
                    else
                        LastError = "Could not read the mouse config image.";
                }
                if (mouse.Features.HasFlag(MouseFeatures.Profiles))
                    MouseProfile = await mouse.ReadCurrentProfileAsync();
                if (mouse.Features.HasFlag(MouseFeatures.LongRange))
                    MouseLongRange = await mouse.ReadLongRangeAsync();
                if (mouse.Features.HasFlag(MouseFeatures.DongleRgb))
                    MouseDongleRgb = await mouse.ReadDongleRgbAsync();
            }
            finally { _commandLock.Release(); }
        }
        catch (Exception ex) { LastError = ex.Message; }
    }

    /// <summary>Re-run the mouse reads (wake-up retry, refresh button).</summary>
    public async Task RefreshMouseAsync()
    {
        if (Mouse is null) return;
        await ReadMouseStateAsync();
        NotifyChanged();
    }

    // ── Mouse operations (one wire action each, like the vendor app) ──────
    // Each returns the service's LastError state; the mouse setters update
    // Mouse.Settings in place on success, so the UI can trust it.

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

    public async Task DisconnectAsync()
    {
        await CloseDevicesAsync();
        NotifyChanged();
    }

    private async Task CloseDevicesAsync()
    {
        _pumpCts?.Cancel();
        if (Keyboard is not null)
        {
            try { await Keyboard.DisposeAsync(); } catch { }
            Keyboard = null;
            KeyboardBattery = null;
        }
        if (Mouse is not null)
        {
            try { await Mouse.DisposeAsync(); } catch { }
            Mouse = null;
            _mouseMacros = null;
        }
        MouseAsleep = false;
    }

    // ── Device → app sync (StatusChanged pump + fallback poll) ───────────
    //
    // The vendor protocol pushes unsolicited StatusChanged reports whenever
    // the user changes something ON the mouse itself (DPI button cycles the
    // active stage — bit 0 of b5; rate/profile/effect have their own bits,
    // same bit table as the vendor web app's oninputreport handler). Not
    // every firmware actually sends them, so the pump also polls the 2-byte
    // CurrentDpi field on a slow tick and keeps battery fresh; reads happen
    // under the command lock, so they can never interleave with Apply*
    // traffic, and failures back off so a sleeping mouse isn't hammered.

    private CancellationTokenSource? _pumpCts;

    private void StartNotifyPump()
    {
        _pumpCts?.Cancel();
        var cts = _pumpCts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            var lastDpiPoll = DateTime.MinValue;
            var lastBatteryPoll = DateTime.MinValue;
            var lastKbBattery = DateTime.MinValue;
            while (!cts.IsCancellationRequested)
            {
                var mouse = Mouse;
                var keyboard = Keyboard;
                if (mouse is null && keyboard is null) return;   // disconnected

                var changed = false;

                if (mouse is not null)
                {
                    byte[]? report = null;
                    try
                    {
                        await _commandLock.WaitAsync(cts.Token);
                        try { report = await mouse.TryReadNotificationAsync(cts.Token); }
                        finally { _commandLock.Release(); }
                    }
                    catch { return; }        // stream gone / cancelled

                    try
                    {
                        if (report is not null && report[0] == (byte)ControlHubProtocol.Cmd.StatusChanged)
                        {
                            Console.WriteLine($"[StudioSession] StatusChanged mask b5={report[5]:X2} b6={report[6]:X2}");
                            changed = await ApplyStatusMaskAsync(mouse, report[5], report[6], cts.Token);
                        }

                        // Fallback for firmwares that never push (or dropped the
                        // report while the tab was reconnecting): one 2-byte flash
                        // field read is a single 16-byte packet — cheap at 1.5 s.
                        var now = DateTime.UtcNow;
                        if (!changed && now - lastDpiPoll > TimeSpan.FromMilliseconds(1500))
                        {
                            lastDpiPoll = now;
                            await _commandLock.WaitAsync(cts.Token);
                            try
                            {
                                var prev = mouse.Settings?.ActiveDpiStage ?? -1;
                                if (!await mouse.RefreshActiveDpiAsync(cts.Token))
                                {
                                    // Device not answering (asleep?) — back off.
                                    lastDpiPoll = now + TimeSpan.FromSeconds(3);
                                }
                                else if (mouse.Settings is not null &&
                                         mouse.Settings.ActiveDpiStage != prev)
                                    changed = true;
                            }
                            finally { _commandLock.Release(); }
                        }

                        if (mouse.Features.HasFlag(MouseFeatures.Battery) &&
                            now - lastBatteryPoll > TimeSpan.FromSeconds(30))
                        {
                            lastBatteryPoll = now;
                            await _commandLock.WaitAsync(cts.Token);
                            try
                            {
                                var batt = await mouse.ReadBatteryAsync(cts.Token);
                                if (batt is not null && batt.ToString() != MouseBattery?.ToString())
                                {
                                    MouseBattery = batt;
                                    changed = true;
                                }
                            }
                            finally { _commandLock.Release(); }
                        }
                    }
                    catch { }
                }
                else
                {
                    // Keyboard-only pump: nothing to await — 1 s ticks.
                    try { await Task.Delay(1000, cts.Token); } catch { return; }
                }

                // Wireless keyboard battery: the vendor polls roughly every
                // 15 s (FUN_004358c0). A null answer (sleeping board) keeps
                // the last known level rather than blanking the bar.
                if (keyboard is not null && keyboard.Features.HasFlag(KeyboardFeatures.Battery) &&
                    DateTime.UtcNow - lastKbBattery > TimeSpan.FromSeconds(15))
                {
                    lastKbBattery = DateTime.UtcNow;
                    try
                    {
                        await _commandLock.WaitAsync(cts.Token);
                        try
                        {
                            var pct = await keyboard.ReadBatteryAsync(cts.Token);
                            if (pct is not null && pct != KeyboardBattery)
                            {
                                KeyboardBattery = pct;
                                changed = true;
                            }
                        }
                        finally { _commandLock.Release(); }
                    }
                    catch { }
                }

                if (changed) NotifyChanged();
            }
        });
    }

    /// <summary>
    /// Vendor StatusChanged bit handling (b5 = mouse core, b6 = sensor tuning):
    /// 1 DPI stage, 2 rate, 4 profile, 8 DPI effect, 32 body light, 64 battery;
    /// b6: 1 LOD, 2 debounce, 4 motion sync (8 flywheel, 16 fps20k — n/a here).
    /// </summary>
    private async Task<bool> ApplyStatusMaskAsync(AjazzMouse mouse, byte mask5, byte mask6, CancellationToken ct)
    {
        if ((mask5 & 4) != 0)                      // profile switched (on-device)
        {
            MouseProfile = await mouse.ReadCurrentProfileAsync(ct) ?? MouseProfile;
            await mouse.ReadConfigAsync(ct);       // every profile has its own image
            return true;
        }
        if ((mask5 & 64) != 0)                     // battery changed
        {
            var batt = await mouse.ReadBatteryAsync(ct);
            if (batt is null) return false;
            MouseBattery = batt;
            return true;
        }
        if ((mask5 & (2 | 8)) != 0 || (mask6 & (1 | 2 | 4)) != 0)
        {
            await mouse.ReadConfigAsync(ct);       // rate / effect / LOD / debounce / motion sync
            return true;
        }
        return false;                              // bits we don't surface
    }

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

    // ---- RGB draft state (the picker's working selection) ----
    // Kept here rather than in the page so the RGB panel module, the page
    // accent, the on-keyboard preview and the settings snapshot all read one
    // truth. Rgb is the wire-facing config ApplyRgbAsync sends; Draft* are what
    // the user has picked, folded into Rgb by SyncRgbFromDraft before a send.
    // Brand red, not the template blue this started as: the accent follows the
    // selection even while disconnected, so a first-time visitor sees their
    // restored colour across the whole UI.
    public const string BrandRed = "#e10600";

    private Effect _draftEffect = Effect.Static;
    public Effect DraftEffect
    {
        get => _draftEffect;
        set { if (_draftEffect == value) return; _draftEffect = value; NotifyChanged(); }
    }

    // Plain setter: the colour pump writes this ~12×/s while dragging and must
    // NOT re-render the page — it pushes the accent/preview straight to the DOM
    // via JS instead. Discrete changes that do need a repaint (effect pick,
    // restore) run inside a component handler that re-renders anyway.
    public string DraftHex { get; set; } = BrandRed;

    // The effect dropdown's open flag. Home's deck-key click clears it (the
    // board sits outside the dropdown's backdrop); the parent re-render that
    // click triggers carries the change back into the module, so no event.
    public bool EffectMenuOpen { get; set; }

    /// <summary>Fold the picked effect/colour into the wire Rgb config. Spectrum
    /// and Colourful go out white (or the Direct rainbow bit) so the picked hex
    /// doesn't tint a multi-colour effect.</summary>
    public void SyncRgbFromDraft()
    {
        Rgb.Effect = DraftEffect;
        Rgb.Color = DraftEffect switch
        {
            // Direct encodes rainbow as a colour bit, SinoWealth as palette slot 7.
            Effect.Spectrum when Keyboard?.CommunicationFormat
                is CommunicationFormat.Direct or CommunicationFormat.SinoWealth
                => Color.Rainbow,
            Effect.Spectrum or Effect.Colourful => Color.White,
            _ => Color.Parse(DraftHex),
        };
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

    // ---- Derived styling: page accent + on-keyboard preview ----
    // Effects the picked colour does not apply to: Spectrum is a rainbow,
    // Colourful chooses a hue per key, LED Off has no light. They keep the brand
    // accent and are not fed --key-color in the preview. One property so the
    // three cannot drift apart.
    public bool HasPickedColor => DraftEffect is not (Effect.Spectrum or Effect.Colourful or Effect.LedOff);

    // The selected effect colour, always — the selection is the selection
    // whether or not a keyboard is plugged in. No-single-colour effects stay brand red.
    public string ThemeAccent => HasPickedColor ? DraftHex : BrandRed;
    public string ThemeAccentDim => ScaleHex(ThemeAccent, 0.45);

    // The .glow/.underglow layers read --key-color/--key-glow; feeding them from
    // the selection makes the preview mirror the device. Effect classes add the
    // CSS animations; speed maps to duration.
    public string EffectPreviewClass => IsConnected
        ? DraftEffect switch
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
    public string DirectionClass =>
        IsConnected && Rgb.Direction == Direction.RightToLeft ? "fx-rev" : "";

    public string EffectPreviewStyle
    {
        get
        {
            if (!IsConnected) return "";
            // LED Off: no colour and no halo. Leaving --key-color unset makes the
            // legends fall back to plain ink, which is what the board shows.
            if (DraftEffect == Effect.LedOff) return "--key-glow:0";
            var step = (int)Rgb.Speed;
            var secs = 0.8 + step * 0.9;                              // 0.8s … 5.3s
            var color = HasPickedColor ? $"--key-color:{DraftHex}; --key-glow-color:{KeyGlowRgba}; " : "";
            // --fx-step carries the raw slider index alongside the derived base. The
            // base suits looping effects, but a press-triggered one like Ripples has a
            // much narrower natural range (its ring crawled at 5.3s), so it maps the
            // index itself rather than reverse-engineering this formula.
            return $"{color}--key-glow:{Glow:F2}; --fx-speed:{secs:F1}s; --fx-step:{step}";
        }
    }

    // Preview glow strength: brightness 0…5 → 0.12…1.0 (5 = the hardware's 100% step).
    public double Glow => 0.12 + (int)Rgb.Brightness * 0.176;

    // rgba() glow color for the key box/text-shadow, so CSS needs no color-mix()
    // per key when the accent changes.
    public string KeyGlowRgba => ToRgba(DraftHex, Glow);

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

    public async Task ApplyResponseLevelAsync()
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.ResponseLevel)) return;
        await _commandLock.WaitAsync();
        try
        {
            await KeyboardCommands.For(Keyboard).SendResponseLevelAsync(ResponseLevel, SleepTime);
            LastError = null;
        }
        catch (Exception ex) { LastError = ex.Message; }
        finally { _commandLock.Release(); }
        NotifyChanged();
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
    /// every entry, there's no incremental update on the wire.
    /// </summary>
    public async Task SetKeyRemapAsync(int keyIndex, byte? hidCode)
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.KeyRemap)) return;

        List<(int KeyIndex, byte OwnCode)>? cleared = null;
        bool had = KeyRemaps.Remove(keyIndex) | KeyMacroBinds.Remove(keyIndex);
        if (hidCode is null)
        {
            if (had && KeyboardLayout.HidCodeFor(keyIndex) is byte own)
                cleared = [(keyIndex, own)];
        }
        else
            KeyRemaps[keyIndex] = hidCode.Value;

        await PushRemapsAsync(cleared);
    }

    /// <summary>Bind a key to a macro slot (keymap record [06 slot mode
    /// count]) and push the table — replaces any keycode remap on it.</summary>
    public async Task BindKeyToMacroAsync(int keyIndex, int slot, MacroPlay play, int count)
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.KeyRemap)) return;
        KeyRemaps.Remove(keyIndex);
        KeyMacroBinds[keyIndex] = (slot, play, play == MacroPlay.Repeat ? Math.Clamp(count, 1, 255) : 0);
        await PushRemapsAsync();
    }

    /// <summary>
    /// Push the current in-memory remap table to the device. Also used right
    /// after connecting to restore remaps persisted in the browser (the
    /// keyboard forgets them on power cycle).
    /// </summary>
    public async Task PushRemapsAsync(IReadOnlyCollection<(int KeyIndex, byte OwnCode)>? cleared = null)
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.KeyRemap)) return;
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
        }
        catch (Exception ex) { LastError = ex.Message; }
        NotifyChanged();
    }

    public async Task ClearAllRemapsAsync()
    {
        if (Keyboard is null) return;
        // The radio updates keys one at a time and restores a key by
        // re-assigning it to its own hid code, so clearing must name them.
        var cleared = KeyRemaps.Keys.Concat(KeyMacroBinds.Keys)
            .Distinct()
            .Select(k => (k, KeyboardLayout.HidCodeFor(k)))
            .Where(x => x.Item2 is not null)
            .Select(x => (x.k, x.Item2!.Value))
            .ToList();
        KeyRemaps.Clear();
        KeyMacroBinds.Clear();
        try
        {
            await _commandLock.WaitAsync();
            try { await KeyboardCommands.For(Keyboard).SendKeyRemapAsync(new KeyRemapTable(), cleared); }
            finally { _commandLock.Release(); }
            LastError = null;
        }
        catch (Exception ex) { LastError = ex.Message; }
        NotifyChanged();
    }

    // ── Keyboard macros (AK980 flash macro table) ─────────────────────────
    //
    // Every save re-streams the WHOLE table: the wire has no incremental
    // macro write (04 19 erases the stored set before the pages arrive;
    // the radio re-sends all chunks). Recording a slot with no steps
    // deletes it; keys bound to a deleted macro are freed.

    /// <summary>Define or replace one macro slot and stream the table.</summary>
    public async Task<bool> SetKeyboardMacroAsync(int slot, string name, IReadOnlyList<KeyboardMacroStep> steps)
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.Macros)) return false;
        KeyboardMacros[slot] = steps.Count == 0 ? null : new KeyboardMacro(name, [.. steps]);
        return await PushMacrosAsync();
    }

    /// <summary>Empty one slot; keys bound to it go back to default.</summary>
    public async Task<bool> ClearKeyboardMacroAsync(int slot)
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.Macros)) return false;
        KeyboardMacros[slot] = null;
        List<(int KeyIndex, byte OwnCode)>? freed = null;
        var keys = KeyMacroBinds.Where(b => b.Value.Slot == slot).Select(b => b.Key).ToList();
        foreach (var k in keys)
        {
            KeyMacroBinds.Remove(k);
            if (KeyboardLayout.HidCodeFor(k) is byte own)
                (freed ??= []).Add((k, own));
        }
        var ok = await PushMacrosAsync();
        await PushRemapsAsync(freed);
        return ok;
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
    /// Conversion runs on the thread pool (ImageSharp is CPU-bound and WASM is
    /// single-threaded, so the UI would freeze otherwise); the stream is copied
    /// into memory first because ImageSharp needs random access and the browser
    /// file stream is forward-only.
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
            var frames = await Task.Run(() => FrameConversion.ConvertToFrames(buffer, screen, convProgress), ct);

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

    public async ValueTask DisposeAsync()
    {
        await CloseDevicesAsync();
        _rgbDebounce?.Cancel();
        _commandLock.Dispose();
    }
}
