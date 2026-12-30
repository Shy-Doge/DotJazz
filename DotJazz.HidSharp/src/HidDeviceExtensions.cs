using HidSharp;

namespace DotJazz.Core.Hid;

/// <summary>
/// HidSharp 2.x doesn't expose UsagePage directly on HidDevice.
/// We parse it from the raw report descriptor bytes (first Usage Page item).
/// A Usage Page item has tag = 0x05 in short-form: byte is (tag=0x04 << 2) | size=1 → 0x05 0xXX
/// or 0x06 0xXX 0xXX for 2-byte values.
/// </summary>
public static class HidDeviceExtensions
{
    public static ushort GetUsagePage(HidDevice device)
    {
        try
        {
            var raw = device.GetRawReportDescriptor();
            return ParseUsagePage(raw);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>Every usage page declared anywhere in the report descriptor,
    /// in descriptor order (a device with several top-level collections has
    /// several). Registry matching uses this — the protocol collection is
    /// not necessarily the first.</summary>
    public static ushort[] GetUsagePages(HidDevice device)
    {
        try
        {
            var raw = device.GetRawReportDescriptor();
            return ParseUsagePages(raw);
        }
        catch
        {
            return [];
        }
    }
    
    public static bool HasInterruptOutEndpoint(HidDevice device)
    {
        try
        {
            return device.GetMaxOutputReportLength() > 0
                   && device.GetMaxInputReportLength() > 0
                   && GetUsagePage(device) != 0xFF13;
        }
        catch { return false; }
    }

    private static ushort ParseUsagePage(byte[] descriptor)
    {
        int i = 0;
        while (i < descriptor.Length)
        {
            byte item = descriptor[i];
            int tag  = (item >> 4) & 0x0F;
            int type = (item >> 2) & 0x03;
            int size = item & 0x03;
            if (size == 3) size = 4; // long item

            // Usage Page: tag=0x00, type=1 (Global)
            if (tag == 0x00 && type == 1)
            {
                if (size == 1 && i + 1 < descriptor.Length)
                    return descriptor[i + 1];
                if (size == 2 && i + 2 < descriptor.Length)
                    return (ushort)(descriptor[i + 1] | (descriptor[i + 2] << 8));
            }

            i += 1 + size;
        }
        return 0;
    }

    private static ushort[] ParseUsagePages(byte[] descriptor)
    {
        var pages = new List<ushort>();
        int i = 0;
        while (i < descriptor.Length)
        {
            byte item = descriptor[i];
            int tag  = (item >> 4) & 0x0F;
            int type = (item >> 2) & 0x03;
            int size = item & 0x03;
            if (size == 3) size = 4; // long item

            // Usage Page: tag=0x00, type=1 (Global)
            if (tag == 0x00 && type == 1 && i + 1 + size <= descriptor.Length)
            {
                ushort page = size switch
                {
                    1 when i + 1 < descriptor.Length => descriptor[i + 1],
                    2 when i + 2 < descriptor.Length =>
                        (ushort)(descriptor[i + 1] | (descriptor[i + 2] << 8)),
                    4 when i + 4 < descriptor.Length =>   // extended pages fit 16 bits
                        (ushort)(descriptor[i + 1] | (descriptor[i + 2] << 8)),
                    _ => 0,
                };
                if (page != 0 && !pages.Contains(page))
                    pages.Add(page);
            }

            i += 1 + size;
        }
        return [.. pages];
    }
}
