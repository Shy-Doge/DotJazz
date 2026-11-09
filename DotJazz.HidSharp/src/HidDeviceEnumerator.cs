using DotJazz.Core.Hid;
using HidSharp;

namespace DotJazz.Core.HidSharp;

public sealed class HidDeviceEnumerator : IDeviceEnumerator
{
    public Task<IReadOnlyList<IHidDevice>> GetDevicesAsync(CancellationToken ct = default)
        => Task.Run(() =>
            (IReadOnlyList<IHidDevice>)DeviceList.Local.GetHidDevices()
                .Select(d => (IHidDevice)new HidDeviceWrapper(d))
                .ToList(), ct);

    public async Task<IReadOnlyList<IHidDevice>> GetDevicesAsync(ushort vendorId, ushort productId, CancellationToken ct = default)
    {
        var all = await GetDevicesAsync(ct);
        return all.Where(d => d.VendorId == vendorId && d.ProductId == productId).ToList();
    }
}