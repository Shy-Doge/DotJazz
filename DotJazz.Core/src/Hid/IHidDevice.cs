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
    string ProductName { get; }
    int MaxOutputReportLength { get; }

    Task<IHidStream> OpenAsync(CancellationToken ct = default);
}