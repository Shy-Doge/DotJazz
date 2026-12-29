using DotJazz.Core.Enums;
using DotJazz.Core.Hid;
using DotJazz.Core.Protocols;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Mice;

/// <summary>Identifies a mouse type by its concrete C# type (mirrors KeyboardKind).</summary>
public readonly struct MouseKind : IEquatable<MouseKind>
{
    public Type Type { get; }
    public MouseKind(Type t) => Type = t;
    public bool Equals(MouseKind other) => Type == other.Type;
    public override bool Equals(object? obj) => obj is MouseKind k && Equals(k);
    public override int GetHashCode() => Type.GetHashCode();
    public static bool operator ==(MouseKind a, MouseKind b) => a.Equals(b);
    public static bool operator !=(MouseKind a, MouseKind b) => !a.Equals(b);
}

/// <summary>Battery reading from cmd 4.</summary>
public sealed record MouseBattery(int? LevelPercent, bool Charging, int? VoltageMilliVolts);

/// <summary>
/// Base class for ControlHub-protocol mice (Attack Shark and siblings — same
/// vendor SDK as the "ATTACK SHARK MOUSE HUB" / controlhub.top app).
/// Talks exclusively through IHidStream so it runs natively and in the browser.
/// </summary>
public abstract class AjazzMouse : IAsyncDisposable
{
    protected IHidStream Stream { get; }
    protected ControlHubProtocol Proto { get; }

    // ── Identity (subclass-provided) ──────────────────────────────────────
    public abstract ushort VendorId { get; }
    public abstract IReadOnlyList<ushort> ProductIds { get; }
    /// <summary>Usage page of the control collection as it appears first in
    /// the HID descriptor (0xFF05 for these mice; the command collection
    /// itself is 0xFF02 with report ID 8).</summary>
    public virtual ushort UsagePage => 0xFF05;
    public abstract MouseFeatures Features { get; }
    public abstract string Manufacturer { get; }
    public abstract string Name { get; }

    // ── Device limits (subclass-provided) ─────────────────────────────────
    public abstract int MaxDpi { get; }
    public abstract int MaxDpiStages { get; }
    public abstract IReadOnlyList<int> SupportedReportRates { get; }
    protected virtual DpiSensorTable DpiSensor => DpiSensorTable.Paw3395;

    public MouseKind Kind => new(GetType());

    // ── Handshake state ───────────────────────────────────────────────────
    public byte Cid { get; private set; }
    public byte Mid { get; private set; }
    public MouseConnectionType ConnectionType { get; private set; }

    /// <summary>Last decoded config image (null until ReadConfigAsync succeeds).</summary>
    public MouseSettings? Settings { get; private set; }

    /// <summary>Address of the mouse as seen by the dongle (wireless only).</summary>
    public string? WirelessAddress { get; private set; }

    protected AjazzMouse(IHidStream stream)
    {
        Stream = stream;
        Proto = new ControlHubProtocol(stream);
    }

    /// <summary>Max polling rate usable over the current connection path.</summary>
    public int ConnectionMaxReportRate => ConnectionType.MaxReportRate();

    // ── Protocol surface ──────────────────────────────────────────────────

    /// <summary>
    /// Identify the mouse: EncryptionData handshake (8 random bytes) yields
    /// cid/mid/connection type. Must be the first command after opening.
    /// </summary>
    public async Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        var nonce = new byte[8];
        Random.Shared.NextBytes(nonce);
        for (int i = 0; i < nonce.Length; i++) if (nonce[i] == 0) nonce[i] = 1; // vendor uses 1..255

        var rep = await Proto.TransactAsync(ControlHubProtocol.Cmd.EncryptionData, payload: nonce, ct: ct);
        if (rep is null) return false;

