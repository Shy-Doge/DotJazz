using DotJazz.Core.Hid;

namespace DotJazz.Core.Protocols;

/// <summary>
/// 2.4 G transport for the SinoWealth "010C" family (dongle 3554:FA09,
/// Bluetooth 3554:FA07) — 20-byte reports with report ID 0x13, echoed
/// packet by packet.
///
/// Reversed from the vendor app (OemDrv.exe, CDev3632::AccessData):
///
///   [0]  report ID 0x13
///   [1]  command (writes 0x01..0x09/0x88, reads = write | 0x40, model 0x05)
///   [2]  packet count — in an echo, bit 7 set means "corrupt, resend"
///   [3]  packet index
///   [4]  argument &lt;&lt; 4 | data length (≤14)
///   [5..18] payload
///   [19] checksum: sum of bytes 0..18 mod 256
///
/// Writes: 15 ms pacing (the driver's per-frame sleep), then wait for the
/// echo of that exact packet; on timeout or a set bit 7 resend up to 5
/// times. The realtime stream (0x88) and 0x80+ commands are never echoed —
/// the driver skips the wait for them.
///
/// Reads: send one empty-body request frame; the keyboard answers with the
/// whole block as data frames, whose packet count may be SMALLER than the
/// block needs (the firmware leaves the unused tail out). Place replies by
/// their index — the dongle sometimes repeats a packet, and appending in
/// arrival order shifts everything after the repeat (the OEM driver has
/// exactly that bug; it corrupts its own config reads).
/// </summary>
internal sealed class SinoRadioProtocol
{
    public const byte ReportId      = 0x13;
    public const int  FrameSize     = 20;
    public const int  DataPerPacket = 14;

    private const int PacingMs     = 15;      // driver's per-frame sleep (0xf)
    private const int MaxResends   = 5;       // driver's ≤5 echo retries
    private const int EchoBudgetMs = 1000;    // per attempt
    private const int ReadBudgetMs = 3000;    // whole block reply

    private readonly IHidStream _stream;

    public SinoRadioProtocol(IHidStream stream) => _stream = stream;

    static byte Checksum(byte[] frame)
    {
        byte sum = 0;
        for (int i = 0; i < FrameSize - 1; i++) sum += frame[i];
        return sum;
    }

    static byte[] BuildFrame(byte cmd, int count, int index, int arg,
        byte[]? data = null, int off = 0, int len = 0)
    {
        if (len > DataPerPacket)
            throw new ArgumentException($"A radio frame carries at most {DataPerPacket} bytes.", nameof(len));
        var f = new byte[FrameSize];
        f[0] = ReportId;
        f[1] = cmd;
        f[2] = (byte)count;
        f[3] = (byte)index;
        f[4] = (byte)((arg & 0x0F) << 4 | len & 0x0F);
        if (data is not null)
            Array.Copy(data, off, f, 5, len);
        f[19] = Checksum(f);
        return f;
    }

    /// <summary>
    /// Read one frame and normalize to our 20-byte layout (ID at [0]).
    /// Backends differ on the ID byte — HidSharp's Read strips it, WebHid
    /// prepends it — so accept either form (same dance as ControlHub).
    /// </summary>
    private async Task<byte[]?> ReadFrameAsync(CancellationToken ct)
    {
        var buf = new byte[FrameSize];
        int n;
        try { n = await _stream.ReadAsync(buf, ct); }
        catch (OperationCanceledException) { throw; }
        catch { return null; }               // timeout / backend hiccup
        if (n == FrameSize && buf[0] == ReportId) return buf;
        if (n == FrameSize - 1)              // payload without the ID
        {
            var f = new byte[FrameSize];
            f[0] = ReportId;
            Buffer.BlockCopy(buf, 0, f, 1, FrameSize - 1);
            return f;
        }
        return null;                         // some other report
    }

