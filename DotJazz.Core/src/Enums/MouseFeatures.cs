namespace DotJazz.Core.Enums;

/// <summary>What a ControlHub mouse supports (feature bitmask like KeyboardFeatures).</summary>
[Flags]
public enum MouseFeatures
{
    None        = 0,
    Battery     = 1 << 0,
    Version     = 1 << 1,
    Dpi         = 1 << 2,
    ReportRate  = 1 << 3,
    Light       = 1 << 4,
    Profiles    = 1 << 5,
    DongleInfo  = 1 << 6,
    Remap       = 1 << 7,
    SensorTuning = 1 << 8,
    DongleRgb   = 1 << 9,
    LongRange   = 1 << 10,
}

/// <summary>
/// How the mouse talks to the PC, from the EncryptionData handshake (reply byte 11).
/// Determines the maximum report rate the firmware will accept.
/// </summary>
public enum MouseConnectionType : byte
{
    Wireless1K = 0,
    Wireless4K = 1,
    Wired1K = 2,
    Wired8K = 3,
    Wireless2K = 4,
    Wireless8K = 5,
    ChargingBase = 6,
}

public static class MouseConnectionTypeExtensions
{
    /// <summary>Max polling rate (Hz) this connection path carries.</summary>
    public static int MaxReportRate(this MouseConnectionType t) => t switch
    {
        MouseConnectionType.Wireless1K => 1000,
        MouseConnectionType.Wireless2K => 2000,
        MouseConnectionType.Wireless4K => 4000,
        MouseConnectionType.Wired1K    => 1000,
        MouseConnectionType.Wired8K    => 8000,
        MouseConnectionType.Wireless8K => 8000,
        _                              => 1000,
    };

    public static bool IsWired(this MouseConnectionType t)
        => t is MouseConnectionType.Wired1K or MouseConnectionType.Wired8K;
}
