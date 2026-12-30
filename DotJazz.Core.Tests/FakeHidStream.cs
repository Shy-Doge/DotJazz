using DotJazz.Core.Hid;

namespace DotJazz.Core.Tests;

/// <summary>
/// Programmable IHidStream for protocol tests. Records every write; reads
/// come from a queue, optionally fed by <see cref="AutoRespond"/> on each
/// write. An empty queue answers ReadAsync with 0 bytes — exactly what a
/// WebHID timeout (or a sleeping keyboard) looks like on the wire. Spend
/// <see cref="AckBudget"/> to make a device go silent mid-command.
///
/// Cancellation is honoured eagerly (pre-cancelled or cancelled-before-call),
/// which is what the Core code paths need to distinguish a real cancellation
/// from a device timeout.
/// </summary>
public sealed class FakeHidStream : IHidStream
{
    /// <summary>Payloads passed to WriteAsync/SetFeatureAsync (cloned).</summary>
    public List<byte[]> Writes { get; } = [];
    /// <summary>Reports passed to WriteReportAsync (cloned payload, no ID byte).</summary>
    public List<(byte ReportId, byte[] Data)> ReportWrites { get; } = [];
    /// <summary>Reports waiting for the next ReadAsync (cloned on dequeue).</summary>
    public Queue<byte[]> ReadQueue { get; } = [];

    /// <summary>Called with every write payload; a non-null return is queued
    /// as the reply to the next ReadAsync.</summary>
    public Func<byte[], byte[]>? AutoRespond { get; set; }

    /// <summary>Auto-replies still granted. Set to N to acknowledge the first
    /// N writes and simulate a device that stops answering afterwards.</summary>
    public int AckBudget { get; set; } = int.MaxValue;

    public bool Disposed { get; private set; }

    public string DevicePath => "fake:0";
    public int ReadTimeout { get; set; }

    public Task WriteAsync(byte[] buf, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Writes.Add((byte[])buf.Clone());
        AutoRespondNow(buf);
        return Task.CompletedTask;
    }

    public Task WriteReportAsync(byte reportId, byte[] data, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ReportWrites.Add((reportId, (byte[])data.Clone()));
        AutoRespondNow(data);
        return Task.CompletedTask;
    }

    public Task<int> ReadAsync(byte[] buf, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (ReadQueue.Count == 0) return Task.FromResult(0);   // timeout — no data
        var r = ReadQueue.Dequeue();
        int n = Math.Min(r.Length, buf.Length);
        r.AsSpan(0, n).CopyTo(buf);
        return Task.FromResult(n);
    }

    public Task SetFeatureAsync(byte[] buf, CancellationToken ct = default) => WriteAsync(buf, ct);

    /// <summary>
    /// The feature-report channel mirrors HidSharp: a timeout THROWS
    /// (there is no zero-length GetFeature), so the wired keyboards'
    /// ReadAsync-over-GetFeature sees device silence as an exception.
    /// </summary>
    public Task GetFeatureAsync(byte[] buf, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (ReadQueue.Count == 0)
            throw new TimeoutException("fake: no feature report in time (nobody answered)");
        var r = ReadQueue.Dequeue();
        r.AsSpan(0, Math.Min(r.Length, buf.Length)).CopyTo(buf);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }

    /// <summary>Count of recorded 65-byte control messages of a kind
    /// (buf[1]==0x04, buf[2]==kind) — used to assert on sessions/SAVE/FINISH.</summary>
    public int ControlWrites(byte kind) =>
        Writes.Count(w => w.Length > 2 && w[1] == 0x04 && w[2] == kind);

    private void AutoRespondNow(byte[] written)
    {
        if (AckBudget <= 0 || AutoRespond is null) return;
        var reply = AutoRespond(written);
        if (reply is null) return;
        AckBudget--;
        ReadQueue.Enqueue(reply);
    }
}
