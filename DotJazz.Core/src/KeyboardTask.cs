using DotJazz.Core.Enums;
using DotJazz.Core.Hid;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;
using Microsoft.Extensions.Logging;

namespace DotJazz.Core;

public sealed class KeyboardTask : IAsyncDisposable
{
    private readonly ILogger<KeyboardTask> _log;
    private readonly IDeviceEnumerator _enumerator;

    private AppConfig _config;

    private sealed record DeviceEntry(
        AjazzKeyboard Keyboard,
        KeyboardId Id,
        RgbConfig? LastRgb,
        ResponseLevel? LastLevel,
        SleepTime? LastSleep,
        Dictionary<int, byte>? LastRemaps,
        bool TimeSyncPending = false,
        DateTime? TimeBackoff = null,
        DateTime? RgbBackoff = null,
        DateTime? LevelBackoff = null,
        DateTime? RemapBackoff = null);

    /// <summary>A failed send (sleeping board, dropped ACK) is retried at most
    /// this often — the USB re-scan tick fires every second, and without a
    /// backoff one sleeping keyboard logged an error per second forever. A
    /// config.toml change clears all backoffs so an intentional edit applies
    /// immediately.</summary>
    private const int BackoffSeconds = 30;

    private static bool InBackoff(DateTime? until) => until.HasValue && DateTime.UtcNow < until.Value;

    private readonly Dictionary<string, DeviceEntry> _openDevices = [];

    private readonly System.Threading.Channels.Channel<bool> _events =
        System.Threading.Channels.Channel.CreateUnbounded<bool>();

    private TaskEventSources? _eventSources;

    public KeyboardTask(AppConfig config, IDeviceEnumerator enumerator, ILogger<KeyboardTask> log)    {
        _config = config;
        _enumerator = enumerator;
        _log = log;
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        if (_config.Hacks.DelaySecs > 0)
            await Task.Delay(TimeSpan.FromSeconds(_config.Hacks.DelaySecs), ct);

        _eventSources = new TaskEventSources("usb-poller",
            () =>
            {
                _log.LogInformation("config.toml changed, updating keyboards");
                _events.Writer.TryWrite(true);
            },
            () => _events.Writer.TryWrite(false));

        var reader = _events.Reader;
        while (await reader.WaitToReadAsync(ct))
        {
            while (reader.TryRead(out bool reloadConfig))
            {
                if (reloadConfig)
                {
                    try
                    {
                        var text = File.ReadAllText("config.toml");
                        _config = AppConfig.ParseToml(text);
                        _log.LogInformation("config.toml reloaded");
                    }
                    catch (Exception ex)
                    {
                        _log.LogError("Failed to reload config.toml: {Error}", ex.Message);
                        continue;
                    }
                }

                await RefreshDevicesAsync(reloadConfig, ct);
            }
        }
    }

    private async Task RefreshDevicesAsync(bool configChanged, CancellationToken ct)
    {
        if (configChanged)
            foreach (var (path, entry) in _openDevices)
                _openDevices[path] = entry with
                {
                    TimeBackoff = null, RgbBackoff = null,
                    LevelBackoff = null, RemapBackoff = null,
                };

        var hidDevices = (await _enumerator.GetDevicesAsync(ct)).ToList();
        var foundPaths = new HashSet<string>();

        foreach (var device in hidDevices)
        {
            var path = device.DevicePath;
            foundPaths.Add(path);

            if (_openDevices.ContainsKey(path))
                continue;

            var keyboard = await KeyboardRegistry.TryOpenAsync(device, _enumerator, ct);
            if (keyboard is null)
                continue;

            // Skip the aux interface for wireless — it gets opened as StreamAux by TryOpen
            if (keyboard is Ak980Wireless && device.MaxOutputReportLength < 64)
            {
                await keyboard.DisposeAsync();
                continue;
            }

            var id = KeyboardId.From(device);

            _log.LogInformation("New keyboard connected: {Manufacturer} {Name} (id: {Id}, path: {Path})",
                keyboard.Manufacturer, keyboard.Name, id, path);

            // Time sync happens in SyncTimeAsync below — on this same pass for
            // a fresh device, and every backoff interval until it succeeds
            // (a sleeping board on first connect used to stay unsynced until
            // someone unplugged it).
            _openDevices[path] = new DeviceEntry(
                keyboard, id, null, null, null, null,
                TimeSyncPending: keyboard.Features.HasFlag(KeyboardFeatures.TimeSync));
        }

        // Remove disconnected
        foreach (var path in _openDevices.Keys.Where(p => !foundPaths.Contains(p)).ToList())
        {
            _log.LogInformation("Keyboard disconnected: {Path}", path);
            await _openDevices[path].Keyboard.DisposeAsync();
            _openDevices.Remove(path);
        }

        await SyncTimeAsync(ct);
        await UpdateRgbAsync(ct);
        await UpdateResponseLevelAsync(ct);
        await UpdateKeyRemapsAsync(ct);
    }

    private async Task SyncTimeAsync(CancellationToken ct)
    {
        foreach (var (path, entry) in _openDevices)
        {
            if (!entry.TimeSyncPending || InBackoff(entry.TimeBackoff)) continue;
            try
            {
                await KeyboardCommands.For(entry.Keyboard).SendTimeSyncAsync(DateTime.Now, ct);
                _openDevices[path] = entry with { TimeSyncPending = false };
                _log.LogInformation("Synced time!");
            }
            catch (Exception ex)
            {
                _openDevices[path] = entry with { TimeBackoff = DateTime.UtcNow.AddSeconds(BackoffSeconds) };
                _log.LogWarning("Time sync failed for {Name}, retrying in {Sec}s: {Error}",
                    entry.Keyboard.Name, BackoffSeconds, ex.Message);
            }
        }
    }

