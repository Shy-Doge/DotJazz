using DotJazz.Core.Enums;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Reports;
using DotJazz.Core.Utils;
using Xunit;

namespace DotJazz.Core.Tests;

/// <summary>
/// SinoWealth system settings (sleep, debounce, the ‡ system mode / win
/// lock fields and the FF FF factory-reset marker) driven end-to-end over
/// the radio transport: every write must go through the model gate, read
/// the live config first, patch only its own bytes and keep the trailer —
/// the vendor's own read-modify-write discipline.
/// </summary>
public class SinoSystemTests
{
    private static readonly byte[] F99Psd = [0x03, 0x00, 0x00, 0x00, 0x00, 0xA4];

    private static byte[] RadioFrame(byte cmd, byte count, byte idx, int arg, byte[] data)
    {
        var f = new byte[20];
        f[0] = 0x13; f[1] = cmd; f[2] = count; f[3] = idx;
        f[4] = (byte)((arg & 0x0F) << 4 | data.Length & 0x0F);
        data.CopyTo(f.AsSpan(5));
        byte sum = 0;
        for (int i = 0; i < 19; i++) sum += f[i];
        f[19] = sum;
        return f;
    }

    /// <summary>A config block with recognisable content and a valid trailer.</summary>
    private static byte[] ConfigBytes(byte seed = 0x40)
    {
        var cfg = new byte[128];
        for (int i = 0; i < 128; i++) cfg[i] = (byte)(seed + i);
        cfg[0x0A] = 0x01;                      // effect id (ConfigLooksValid bound)
        cfg[0x7E] = 0x5A; cfg[0x7F] = 0xA5;    // trailer
        return cfg;
    }

    /// <summary>Stream auto-responder: answers the model read, the config
    /// read packets and (optionally) palette/per-key reads; echoes writes.</summary>
    private static FakeHidStream StreamWithConfig(
        byte[] cfg, byte[]? palette = null, byte[]? perKey = null)
    {
        var stream = new FakeHidStream();
        stream.AutoRespond = w =>
        {
            if (w.Length != 19) return null;
            if (w[0] == 0x05 && (w[3] & 0x0F) == 0)
                return RadioFrame(0x05, 1, 0, 0, Pad14(F99Psd));
            if ((w[3] & 0x0F) == 0)           // a block READ request (len nibble 0)
            {
                byte[]? block = w[0] switch
                {
                    0x44 => cfg,
                    0x49 => palette,
                    0x42 => perKey,
                    _ => null,
                };
                if (block is not null)
                {
                    int packets = (block.Length + 13) / 14;
                    byte[][] parts = new byte[packets][];
                    for (int i = 0; i < packets; i++)
                    {
                        int len = Math.Min(14, block.Length - i * 14);
                        var data = new byte[len];
                        Array.Copy(block, i * 14, data, 0, len);
                        parts[i] = RadioFrame(w[0], (byte)packets, (byte)i, 0, data);
                    }
                    for (int i = packets - 1; i >= 1; i--) stream.ReadQueue.Enqueue(parts[i]);
                    return parts[0];
                }
            }
            return (byte[])w.Clone();                 // echo every write packet
        };
        return stream;
    }

    private static byte[] Pad14(byte[] b)
    {
        var r = new byte[14];
        b.CopyTo(r, 0);
        return r;
    }

    /// <summary>Reassemble the config the board was written (cmd 0x04 packets).</summary>
    private static byte[] WrittenConfig(FakeHidStream s)
    {
        var cfg = new byte[140];
        foreach (var w in s.ReportWrites)
        {
            var d = w.Data;
            if (d.Length != 19 || d[0] != 0x04) continue;
            int len = d[3] & 0x0F;
            Array.Copy(d, 4, cfg, d[2] * 14, len);
        }
        return cfg;
    }

