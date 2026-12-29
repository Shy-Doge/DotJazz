using DotJazz.Core.Enums;
using DotJazz.Core.Hid;
using DotJazz.Core.Mice;
using DotJazz.Core.Utils;
using Microsoft.Extensions.Logging;

namespace DotJazz.Core;

/// <summary>
/// Mouse counterpart of KeyboardTask: discovers ControlHub mice, logs their
/// state on connect, and applies [mice.&lt;id&gt;] config (report rate, DPI
/// stages/colors, active stage, light) — writing only what differs from the
/// device's live state, and re-checking on config hot-reload and USB re-plug.
/// </summary>
public sealed class MouseTask : IAsyncDisposable
{
    private readonly ILogger _log;
    private readonly IDeviceEnumerator _enumerator;

    private AppConfig _config;

    private sealed record DeviceEntry(
        AjazzMouse Mouse,
        MouseId Id,
        MouseSettings? LastApplied);

    private readonly Dictionary<string, DeviceEntry> _openDevices = [];

    private readonly System.Threading.Channels.Channel<bool> _events =
        System.Threading.Channels.Channel.CreateUnbounded<bool>();

    private volatile bool _disposed;

    public MouseTask(AppConfig config, IDeviceEnumerator enumerator, ILogger log)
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
                        _config = AppConfig.ParseToml(File.ReadAllText("config.toml"));
                        _log.LogInformation("config.toml reloaded (mice)");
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
            if (_openDevices.ContainsKey(path)) continue;

            var mouse = await MouseRegistry.TryOpenAsync(device, ct);
            if (mouse is null) continue;

            try
            {
                if (!await mouse.ConnectAsync(ct))
                {
                    // Matching VID/PID/usage-page but no ControlHub handshake — not ours.
                    await mouse.DisposeAsync();
                    continue;
                }
            }
            catch (Exception ex)
            {
                _log.LogWarning("Handshake with {Path} failed: {Error}", path, ex.Message);
                await mouse.DisposeAsync();
                continue;
            }

