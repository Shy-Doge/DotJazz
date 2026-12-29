using DotJazz.Core.Protocols;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Mice;

/// <summary>One DPI stage: X/Y resolution plus the indicator LED color.</summary>
public sealed record DpiStage(int X, int Y, Color Color)
{
    public int Value => X;
}

/// <summary>Mouse LED (scroll/logo light) state, flash offsets 160..168.</summary>
public sealed record MouseLightState(bool On, byte Mode, Color Color, byte Speed, byte Brightness);

/// <summary>
/// DPI effect light (wheel / DPI-button LED), flash offsets 76..82. The vendor
/// app's "DPI Lighting Effect" panel: mode 1 = Always On, 2 = Breathing, and a
/// separate state byte switches the light off without forgetting the mode.
/// Brightness is stored as a raw 0..255 duty byte; the vendor UI maps its 10
/// steps onto specific values (wg()/bg()), reproduced here.
/// </summary>
public sealed record MouseDpiEffect(bool On, byte Mode, int BrightnessLevel, int Speed)
{
    /// <summary>Flash brightness byte for UI level 1..10 (vendor wg()).</summary>
    public static byte ByteFromLevel(int level) => level switch
    {
        1 => 16,
        5 => 128,
        9 => 230,
        10 => 255,
        _ => (byte)(30 * (Math.Clamp(level, 2, 8) - 1)),
    };

    /// <summary>UI level 1..10 for a flash brightness byte (vendor bg()).</summary>
    public static int LevelFromByte(byte b) => b % 30 == 0
        ? Math.Clamp(b / 30 + 1, 1, 10)
        : b switch { 16 => 1, 128 => 5, 230 => 9, 255 => 10, _ => 5 };
}

/// <summary>
/// Remapped action for one mouse button (flash KeyFunction region, offset 96).
/// 4-byte record [type, param-hi, param-lo, csum] — but for DPILock the param
/// bytes are little-endian (vendor special case). Param meaning per type:
/// MouseKey 0x0100 L / 0x0200 R / 0x0400 M / 0x0800 back / 0x1000 fwd;
/// DpiSwitch 0x0100 cycle / 0x0200 + / 0x0300 -; Tilt 0x0100 left / 0x0200 right;
/// DpiLock = DPI value 100..1200; Macro/FireKey/ShortcutKey carry their own ids.
/// </summary>
public readonly record struct MouseKeyFunction(byte Type, int Param)
{
    public static MouseKeyFunction Disabled => new(0, 0);
}

/// <summary>Vendor `fs` action-type enum for button remaps.</summary>
public static class MouseKeyType
{
    public const byte Disable = 0;
    public const byte MouseKey = 1;
    public const byte DpiSwitch = 2;
    public const byte TiltRoll = 3;
    public const byte FireKey = 4;
    public const byte ShortcutKey = 5;
    public const byte Macro = 6;
    public const byte ReportRateSwitch = 7;
    public const byte LightSwitch = 8;
    public const byte ProfileSwitch = 9;
    public const byte DpiLock = 10;
    public const byte WheelRoll = 11;
}

/// <summary>
/// Decoded view of a ControlHub mouse's config flash image (see
/// docs/mouse-protocol.md for the layout). Decode tolerates absent optional
/// fields: entries whose embedded checksum doesn't match 85 are skipped.
/// </summary>
public sealed class MouseSettings
{
    // ── Flash offsets (vendor `ae` table) ─────────────────────────────────
    internal static class Off
    {
        public const int ReportRate = 0;
        public const int MaxDpiStage = 2;
        public const int CurrentDpi = 4;
        public const int WheelBhopTime = 6;
        public const int KeyOperation = 8;
        public const int Lod = 10;
        public const int DpiValue = 12;      // 4 bytes/stage
        public const int DpiColor = 44;      // 4 bytes/stage
        public const int DpiEffectMode = 76;
        public const int DpiEffectBrightness = 78;
        public const int DpiEffectSpeed = 80;
        public const int DpiEffectState = 82;
        public const int KeyFunction = 96;   // 4 bytes/key
        public const int Light = 160;        // 7-byte record: mode,r,g,b,speed,bright,ck
        public const int LightState = 167;   // 2-byte field
        public const int DebounceTime = 169;
        public const int MotionSync = 171;
        public const int SleepTime = 173;
        public const int AngleSnap = 175;
        public const int Ripple = 177;
        public const int MovingOffLight = 179;
        public const int PerformanceState = 181;
        public const int Performance = 183;
        public const int SensorMode = 185;
        public const int GameId = 200;       // 5-byte record: profile,motor,?,?,csum
        public const int ShortcutKey = 256;  // 32 bytes/key
        public const int Macro = 768;        // 384 bytes/key
    }