    /// <summary>
    /// "Are you there?" (cmd 0x07) — a bare frame, no echo is expected.
    /// Waking the board and learning quickly that it's asleep beats
    /// burning all five echo retries on every packet.
    /// </summary>
    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        var frame = BuildFrame(0x07, 1, 0, 0);
        await StreamWriteAsync(frame, ct);
        // Drain whatever arrives: an 0A notification (online/offline/battery)
        // is proof of life; anything else means nobody answered.
        var buf = await ReadFrameAsync(ct);
        return buf is not null && buf[1] == 0x0A && Checksum(buf) == buf[19];
    }

    public async Task WriteBlockAsync(byte writeCmd, int arg, byte[] data, CancellationToken ct = default)
    {
        if (data.Length < 1) throw new ArgumentException("Block must be at least 1 byte.", nameof(data));
        int total = (data.Length + DataPerPacket - 1) / DataPerPacket;

        for (int i = 0; i < total; i++)
        {
            int off = i * DataPerPacket;
            int len = Math.Min(DataPerPacket, data.Length - off);
            var frame = BuildFrame(writeCmd, total, i, arg, data, off, len);
            await WriteFrameEchoedAsync(frame, ct);
        }
    }

    private async Task WriteFrameEchoedAsync(byte[] frame, CancellationToken ct)
    {
        for (int attempt = 0; attempt < MaxResends; attempt++)
        {
            await StreamWriteAsync(frame, ct);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < EchoBudgetMs && !ct.IsCancellationRequested)
            {
                var buf = await ReadFrameAsync(ct);
                if (buf is null) break;       // read timeout / junk — resend
                // Bit 7 on byte 2 is the NAK ("corrupt, resend") — stamped
                // after the checksum, so accept a checksum that matches with
                // that bit masked off as well.
                bool ckOk = Checksum(buf) == buf[19]
                    || Checksum(buf) - (buf[2] & 0x80) == buf[19];
                if (!ckOk)
                    continue;
                // An echo repeats command, index and argument nibble.
                if (buf[1] != frame[1] || buf[3] != frame[3] || (buf[4] >> 4) != (frame[4] >> 4))
                    continue;                // data of another transfer / notification — skip
                if ((buf[2] & 0x80) != 0)
                    break;                   // "corrupt, send again" → resend
                return;                      // accepted
            }
        }
        throw new TimeoutException(
            $"SinoRadio echo timeout for cmd {frame[1]:X2} packet {frame[3]} " +
            "(keyboard asleep or out of range)");
    }

    /// <summary>
    /// Request a block (empty-body frame) and reassemble the reply by
    /// packet index. The board may declare FEWER packets than the block
    /// needs — verified on an F87 Pro: a matrix comes back as 36 packets
    /// (504 bytes), leaving out the unused end and the 5A A5 trailer (see
    /// docs/sino-protocol.md). Those trailing bytes stay zero here; callers
    /// that write the block back must account for them (the matrix writer
    /// restores the trailer). What must NEVER pass is a missing packet
    /// among those the board DID declare: the hole would be zero bytes the
    /// caller writes straight back, silently disabling whatever lived there.
    /// </summary>
    public async Task<byte[]> ReadBlockAsync(byte readCmd, int arg, int size, CancellationToken ct = default)
    {
        var request = BuildFrame(readCmd, 1, 0, arg);
        await StreamWriteAsync(request, ct);

        var data = new byte[size];
        var seen = new List<bool>();
        int count = -1;
        int received = 0;
        int expected = (size + DataPerPacket - 1) / DataPerPacket;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ReadBudgetMs && !ct.IsCancellationRequested)
        {
            var buf = await ReadFrameAsync(ct);
            if (buf is null) continue;        // read timeout — keep listening
            if (Checksum(buf) != buf[19])
                continue;
            if (buf[1] != readCmd || (buf[4] >> 4) != (arg & 0x0F))
                continue;                    // other command's traffic / notification
            int len = buf[4] & 0x0F;
            if (len == 0) continue;          // the echo of our own request

            if (count < 0)
            {
                int declared = buf[2] & 0x7F;
                if (declared < 1)
                    throw new IOException(
                        $"SinoRadio read {readCmd:X2}: device declared {declared} packets");
                // The count is the BOARD's block size, which may exceed what
                // we asked for (and on real boards comes in SMALLER: the
                // unused tail and its trailer are simply left out) — packets
                // past the requested size are not ours to wait for, and
                // packets the board never declared are not missing. Every
                // packet it DID declare must actually arrive, though.
                count = Math.Min(declared, expected);
                seen.AddRange(new bool[count]);
            }
            int idx = buf[3];
            if (idx >= count || seen[idx]) continue;   // dongle repeats — index wins
            seen[idx] = true;
            received++;

            int at = idx * DataPerPacket;
            Buffer.BlockCopy(buf, 5, data, at, Math.Min(len, size - at));
            if (received == count) break;
        }

        if (received == 0)
            throw new TimeoutException(
                $"SinoRadio read {readCmd:X2}: no reply (keyboard asleep or out of range)");
        if (received < count)
            throw new IOException(
                $"SinoRadio read {readCmd:X2}: got {received}/{count} packets " +
                $"within {ReadBudgetMs} ms — refusing an incomplete block");
        return data;
    }

    /// <summary>
    /// Battery over the radio: the OEM driver reads cmd 0x4A for its
    /// onboard-profile field, but this keyboard family answers with the
    /// battery instead — percent in the first data byte, then the flags of
    /// the 05 notification (0x01/0x10 = battery/cable-charging).
    /// </summary>
    public async Task<int?> ReadBatteryAsync(CancellationToken ct = default)
    {
        try
        {
            var block = await ReadBlockAsync(0x4A, 0, DataPerPacket, ct: ct);
            int percent = block[0];
            return percent is >= 0 and <= 100 ? percent : (int?)null;
        }
        catch (TimeoutException) { return null; }
    }

    private async Task StreamWriteAsync(byte[] frame, CancellationToken ct)
    {
        await Task.Delay(PacingMs, ct);
        // Payload without the report ID byte (the stream layer re-adds it).
        await _stream.WriteReportAsync(ReportId, frame.AsSpan(1).ToArray(), ct);
    }
}
