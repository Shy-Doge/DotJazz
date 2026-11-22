using DotJazz.Core.Enums;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;
using DotJazz.WebHid;

namespace DotJazz.Blazor.Services;

/// <summary>
/// Single-keyboard session for the Studio UI. Holds the currently connected
/// AjazzKeyboard (if any) plus the RGB/response-level/remap state the UI
/// edits, and pushes changes to the device via KeyboardCommands.
///
/// This intentionally does NOT read/write config.toml — the UI itself is the
/// config editor now. KeyboardTask/AppConfig stay as-is for the console app.
/// </summary>
public sealed class KeyboardSessionService : IAsyncDisposable
{
    private readonly WebHidDeviceEnumerator _enumerator;

    // Serializes every command sent to the device. Each Apply*/Set*/Upload*
    // call does its own multi-step wire protocol (BEGIN/CMD/DATA/END) via
    // StandardProtocol — without this lock, two calls firing close together
    // (e.g. dragging a slider, or clicking Effect right after Speed) interleave
    // their writes/reads on the same HID stream and corrupt each other, which
    // is why effects were only "sometimes" applying.
    private readonly SemaphoreSlim _commandLock = new(1, 1);

    public KeyboardSessionService(WebHidDeviceEnumerator enumerator)
    {
        _enumerator = enumerator;
    }

    public AjazzKeyboard? Keyboard { get; private set; }
    public bool IsConnected => Keyboard is not null;
    public string StatusText => IsConnected ? "CONNECTED" : "DISCONNECTED";

    // Webapp default: the hardware's 100% brightness step (the shared
    // RgbConfig default stays "Highest" so the CLI semantics don't change).
    public RgbConfig Rgb { get; } = new() { Brightness = Brightness.Full };
    public ResponseLevel ResponseLevel { get; set; } = ResponseLevel.Level1;
    public SleepTime SleepTime { get; set; } = SleepTime.OneMinute;

    /// <summary>key_index (1-123, per rgb-keyboard.xml) -> HID keycode.</summary>
    public Dictionary<int, byte> KeyRemaps { get; } = new();

    public string? LastError { get; private set; }

    /// <summary>0-1 while a GIF upload is in flight; null when idle.</summary>
    public double? GifUploadProgress { get; private set; }

    /// <summary>"Converting…" / "Transferring…" while an upload runs, else null.</summary>
    public string? GifUploadPhase { get; private set; }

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

            // Reconnecting replaces Keyboard — close the previous stream so we
            // don't leak an open handle on the same device (each leaked handle
            // confuses the firmware's protocol state machine). Must happen
            // after RequestAnyDeviceAsync: any await before it kills the
            // user-gesture context WebHID needs for the permission prompt.
            if (Keyboard is not null)
            {
                try { await Keyboard.DisposeAsync(); } catch { }
                Keyboard = null;
            }

            AjazzKeyboard? keyboard = null;
            foreach (var candidate in picked)
            {
                keyboard = await KeyboardRegistry.TryOpenAsync(candidate, _enumerator);
                if (keyboard is not null) break;
            }

            if (keyboard is null)
            {
                var name = picked[0].ProductName;
                LastError = $"'{name}' isn't a supported Ajazz keyboard.";
                NotifyChanged();
                return;
            }

            Keyboard = keyboard;
            // NOTE: KeyRemaps intentionally survives reconnects — the browser
            // persists them (SettingsService) and OnConnectClick re-pushes the
            // table, so a keyboard power cycle doesn't lose the user's work.

            if (Keyboard.Features.HasFlag(KeyboardFeatures.TimeSync))
            {
                try
                {
                    await _commandLock.WaitAsync();
                    try { await KeyboardCommands.For(Keyboard).SendTimeSyncAsync(DateTime.Now); }
                    finally { _commandLock.Release(); }
                }
                catch { /* non-fatal — keyboard still usable without a time sync */ }
            }

            NotifyChanged();
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            NotifyChanged();
        }
    }

    public async Task DisconnectAsync()
    {
        if (Keyboard is not null)
            await Keyboard.DisposeAsync();
        Keyboard = null;
        NotifyChanged();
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

        if (hidCode is null)
            KeyRemaps.Remove(keyIndex);
        else
            KeyRemaps[keyIndex] = hidCode.Value;

        await PushRemapsAsync();
    }

    /// <summary>
    /// Push the current in-memory remap table to the device. Also used right
    /// after connecting to restore remaps persisted in the browser (the
    /// keyboard forgets them on power cycle).
    /// </summary>
    public async Task PushRemapsAsync()
    {
        if (Keyboard is null || !Keyboard.Features.HasFlag(KeyboardFeatures.KeyRemap)) return;
        try
        {
            var table = new KeyRemapTable();
            foreach (var (idx, code) in KeyRemaps)
                table.Set(idx, code);

            await _commandLock.WaitAsync();
            try { await KeyboardCommands.For(Keyboard).SendKeyRemapAsync(table); }
            finally { _commandLock.Release(); }
            LastError = null;
        }
        catch (Exception ex) { LastError = ex.Message; }
        NotifyChanged();
    }

    public async Task ClearAllRemapsAsync()
    {
        if (Keyboard is null) return;
        KeyRemaps.Clear();
        try
        {
            await _commandLock.WaitAsync();
            try { await KeyboardCommands.For(Keyboard).SendKeyRemapAsync(new KeyRemapTable()); }
            finally { _commandLock.Release(); }
            LastError = null;
        }
        catch (Exception ex) { LastError = ex.Message; }
        NotifyChanged();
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
        if (Keyboard is not null)
            await Keyboard.DisposeAsync();
        _commandLock.Dispose();
    }
}