    private async Task UpdateRgbAsync(CancellationToken ct)
    {
        foreach (var (path, entry) in _openDevices)
        {
            if (!entry.Keyboard.Features.HasFlag(KeyboardFeatures.Rgb)) continue;
            if (InBackoff(entry.RgbBackoff)) continue;
            if (!_config.Keyboards.TryGetValue(entry.Id.Value, out var kbConfig))
            {
                _log.LogWarning("No config entry for keyboard id {Id} ({Name})", entry.Id.Value, entry.Keyboard.Name);
                continue;
            }

            var rgb = kbConfig.Rgb;
            if (entry.LastRgb?.Equals(rgb) == true) continue;

            try
            {
                _log.LogInformation("Sending RGB to {Name} ({Path})", entry.Keyboard.Name, path);
                await KeyboardCommands.For(entry.Keyboard).SendRgbAsync(rgb, ct);
                _log.LogInformation("RGB sent successfully to {Name}", entry.Keyboard.Name);
                _openDevices[path] = entry with { LastRgb = rgb };
            }
            catch (Exception ex)
            {
                _openDevices[path] = entry with { RgbBackoff = DateTime.UtcNow.AddSeconds(BackoffSeconds) };
                _log.LogWarning("Failed to send RGB to {Path} (retrying in {Sec}s): {Error}",
                    path, BackoffSeconds, ex.Message);
            }
        }
    }

    // ResponseLevel and SleepTime are sent in a single packet on the wire (see
    // ResponseLevelCommand), so they're updated together here. Either value
    // changing triggers a send, and we always send both — falling back to the
    // device's last-known value (or a sane default) for whichever one didn't
    // change, so neither setting clobbers the other.
    private async Task UpdateResponseLevelAsync(CancellationToken ct)
    {
        foreach (var (path, entry) in _openDevices)
        {
            if (!entry.Keyboard.Features.HasFlag(KeyboardFeatures.ResponseLevel)) continue;
            if (InBackoff(entry.LevelBackoff)) continue;
            if (!_config.Keyboards.TryGetValue(entry.Id.Value, out var kbConfig)) continue;

            var configLevel = kbConfig.ResponseLevel;
            var configSleep = kbConfig.SleepTime;
            if (configLevel is null && configSleep is null) continue;

            var levelChanged = configLevel is not null && entry.LastLevel != configLevel;
            var sleepChanged = configSleep is not null && entry.LastSleep != configSleep;
            if (!levelChanged && !sleepChanged) continue;

            var level = configLevel ?? entry.LastLevel ?? ResponseLevel.Level1;
            var sleep = configSleep ?? entry.LastSleep ?? SleepTime.Never;

            try
            {
                await KeyboardCommands.For(entry.Keyboard).SendResponseLevelAsync(level, sleep, ct: ct);
                _openDevices[path] = entry with { LastLevel = level, LastSleep = sleep };
                _log.LogInformation("Response level set to {Level}, sleep timer set to {Sleep} on {Name}",
                    level, sleep, entry.Keyboard.Name);
            }
            catch (Exception ex)
            {
                _openDevices[path] = entry with { LevelBackoff = DateTime.UtcNow.AddSeconds(BackoffSeconds) };
                _log.LogWarning("Failed to set response level/sleep timer on {Path} (retrying in {Sec}s): {Error}",
                    path, BackoffSeconds, ex.Message);
            }
        }
    }

    private async Task UpdateKeyRemapsAsync(CancellationToken ct)
    {
        foreach (var (path, entry) in _openDevices)
        {
            if (!entry.Keyboard.Features.HasFlag(KeyboardFeatures.KeyRemap)) continue;
            if (InBackoff(entry.RemapBackoff)) continue;
            if (!_config.Keyboards.TryGetValue(entry.Id.Value, out var kbConfig)) continue;

            var remaps = kbConfig.KeyRemaps;
            if (entry.LastRemaps is not null && RemapsEqual(entry.LastRemaps, remaps)) continue;

            try
            {
                var table = new KeyRemapTable();
                foreach (var (keyIndex, hidCode) in remaps)
                    table.Set(keyIndex, hidCode);

                await KeyboardCommands.For(entry.Keyboard).SendKeyRemapAsync(table, ct);
                _openDevices[path] = entry with { LastRemaps = remaps };
                _log.LogInformation("Key remaps applied ({Count} keys) on {Name}", remaps.Count, entry.Keyboard.Name);
            }
            catch (Exception ex)
            {
                _openDevices[path] = entry with { RemapBackoff = DateTime.UtcNow.AddSeconds(BackoffSeconds) };
                _log.LogWarning("Failed to apply key remaps on {Path} (retrying in {Sec}s): {Error}",
                    path, BackoffSeconds, ex.Message);
            }
        }
    }

    private static bool RemapsEqual(Dictionary<int, byte> a, Dictionary<int, byte> b)
    {
        if (a.Count != b.Count) return false;
        foreach (var (k, v) in a)
            if (!b.TryGetValue(k, out var bv) || bv != v) return false;
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        _eventSources?.Dispose();
        _events.Writer.TryComplete();
        foreach (var (_, entry) in _openDevices)
            await entry.Keyboard.DisposeAsync();
    }
}