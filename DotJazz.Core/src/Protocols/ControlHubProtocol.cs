using DotJazz.Core.Hid;

namespace DotJazz.Core.Protocols;

/// <summary>
/// Attack Shark / ControlHub mouse wire protocol (see docs/mouse-protocol.md):
/// every command is a 16-byte packet on interrupt-OUT report ID 8, replies come
/// back as input reports with the same ID and echo the request header.
///
/// Packet layout:
///   b0 command · b1 0 · b2..3 arg (BE) · b4 payload length (flash offset for
///   reads carries the chunk length here) · b5.. payload · b15 checksum
///
/// Checksum: report_id + sum(b0..b15) == 0x55 (85).
/// </summary>
public sealed class ControlHubProtocol
{
    public const byte ReportId = 8;
    public const int PacketLength = 16;

    /// <summary>Flash chunk payload per request (vendor max: 10).</summary>
    public const int FlashChunk = 10;

    public enum Cmd : byte
    {
        EncryptionData = 1,
        PCDriverStatus = 2,
        DeviceOnLine = 3,
        BatteryLevel = 4,
        DongleEnterPair = 5,
        GetPairState = 6,
        WriteFlashData = 7,
        ReadFlashData = 8,
        ClearSetting = 9,
        StatusChanged = 10,
        GetCurrentConfig = 14,
        SetCurrentConfig = 15,
        ReadVersionID = 18,
        Set4KDongleRGB = 20,
        Get4KDongleRGBValue = 21,
        SetLongRangeMode = 22,
        GetLongRangeMode = 23,
        SetDongleRGBBarMode = 24,
        GetDongleRGBBarMode = 25,
        GetDongleVersion = 29,
    }

    private readonly IHidStream _stream;
    private readonly byte[] _readBuf = new byte[PacketLength + 1];

    public ControlHubProtocol(IHidStream stream) => _stream = stream;

    /// <summary>Unsolicited reports (StatusChanged etc.) seen while waiting.</summary>
    public Action<byte[]>? OnNotification { get; set; }

    /// <summary>Packet checksum byte for a 16-byte buffer (b15 computed over b0..b14).</summary>
    public static byte Checksum(ReadOnlySpan<byte> packet)
    {
        int sum = 0;
        for (int i = 0; i < PacketLength - 1; i++) sum += packet[i];
        return (byte)((85 - ReportId - sum) & 0xFF);
    }

    /// <summary>
    /// Per-record checksum used inside flash images: records end with a byte
    /// that makes sum(record) == 85 (e.g. [value, 85-value] or [r,g,b,csum]).
    /// </summary>
    public static byte RecordChecksum(ReadOnlySpan<byte> recordWithoutChecksum)
    {
        int sum = 0;
        foreach (var b in recordWithoutChecksum) sum += b;
        return (byte)((85 - sum) & 0xFF);
    }

    /// <summary>True when the 2-byte flash field at offset passes its checksum.</summary>
    public static bool FieldValid(ReadOnlySpan<byte> flash, int offset)
        => offset + 1 < flash.Length && ((flash[offset] + flash[offset + 1]) & 0xFF) == 85;

