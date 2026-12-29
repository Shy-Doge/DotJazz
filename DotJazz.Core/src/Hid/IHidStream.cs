namespace DotJazz.Core.Hid;

/// <summary>
/// Abstraction over an open HID connection. All I/O is async so that the
/// WebHID implementation (Promise-based, must run on the browser's single
/// JS thread) and the native HidSharp implementation (blocking OS calls)
/// can both implement it correctly — HidSharp just wraps its synchronous
/// calls in Task.Run, WebHid awaits the real JS Promise.
/// </summary>
public interface IHidStream : IAsyncDisposable
{
    string DevicePath { get; }
    int ReadTimeout { set; }

    Task WriteAsync(byte[] buf, CancellationToken ct = default);
    /// <summary>Send an interrupt-OUT report with an explicit report ID.
    /// data excludes the ID byte (HidSharp prepends it, WebHID takes it as
    /// the reportId argument).</summary>
    Task WriteReportAsync(byte reportId, byte[] data, CancellationToken ct = default);
    Task<int> ReadAsync(byte[] buf, CancellationToken ct = default);
    Task SetFeatureAsync(byte[] buf, CancellationToken ct = default);
    Task GetFeatureAsync(byte[] buf, CancellationToken ct = default);
}