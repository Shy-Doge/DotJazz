using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Reports;

public static class GifUploadCommand
{
    public const int HeaderSize = 256;
    public const int ChunkSize  = 4096;

    internal const byte CmdByte  = 0x72;
    internal const byte CmdByte3 = 0x03;

    internal static byte[] BuildImageCfgCmd(int chunkCount)
    {
        var buf = new byte[65];
        buf[1]  = 0x04;
        buf[2]  = CmdByte;
        buf[3]  = CmdByte3;
        buf[9]  = (byte)(chunkCount & 0xFF);
        buf[10] = (byte)((chunkCount >> 8) & 0xFF);
        return buf;
    }

    /// <summary>
    /// Builds the full upload payload:
    ///   [256-byte header][frame 0 pixels][frame 1 pixels]...[0xFF padding to chunk boundary]
    ///
    /// Header layout:
    ///   byte  0      : frame count (1–255)
    ///   bytes 1..N   : per-frame delay in units of 2 ms (min 1)
    ///   bytes N+1..255: 0xFF
    /// </summary>
    public static (byte[] Payload, int ChunkCount) BuildPayload(
        List<(byte[] Pixels, int DelayMs)> frames,
        ScreenInfo screen)
    {
        if (frames.Count == 0)
            throw new ArgumentException("Frame list is empty.", nameof(frames));
        if (frames.Count > screen.MaxGifFrames)
            throw new ArgumentException($"Frame count {frames.Count} exceeds keyboard limit of {screen.MaxGifFrames}.", nameof(frames));

        int frameSize = screen.Width * screen.Height * 2;

        // 256-byte header
        var header = new byte[HeaderSize];
        Array.Fill(header, (byte)0xFF);
        header[0] = (byte)frames.Count;
        for (int i = 0; i < frames.Count; i++)
        {
            int units = Math.Max(1, frames[i].DelayMs / 2);
            if (units > 255) units = 255;
            header[1 + i] = (byte)units;
        }

        int rawLen     = HeaderSize + frames.Count * frameSize;
        int chunkCount = (rawLen + ChunkSize - 1) / ChunkSize;
        int paddedLen  = chunkCount * ChunkSize;

        var payload = new byte[paddedLen];
        Array.Fill(payload, (byte)0xFF);
        Buffer.BlockCopy(header, 0, payload, 0, HeaderSize);

        int writePos = HeaderSize;
        foreach (var (pixels, _) in frames)
        {
            Buffer.BlockCopy(pixels, 0, payload, writePos, pixels.Length);
            writePos += pixels.Length;
        }

        return (payload, chunkCount);
    }
}