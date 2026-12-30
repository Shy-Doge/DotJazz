using DotJazz.Core.Reports;
using DotJazz.Core.Utils;
using Xunit;

namespace DotJazz.Core.Tests;

/// <summary>
/// GIF upload payload layout: [256-byte header][frame pixels…][0xFF padding],
/// chunked at 4096 bytes. The board reads the frame count from byte 0 and
/// per-frame delays (2 ms units, 1..255) from byte 1 onwards — a wrong
/// header shows as a corrupt or short animation on the screen, not an error.
/// </summary>
public class GifPayloadTests
{
    private static ScreenInfo Screen => new(240, 135, 140);
    private static int FrameSize => 240 * 135 * 2;

    private static byte[] Pixels(byte fill) => Enumerable.Repeat(fill, FrameSize).ToArray();

    [Fact]
    public void SingleFrame_ChunksAndHeader()
    {
        var (payload, chunks) = GifUploadCommand.BuildPayload(
            [(Pixels(0x7F), 100)], Screen);

        Assert.Equal(16, chunks);                       // ceil((256 + 64800) / 4096)
        Assert.Equal(16 * 4096, payload.Length);        // padded to whole chunks
        Assert.Equal(1, payload[0]);                    // frame count
        Assert.Equal(50, payload[1]);                   // 100 ms / 2 ms units
        Assert.Equal(0x7F, payload[256]);               // frame data starts after the header
        Assert.Equal(0x7F, payload[256 + FrameSize - 1]);
        Assert.Equal(0xFF, payload[^1]);                // padding
    }

    [Fact]
    public void MultipleFrames_AreContiguousAndCounted()
    {
        var (payload, _) = GifUploadCommand.BuildPayload(
            [(Pixels(0x11), 40), (Pixels(0x22), 60), (Pixels(0x33), 1)], Screen);

        Assert.Equal(3, payload[0]);
        Assert.Equal(20, payload[1]);
        Assert.Equal(30, payload[2]);
        Assert.Equal(1, payload[3]);                    // 1 ms clamps UP to one unit
        Assert.Equal(0x11, payload[256]);
        Assert.Equal(0x22, payload[256 + FrameSize]);
        Assert.Equal(0x33, payload[256 + 2 * FrameSize]);
    }

    [Fact]
    public void LongDelays_ClampTo255Units()
    {
        var (payload, _) = GifUploadCommand.BuildPayload([(Pixels(0), 10_000)], Screen);
        Assert.Equal(255, payload[1]);                  // 5000 units clamps, never wraps
    }

    [Fact]
    public void EmptyFrameList_Throws()
        => Assert.Throws<ArgumentException>(() =>
            GifUploadCommand.BuildPayload([], Screen));

    [Fact]
    public void TooManyFrames_Throws()
    {
        var frames = Enumerable.Range(0, 141)
            .Select(_ => (Pixels(0), 100)).ToList();
        Assert.Throws<ArgumentException>(() =>
            GifUploadCommand.BuildPayload(frames, Screen));
    }
}