    [Fact]
    public async Task WriteSystemSettings_PatchesItsFourBytes_PreservesTheRest()
    {
        var cfg = ConfigBytes();
        cfg[0x03] = 0; cfg[0x0F] = 0; cfg[0x18] = 0; cfg[0x1B] = 0;   // start cleared
        var stream = StreamWithConfig(cfg);
        var kb = new AulaF99Wireless(stream);

        await kb.WriteSystemSettingsAsync(SleepTime.FiveMinutes, 3, SystemMode.Mac, winLocked: true);

        var written = WrittenConfig(stream);
        Assert.Equal(10, written[0x18]);            // 5 min in 30-second units
        Assert.Equal(3, written[0x03]);             // debounce step → 4 ms
        Assert.Equal(2, written[0x1B]);             // macOS
        Assert.Equal(1, written[0x0F]);             // Win locked
        // Untouched neighbours survive verbatim:
        Assert.Equal(0x40 + 0x10, written[0x10]);   // lock-all byte
        Assert.Equal(0x01, written[0x0A]);          // effect id
        Assert.Equal(0x5A, written[0x7E]);          // trailer re-sealed
        Assert.Equal(0xA5, written[0x7F]);
    }

    [Fact]
    public async Task WriteSystemSettings_NeverRuns_WithoutTheModelCheck()
    {
        var stream = StreamWithConfig(ConfigBytes());
        // Swap the identity the board answers with: wrong Psd → refuse.
        var kb = new AulaF99Wireless(WrongIdStream());

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => kb.WriteSystemSettingsAsync(SleepTime.OneMinute, 1, SystemMode.Windows, false));
        Assert.False(stream.ReportWrites.Any(w => w.Data.Length == 19 && w.Data[0] == 0x04));
    }

    private static FakeHidStream WrongIdStream()
    {
        var s = StreamWithConfig(ConfigBytes());
        var orig = s.AutoRespond;
        s.AutoRespond = w =>
        {
            if (w.Length == 19 && w[0] == 0x05)
                return RadioFrame(0x05, 1, 0, 0, Pad14([0x03, 0x00, 0x00, 0x00, 0x00, 0xCD]));
            return orig(w);
        };
        return s;
    }

    [Fact]
    public async Task ReadSystemState_ParsesSleepDebounceModeAndLock()
    {
        var cfg = ConfigBytes();
        cfg[0x18] = 60;      // 30 minutes
        cfg[0x03] = 2;
        cfg[0x1B] = 3;       // iOS
        cfg[0x0F] = 1;
        var kb = new AulaF99Wireless(StreamWithConfig(cfg));

        var state = await kb.ReadSystemStateAsync();

        Assert.Equal(SleepTime.ThirtyMinutes, state.Sleep);
        Assert.Equal(2, state.Debounce);
        Assert.Equal(SystemMode.IOS, state.Mode);
        Assert.True(state.WinLocked);
    }

    [Fact]
    public async Task ReadSystemState_KeepsSaneDefaults_OnJunkValues()
    {
        var cfg = ConfigBytes();
        cfg[0x18] = 7;       // 3.5 min of 30-s units → nearest step is 5 min
        cfg[0x1B] = 0x77;    // unknown mode → Windows
        var kb = new AulaF99Wireless(StreamWithConfig(cfg));

        var state = await kb.ReadSystemStateAsync();

        Assert.Equal(SleepTime.FiveMinutes, state.Sleep);
        Assert.Equal(SystemMode.Windows, state.Mode);
    }

    [Fact]
    public async Task FactoryReset_WritesTheOemMarker_KeepsEverythingElse()
    {
        var cfg = ConfigBytes();
        var stream = StreamWithConfig(cfg);
        var kb = new AulaF99Wireless(stream);

        await kb.FactoryResetAsync();

        var written = WrittenConfig(stream);
        Assert.Equal(0xFF, written[0x38]);
        Assert.Equal(0xFF, written[0x39]);
        Assert.Equal(0x40 + 0x3A, written[0x3A]);   // the byte after the marker is untouched
    }

    // ── Self-define (per-key colours) ──────────────────────────────────────

    [Fact]
    public void BuildPerKeyPlane_WritesThreePlanesAndSeals()
    {
        var block = SinoWealthCommand.BuildPerKeyPlane(new Dictionary<int, int>
        {
            [7] = 0x112233, [112] = 0x445566, [200] = 0x010101,   // out of range skipped
        });

        Assert.Equal(384, block.Length);
        Assert.Equal(0x11, block[7]);            // red plane @ 0x000
        Assert.Equal(0x22, block[0x07E + 7]);    // green plane @ 0x07E
        Assert.Equal(0x33, block[0x0FC + 7]);    // blue plane @ 0x0FC
        Assert.Equal(0x44, block[112]);
        Assert.Equal(0x66, block[0x0FC + 112]);
        Assert.Equal(0x5A, block[0x17E]);        // trailer on the block end
        Assert.Equal(0xA5, block[0x17F]);
        Assert.Equal(0, block[8]);               // untouched neighbours stay off
    }

    [Fact]
    public void ParsePerKeyPlane_RoundTrips_SkipsOffKeys()
    {
        var colors = new Dictionary<int, int> { [0] = 0xFF0000, [61] = 0x00FF00, [107] = 0x0000FF };
        var parsed = SinoWealthCommand.ParsePerKeyPlane(
            SinoWealthCommand.BuildPerKeyPlane(colors));

        Assert.Equal(colors, parsed);   // black/off never comes back
    }

    [Fact]
    public void ApplyRgb_SelfDefine_SetsIdFlagAndOwnBrightness()
    {
        var cfg = ConfigBytes();
        var palette = new byte[512];
        var rgb = new DotJazz.Core.Utils.RgbConfig
        {
            Effect = DotJazz.Core.Utils.Effect.SelfDefine,
            Brightness = DotJazz.Core.Utils.Brightness.Full,   // family max is 4
        };

        SinoWealthCommand.ApplyRgb(cfg, palette, rgb);

        Assert.Equal(0x15, cfg[0x0A]);    // effect id self-define
        Assert.Equal(1, cfg[0x09]);       // the flag that shows the planes
        Assert.Equal(4, cfg[0x75]);       // per-key brightness, clamped
    }

    [Fact]
    public async Task SendSinoRgb_SelfDefine_WritesConfigPaletteAndPlanes()
    {
        var cfg = ConfigBytes();
        var palette = new byte[512];
        var plane = SinoWealthCommand.BuildPerKeyPlane(new Dictionary<int, int> { [0] = 0xABCDEF });
        var stream = StreamWithConfig(cfg, palette, perKey: plane);
        var kb = new AulaF99Wireless(stream);

        var rgb = new DotJazz.Core.Utils.RgbConfig
        {
            Effect = DotJazz.Core.Utils.Effect.SelfDefine,
            PerKey = plane,
        };
        await kb.SendSinoRgbAsync(rgb);

        // Reassemble the per-key write (cmd 0x02, group 0) from the packets.
        var written = new byte[384];
        foreach (var w in stream.ReportWrites)
        {
            var d = w.Data;
            if (d.Length != 19 || d[0] != 0x02) continue;
            int len = d[3] & 0x0F;
            Array.Copy(d, 4, written, d[2] * 14, len);
        }
        Assert.Equal(0xAB, written[0]);          // red plane
        Assert.Equal(0xCD, written[0x07E]);      // green plane
        Assert.Equal(0xEF, written[0x0FC]);      // blue plane
        Assert.Equal(0x5A, written[0x17E]);
    }

    [Fact]
    public async Task ReadSelfDefineColors_ParsesTheBoardsPlanes()
    {
        var plane = SinoWealthCommand.BuildPerKeyPlane(new Dictionary<int, int> { [42] = 0x010203 });
        var kb = new AulaF99Wireless(StreamWithConfig(ConfigBytes(), perKey: plane));

        var colors = await kb.ReadSelfDefineColorsAsync();

        Assert.Equal(new Dictionary<int, int> { [42] = 0x010203 }, colors);
    }

    [Fact]
    public async Task InvalidConfigBlock_IsRefused_NotWrittenBack()
    {
        var cfg = ConfigBytes();
        cfg[0x7E] = 0x00; cfg[0x7F] = 0x00;   // trailer gone → garbage read
        var kb = new AulaF99Wireless(StreamWithConfig(cfg));

        await Assert.ThrowsAsync<IOException>(
            () => kb.WriteSystemSettingsAsync(SleepTime.OneMinute, 1, SystemMode.Windows, false));
    }
}
