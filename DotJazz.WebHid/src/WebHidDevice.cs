using DotJazz.Core.Hid;
using Microsoft.JSInterop;

namespace DotJazz.WebHid;

public sealed class WebHidDevice : IHidDevice
{
    private readonly IJSObjectReference _ref;
    private readonly DeviceInfo _info;

    // Construct via WebHidDeviceEnumerator.WrapAsync — needs one JS round trip
    // to read the device's identity, so there's no synchronous constructor.
    private WebHidDevice(IJSObjectReference jsRef, DeviceInfo info)
    {
        _ref = jsRef;
        _info = info;
    }

    internal static async Task<WebHidDevice> WrapAsync(IJSObjectReference jsRef, CancellationToken ct = default)
    {
        var info = await jsRef.InvokeAsync<DeviceInfo>("describe", ct);
        return new WebHidDevice(jsRef, info);
    }

    public ushort VendorId              => _info.VendorId;
    public ushort ProductId             => _info.ProductId;
    public ushort ReleaseNumber         => 0; // not exposed by WebHID
    public string DevicePath            => _info.DevicePath;
    public ushort UsagePage             => _info.UsagePage;
    // Fallback for wrappers describing older blobs without the list.
    public System.Collections.Generic.IReadOnlyList<ushort> UsagePages
        => _info.UsagePages is { Length: > 0 } pages ? pages : new[] { _info.UsagePage };
    public string ProductName           => _info.ProductName ?? string.Empty;
    public int    MaxOutputReportLength => 64; // WebHID doesn't expose this; 64 is standard HID

    public async Task<IHidStream> OpenAsync(CancellationToken ct = default)
    {
        await _ref.InvokeVoidAsync("open", ct);
        return new WebHidStream(_ref, _info.DevicePath);
    }

    internal sealed class DeviceInfo
    {
        public ushort VendorId { get; set; }
        public ushort ProductId { get; set; }
        public ushort UsagePage { get; set; }
        public ushort[]? UsagePages { get; set; }
        public string? ProductName { get; set; }
        public string DevicePath { get; set; } = string.Empty;
    }
}