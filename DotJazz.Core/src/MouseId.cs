using DotJazz.Core.Hid;

namespace DotJazz.Core;

/// <summary>
/// Stable identifier for a connected HID mouse — same derivation as
/// KeyboardId ((usage_page &lt;&lt; 48) | (vendor &lt;&lt; 32) | (product &lt;&lt; 16) | release),
/// separate type so keyboard and mouse config tables can't cross-wire.
/// </summary>
public readonly record struct MouseId(ulong Value)
{
    public static MouseId From(IHidDevice device)
    {
        ulong usagePage = device.UsagePage;
        ulong vendorId  = device.VendorId;
        ulong productId = device.ProductId;
        ulong release   = device.ReleaseNumber;
        return new((usagePage << 48) | (vendorId << 32) | (productId << 16) | release);
    }

    public override string ToString() => Value.ToString();
}
