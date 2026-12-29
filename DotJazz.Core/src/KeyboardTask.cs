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
        Dictionary<int, byte>? LastRemaps);

    private readonly Dictionary<string, DeviceEntry> _openDevices = [];

    private readonly System.Threading.Channels.Channel<bool> _events =
        System.Threading.Channels.Channel.CreateUnbounded<bool>();

    private volatile bool _disposed;

    public KeyboardTask(AppConfig config, IDeviceEnumerator enumerator, ILogger<KeyboardTask> log)
    {
        _config = config;
        _enumerator = enumerator;
        _log = log;
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        if (_config.Hacks.DelaySecs > 0)
            await Task.Delay(TimeSpan.FromSeconds(_config.Hacks.DelaySecs), ct);

        StartConfigWatcher();
        StartUsbPoller();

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

                await RefreshDevicesAsync(ct);
            }
        }
    }

    private async Task RefreshDevicesAsync(CancellationToken ct)
    {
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

            if (keyboard.Features.HasFlag(KeyboardFeatures.TimeSync))
            {
                try
                {
                    await KeyboardCommands.For(keyboard).SendTimeSyncAsync(DateTime.Now, ct);
                    _log.LogInformation("Synced time!");
                }
                catch (Exception ex) { _log.LogWarning("Time sync failed: {Error}", ex.Message); }
            }

            _openDevices[path] = new DeviceEntry(keyboard, id, null, null, null, null);
        }

        // Remove disconnected
        foreach (var path in _openDevices.Keys.Where(p => !foundPaths.Contains(p)).ToList())
        {
            _log.LogInformation("Keyboard disconnected: {Path}", path);
            await _openDevices[path].Keyboard.DisposeAsync();
            _openDevices.Remove(path);
        }

        await UpdateRgbAsync(ct);
        await UpdateResponseLevelAsync(ct);
        await UpdateKeyRemapsAsync(ct);
    }

    private async Task UpdateRgbAsync(CancellationToken ct)
    {
        foreach (var (path, entry) in _openDevices)
        {
            if (!entry.Keyboard.Features.HasFlag(KeyboardFeatures.Rgb)) continue;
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
                _log.LogError("Failed to send RGB to {Path}: {Error}", path, ex.Message);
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
                await KeyboardCommands.For(entry.Keyboard).SendResponseLevelAsync(level, sleep, ct);
                _openDevices[path] = entry with { LastLevel = level, LastSleep = sleep };
                _log.LogInformation("Response level set to {Level}, sleep timer set to {Sleep} on {Name}",
                    level, sleep, entry.Keyboard.Name);
            }
            catch (Exception ex)
            {
                _log.LogError("Failed to set response level/sleep timer on {Path}: {Error}", path, ex.Message);
            }
        }
    }

    private async Task UpdateKeyRemapsAsync(CancellationToken ct)
    {
        foreach (var (path, entry) in _openDevices)
        {
            if (!entry.Keyboard.Features.HasFlag(KeyboardFeatures.KeyRemap)) continue;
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
                _log.LogError("Failed to apply key remaps on {Path}: {Error}", path, ex.Message);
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

    private void StartConfigWatcher()
    {
        var watcher = new FileSystemWatcher(".", "config.toml")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };

        System.Threading.Timer? debounce = null;

        FileSystemEventHandler OnFile = (_, _) =>
        {
            debounce?.Dispose();
            debounce = new System.Threading.Timer(_ =>
            {
                _log.LogInformation("config.toml changed, updating keyboards");
                _events.Writer.TryWrite(true);
            }, null, 50, Timeout.Infinite);
        };
        watcher.Changed += OnFile;
        watcher.Created += OnFile;   // sed -i style: replace-by-rename
        watcher.Renamed += (_, _) => OnFile(null!, default!);
    }

    private void StartUsbPoller()
    {
        var thread = new Thread(() =>
        {
            while (!_disposed)
            {
                _events.Writer.TryWrite(false);
                Thread.Sleep(1000);
            }
        })
        {
            IsBackground = true,
            Name = "usb-poller",
        };
        thread.Start();
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        _events.Writer.TryComplete();
        foreach (var (_, entry) in _openDevices)
            await entry.Keyboard.DisposeAsync();
    }
}