    /// <summary>Raw config flash image (first 256 bytes region).</summary>
    public required byte[] Flash { get; init; }

    public int ReportRateHz { get; set; }
    public int DpiStageCount { get; set; }
    public int ActiveDpiStage { get; set; }
    public DpiStage[] DpiStages { get; set; } = [];
    public MouseLightState Light { get; set; } = new(false, 0, Color.White, 0, 0);
    public MouseDpiEffect DpiEffect { get; set; } = new(false, 1, 5, 3);
    public bool MotionSync { get; set; }
    public int Lod { get; set; }
    public int DebounceMs { get; set; }
    public int SleepTime { get; set; }
    public int KeyOperation { get; set; }
    public byte GameId { get; set; }
    public byte MotorIndex { get; set; }
    public bool AngleSnap { get; set; }
    public bool Ripple { get; set; }
    public bool PerformanceState { get; set; }
    public int Performance { get; set; }
    public int SensorMode { get; set; }

    /// <summary>Remap records for the 5 standard buttons (index 0 L, 1 R, 2 M, 3 back, 4 fwd).</summary>
    public MouseKeyFunction[] KeyFunctions { get; set; } = [];

    /// <summary>Copy with the writable feature fields replaced (target-state math).</summary>
    public MouseSettings Overlay(int reportRateHz, int activeDpiStage, DpiStage[] dpiStages, MouseLightState light)
        => new()
        {
            Flash = Flash,
            ReportRateHz = reportRateHz,
            DpiStageCount = DpiStageCount,
            ActiveDpiStage = activeDpiStage,
            DpiStages = dpiStages,
            Light = light,
            DpiEffect = DpiEffect,
            MotionSync = MotionSync,
            Lod = Lod,
            DebounceMs = DebounceMs,
            SleepTime = SleepTime,
            KeyOperation = KeyOperation,
            GameId = GameId,
            MotorIndex = MotorIndex,
            AngleSnap = AngleSnap,
            Ripple = Ripple,
            PerformanceState = PerformanceState,
            Performance = Performance,
            SensorMode = SensorMode,
            KeyFunctions = KeyFunctions,
        };

