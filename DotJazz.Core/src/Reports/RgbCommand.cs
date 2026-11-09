using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Reports;

internal static class RgbCommand
{
    internal const byte PreHeader = 0x13;

    internal static byte[] BuildPayload(RgbConfig rgb)
    {
        var buf = new byte[65];
        buf[15] = 0xAA;
        buf[16] = 0x55;
        rgb.WriteToKeyboardFormat(CommunicationFormat.Standard, buf);
        return buf;
    }

    internal static byte[] BuildDirectPayload(RgbConfig rgb)
    {
        var buf = new byte[65];
        buf[0] = 0x04;
        buf[1] = 0x2A;
        buf[2] = 0x3D;
        buf[3] = 0x06;
        buf[4] = 0x1D;
        rgb.WriteToKeyboardFormat(CommunicationFormat.Direct, buf);
        return buf;
    }
}