using DotJazz.Core.Hid;
using Microsoft.JSInterop;

namespace DotJazz.WebHid;

public sealed class WebHidDeviceEnumerator : IDeviceEnumerator
{
    // GetDevicesAsync(CancellationToken) and GetDevicesAsync(vendorId, productId, ct)
    // below satisfy IDeviceEnumerator directly — no adapter shims needed now that
    // the interface itself is async.
    private readonly IJSRuntime _js;

    public WebHidDeviceEnumerator(IJSRuntime js) => _js = js;

    public async Task<bool> IsSupportedAsync()
        => await _js.InvokeAsync<bool>("WebHid.isSupported");

    // Blazor's JS interop only auto-tracks a JS object as an IJSObjectReference
    // when it's the single, top-level return value of an interop call — it
    // can't do this for each element of a returned array. webhid.js's
    // getDevices/requestDevice therefore return ONE "device list" object
    // (itself trackable as a single IJSObjectReference) exposing getLength()
    // and get(i), rather than a plain IJSObjectReference[]. This helper
    // unwraps that list into individual per-device references, each of which
    // — being a single top-level return value from get(i) — gets tracked
    // correctly in turn.
    private static async Task<IReadOnlyList<IHidDevice>> UnwrapDeviceListAsync(
        IJSObjectReference listRef, CancellationToken ct)
    {
        var length = await listRef.InvokeAsync<int>("getLength", ct);
        var devices = new List<IHidDevice>(length);
        for (var i = 0; i < length; i++)
        {
            var deviceRef = await listRef.InvokeAsync<IJSObjectReference>("get", ct, i);
            devices.Add(await WebHidDevice.WrapAsync(deviceRef, ct));
        }
        return devices;
    }

    /// <summary>
    /// Devices the user has already granted permission for in a previous
    /// session (WebHID remembers grants per-origin). Safe to call on page load.
    /// </summary>
    public async Task<IReadOnlyList<IHidDevice>> GetDevicesAsync(CancellationToken ct = default)
    {
        var listRef = await _js.InvokeAsync<IJSObjectReference>("WebHid.getDevices", ct);
        return await UnwrapDeviceListAsync(listRef, ct);
    }

    public async Task<IReadOnlyList<IHidDevice>> GetDevicesAsync(ushort vendorId, ushort productId, CancellationToken ct = default)
    {
        var all = await GetDevicesAsync(ct);
        return all.Where(d => d.VendorId == vendorId && d.ProductId == productId).ToList();
    }

    /// <summary>
    /// Shows the browser's device picker. MUST be called synchronously from a
    /// real user gesture (e.g. directly inside a button's @onclick handler) —
    /// if there's an `await` before this in the click handler that yields
    /// control back to the browser, WebHID will reject the request as not
    /// being "transient activation".
    /// </summary>
    public async Task<IReadOnlyList<IHidDevice>> RequestDeviceAsync(ushort vendorId, ushort productId, CancellationToken ct = default)
    {
        var filters = new[] { new { vendorId, productId } };
        var listRef = await _js.InvokeAsync<IJSObjectReference>("WebHid.requestDevice", ct, filters);
        return await UnwrapDeviceListAsync(listRef, ct);
    }

    /// <summary>
    /// Shows the browser's device picker with no vendor/product filter, so the
    /// user can pick any HID device. Use this for the "Connect" button, then
    /// run the result through KeyboardRegistry.TryOpenAsync to see if it's a
    /// supported keyboard. Same user-gesture requirement as RequestDeviceAsync.
    /// </summary>
    public async Task<IReadOnlyList<IHidDevice>> RequestAnyDeviceAsync(CancellationToken ct = default)
    {
        var listRef = await _js.InvokeAsync<IJSObjectReference>("WebHid.requestDevice", ct, Array.Empty<object>());
        return await UnwrapDeviceListAsync(listRef, ct);
    }
}