        Cid = rep[9];
        Mid = rep[10];
        ConnectionType = (MouseConnectionType)rep[11];
        return true;
    }

    /// <summary>Wireless: is the mouse itself online through the dongle?</summary>
    public async Task<bool> IsOnlineAsync(CancellationToken ct = default)
    {
        var rep = await Proto.TransactAsync(ControlHubProtocol.Cmd.DeviceOnLine, ct: ct);
        if (rep is null) return false;
        WirelessAddress = string.Join(":", new[] { rep[6], rep[7], rep[8] }.Select(b => b.ToString("X2")));
        return rep[5] == 1;
    }

    public async Task<MouseBattery?> ReadBatteryAsync(CancellationToken ct = default)
    {
        var rep = await Proto.TransactAsync(ControlHubProtocol.Cmd.BatteryLevel, ct: ct);
        if (rep is null) return null;
        // Vendor layout: b5 = level %, b6 = charging, b7..8 = voltage (BE).
        // Some firmwares set b9 = 1 and put the level in b10 instead.
        if (rep[9] == 1)
            return new MouseBattery(rep[10], rep[6] == 1, null);
        int? voltage = (rep[7] << 8 | rep[8]) is var v && v > 0 ? v : null;
        return new MouseBattery(rep[5], rep[6] == 1, voltage);
    }

    /// <summary>Firmware version string, e.g. "v3.01" (minor is hex-formatted, vendor quirk).</summary>
    public async Task<string?> ReadVersionAsync(CancellationToken ct = default)
    {
        var rep = await Proto.TransactAsync(ControlHubProtocol.Cmd.ReadVersionID, ct: ct);
        return rep is null ? null : $"v{rep[5]}.{rep[6]:x2}";
    }

    public async Task<string?> ReadDongleVersionAsync(CancellationToken ct = default)
    {
        var rep = await Proto.TransactAsync(ControlHubProtocol.Cmd.GetDongleVersion, ct: ct);
        return rep is null ? null : $"v{rep[5]}.{rep[6]:x2}";
    }

    /// <summary>Active profile index, or null when the firmware has no profiles.</summary>
    public async Task<byte?> ReadCurrentProfileAsync(CancellationToken ct = default)
    {
        var rep = await Proto.TransactAsync(ControlHubProtocol.Cmd.GetCurrentConfig, ct: ct);
        return rep?.Length > 5 ? rep[5] : null;
    }

    /// <summary>Read + decode the config flash (first 256 bytes).</summary>
    public async Task<bool> ReadConfigAsync(CancellationToken ct = default)
    {
        var image = new byte[256];
        if (!await Proto.ReadFlashAsync(0, 256, image, ct)) return false;
        Settings = MouseSettings.Decode(image, DpiSensor);
        return true;
    }

    // ── Setters (each writes flash fields, like the vendor app) ───────────

    /// <summary>Set the polling rate in Hz (125..8000 depending on model/connection).</summary>
    public async Task<bool> SetReportRateAsync(int hz, CancellationToken ct = default)
    {
        if (!SupportedReportRates.Contains(hz))
            throw new ArgumentOutOfRangeException(nameof(hz), $"Supported rates: {string.Join(", ", SupportedReportRates)}");
        if (hz > ConnectionMaxReportRate)
            throw new ArgumentOutOfRangeException(nameof(hz), $"{hz} Hz exceeds the {ConnectionMaxReportRate} Hz limit of the current connection");

        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.ReportRate, MouseSettings.EncodeReportRate(hz), ct);
        return rep is not null;
    }

    public async Task<bool> SetActiveDpiStageAsync(int stage, CancellationToken ct = default)
    {
        if (stage is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(stage));
        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.CurrentDpi, (byte)stage, ct);
        return rep is not null;
    }

    /// <summary>Set the DPI value of one stage (X and Y together).</summary>
    public async Task<bool> SetDpiStageAsync(int stage, int dpi, CancellationToken ct = default)
        => await SetDpiStageAsync(stage, new DpiStage(dpi, dpi, Settings?.DpiStages.ElementAtOrDefault(stage)?.Color ?? Color.White), ct);

    public async Task<bool> SetDpiStageAsync(int stage, DpiStage value, CancellationToken ct = default)
    {
        if (stage is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(stage));
        if (dpiOutOfRange(value.X) || dpiOutOfRange(value.Y))
            throw new ArgumentOutOfRangeException(nameof(value), $"DPI must be {DpiSensor.MinDpi}..{MaxDpi}");

        var rec = MouseSettings.EncodeDpiStage(value, DpiSensor);
        return await Proto.WriteFlashAsync((ushort)(MouseSettings.Off.DpiValue + stage * 4), rec, ct);
    }

    public async Task<bool> SetDpiColorAsync(int stage, Color color, CancellationToken ct = default)
    {
        if (stage is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(stage));
        return await Proto.WriteFlashAsync((ushort)(MouseSettings.Off.DpiColor + stage * 4), MouseSettings.EncodeDpiColor(color), ct);
    }

    /// <summary>Write the light record (mode/color/speed/brightness) and its on/off field.</summary>
    public async Task<bool> SetLightAsync(MouseLightState light, CancellationToken ct = default)
    {
        if (!await Proto.WriteFlashAsync((ushort)MouseSettings.Off.Light, MouseSettings.EncodeLightRecord(light), ct))
            return false;
        return await Proto.WriteFieldAsync((ushort)MouseSettings.Off.LightState, (byte)(light.On ? 1 : 0), ct) is not null;
    }

    private bool dpiOutOfRange(int dpi)
        => dpi < DpiSensor.MinDpi || dpi > Math.Min(MaxDpi, DpiSensor.MaxEncodableDpi);

    /// <summary>Re-read the config image and return the decoded settings.</summary>
    public async Task<MouseSettings?> ReloadConfigAsync(CancellationToken ct = default)
        => await ReadConfigAsync(ct) ? Settings : null;

    public virtual ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return Stream.DisposeAsync();
    }
}
