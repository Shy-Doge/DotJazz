using DotJazz.Core.Hid;
using HidSharp;

namespace DotJazz.Core.HidSharp;

public sealed class HidDeviceWrapper : IHidDevice
{
    private readonly HidDevice _inner;
    private readonly ushort _usagePage;
    private readonly ushort[] _usagePages;

    public HidDeviceWrapper(HidDevice inner)
    {
        _inner = inner;
        _usagePage = HidDeviceExtensions.GetUsagePage(inner);
        _usagePages = HidDeviceExtensions.GetUsagePages(inner);
    }

    public ushort  VendorId              => (ushort)_inner.VendorID;
    public ushort  ProductId             => (ushort)_inner.ProductID;
    public ushort  ReleaseNumber         => (ushort)_inner.ReleaseNumberBcd;
    public string  DevicePath            => _inner.DevicePath;
    public ushort  UsagePage             => _usagePage;
    public System.Collections.Generic.IReadOnlyList<ushort> UsagePages => _usagePages;
    public string  ProductName           => _inner.ProductName;
    public int     MaxOutputReportLength { get { try { return _inner.GetMaxOutputReportLength(); } catch { return 0; } } }

    public Task<IHidStream> OpenAsync(CancellationToken ct = default)
        => Task.Run(() => (IHidStream)new HidStreamWrapper(_inner.Open()), ct);
}