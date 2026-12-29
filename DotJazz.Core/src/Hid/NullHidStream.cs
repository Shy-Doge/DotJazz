using DotJazz.Core.Hid;

namespace DotJazz.Core.Hid;

/// <summary>
/// No-op IHidStream — used where a stream is required by a signature but
/// there's nothing to actually talk to (e.g. missing aux stream).
/// </summary>
public sealed class NullHidStream : IHidStream
{
    public static readonly NullHidStream Instance = new();

    public string DevicePath => string.Empty;
    public int ReadTimeout { set { } }

    public Task WriteAsync(byte[] buf, CancellationToken ct = default) => Task.CompletedTask;
    public Task WriteReportAsync(byte reportId, byte[] data, CancellationToken ct = default) => Task.CompletedTask;
    public Task<int> ReadAsync(byte[] buf, CancellationToken ct = default) => Task.FromResult(0);
    public Task SetFeatureAsync(byte[] buf, CancellationToken ct = default) => Task.CompletedTask;
    public Task GetFeatureAsync(byte[] buf, CancellationToken ct = default) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}