            await LogConnectedAsync(mouse, path, ct);
            _openDevices[path] = new(mouse, MouseId.From(device), null);
        }

        foreach (var path in _openDevices.Keys.Where(p => !foundPaths.Contains(p)).ToList())
        {
            _log.LogInformation("Mouse disconnected: {Path}", path);
            await _openDevices[path].Mouse.DisposeAsync();
            _openDevices.Remove(path);
        }

        await ApplyConfigsAsync(ct);
    }

    private async Task LogConnectedAsync(AjazzMouse mouse, string path, CancellationToken ct)
    {
        _log.LogInformation("New mouse connected: {Manufacturer} {Name} (cid {Cid}, mid {Mid}, {Conn}, path: {Path})",
            mouse.Manufacturer, mouse.Name, mouse.Cid, mouse.Mid, mouse.ConnectionType, path);

        if (mouse is AttackSharkR11Ultra && mouse.Cid != AttackSharkR11Ultra.ExpectedCid)
            _log.LogWarning("Device cid {Cid} differs from R11 Ultra profile cid {Expected} — settings map may not match",
                mouse.Cid, AttackSharkR11Ultra.ExpectedCid);

        // Wireless mice power down when idle; everything beyond the handshake
        // (and the dongle-local queries) needs the mouse itself awake.
        var online = await mouse.IsOnlineAsync(ct);
        if (!online && !mouse.ConnectionType.IsWired())
        {
            _log.LogInformation("Mouse is sleeping (dongle online, mouse offline) — move it to wake; config will be applied once it answers");
            return;
        }

        if (mouse.Features.HasFlag(MouseFeatures.Battery))
        {
            try
            {
                var batt = await mouse.ReadBatteryAsync(ct);
                if (batt is not null)
                    _log.LogInformation("Battery: {Level}%{Charging}{Voltage}",
                        batt.LevelPercent?.ToString() ?? "?",
                        batt.Charging ? " (charging)" : "",
                        batt.VoltageMilliVolts is int mv ? $" {mv} mV" : "");
                else
                    _log.LogDebug("Battery: no reply");
            }
            catch (Exception ex) { _log.LogWarning("Battery read failed: {Error}", ex.Message); }
        }

        if (mouse.Features.HasFlag(MouseFeatures.Version))
        {
            try
            {
                var ver = await mouse.ReadVersionAsync(ct);
                if (ver is not null) _log.LogInformation("Firmware version: {Version}", ver);
                if (mouse.Features.HasFlag(MouseFeatures.DongleInfo) && !mouse.ConnectionType.IsWired())
                {
                    var dver = await mouse.ReadDongleVersionAsync(ct);
                    if (dver is not null) _log.LogInformation("Dongle version: {Version}", dver);
                }
            }
            catch (Exception ex) { _log.LogWarning("Version read failed: {Error}", ex.Message); }
        }

        try
        {
            if (await mouse.ReadConfigAsync(ct))
                LogSettings(mouse.Settings!);
        }
        catch (Exception ex) { _log.LogWarning("Config read failed: {Error}", ex.Message); }
    }

    private void LogSettings(MouseSettings s)
    {
        _log.LogInformation("Report rate: {Rate} Hz | active DPI stage {Active} of {Count}",
            s.ReportRateHz, s.ActiveDpiStage, s.DpiStageCount);
        for (int i = 0; i < s.DpiStages.Length; i++)
        {
            var d = s.DpiStages[i];
            _log.LogInformation("  DPI stage {Index}: {Dpi}  rgb({R},{G},{B})", i, d.Value, d.Color.R, d.Color.G, d.Color.B);
        }
        _log.LogInformation("Light: {State} mode {Mode} rgb({R},{G},{B}) speed {Speed} brightness {Bright} | LOD {Lod} | debounce {Debounce} ms | motion sync {Ms}",
            s.Light.On ? "on" : "off", s.Light.Mode, s.Light.Color.R, s.Light.Color.G, s.Light.Color.B,
            s.Light.Speed, s.Light.Brightness, s.Lod, s.DebounceMs, s.MotionSync ? "on" : "off");
    }

    private async Task ApplyConfigsAsync(CancellationToken ct)
    {
        foreach (var (path, entry) in _openDevices)
        {
            if (!_config.Mice.TryGetValue(entry.Id.Value, out var cfg))
            {
                _log.LogWarning("No config entry for mouse id {Id} ({Name})", entry.Id.Value, entry.Mouse.Name);
                continue;
            }

            // Need the live device state to diff against.
            if (entry.Mouse.Settings is null)
            {
                try { await entry.Mouse.ReadConfigAsync(ct); }
                catch { continue; }
                if (entry.Mouse.Settings is null) continue;
            }

            var target = Project(entry.Mouse.Settings, cfg);
            if (entry.LastApplied is not null && SettingsEqual(entry.LastApplied, target)) continue;

            // Wireless: only write when the mouse itself is online through the dongle.
            if (!entry.Mouse.ConnectionType.IsWired() && !await entry.Mouse.IsOnlineAsync(ct))
            {
                _log.LogInformation("Mouse {Name} offline (dongle only) — config deferred", entry.Mouse.Name);
                continue;
            }

            try
            {
                await WriteDiffAsync(entry.Mouse, entry.Mouse.Settings, target, ct);
                _openDevices[path] = entry with { LastApplied = target };
                _log.LogInformation("Mouse config applied on {Name} ({Path})", entry.Mouse.Name, path);

                // Re-read the device so the next diff compares against reality,
                // and the log below doubles as verification of what we wrote.
                if (await entry.Mouse.ReadConfigAsync(ct))
                    LogSettings(entry.Mouse.Settings!);
            }
            catch (Exception ex)
            {
                _log.LogError("Failed to apply mouse config on {Path}: {Error}", path, ex.Message);
            }
        }
    }

    /// <summary>Overlay config onto the device-read settings to get the target state.</summary>
    private static MouseSettings Project(MouseSettings device, MouseConfig cfg)
    {
        var stages = device.DpiStages;
        if (cfg.DpiStages is not null || cfg.DpiColors is not null)
        {
            stages = [.. device.DpiStages.Select((d, i) => new DpiStage(
                cfg.DpiStages is not null && i < cfg.DpiStages.Count ? cfg.DpiStages[i] : d.X,
                cfg.DpiStages is not null && i < cfg.DpiStages.Count ? cfg.DpiStages[i] : d.Y,
                cfg.DpiColors is not null && i < cfg.DpiColors.Count ? cfg.DpiColors[i] : d.Color))];
        }

        var light = new MouseLightState(
            cfg.Light.On ?? device.Light.On,
            (byte)(cfg.Light.Mode ?? device.Light.Mode),
            cfg.Light.Color ?? device.Light.Color,
            (byte)(cfg.Light.Speed ?? device.Light.Speed),
            (byte)(cfg.Light.Brightness ?? device.Light.Brightness));

        return device.Overlay(cfg.ReportRate ?? device.ReportRateHz,
            cfg.ActiveDpiStage ?? device.ActiveDpiStage, stages, light);
    }

    private async Task WriteDiffAsync(AjazzMouse mouse, MouseSettings current, MouseSettings target, CancellationToken ct)
    {
        if (target.ReportRateHz != current.ReportRateHz)
        {
            if (!await mouse.SetReportRateAsync(target.ReportRateHz, ct))
                throw new IOException($"set report rate {target.ReportRateHz} Hz timed out");
            _log.LogInformation("  report rate: {From} -> {To} Hz", current.ReportRateHz, target.ReportRateHz);
        }

        if (target.ActiveDpiStage != current.ActiveDpiStage)
        {
            if (!await mouse.SetActiveDpiStageAsync(target.ActiveDpiStage, ct))
                throw new IOException($"set active DPI stage {target.ActiveDpiStage} timed out");
            _log.LogInformation("  active DPI stage: {From} -> {To}", current.ActiveDpiStage, target.ActiveDpiStage);
        }

        for (int i = 0; i < target.DpiStages.Length && i < current.DpiStages.Length; i++)
        {
            var (cur, tgt) = (current.DpiStages[i], target.DpiStages[i]);
            if (cur.X != tgt.X || cur.Y != tgt.Y)
            {
                if (!await mouse.SetDpiStageAsync(i, tgt, ct))
                    throw new IOException($"set DPI stage {i} timed out");
                _log.LogInformation("  DPI stage {Index}: {From} -> {To}", i, cur.Value, tgt.Value);
            }
            if (!cur.Color.Equals(tgt.Color))
            {
                if (!await mouse.SetDpiColorAsync(i, tgt.Color, ct))
                    throw new IOException($"set DPI color {i} timed out");
                _log.LogInformation("  DPI color {Index}: #{R:X2}{G:X2}{B:X2}", i, tgt.Color.R, tgt.Color.G, tgt.Color.B);
            }
        }

        if (target.Light != current.Light)
        {
            if (!await mouse.SetLightAsync(target.Light, ct))
                throw new IOException("set light timed out");
            _log.LogInformation("  light updated");
        }
    }

    private static bool SettingsEqual(MouseSettings a, MouseSettings b)
    {
        if (a.ReportRateHz != b.ReportRateHz || a.ActiveDpiStage != b.ActiveDpiStage) return false;
        if (a.DpiStages.Length != b.DpiStages.Length) return false;
        for (int i = 0; i < a.DpiStages.Length; i++)
            if (a.DpiStages[i].X != b.DpiStages[i].X || a.DpiStages[i].Y != b.DpiStages[i].Y ||
                !a.DpiStages[i].Color.Equals(b.DpiStages[i].Color)) return false;
        return a.Light == b.Light;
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
                _log.LogInformation("config.toml changed, updating mice");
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
            Name = "mouse-poller",
        };
        thread.Start();
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        _events.Writer.TryComplete();
        foreach (var (_, entry) in _openDevices)
            await entry.Mouse.DisposeAsync();
    }
}
