namespace DotJazz.Core.Enums;

/// <summary>
/// Key response level — controls debounce / input latency.
/// Level1 is fastest (2-3ms wired), Level5 is slowest (17-18ms wired).
/// </summary>
public enum ResponseLevel : byte
{
    Level1 = 1,  // 2–3 ms  (fastest)
    Level2 = 2,  // 5–6 ms
    Level3 = 3,  // 10–12 ms
    Level4 = 4,  // 13–14 ms
    Level5 = 5,  // 17–18 ms (slowest)
}

