using DotJazz.Core.Hid;

namespace DotJazz.Core.Protocols;

/// <summary>
/// Wired transport for the SinoWealth "010C" family (AULA F65–F108 and
/// siblings, VID 258A:010C) — every setting block travels as chunked
/// 520-byte HID FEATURE reports.
///
/// Reversed from the vendor app (OemDrv.exe, CDevG5KB::AccessData and its
/// per-command wrappers): the driver builds a 520-byte buffer,
///
///   [0] report ID 0x06 (the Fw==0x18 branch — the F99's KB.ini Fw=24; the
///       other firmware generation uses ID 0x09 instead)
///   [1] command (writes 0x03..0x0A, reads = write | 0x80)
///   [2] argument (matrix layer / colour group; 1 for the model read,
///       2 for the battery read)
///   [3] 0
///   [4] total packet count of this block
///   [5] packet index
///   [6..7] payload length of THIS packet, little endian
///   [8..519] up to 512 payload bytes
///
/// writes it via HidD_SetFeature, and for reads follows up with
/// HidD_GetFeature on the same buffer — the reply re-echoes the command
/// bytes at [1..2] and carries the block data from byte 8. There is NO
/// checksum on the wire (KB.ini's CRC=1 belongs to the radio frames only).
/// Pacing: the driver sleeps before every transfer (≈20 ms) and retries a
/// failed SetFeature up to 3 times with 70 ms between attempts — flash
/// writes are slow, and hammering the endpoint drops the device off USB
/// (confirmed by third-party captures).
/// </summary>
internal sealed class SinoWiredProtocol
{
    public const int ReportLength  = 520;
    public const int DataPerPacket = 512;
    public const byte ReportId     = 0x06;

    private const int PacingMs     = 20;   // driver's per-transfer sleep
    private const int Attempts     = 3;    // driver's iVar2 = 3
    private const int RetryDelayMs = 70;   // driver's FUN_004051c0(0x46)

    private readonly IHidStream _stream;

    public SinoWiredProtocol(IHidStream stream) => _stream = stream;

    /// <summary>
    /// Read a whole block: send the header packet(s) with the read command,
    /// then GET_REPORT them back. data begins at byte 8 of the reply.
    /// </summary>
    public async Task<byte[]> ReadBlockAsync(byte readCmd, byte arg, int size, CancellationToken ct = default)
    {
        if (size < 1) throw new ArgumentException("Block must be at least 1 byte.", nameof(size));
        var data = new byte[size];
        int total = (size + DataPerPacket - 1) / DataPerPacket;

        for (int i = 0; i < total; i++)
        {
            int off = i * DataPerPacket;
            int len = Math.Min(DataPerPacket, size - off);
            await TransferAsync(readCmd, arg, total, i, len, write: null, data, off, ct);
        }
        return data;
    }

    /// <summary>
    /// Write a whole block in ≤512-byte packets. No commit/save command
    /// exists in this family — the firmware flashes each block on receipt.
    /// </summary>
    public async Task WriteBlockAsync(byte writeCmd, byte arg, byte[] data, CancellationToken ct = default)
    {
        if (data.Length < 1) throw new ArgumentException("Block must be at least 1 byte.", nameof(data));
        int total = (data.Length + DataPerPacket - 1) / DataPerPacket;

        for (int i = 0; i < total; i++)
        {
            int off = i * DataPerPacket;
            int len = Math.Min(DataPerPacket, data.Length - off);
            await TransferAsync(writeCmd, arg, total, i, len, data, recv: null, off, ct);
        }
    }

    private async Task TransferAsync(byte cmd, byte arg, int total, int index, int len,
        byte[]? write, byte[]? recv, int off, CancellationToken ct)
    {
        var buf = new byte[ReportLength];
        buf[0] = ReportId;
        buf[1] = cmd;
        buf[2] = arg;
        buf[4] = (byte)total;
        buf[5] = (byte)index;
        buf[6] = (byte)len;
        buf[7] = (byte)(len >> 8);
        if (write is not null)
            Buffer.BlockCopy(write, off, buf, 8, len);

        Exception? last = null;
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            try
            {
                await Task.Delay(PacingMs, ct);
                await _stream.SetFeatureAsync(buf, ct);

                if (recv is not null)
                {
                    await Task.Delay(PacingMs, ct);
                    await _stream.GetFeatureAsync(buf, ct);
                    // The reply echoes the command bytes — a mismatch means
                    // we're talking to a different protocol generation.
                    if (buf[1] != cmd)
                        throw new IOException(
                            $"SinoWired read reply mismatch: cmd {cmd:X2}, echo {buf[1]:X2}");
                    Buffer.BlockCopy(buf, 8, recv, off, len);
                }
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                await Task.Delay(RetryDelayMs, ct);
            }
        }
        throw last!;
    }
}
