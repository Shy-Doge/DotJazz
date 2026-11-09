namespace DotJazz.Core.Utils;

/// <summary>
/// Physical screen dimensions for keyboards that have a display.
/// Null on keyboards without a screen.
/// </summary>
public sealed record ScreenInfo(int Width, int Height, int MaxGifFrames = 50);