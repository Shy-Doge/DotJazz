using DotJazz.Core.Hid;

namespace DotJazz.Core;

/// <summary>
/// Stable identifier for a connected HID keyboard derived from its HID properties:
/// (usage_page << 48) | (vendor << 32) | (product << 16) | release.
/// </summary>
public readonly record struct KeyboardId(ulong Value)
{
    public static KeyboardId From(IHidDevice device)
    {
        ulong usagePage = device.UsagePage;
        ulong vendorId  = device.VendorId;
        ulong productId = device.ProductId;
        ulong release   = device.ReleaseNumber;
        return new((usagePage << 48) | (vendorId << 32) | (productId << 16) | release);
    }

    public override string ToString() => Value.ToString();
}