    /// <summary>
    /// Send one request and wait for the echo. <paramref name="field4"/> lands
    /// in b4 (payload length — or chunk length for flash reads). When
    /// <paramref name="matchArg"/> is set the reply must also echo b2..3
    /// (needed to pair flash-read replies, like the vendor driver does).
    /// Returns the 16-byte reply payload, or null after 5 attempts.
    /// </summary>
    public async Task<byte[]?> TransactAsync(
        Cmd cmd, ushort arg = 0, byte field4 = 0, byte[]? payload = null,
        bool matchArg = false, CancellationToken ct = default)
    {
        var packet = new byte[PacketLength];
        packet[0] = (byte)cmd;
        packet[2] = (byte)(arg >> 8);
        packet[3] = (byte)arg;
        packet[4] = payload is not null ? (byte)payload.Length : field4;
        payload?.CopyTo(packet.AsSpan(5));
        packet[15] = Checksum(packet);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await _stream.WriteReportAsync(ReportId, packet, ct);
            var reply = await ReadReplyAsync(cmd, arg, matchArg, ct);
            if (reply is not null) return reply;
            // Vendor spaces retries ~200 ms apart — retrying at full speed
            // (e.g. after a read layer hiccup) hammers the dongle while its
            // previous reply is still in flight.
            if (attempt < 4) await Task.Delay(200, ct);
        }
        return null;
    }

    /// <summary>Wait for a report echoing cmd (and, for flash reads, the arg).</summary>
    private async Task<byte[]?> ReadReplyAsync(Cmd cmd, ushort arg, bool matchArg, CancellationToken ct)
    {
        // The vendor waits ~200 ms per attempt between retries.
        var deadline = DateTime.UtcNow.AddMilliseconds(400);
        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            int n;
            try { n = await _stream.ReadAsync(_readBuf, ct); }
            catch (Exception ex)
            {
                Console.WriteLine($"[ControlHub] ReadAsync threw: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
            if (n <= 0) continue;

            byte[] payload;
            if (n == PacketLength + 1 && _readBuf[0] == ReportId)
                payload = _readBuf[1..];
            else if (n == PacketLength)
                payload = (byte[])_readBuf.Clone();
            else
                continue; // some other report (mouse data etc.)

            var replyCmd = (Cmd)payload[0];
            if (replyCmd == cmd && (!matchArg || (payload[2] << 8 | payload[3]) == arg))
                return payload;

            OnNotification?.Invoke(payload);
        }
        return null;
    }

    // ── Config flash access ───────────────────────────────────────────────

    /// <summary>
    /// Read [start,end) of the config flash in 10-byte chunks into
    /// <paramref name="image"/>, indexed from 0 = <paramref name="start"/>
    /// (must be at least end-start bytes). False on timeout.
    /// </summary>
    public async Task<bool> ReadFlashAsync(ushort start, ushort end, byte[] image, CancellationToken ct = default)
    {
        for (int off = start; off < end; off += FlashChunk)
        {
            var len = (byte)Math.Min(FlashChunk, end - off);
            var reply = await TransactAsync(Cmd.ReadFlashData, (ushort)off, len, matchArg: true, ct: ct);
            if (reply is null) return false;

            var got = reply[4] & 0x0F;
            reply.AsSpan(5, got).CopyTo(image.AsSpan(off - start, got));
        }
        return true;
    }

    /// <summary>
    /// Write a byte record to the config flash (chunked at 10 bytes, like the
    /// vendor's dt()). The caller's record already carries its own checksum
    /// bytes; acked per chunk.
    /// </summary>
    public async Task<bool> WriteFlashAsync(ushort offset, byte[] record, CancellationToken ct = default)
    {
        for (int done = 0; done < record.Length; done += FlashChunk)
        {
            var len = Math.Min(FlashChunk, record.Length - done);
            var chunk = record.Skip(done).Take(len).ToArray();
            var reply = await TransactAsync(Cmd.WriteFlashData, (ushort)(offset + done), field4: 0, payload: chunk, ct: ct);
            if (reply is null) return false;
        }
        return true;
    }

    /// <summary>Write a [value, 85-value] two-byte flash field (vendor Qe()).</summary>
    public Task<byte[]?> WriteFieldAsync(ushort offset, byte value, CancellationToken ct = default)
        => TransactAsync(Cmd.WriteFlashData, offset,
            payload: [(byte)value, RecordChecksum(stackalloc byte[] { value })], ct: ct);

    /// <summary>Read one control report (any command) within the stream's read
    /// timeout; null if none arrived. Lets hosts pump unsolicited
    /// StatusChanged notifications while idle between commands.</summary>
    public async Task<byte[]?> TryReadReportAsync(CancellationToken ct = default)
    {
        int n;
        try { n = await _stream.ReadAsync(_readBuf, ct); }
        catch { return null; }
        if (n == PacketLength + 1 && _readBuf[0] == ReportId)
            return _readBuf[1..];
        if (n == PacketLength)
            return (byte[])_readBuf.Clone();
        return null;
    }

    /// <summary>Re-read a flash field after a change notification (vendor rn()).</summary>
    public Task<byte[]?> ReadFieldAsync(ushort offset, byte len, CancellationToken ct = default)
        => TransactAsync(Cmd.ReadFlashData, offset, field4: len, matchArg: true, ct: ct);
}
