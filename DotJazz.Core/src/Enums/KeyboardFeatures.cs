namespace DotJazz.Core.Enums;

[Flags]
public enum KeyboardFeatures : long
{
    None = 0,
    Rgb = 0b1,
    TimeSync = 0b10,
    GifUpload = 0b100,
    ResponseLevel = 1 << 3,
    SleepTimer = 1 << 4,
    KeyRemap = 1 << 5,
    Battery = 1 << 6,
    Macros = 1 << 7,
}
