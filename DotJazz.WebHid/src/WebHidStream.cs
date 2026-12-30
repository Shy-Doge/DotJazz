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

    // Mirrors HidSharp/kernel semantics: buf[0] is the report ID (0 =
    // unnumbered) and only buf[1..] hits the wire. WebHID's sendReport takes
    // the bare payload — passing the whole buffer (65 bytes for a 64-byte
    // report) fails with NotAllowedError, which is why the wireless
    // keyboards could never write through the browser (wired boards go via
    // SetFeatureAsync and were unaffected).
    public async Task WriteAsync(byte[] buf, CancellationToken ct = default)
    {
        if (buf.Length <= 65)
        {
            await _ref.InvokeVoidAsync("sendReport", ct, buf[0], buf[1..]).AsTask();
            return;
        }

        // Raw block write (GIF upload): the WHOLE buffer is data — native
        // HID splits an oversized write into consecutive default-ID output
        // reports, so do the same here. One oversized sendReport dies with
        // NotAllowedError, and webhid.js's size fallback would silently
        // truncate every 4096-byte chunk to its first 32 bytes.
        for (int off = 0; off < buf.Length; off += 64)
        {
            int len = Math.Min(64, buf.Length - off);
            var slice = new byte[len];
            Array.Copy(buf, off, slice, 0, len);
            await _ref.InvokeVoidAsync("sendReport", ct, (byte)0, slice).AsTask();
        }
    }

    public Task WriteReportAsync(byte reportId, byte[] data, CancellationToken ct = default)
        => _ref.InvokeVoidAsync("sendReport", ct, reportId, data).AsTask();

    // webhid.js learns the real limit by probing sendReport sizes (Chrome
    // exposes no maxOutputReportSize); see probeMaxOutput there.
    public Task<int> GetMaxOutputPayloadAsync(CancellationToken ct = default)
        => _ref.InvokeAsync<int>("probeMaxOutput", ct).AsTask();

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