namespace DotJazz.Core.Enums;

/// <summary>
/// Which host OS the keyboard behaves for (key mappings and the media/
/// modifier layer follow it). SinoWealth family: config byte 0x1B, values
/// from the vendor binary (never confirmed on hardware — see docs).
/// </summary>
public enum SystemMode : byte
{
    Windows = 0,
    Android = 1,
    Mac     = 2,
    IOS     = 3,
}
