namespace DotJazz.Core.Reports;

internal static class TimeSyncCommand
{
    internal const byte PreHeader = 0x28;

    internal static byte[] BuildPayload(DateTime localTime)
    {
        var buf = new byte[65];
        buf[2]  = 0x01;
        buf[3]  = 0x5A;
        buf[4]  = (byte)(localTime.Year % 100);
        buf[5]  = (byte)localTime.Month;
        buf[6]  = (byte)localTime.Day;
        buf[7]  = (byte)localTime.Hour;
        buf[8]  = (byte)localTime.Minute;
        buf[9]  = (byte)localTime.Second;
        buf[63] = 0xAA;
        buf[64] = 0x55;
        return buf;
    }
}