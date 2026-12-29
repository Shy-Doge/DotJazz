using DotJazz.Core.Hid;
using Microsoft.JSInterop;

namespace DotJazz.WebHid;

public sealed class WebHidStream : IHidStream
{
    private readonly IJSObjectReference _ref;

    public WebHidStream(IJSObjectReference jsRef, string devicePath)
    {
        _ref = jsRef;
        DevicePath = devicePath;
    }

    public string DevicePath { get; }

    // WebHID has no polling Read; receiveReport(timeoutMs) is the JS-side wait.
    // Honoring ReadTimeout lets idle notification pumps peek with a tiny
    // window instead of blocking the shared command lock for a full second.
    private int _readTimeoutMs = 1000;
    public int ReadTimeout { set => _readTimeoutMs = Math.Clamp(value, 50, 5000); }

    public Task WriteAsync(byte[] buf, CancellationToken ct = default)
        => _ref.InvokeVoidAsync("sendReport", ct, (byte)0, buf).AsTask();

    public Task WriteReportAsync(byte reportId, byte[] data, CancellationToken ct = default)
        => _ref.InvokeVoidAsync("sendReport", ct, reportId, data).AsTask();

    /// <summary>
    /// WebHID has no polling Read — reports arrive as "inputreport" events.
    /// webhid.js buffers the most recent report(s) per device and this awaits
    /// the next one (or the given timeout), matching the try/catch-tolerant
    /// pattern Core already uses around ack reads.
    /// </summary>
    public async Task<int> ReadAsync(byte[] buf, CancellationToken ct = default)
    {
        var result = await _ref.InvokeAsync<byte[]?>("receiveReport", ct, _readTimeoutMs);
        if (result is null) return 0;
        result.CopyTo(buf, 0);
        return result.Length;
    }

    public Task SetFeatureAsync(byte[] buf, CancellationToken ct = default)
        => _ref.InvokeVoidAsync("sendFeatureReport", ct, buf[0], buf[1..]).AsTask();

    public async Task GetFeatureAsync(byte[] buf, CancellationToken ct = default)
    {
        var result = await _ref.InvokeAsync<byte[]>("receiveFeatureReport", ct, buf[0]);
        result.CopyTo(buf, 0);
    }

    public async ValueTask DisposeAsync()
        => await _ref.InvokeVoidAsync("close");
}