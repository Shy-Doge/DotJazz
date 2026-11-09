using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp;

namespace DotJazz.Core.Utils;

public class FrameConversion
{
    public static List<(byte[] Pixels, int DelayMs)> ConvertGif(string gifPath, ScreenInfo screen)
    {
        using var stream = File.OpenRead(gifPath);
        return ConvertGif(stream, screen);
    }

    /// <summary>
    /// Stream-based overload for environments without a filesystem (Blazor WASM
    /// file pickers). The stream must be seekable enough for ImageSharp to probe
    /// the GIF header; browser streams satisfy this.
    /// </summary>
    public static List<(byte[] Pixels, int DelayMs)> ConvertGif(Stream gifStream, ScreenInfo screen, IProgress<double>? progress = null)
    {
        using var image = Image.Load<Rgba32>(gifStream);
        var frames = new List<(byte[] Pixels, int DelayMs)>();
        int frameSize = screen.Width * screen.Height * 2;

        int totalFrames = image.Frames.Count;
        int frameLimit  = screen.MaxGifFrames;

        if (totalFrames > frameLimit)
        {
            Console.WriteLine($"Warning: GIF has {totalFrames} frames but {screen.Width}x{screen.Height} screen supports a maximum of {frameLimit}. It will be trimmed to {frameLimit} frames.");
            totalFrames = frameLimit;
        }

        for (int i = 0; i < totalFrames; i++)
        {
            // GIF frame delay is stored in centiseconds → multiply by 10 for ms
            var metadata = image.Frames[i].Metadata.GetGifMetadata();
            int delayMs  = metadata.FrameDelay * 10;
            if (delayMs <= 0) delayMs = 100;

            using var frame = image.Frames.CloneFrame(i);

            float scale = Math.Min((float)screen.Width / frame.Width, (float)screen.Height / frame.Height);
            int newW = Math.Max(1, (int)Math.Round(frame.Width  * scale));
            int newH = Math.Max(1, (int)Math.Round(frame.Height * scale));

            frame.Mutate(ctx => ctx.Resize(newW, newH, KnownResamplers.Lanczos3));

            int offsetX = (screen.Width  - newW) / 2;
            int offsetY = (screen.Height - newH) / 2;

            var buf = new byte[frameSize];

            frame.ProcessPixelRows(acc =>
            {
                for (int y = 0; y < screen.Height; y++)
                {
                    int srcY = y - offsetY;
                    for (int x = 0; x < screen.Width; x++)
                    {
                        int srcX = x - offsetX;
                        Rgba32 p = new Rgba32(0, 0, 0, 255);
                        if (srcY >= 0 && srcY < newH && srcX >= 0 && srcX < newW)
                        {
                            var row = acc.GetRowSpan(srcY);
                            p = row[srcX];
                        }

                        ushort v = (ushort)(((p.R >> 3) << 11) | ((p.G >> 2) << 5) | (p.B >> 3));
                        int byteIdx = (y * screen.Width + x) * 2;
                        buf[byteIdx]     = (byte)(v & 0xFF);
                        buf[byteIdx + 1] = (byte)(v >> 8);
                    }
                }
            });

            frames.Add((buf, delayMs));
            progress?.Report((i + 1) / (double)totalFrames);
        }

        return frames;
    }
}