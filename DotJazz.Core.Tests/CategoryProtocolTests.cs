using DotJazz.Core;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;
using Xunit;

namespace DotJazz.Core.Tests;

/// <summary>
/// The 2.4 G category protocol: the firmware echoes command bytes 1..3 back,
/// and that echo is the only confirmation a frame landed. A missing echo
/// (sleeping board) must fail the command instead of reporting success.
/// Driven via AjazzKeyboard.SendCategoryRgbAsync directly — KeyboardCommands
/// only routes there once the 33-byte vendor pipe has been detected, which
/// is runtime device-discovery state, not protocol behaviour.
/// </summary>
public class CategoryProtocolTests
{
    /// <summary>Dongle echo: reply bytes 0..2 = the written frame's bytes 1..3.</summary>
    private static byte[] Echo(byte[] frame)
    {
        var r = new byte[65];
        r[0] = frame[1];
        r[1] = frame[2];
        r[2] = frame[3];
        return r;
    }

    [Fact]
    public async Task SendCategoryRgb_SucceedsOnEcho()
    {
        var stream = new FakeHidStream { AutoRespond = Echo };
        var kb = new Ak980Wireless(stream);

        await kb.SendCategoryRgbAsync(new RgbConfig());

        Assert.Single(stream.Writes);   // one echo-synchronized frame, nothing else
    }

    [Fact]
    public async Task SendCategoryRgb_NoEcho_ThrowsDeviceUnresponsive()
    {
        var stream = new FakeHidStream();   // board asleep: answers nothing
        var kb = new Ak980Wireless(stream);

        await Assert.ThrowsAsync<DeviceUnresponsiveException>(
            () => kb.SendCategoryRgbAsync(new RgbConfig()));
    }

    [Fact]
    public async Task SendCategoryRgb_WrongEcho_ThrowsDeviceUnresponsive()
    {
        // A report that never matches the command bytes is not an echo.
        var stream = new FakeHidStream { AutoRespond = _ => new byte[65] };
        var kb = new Ak980Wireless(stream);

        await Assert.ThrowsAsync<DeviceUnresponsiveException>(
            () => kb.SendCategoryRgbAsync(new RgbConfig()));
    }

    [Fact]
    public async Task SendCategoryRgb_SkipsUnrelatedReportThenMatches()
    {
        // Keystroke reports interleave with command replies on the dongle —
        // the echo loop must skip non-matching reports and still accept the
        // echo when it arrives (garbage is queued before the write, the echo
        // is auto-queued by it).
        var stream = new FakeHidStream();
        stream.ReadQueue.Enqueue(new byte[65]);    // unrelated report (no match)
        stream.AutoRespond = Echo;
        var kb = new Ak980Wireless(stream);

        await kb.SendCategoryRgbAsync(new RgbConfig());   // must not throw
    }

    [Fact]
    public async Task SendCategoryRgb_Cancellation_Propagates()
    {
        var stream = new FakeHidStream { AutoRespond = Echo };
        var kb = new Ak980Wireless(stream);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => kb.SendCategoryRgbAsync(new RgbConfig(), cts.Token));
    }
}
