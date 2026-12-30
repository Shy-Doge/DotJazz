namespace DotJazz.Core.Hid;

/// <summary>
/// Abstraction over a HID device. UsagePage is pre-parsed by the platform implementation
/// so Core never needs to touch raw report descriptors.
/// </summary>
public interface IHidDevice
{
    ushort VendorId { get; }
    ushort ProductId { get; }
    ushort ReleaseNumber { get; }
    string DevicePath { get; }
    ushort UsagePage { get; }
    /// <summary>Every usage page the device exposes. A device may carry
    /// several vendor-defined collections (the AULA 2.4G dongle declares
    /// FF04 AND FF02 — the protocol one is not necessarily first), so
    /// registry matching must consider them all, not one "primary" page.</summary>
    System.Collections.Generic.IReadOnlyList<ushort> UsagePages => new[] { UsagePage };
    string ProductName { get; }
    int MaxOutputReportLength { get; }

    Task<IHidStream> OpenAsync(CancellationToken ct = default);
}