    public static MouseSettings Decode(byte[] flash, DpiSensorTable dpiTable)
    {
        var s = new MouseSettings { Flash = flash };

        int rateRaw = ControlHubProtocol.FieldValid(flash, Off.ReportRate) ? flash[Off.ReportRate] : 1;
        // decode: raw >= 16 → (raw/16)*2000 Hz, else 1000/raw  (vendor l9())
        s.ReportRateHz = rateRaw >= 16 ? rateRaw / 16 * 2000 : 1000 / Math.Max(1, rateRaw);

        s.DpiStageCount = ControlHubProtocol.FieldValid(flash, Off.MaxDpiStage) ? flash[Off.MaxDpiStage] : 0;
        s.ActiveDpiStage = ControlHubProtocol.FieldValid(flash, Off.CurrentDpi) ? flash[Off.CurrentDpi] : 0;

        var stages = new List<DpiStage>();
        for (int e = 0; e < 8; e++)
        {
            int t = Off.DpiValue + e * 4;
            if (t + 3 >= flash.Length) break;
            byte b0 = flash[t], b1 = flash[t + 1], b2 = flash[t + 2];
            if ((b0 + b1 + b2 + flash[t + 3]) % 256 != 85) break; // unused stage

            int rawX = b0 | ((b2 >> 2) & 3) << 8;
            int rawY = b1 | ((b2 >> 6) & 3) << 8;
            byte exX = (byte)(b2 & 1);
            byte exY = (byte)((b2 >> 4) & 1);

            int c = Off.DpiColor + e * 4;
            var color = c + 2 < flash.Length ? new Color(flash[c], flash[c + 1], flash[c + 2]) : Color.White;
            stages.Add(new DpiStage(dpiTable.Decode(rawX, exX), dpiTable.Decode(rawY, exY), color));
        }
        // Slots beyond the declared stage count hold stale data — drop them.
        if (ControlHubProtocol.FieldValid(flash, Off.MaxDpiStage) && flash[Off.MaxDpiStage] > 0
            && flash[Off.MaxDpiStage] < stages.Count)
            stages = stages[..flash[Off.MaxDpiStage]];
        s.DpiStages = [.. stages];

        int lt = Off.Light;
        if (lt + 6 < flash.Length && (flash[lt] + flash[lt + 1] + flash[lt + 2] + flash[lt + 3]
                                     + flash[lt + 4] + flash[lt + 5] + flash[lt + 6]) % 256 == 85)
        {
            s.Light = new MouseLightState(
                On: ControlHubProtocol.FieldValid(flash, Off.LightState) && flash[Off.LightState] == 1,
                Mode: flash[lt],
                Color: new Color(flash[lt + 1], flash[lt + 2], flash[lt + 3]),
                Speed: flash[lt + 4],
                Brightness: flash[lt + 5]);
        }

        s.Lod = ControlHubProtocol.FieldValid(flash, Off.Lod) ? flash[Off.Lod] : 0;
        s.DebounceMs = ControlHubProtocol.FieldValid(flash, Off.DebounceTime) ? flash[Off.DebounceTime] : 0;
        s.MotionSync = ControlHubProtocol.FieldValid(flash, Off.MotionSync) && flash[Off.MotionSync] == 1;
        s.SleepTime = ControlHubProtocol.FieldValid(flash, Off.SleepTime) ? flash[Off.SleepTime] : 0;
        s.KeyOperation = ControlHubProtocol.FieldValid(flash, Off.KeyOperation) ? flash[Off.KeyOperation] : 0;
        s.AngleSnap = ControlHubProtocol.FieldValid(flash, Off.AngleSnap) && flash[Off.AngleSnap] == 1;
        s.Ripple = ControlHubProtocol.FieldValid(flash, Off.Ripple) && flash[Off.Ripple] == 1;
        s.PerformanceState = ControlHubProtocol.FieldValid(flash, Off.PerformanceState) && flash[Off.PerformanceState] == 1;
        s.Performance = ControlHubProtocol.FieldValid(flash, Off.Performance) ? flash[Off.Performance] : 0;
        s.SensorMode = ControlHubProtocol.FieldValid(flash, Off.SensorMode) ? flash[Off.SensorMode] : 0;

        // Profile + motor live in one 5-byte record: sum(b0..b4) & 255 == 85.
        int g = Off.GameId;
        if (g + 4 < flash.Length && (flash[g] + flash[g + 1] + flash[g + 2] + flash[g + 3] + flash[g + 4]) % 256 == 85)
        {
            s.GameId = flash[g];
            s.MotorIndex = flash[g + 1];
        }

        // Button remaps: 4-byte records at KeyFunction + index*4 (5 standard buttons).
        var funcs = new List<MouseKeyFunction>();
        for (int i = 0; i < 5; i++)
        {
            int k = Off.KeyFunction + i * 4;
            if (k + 3 >= flash.Length ||
                (flash[k] + flash[k + 1] + flash[k + 2] + flash[k + 3]) % 256 != 85)
                break;
            int param = flash[k] == MouseKeyType.DpiLock
                // DPI Lock stores the sensor-table value LE16 (vendor ns()):
                // val = dpi/50 - 1 for the 100..1200 UI range (ex bit unused).
                ? (flash[k + 1] | flash[k + 2] << 8) * 50 + 50
                : flash[k + 1] << 8 | flash[k + 2];
            funcs.Add(new MouseKeyFunction(flash[k], param));
        }
        s.KeyFunctions = [.. funcs];

        // DPI effect light (offsets 76/78/80/82 are 2-byte [v, 85-v] fields).
        if (ControlHubProtocol.FieldValid(flash, Off.DpiEffectMode))
        {
            byte bright = ControlHubProtocol.FieldValid(flash, Off.DpiEffectBrightness) ? flash[Off.DpiEffectBrightness] : (byte)128;
            byte speed = ControlHubProtocol.FieldValid(flash, Off.DpiEffectSpeed) ? flash[Off.DpiEffectSpeed] : (byte)3;
            s.DpiEffect = new MouseDpiEffect(
                On: ControlHubProtocol.FieldValid(flash, Off.DpiEffectState) && flash[Off.DpiEffectState] == 1,
                Mode: flash[Off.DpiEffectMode],
                BrightnessLevel: MouseDpiEffect.LevelFromByte(bright),
                Speed: Math.Clamp((int)speed, 1, 5));
        }

        return s;
    }

