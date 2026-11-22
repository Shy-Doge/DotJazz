using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp;

namespace DotJazz.Core.Utils;

public class FrameConversion
{
    public static List<(byte[] Pixels, int DelayMs)> ConvertToFrames(string imagePath, ScreenInfo screen)
    {
        using var stream = File.OpenRead(imagePath);
        return ConvertToFrames(stream, screen);
    }

    /// <summary>
    /// Stream-based overload for environments without a filesystem (Blazor WASM
    /// file pickers). The stream must be seekable enough for ImageSharp to probe
    /// the image header; browser streams satisfy this.
    ///
    /// ImageSharp sniffs the format, so anything it decodes works: GIF, PNG,
    /// JPEG, BMP, TIFF, WebP. A still image is simply a one-frame animation,
    /// which is all the wire format knows about — it carries raw RGB565 bitmaps,
    /// never an encoded file.
    /// </summary>
    public static List<(byte[] Pixels, int DelayMs)> ConvertToFrames(Stream imageStream, ScreenInfo screen, IProgress<double>? progress = null)
    {
        using var image = Image.Load<Rgba32>(imageStream);
        var frames = new List<(byte[] Pixels, int DelayMs)>();
        int frameSize = screen.Width * screen.Height * 2;

        int totalFrames = image.Frames.Count;
        int frameLimit  = screen.MaxGifFrames;

        if (totalFrames > frameLimit)
        {
            Console.WriteLine($"Warning: image has {totalFrames} frames but {screen.Width}x{screen.Height} screen supports a maximum of {frameLimit}. It will be trimmed to {frameLimit} frames.");
            totalFrames = frameLimit;
        }

        for (int i = 0; i < totalFrames; i++)
        {
            // GIF frame delay is stored in centiseconds → multiply by 10 for ms.
            // A still image carries no GIF metadata, so FrameDelay reads 0 and
            // falls through to the default below; the keyboard just holds the
            // single frame.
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

                        // RGB565 has no alpha channel, so composite onto black
                        // before packing. Skipping this paints whatever colour is
                        // stored under a transparent pixel — visible as solid
                        // blocks in PNGs and bright fringes on anti-aliased
                        // edges. GIF transparency is 1-bit, so this only widens
                        // correctness there.
                        byte r = (byte)(p.R * p.A / 255);
                        byte g = (byte)(p.G * p.A / 255);
                        byte b = (byte)(p.B * p.A / 255);
                        ushort v = (ushort)(((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3));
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
