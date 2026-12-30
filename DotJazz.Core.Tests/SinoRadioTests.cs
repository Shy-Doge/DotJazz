using DotJazz.Core.Hid;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Protocols;
using Xunit;

namespace DotJazz.Core.Tests;

/// <summary>
/// Radio transport (AULA F99 dongle): a block read must only succeed when
/// EVERY packet the board declared actually arrived — a partial read used to
/// return a buffer with zero holes that a remap push would write straight
/// back, silently disabling keys. Corrupt frames and other traffic are
/// skipped, not trusted, and the model check must REFUSE writes when the
/// board answers a different Psd (several AULA models share the dongle id).
/// </summary>
public class SinoRadioProtocolTests
{
    /// <summary>Build a 20-byte radio frame the way the firmware does:
    /// report id 0x13, sum of bytes 0..18 at [19].</summary>
    private static byte[] Frame(byte cmd, byte count, byte idx, int arg,
        byte[]? data = null, bool corruptCk = false)
    {
        var f = new byte[20];
        f[0] = 0x13;
        f[1] = cmd;
        f[2] = count;
        f[3] = idx;
        f[4] = (byte)((arg & 0x0F) << 4 | (data?.Length ?? 0) & 0x0F);
        data?.CopyTo(f.AsSpan(5));
        byte sum = 0;
        for (int i = 0; i < 19; i++) sum += f[i];
        f[19] = corruptCk ? (byte)(sum + 1) : sum;
        return f;
    }

    private static byte[] Data(int len, byte seed = 1) =>
        Enumerable.Range(0, len).Select(i => (byte)(seed + i)).ToArray();

    /// <summary>Protocol on a stream whose replies for the block request are
    /// pre-scripted. One write answers them ALL (the request is a single
    /// write; the block reply arrives as several reports). Note the protocol
    /// writes via WriteReportAsync — AutoRespond sees the 19-byte payload
    /// WITHOUT the report ID; replies carry it (either form parses back).</summary>
    private static (SinoRadioProtocol Proto, FakeHidStream Stream)
        RadioWith(params byte[][] replies)
    {
        var stream = new FakeHidStream();
        var queue = new Queue<byte[]>(replies);
        stream.AutoRespond = _ =>
        {
            if (queue.Count == 0) return null;
            var first = queue.Dequeue();
            while (queue.Count > 0) stream.ReadQueue.Enqueue(queue.Dequeue());
            return first;
        };
        return (new SinoRadioProtocol(stream), stream);
    }

    [Fact]
    public async Task ReadBlockAsync_ReturnsAllPackets_WhenEveryOneArrives()
    {
        var (proto, _) = RadioWith(
            Frame(0x41, 2, 0, 0, Data(14, 1)),
            Frame(0x41, 2, 1, 0, Data(14, 100)));

        var data = await proto.ReadBlockAsync(0x41, 0, 28);

        Assert.Equal(28, data.Length);
        Assert.Equal(1, data[0]);
        Assert.Equal(100, data[14]);   // packet 1 landed at its index, not appended
    }

    [Fact]
    public async Task ReadBlockAsync_Throws_WhenAPacketIsDropped()
    {
        // The board declares 2 packets; only the first ever arrives. The old
        // code returned here with 14 zero bytes that a remap write-back would
        // have committed as "no mapping" — keys silently disabled.
        var (proto, _) = RadioWith(Frame(0x41, 2, 0, 0, Data(14)));

        var ex = await Assert.ThrowsAsync<IOException>(
            () => proto.ReadBlockAsync(0x41, 0, 28));
        Assert.Contains("1/2 packets", ex.Message);
    }

    [Fact]
    public async Task ReadBlockAsync_SkipsCorruptAndForeignFrames_ButNotSilentlyLosingPackets()
    {
        var (proto, _) = RadioWith(
            Frame(0x41, 2, 0, 0, Data(14), corruptCk: true),   // bad checksum — skipped
            Frame(0x0A, 1, 0, 0, Data(6)),                     // notification — skipped
            Frame(0x41, 2, 0, 0, Data(14, 1)),                 // the real packet 0
            Frame(0x41, 2, 1, 0, Data(14, 100)));

        var data = await proto.ReadBlockAsync(0x41, 0, 28);

        Assert.Equal(1, data[0]);
        Assert.Equal(100, data[14]);
    }

    [Fact]
    public async Task ReadBlockAsync_ToleratesSmallerDeclaredCount_TailStaysZero()
    {
        // Documented firmware behavior: it may declare fewer packets than the
        // block needs and leave the unused tail out — that is not a dropout.
        var (proto, _) = RadioWith(Frame(0x44, 1, 0, 0, Data(14)));

        var data = await proto.ReadBlockAsync(0x44, 0, 28);

        Assert.Equal(14, data[..14].Count(b => b != 0));
        Assert.All(data[14..], b => Assert.Equal(0, b));
    }

    [Fact]
    public async Task ReadBlockAsync_ToleratesLargerDeclaredCount_WaitsOnlyForOurRange()
    {
        // The count is the BOARD's block size; past the requested size the
        // packets are not ours to wait for (the old code clamped the same way).
        var (proto, _) = RadioWith(Frame(0x44, 3, 0, 0, Data(14)));

        var data = await proto.ReadBlockAsync(0x44, 0, 14);

        Assert.Equal(14, data.Length);
        Assert.Equal(1, data[0]);
    }

