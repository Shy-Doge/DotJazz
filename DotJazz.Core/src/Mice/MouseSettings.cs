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
        public const int GameId = 200;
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
    public bool MotionSync { get; set; }
    public int Lod { get; set; }
    public int DebounceMs { get; set; }
    public int SleepTime { get; set; }
    public int KeyOperation { get; set; }
    public byte GameId { get; set; }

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
            MotionSync = MotionSync,
            Lod = Lod,
            DebounceMs = DebounceMs,
            SleepTime = SleepTime,
            KeyOperation = KeyOperation,
            GameId = GameId,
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
        s.GameId = ControlHubProtocol.FieldValid(flash, Off.GameId) ? flash[Off.GameId] : (byte)0;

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

    /// <summary>Encode the 7-byte light record: [mode, r, g, b, speed, brightness, csum].</summary>
    public static byte[] EncodeLightRecord(MouseLightState light)
    {
        var rec = new byte[] { light.Mode, light.Color.R, light.Color.G, light.Color.B, light.Speed, light.Brightness, 0 };
        rec[6] = ControlHubProtocol.RecordChecksum(rec.AsSpan(0, 6));
        return rec;
    }
}