    // ── Encoders (values → flash field bytes) ─────────────────────────────

    /// <summary>Encode a polling rate (Hz) into its raw flash byte (vendor s9()).</summary>
    public static byte EncodeReportRate(int hz)
        => (byte)(hz <= 1000 ? 1000 / hz : hz / 1000 * 16);

    /// <summary>Encode one DPI stage record: [x_raw, y_raw, packed-highs, csum].</summary>
    public static byte[] EncodeDpiStage(DpiStage stage, DpiSensorTable table)
    {
        var (rawX, exX) = table.Encode(stage.X);
        var (rawY, exY) = table.Encode(stage.Y);
        var rec = new byte[4];
        rec[0] = (byte)(rawX & 0xFF);
        rec[1] = (byte)(rawY & 0xFF);
        rec[2] = (byte)((((rawX >> 8) & 3) << 2) | (((rawY >> 8) & 3) << 6) | exX | (exY << 4));
        rec[3] = ControlHubProtocol.RecordChecksum(rec.AsSpan(0, 3));
        return rec;
    }

    /// <summary>Encode a DPI stage indicator color record: [r, g, b, csum].</summary>
    public static byte[] EncodeDpiColor(Color color)
    {
        var rec = new byte[] { color.R, color.G, color.B, 0 };
        rec[3] = ControlHubProtocol.RecordChecksum(rec.AsSpan(0, 3));
        return rec;
    }

    /// <summary>Encode a button remap record: [type, param-hi, param-lo, csum].</summary>
    /// <remarks>
    /// DPI Lock is the vendor's LE special case AND goes through the sensor
    /// range table (ns()): the wire carries dpi/50 - 1, not the raw DPI.
    /// </remarks>
    public static byte[] EncodeKeyFunction(MouseKeyFunction f)
    {
        var rec = new byte[4];
        rec[0] = f.Type;
        if (f.Type == MouseKeyType.DpiLock)
        {
            int val = f.Param / 50 - 1;
            rec[1] = (byte)(val & 0xFF);
            rec[2] = (byte)(val >> 8);
        }
        else
        {
            rec[1] = (byte)(f.Param >> 8);
            rec[2] = (byte)(f.Param & 0xFF);
        }
        rec[3] = ControlHubProtocol.RecordChecksum(rec.AsSpan(0, 3));
        return rec;
    }

    /// <summary>Encode the 7-byte light record: [mode, r, g, b, speed, brightness, csum].</summary>
    public static byte[] EncodeLightRecord(MouseLightState light)
    {
        var rec = new byte[] { light.Mode, light.Color.R, light.Color.G, light.Color.B, light.Speed, light.Brightness, 0 };
        rec[6] = ControlHubProtocol.RecordChecksum(rec.AsSpan(0, 6));
        return rec;
    }
}
