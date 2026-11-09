namespace DotJazz.Core.Enums;

public class RgbFeatures
{
    public enum Brightness : byte
    {
        Lowest = 0,
        Low = 1,
        Medium = 2,
        High = 3,
        Highest = 4,
        Full = 5,
    }

    public enum Speed : byte
    {
        Fastest = 0,
        Fast = 1,
        Medium = 2,
        Slow = 3,
        Slower = 4,
        Slowest = 5,
    }

    public enum Direction : byte
    {
        LeftToRight = 0,
        RightToLeft = 1,
    }

    public enum Effect
    {
        Static,
        // AK820
        Corrugated, Cloud, Serpentine, Spectrum, Breath, Reaction, Ripples,
        Traverse, Stars, Flowers, Roll, Wave, Cartoon, Rain, Scan, Surmount, Speed,
        // AK35i / F75Max
        Glittering, Falling, Colourful, Outward, Scrolling, Rolling, Rotating,
        Explode, Launch, Flowing, Pulsating, Tilt, Shuttle,
        // AK980
        // Spectrum, Breath, Ripples, Glittering, Falling, Colourful, Outward, Scrolling,
        // Rolling, Rotating, Explode, Launch, Flowing, Pulsating
    }
}