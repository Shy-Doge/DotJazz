namespace DotJazz.Core.Hid;

/// <summary>
/// Abstraction over device enumeration. Replaces DeviceList.Local in Core.
/// </summary>
public interface IDeviceEnumerator
{
    Task<IReadOnlyList<IHidDevice>> GetDevicesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<IHidDevice>> GetDevicesAsync(ushort vendorId, ushort productId, CancellationToken ct = default);
}