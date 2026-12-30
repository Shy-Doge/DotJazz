using DotJazz.Core.Utils;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace DotJazz.Core.Tests;

/// <summary>
/// GIF → RGB565 conversion (ImageSharp): frame trimming, delay handling and
/// the async (yielding) variant returning byte-identical output to the sync
/// one — the async path is what Blazor uses, and its yields are the only
/// thing keeping the WASM UI responsive during conversion.
/// </summary>
public class FrameConversionTests
{
    private static Stream MakeGif(int frames, int delayCs)
    {
        using var img = new Image<Rgba32>(8, 8);
        img.Frames.RootFrame.Metadata.GetGifMetadata().FrameDelay = (ushort)delayCs;
        for (int f = 1; f < frames; f++)
        {
            // AddFrame takes ownership of the cloned frame — don't dispose it.
            var clone = img.Frames.CloneFrame(0);
            clone.Frames.RootFrame.Metadata.GetGifMetadata().FrameDelay = (ushort)delayCs;
            img.Frames.AddFrame(clone.Frames.RootFrame);
        }
        var ms = new MemoryStream();
        img.SaveAsGif(ms);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public async Task SyncAndAsyncVariants_ProduceIdenticalFrames()
    {
        var screen = new ScreenInfo(240, 135, 140);
        using var a = MakeGif(3, 10);
        using var b = MakeGif(3, 10);

        var sync = FrameConversion.ConvertToFrames(a, screen);
        var async = await FrameConversion.ConvertToFramesAsync(b, screen);

        Assert.Equal(sync.Count, async.Count);
        for (int i = 0; i < sync.Count; i++)
        {
            Assert.Equal(sync[i].DelayMs, async[i].DelayMs);   // 10 cs → 100 ms
            Assert.Equal(sync[i].Pixels, async[i].Pixels);
        }
    }

    [Fact]
    public async Task FrameLimit_TrimsAndProgressCompletes()
    {
        var screen = new ScreenInfo(240, 135, 2);   // max 2 frames
        using var gif = MakeGif(5, 20);
        double last = 0;
        var progress = new Progress<double>(p => last = p);

        var frames = await FrameConversion.ConvertToFramesAsync(gif, screen, progress);

        Assert.Equal(2, frames.Count);
        Assert.Equal(200, frames[0].DelayMs);
        Assert.Equal(1.0, last, precision: 3);
    }

    [Fact]
    public async Task Cancellation_StopsConversion()
    {
        using var gif = MakeGif(4, 10);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => FrameConversion.ConvertToFramesAsync(gif, new ScreenInfo(240, 135, 140), null, cts.Token));
    }
}