    [Fact]
    public async Task ReadBlockAsync_ThrowsOnSilence()
    {
        var (proto, _) = RadioWith();   // nobody answers
        await Assert.ThrowsAsync<TimeoutException>(
            () => proto.ReadBlockAsync(0x41, 0, 14));
    }

    [Fact]
    public async Task WriteBlockAsync_ResendsOnNak_ThenSucceeds()
    {
        var stream = new FakeHidStream();
        var seen = 0;
        stream.AutoRespond = w =>
        {
            // First echo says "corrupt, resend" (bit 7 on the count byte —
            // payload index 1 — stamped after the checksum, so the checksum
            // stays valid under the mask).
            var nak = ++seen == 1;
            var echo = (byte[])w.Clone();
            if (nak) echo[1] |= 0x80;
            return echo;
        };
        var proto = new SinoRadioProtocol(stream);

        await proto.WriteBlockAsync(0x01, 0, Data(14));

        Assert.Equal(2, stream.ReportWrites.Count);   // NAK'd once, then accepted
    }

    [Fact]
    public async Task WriteBlockAsync_ThrowsAfterFiveSilentAttempts()
    {
        var (proto, stream) = RadioWith();   // every write goes out unanswered
        await Assert.ThrowsAsync<TimeoutException>(
            () => proto.WriteBlockAsync(0x01, 0, Data(14)));
        Assert.Equal(5, stream.ReportWrites.Count);
    }
}

/// <summary>
/// The wire-level model check (shared SinoWealth base): a Psd mismatch must
/// REFUSE the write — same-USB-id siblings would get blocks laid out for the
/// wrong model — and a failed check must not be cached, so the next attempt
/// re-reads instead of trusting a check that never succeeded.
/// </summary>
public class SinoModelCheckTests
{
    private static readonly byte[] F99Psd = [0x03, 0x00, 0x00, 0x00, 0x00, 0xA4];

    private static byte[] ModelReply(byte[] psd) =>
        SinoRadioFrame(0x05, psd);

    private static byte[] SinoRadioFrame(byte cmd, byte[] psd)
    {
        var data = new byte[14];
        psd.CopyTo(data, 0);
        var f = new byte[20];
        f[0] = 0x13; f[1] = cmd; f[2] = 1; f[3] = 0;
        f[4] = 14;                      // arg 0, len 14
        data.CopyTo(f.AsSpan(5));
        byte sum = 0;
        for (int i = 0; i < 19; i++) sum += f[i];
        f[19] = sum;
        return f;
    }

    private static int ModelReads(FakeHidStream s) =>
        s.ReportWrites.Count(r => r.Data.Length == 19 &&
                                  r.Data[0] == 0x05 && (r.Data[3] & 0x0F) == 0);

    private static bool HasMacroWrites(FakeHidStream s) =>
        s.ReportWrites.Any(r => r.Data.Length == 19 && r.Data[0] == 0x03);

    private static FakeHidStream StreamReplying(byte[] psd)
    {
        var stream = new FakeHidStream();
        stream.AutoRespond = w =>
        {
            // AutoRespond sees the 19-byte payload: [cmd, count, idx, arg|len, …]
            if (w.Length == 19 && w[0] == 0x05 && (w[3] & 0x0F) == 0)
                return ModelReply(psd);
            return (byte[])w.Clone();      // every write packet is echoed verbatim
        };
        return stream;
    }

    private static List<Core.Utils.KeyboardMacro?> NoMacros() =>
        new(new Core.Utils.KeyboardMacro?[10]);

    [Fact]
    public async Task WrongModel_RefusesTheWrite_AndIsNotCached()
    {
        var stream = StreamReplying([0x03, 0x00, 0x00, 0x00, 0x00, 0xA5]);
        var kb = new AulaF99Wireless(stream);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => kb.SendSinoMacrosAsync(NoMacros()));
        Assert.Contains("Model check", ex.Message);
        // Nothing past the check touched the board: no macro block (0x03) writes.
        Assert.False(HasMacroWrites(stream));

        // The failed check was NOT marked done — the retry reads the model again.
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => kb.SendSinoMacrosAsync(NoMacros()));
        Assert.Equal(2, ModelReads(stream));
    }

    [Fact]
    public async Task MatchingModel_Writes_AndCachesTheCheck()
    {
        var stream = StreamReplying(F99Psd);
        var kb = new AulaF99Wireless(stream);

        await kb.SendSinoMacrosAsync(NoMacros());
        Assert.True(HasMacroWrites(stream));

        await kb.SendSinoMacrosAsync(NoMacros());
        Assert.Equal(1, ModelReads(stream));   // checked once, trusted after
    }

    [Fact]
    public async Task SilentBoard_StillProceeds_AndRechecksNextTime()
    {
        // The model read itself failing (sleeping board) must not be a hard
        // stop: the write attempts have their own echo timeouts to fail on.
        var stream = new FakeHidStream { AckBudget = 0 };
        var kb = new AulaF99Wireless(stream);

        // Model check is answered by silence → proceeds; the macro write then
        // times out its five resends.
        await Assert.ThrowsAsync<TimeoutException>(
            () => kb.SendSinoMacrosAsync(NoMacros()));

        // The inconclusive check was not cached: a second attempt reads again.
        await Assert.ThrowsAsync<TimeoutException>(
            () => kb.SendSinoMacrosAsync(NoMacros()));
        Assert.Equal(2, ModelReads(stream));
    }
}
