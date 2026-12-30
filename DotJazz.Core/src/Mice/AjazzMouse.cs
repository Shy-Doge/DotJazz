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
/// 8K-dongle status LED (cmds 20/21). Vendor modes: 1 = report rate color,
/// 2 = battery level color, 3 = battery warning only (off until low).
/// </summary>
public sealed record DongleRgbState(byte Mode, Color Color1, Color Color2, Color Color3);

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

    /// <summary>
    /// One short-timeout peek for an unsolicited report (StatusChanged etc.).
    /// Returns the 16-byte payload, or null when the device sent nothing —
    /// hosts poll this while idle. The tiny read window keeps the shared
    /// stream (and the caller's command lock) from being held long.
    /// </summary>
    public async Task<byte[]?> TryReadNotificationAsync(CancellationToken ct = default)
    {
        Stream.ReadTimeout = 120;
        try { return await Proto.TryReadReportAsync(ct); }
        finally { Stream.ReadTimeout = 500; }
    }

    /// <summary>
    /// Re-read the CurrentDpi flash field after the mouse changed the active
    /// DPI stage itself (its DPI button; vendor rn(CurrentDPI, 2) on
    /// StatusChanged bit 0). Updates Settings.ActiveDpiStage in place.
    /// </summary>
    public async Task<bool> RefreshActiveDpiAsync(CancellationToken ct = default)
    {
        if (Settings is null) return false;
        var rep = await Proto.ReadFieldAsync((ushort)MouseSettings.Off.CurrentDpi, 2, ct);
        if (rep is null) return false;
        // Reply carries the field at b5 with its [value, 85-value] checksum.
        if (!ControlHubProtocol.FieldValid(rep.AsSpan(5), 0)) return false;
        if (rep[5] >= Settings.DpiStages.Length) return false;
        Settings.ActiveDpiStage = rep[5];
        return true;
    }

    // ── Setters (each writes flash fields, like the vendor app). On success
    // the decoded Settings image is updated in place, so callers never need
    // a full re-read to keep their view consistent. ─────────────────────────

    /// <summary>Set the polling rate in Hz (125..8000 depending on model/connection).</summary>
    public async Task<bool> SetReportRateAsync(int hz, CancellationToken ct = default)
    {
        if (!SupportedReportRates.Contains(hz))
            throw new ArgumentOutOfRangeException(nameof(hz), $"Supported rates: {string.Join(", ", SupportedReportRates)}");
        if (hz > ConnectionMaxReportRate)
            throw new ArgumentOutOfRangeException(nameof(hz), $"{hz} Hz exceeds the {ConnectionMaxReportRate} Hz limit of the current connection");

        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.ReportRate, MouseSettings.EncodeReportRate(hz), ct);
        if (rep is not null && Settings is not null) Settings.ReportRateHz = hz;
        return rep is not null;
    }

    public async Task<bool> SetActiveDpiStageAsync(int stage, CancellationToken ct = default)
    {
        if (stage is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(stage));
        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.CurrentDpi, (byte)stage, ct);
        if (rep is not null && Settings is not null) Settings.ActiveDpiStage = stage;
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
        if (!await Proto.WriteFlashAsync((ushort)(MouseSettings.Off.DpiValue + stage * 4), rec, ct))
            return false;
        if (Settings is not null && stage < Settings.DpiStages.Length)
            Settings.DpiStages[stage] = value;
        return true;
    }

    public async Task<bool> SetDpiColorAsync(int stage, Color color, CancellationToken ct = default)
    {
        if (stage is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(stage));
        if (!await Proto.WriteFlashAsync((ushort)(MouseSettings.Off.DpiColor + stage * 4), MouseSettings.EncodeDpiColor(color), ct))
            return false;
        if (Settings is not null && stage < Settings.DpiStages.Length)
            Settings.DpiStages[stage] = Settings.DpiStages[stage] with { Color = color };
        return true;
    }

    /// <summary>Write the light record (mode/color/speed/brightness) and its on/off field.</summary>
    public async Task<bool> SetLightAsync(MouseLightState light, CancellationToken ct = default)
    {
        if (!await Proto.WriteFlashAsync((ushort)MouseSettings.Off.Light, MouseSettings.EncodeLightRecord(light), ct))
            return false;
        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.LightState, (byte)(light.On ? 1 : 0), ct);
        if (rep is not null && Settings is not null) Settings.Light = light;
        return rep is not null;
    }

    // ── DPI effect light (wheel/DPI LED, vendor "DPI Lighting Effect") ─────
    // Vendor behaviour reproduced: picking a mode writes the mode byte AND
    // turns the light on; "off" only clears the state byte, keeping the mode.

    /// <summary>Clear or set the DPI light state byte (mode is remembered).</summary>
    public async Task<bool> SetDpiLightOnAsync(bool on, CancellationToken ct = default)
    {
        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.DpiEffectState, (byte)(on ? 1 : 0), ct);
        if (rep is not null && Settings is not null)
            Settings.DpiEffect = Settings.DpiEffect with { On = on };
        return rep is not null;
    }

    /// <summary>Select DPI light mode (1 = Always On, 2 = Breathing) and switch the light on.</summary>
    public async Task<bool> SetDpiLightModeAsync(byte mode, CancellationToken ct = default)
    {
        if (mode is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(mode), "DPI light modes: 1 = Always On, 2 = Breathing");
        if (await Proto.WriteFieldAsync((ushort)MouseSettings.Off.DpiEffectMode, mode, ct) is null)
            return false;
        if (!await SetDpiLightOnAsync(true, ct)) return false;
        if (Settings is not null)
            Settings.DpiEffect = Settings.DpiEffect with { On = true, Mode = mode };
        return true;
    }

    /// <summary>Set DPI light brightness (UI level 1..10, encoded per the vendor's byte table).</summary>
    public async Task<bool> SetDpiLightBrightnessAsync(int level, CancellationToken ct = default)
    {
        if (level is < 1 or > 10) throw new ArgumentOutOfRangeException(nameof(level));
        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.DpiEffectBrightness,
            MouseDpiEffect.ByteFromLevel(level), ct);
        if (rep is not null && Settings is not null)
            Settings.DpiEffect = Settings.DpiEffect with { BrightnessLevel = level };
        return rep is not null;
    }

    /// <summary>Set DPI light breathing speed (1..5; unused by the Always On mode).</summary>
    public async Task<bool> SetDpiLightSpeedAsync(int speed, CancellationToken ct = default)
    {
        if (speed is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(speed));
        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.DpiEffectSpeed, (byte)speed, ct);
        if (rep is not null && Settings is not null)
            Settings.DpiEffect = Settings.DpiEffect with { Speed = speed };
        return rep is not null;
    }

    // ── Sensor tuning (vendor "Sensor" + "Advanced" tabs) ─────────────────

    /// <summary>Number of active DPI stages (1..MaxDpiStages).</summary>
    public async Task<bool> SetMaxDpiStagesAsync(int count, CancellationToken ct = default)
    {
        if (count is < 1 or > 8 || count > MaxDpiStages)
            throw new ArgumentOutOfRangeException(nameof(count), $"1..{MaxDpiStages}");
        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.MaxDpiStage, (byte)count, ct);
        if (rep is not null && Settings is not null) Settings.DpiStageCount = count;
        return rep is not null;
    }

    /// <summary>Lift-off distance code (model table, e.g. 3950: 3=0.7mm, 1=1mm, 2=2mm).</summary>
    public async Task<bool> SetLodAsync(int code, CancellationToken ct = default)
    {
        if (code is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(code));
        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.Lod, (byte)code, ct);
        if (rep is not null && Settings is not null) Settings.Lod = code;
        return rep is not null;
    }

    /// <summary>Key de-shake (debounce) time in ms (0..15; lower risks double clicks).</summary>
    public async Task<bool> SetDebounceAsync(int ms, CancellationToken ct = default)
    {
        if (ms is < 0 or > 15) throw new ArgumentOutOfRangeException(nameof(ms));
        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.DebounceTime, (byte)ms, ct);
        if (rep is not null && Settings is not null) Settings.DebounceMs = ms;
        return rep is not null;
    }

    public async Task<bool> SetMotionSyncAsync(bool on, CancellationToken ct = default)
    {
        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.MotionSync, (byte)(on ? 1 : 0), ct);
        if (rep is not null && Settings is not null) Settings.MotionSync = on;
        return rep is not null;
    }

    /// <summary>Straight-line correction (vendor "Angle").</summary>
    public async Task<bool> SetAngleSnapAsync(bool on, CancellationToken ct = default)
    {
        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.AngleSnap, (byte)(on ? 1 : 0), ct);
        if (rep is not null && Settings is not null) Settings.AngleSnap = on;
        return rep is not null;
    }

    /// <summary>Ripple correction (vendor "Ripple").</summary>
    public async Task<bool> SetRippleAsync(bool on, CancellationToken ct = default)
    {
        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.Ripple, (byte)(on ? 1 : 0), ct);
        if (rep is not null && Settings is not null) Settings.Ripple = on;
        return rep is not null;
    }

    /// <summary>Sensor power mode: 0 = LP, 1 = HP (wired Corded mode is automatic).</summary>
    public async Task<bool> SetSensorModeAsync(int mode, CancellationToken ct = default)
    {
        if (mode is not (0 or 1)) throw new ArgumentOutOfRangeException(nameof(mode), "0 = LP, 1 = HP");
        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.SensorMode, (byte)mode, ct);
        if (rep is not null && Settings is not null) Settings.SensorMode = mode;
        return rep is not null;
    }

    /// <summary>Sleep time code (vendor table: 1,3,6,12,30,60,90 ≈ 10 s .. 15 min).</summary>
    public async Task<bool> SetSleepTimeAsync(int code, CancellationToken ct = default)
    {
        if (code is < 0 or > 127) throw new ArgumentOutOfRangeException(nameof(code));
        var rep = await Proto.WriteFieldAsync((ushort)MouseSettings.Off.SleepTime, (byte)code, ct);
        if (rep is not null && Settings is not null) Settings.SleepTime = code;
        return rep is not null;
    }

    // ── Button remap (vendor "Button" tab, flash KeyFunction region) ──────

    /// <summary>
    /// Write one button's remap record (index 0 L, 1 R, 2 M, 3 back, 4 fwd).
    /// The vendor refuses to disable the left button; reproduced here.
    /// Everything else is free — every button can take any action, even
    /// leaving the mouse momentarily without a Left Button mapping. That is
    /// a recoverable state (the studio's "Clear all remaps" and the vendor
    /// tool both restore it), so we don't second-guess it.
    /// </summary>
    public async Task<bool> SetKeyFunctionAsync(int index, MouseKeyFunction fn, CancellationToken ct = default)
    {
        if (index is < 0 or > 4) throw new ArgumentOutOfRangeException(nameof(index));
        if (index == 0 && fn.Type == MouseKeyType.Disable)
            throw new ArgumentException("The left button must be retained", nameof(fn));

        if (!await Proto.WriteFlashAsync((ushort)(MouseSettings.Off.KeyFunction + index * 4),
                MouseSettings.EncodeKeyFunction(fn), ct))
            return false;
        if (Settings is not null)
        {
            var funcs = (MouseKeyFunction[])Settings.KeyFunctions.Clone();
            while (funcs.Length <= index) funcs = [.. funcs, new MouseKeyFunction(MouseKeyType.MouseKey, 0x0100 << funcs.Length)];
            funcs[index] = fn;
            Settings.KeyFunctions = funcs;
        }
        return true;
    }

    /// <summary>
    /// Restore all five buttons to their factory keys (each button its own
    /// mouse key). Macro slots keep their recordings — only bindings reset.
    /// Button 0 goes back first so the mouse regains its Left Button as the
    /// earliest write lands.
    /// </summary>
    public async Task<bool> ClearKeyFunctionsAsync(CancellationToken ct = default)
    {
        for (int i = 0; i < 5; i++)
            if (!await SetKeyFunctionAsync(i,
                    new MouseKeyFunction(MouseKeyType.MouseKey, 0x0100 << i), ct))
                return false;
        return true;
    }

    // ── Macros (per-button 384-byte flash slots, vendor "Macro" tab) ──────

    /// <summary>
    /// Read one button's macro slot (768 + 384·button). Returns the decoded
    /// macro with the loop mode filled in from that button's KeyFunction
    /// (param low byte); an untouched slot decodes to an empty macro.
    /// </summary>
    public async Task<MouseMacro?> ReadMacroAsync(int button, CancellationToken ct = default)
    {
        if (button is < 0 or > 4) throw new ArgumentOutOfRangeException(nameof(button));
        var slot = new byte[MouseMacroCodec.SlotSize];
        ushort start = (ushort)(MouseSettings.Off.Macro + button * MouseMacroCodec.SlotSize);
        if (!await Proto.ReadFlashAsync(start, (ushort)(start + MouseMacroCodec.SlotSize), slot, ct))
            return null;
        var macro = MouseMacroCodec.Decode(slot);
        int loop = 0;
        if (Settings is not null && button < Settings.KeyFunctions.Length)
        {
            var fn = Settings.KeyFunctions[button];
            if (fn.Type == MouseKeyType.Macro) loop = fn.Param & 0xFF;
        }
        return macro with { Loop = loop == 0 ? MouseMacro.LoopUntilReleased : loop };
    }

    /// <summary>Write a button's macro and bind the button to it (KeyFunction
    /// type 6, param = button &lt;&lt; 8 | loop). The macro is written FIRST:
    /// binding before the data would leave the button firing a stale or empty
    /// slot if the flash write fails halfway (one press of the vendor's save
    /// flow, in the order that fails safe).</summary>
    public async Task<bool> SetMacroAsync(int button, MouseMacro macro, CancellationToken ct = default)
    {
        if (button is < 0 or > 4) throw new ArgumentOutOfRangeException(nameof(button));
        ushort start = (ushort)(MouseSettings.Off.Macro + button * MouseMacroCodec.SlotSize);
        if (!await Proto.WriteFlashAsync(start, MouseMacroCodec.Encode(macro), ct))
            return false;
        return await SetKeyFunctionAsync(button, new MouseKeyFunction(MouseKeyType.Macro, (button << 8) | (macro.Loop & 0xFF)), ct);
    }

    /// <summary>Erase a button's macro slot (384 zero bytes) and restore the
    /// button to its default key. Vendor `Restore_MS_Macro`.</summary>
    public async Task<bool> ClearMacroAsync(int button, CancellationToken ct = default)
    {
        if (button is < 0 or > 4) throw new ArgumentOutOfRangeException(nameof(button));
        ushort start = (ushort)(MouseSettings.Off.Macro + button * MouseMacroCodec.SlotSize);
        if (!await Proto.WriteFlashAsync(start, new byte[MouseMacroCodec.SlotSize], ct))
            return false;
        await SetKeyFunctionAsync(button, new MouseKeyFunction(MouseKeyType.MouseKey, 0x0100 << button), ct);
        return true;
    }

    // ── Live commands (not flash-backed) ──────────────────────────────────

    /// <summary>Switch the active on-device profile (Configuration N, 0-based).</summary>
    public async Task<bool> SetProfileAsync(int profile, CancellationToken ct = default)
    {
        if (profile is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(profile));
        var rep = await Proto.TransactAsync(ControlHubProtocol.Cmd.SetCurrentConfig,
            payload: [(byte)profile], ct: ct);
        return rep is not null;
    }

    /// <summary>Factory reset: firmware restores defaults (device re-initialises).</summary>
    public async Task<bool> RestoreFactoryAsync(CancellationToken ct = default)
        => await Proto.TransactAsync(ControlHubProtocol.Cmd.ClearSetting, ct: ct) is not null;

    /// <summary>Read long-distance (anti-interference) mode via cmd 23.</summary>
    public async Task<bool?> ReadLongRangeAsync(CancellationToken ct = default)
    {
        var rep = await Proto.TransactAsync(ControlHubProtocol.Cmd.GetLongRangeMode, ct: ct);
        return rep is null ? null : rep[5] == 1;
    }

    public async Task<bool> SetLongRangeAsync(bool on, CancellationToken ct = default)
    {
        var rep = await Proto.TransactAsync(ControlHubProtocol.Cmd.SetLongRangeMode,
            payload: [(byte)(on ? 1 : 0)], ct: ct);
        return rep is not null;
    }

    /// <summary>8K-dongle status LED (cmd 21): mode + 3 colors.</summary>
    public async Task<DongleRgbState?> ReadDongleRgbAsync(CancellationToken ct = default)
    {
        var rep = await Proto.TransactAsync(ControlHubProtocol.Cmd.Get4KDongleRGBValue, ct: ct);
        if (rep is null) return null;
        return new DongleRgbState(rep[5],
            new Color(rep[6], rep[7], rep[8]),
            new Color(rep[9], rep[10], rep[11]),
            new Color(rep[12], rep[13], rep[14]));
    }

    /// <summary>Write the 8K-dongle status LED (cmd 20, 10-byte payload).</summary>
    public async Task<bool> SetDongleRgbAsync(DongleRgbState state, CancellationToken ct = default)
    {
        byte[] payload =
        [
            state.Mode,
            state.Color1.R, state.Color1.G, state.Color1.B,
            state.Color2.R, state.Color2.G, state.Color2.B,
            state.Color3.R, state.Color3.G, state.Color3.B,
        ];
        var rep = await Proto.TransactAsync(ControlHubProtocol.Cmd.Set4KDongleRGB, payload: payload, ct: ct);
        return rep is not null;
    }

    /// <summary>Slider table: every encodable DPI value up to this model's max.</summary>
    public IReadOnlyList<int> BuildDpiStepTable() => DpiSensor.BuildStepTable(Math.Min(MaxDpi, DpiSensor.MaxEncodableDpi));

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
