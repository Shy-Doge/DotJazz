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
///
/// Split by concern (partial classes): this file keeps the session
/// (connect/disconnect) and the device→app sync pump; StudioSession.Mouse.cs
/// the ControlHub operations, StudioSession.Keyboard.cs the keyboard commands
/// (RGB, remaps, macros, GIF), StudioSession.Preview.cs the derived styling.
/// </summary>
public sealed partial class StudioSession : IAsyncDisposable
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

    // System-tab extras (vendor-parity). The AK980 pair (toggles/fn) rides
    // the system frame; the SinoWealth set (debounce/system mode/win lock)
    // patches the config block. Persisted with the rest of the device
    // settings; SinoWealth values are overwritten by the device on connect
    // (the config block is the source of truth there).
    public int DebounceStep { get; set; } = 1;              // 0–4 → 1–5 ms
    public bool FnToggle { get; set; }                      // AK980: fn layer toggles
    public bool DisableWin { get; set; }
    public bool DisableAltTab { get; set; }
    public bool DisableAltF4 { get; set; }
    public SystemMode SystemMode { get; set; }              // SinoWealth ‡
    public bool WinLock { get; set; }                       // SinoWealth ‡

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

    /// <summary>Key indices the device was last successfully told about
    /// (remap or macro bind). Survives in-memory across reconnects and
    /// imports: on the next connect the keys that fell out of the tables are
    /// restored by name, so an import that REMOVES remaps (including an empty
    /// set) takes them off the board instead of leaving stale mappings.</summary>
    private readonly HashSet<int> _deviceRemapKeys = new();

    /// <summary>"vid:pid" -> the above, kept per keyboard and persisted
    /// through SettingsService — a page reload used to wipe it, leaving a
    /// re-connect with no memory of which keys the board still held.</summary>
    private readonly Dictionary<string, List<int>> _storedDeviceRemapKeys = new();

    /// <summary>Raised when the pushed-key map changes, so the host can
    /// persist it alongside the rest of the settings.</summary>
    public event Action? DeviceRemapStateDirty;

    private static string DeviceKey(AjazzKeyboard kb) => $"{kb.VendorId:X4}:{kb.ProductId:X4}";

    /// <summary>Seed the persisted per-device map from a settings snapshot
    /// (startup restore or import).</summary>
    public void RestoreDeviceRemapKeys(Dictionary<string, List<int>> stored)
    {
        _storedDeviceRemapKeys.Clear();
        foreach (var (k, v) in stored)
            _storedDeviceRemapKeys[k] = v;
    }

    /// <summary>The persisted map as stored — BuildSnapshot calls this on any
    /// change, including before a connect has seeded the live set, so the
    /// just-saved map must not be overwritten (with empty, say) by a device
    /// state that was never established. Push success writes straight into
    /// the stored map, so it is never behind the live one.</summary>
    public Dictionary<string, List<int>> CaptureDeviceRemapKeys() => new(_storedDeviceRemapKeys);

    public string? LastError { get; private set; }

    /// <summary>0-1 while a GIF upload is in flight; null when idle.</summary>
    public double? GifUploadProgress { get; private set; }

    /// <summary>"Converting…" / "Transferring…" while an upload runs, else null.</summary>
    public string? GifUploadPhase { get; private set; }

    /// <summary>Non-fatal notice from the last upload (e.g. the GIF was
    /// trimmed to the screen's frame limit) — the console alone meant nobody
    /// ever saw it. Cleared when the next upload starts.</summary>
    public string? GifUploadNotice { get; private set; }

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

            // SinoWealth keeps system settings on the board itself (Fn
            // shortcuts change them) — read them back so the panel shows
            // the truth, not the last-persisted guess.
            if (keyboard is not null)
            {
                await SyncSystemStateFromDeviceAsync();
                await SyncSelfDefineFromDeviceAsync();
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

    public async Task DisconnectAsync()
    {
        await CloseDevicesAsync();
        NotifyChanged();
    }

    /// <summary>
    /// Close both device handles under the command lock: an Apply*/upload in
    /// flight must not keep writing to a stream that's being disposed under it
    /// (the lock also means the pump has exited its current read before the
    /// handle goes away). Cancellation of the pump is requested first so it
    /// can't re-acquire the lock behind our back.
    /// </summary>
    private async Task CloseDevicesAsync()
    {
        _pumpCts?.Cancel();
        await _commandLock.WaitAsync();
        try
        {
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
        finally { _commandLock.Release(); }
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
                    catch (OperationCanceledException) { return; }
                    catch (Exception ex)
                    {
                        // Stream gone or transport error: the pump dies with
                        // it. Say so — silently stopping left the UI showing
                        // CONNECTED with a frozen battery/DPI readout.
                        LastError = $"Lost contact with the device ({ex.Message}). Reconnect to continue.";
                        NotifyChanged();
                        return;
                    }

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

    public async ValueTask DisposeAsync()
    {
        await CloseDevicesAsync();
        _rgbDebounce?.Cancel();
        _commandLock.Dispose();
    }
}
