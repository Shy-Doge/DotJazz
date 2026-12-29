using DotJazz.Core.Hid;
using HidSharp;

namespace DotJazz.Core.HidSharp;

/// <summary>
/// Task.Run is used (not Task.FromResult) because HidSharp's Read blocks the
/// calling thread waiting for a report — wrapping it in Task.Run moves that
/// block onto a thread-pool thread instead of blocking the caller.
/// </summary>
public sealed class HidStreamWrapper : IHidStream
{
    private readonly HidStream _inner;

    public HidStreamWrapper(HidStream inner) => _inner = inner;

    public string DevicePath => _inner.Device.DevicePath;
    public int ReadTimeout { set => _inner.ReadTimeout = value; }

    public Task WriteAsync(byte[] buf, CancellationToken ct = default)
        => Task.Run(() => _inner.Write(buf), ct);

    public Task WriteReportAsync(byte reportId, byte[] data, CancellationToken ct = default)
    {
        var buf = new byte[data.Length + 1];
        buf[0] = reportId;
        data.CopyTo(buf, 1);
        return Task.Run(() => _inner.Write(buf), ct);
    }

    // HidSharp validates buffer length against the report descriptor before
    // touching the wire, so wrong-size probes are rejected locally; a
    // right-size zero frame is inert (same probe webhid.js does).
    public Task<int> GetMaxOutputPayloadAsync(CancellationToken ct = default)
        => Task.Run(() =>
        {
            foreach (var size in new[] { 64, 32, 16 })
            {
                try { _inner.Write(new byte[size + 1]); return size; }
                catch (Exception) { }
            }
            return 0;
        }, ct);

    public Task<int> ReadAsync(byte[] buf, CancellationToken ct = default)
        => Task.Run(() => _inner.Read(buf), ct);

    public Task SetFeatureAsync(byte[] buf, CancellationToken ct = default)
        => Task.Run(() => _inner.SetFeature(buf), ct);

    public Task GetFeatureAsync(byte[] buf, CancellationToken ct = default)
        => Task.Run(() => _inner.GetFeature(buf), ct);

    public ValueTask DisposeAsync()
    {
        _inner.Dispose();
        return ValueTask.CompletedTask;
    }
}