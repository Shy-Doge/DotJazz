using DotJazz.Core;
using DotJazz.Core.Enums;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;
using Xunit;

namespace DotJazz.Core.Tests;

/// <summary>
/// The wired 04-session: every step must be acknowledged, the SAVE commit
/// runs exactly once and only on the success path, and cancellation is never
/// mistaken for a device timeout. (Regression cover for the review finding
/// that dispose could commit a half-failed session, and that remap/GIF
/// sessions saved twice — once inline, once from dispose.)
/// </summary>
public class StandardProtocolTests
{
    /// <summary>The device's acknowledgement report (starts with 0x04).</summary>
    private static byte[] Ack()
    {
        var b = new byte[65];
        b[0] = 0x04;
        return b;
    }

    [Fact]
    public async Task SendRgbAsync_CommitsExactlyOnce_OnSuccess()
    {
        var stream = new FakeHidStream { AutoRespond = _ => Ack() };
        var kb = new Ak980(stream);

        await KeyboardCommands.For(kb).SendRgbAsync(new RgbConfig());

        Assert.Equal(1, stream.ControlWrites(0x18));   // one session
        Assert.Equal(1, stream.ControlWrites(0x02));   // exactly one SAVE (RGB used to rely on dispose)
    }

    [Fact]
    public async Task SendTimeSyncAsync_CommitsExactlyOnce_OnSuccess()
    {
        var stream = new FakeHidStream { AutoRespond = _ => Ack() };
        var kb = new Ak980(stream);

        await KeyboardCommands.For(kb).SendTimeSyncAsync(new DateTime(2026, 12, 30, 12, 0, 0));

        Assert.Equal(1, stream.ControlWrites(0x02));   // time sync used to rely on dispose, too
    }

    [Fact]
    public async Task SendRgbAsync_MissingAck_Throws_AndNeverCommits()
    {
        var stream = new FakeHidStream();   // device answers nothing at all
        var kb = new Ak980(stream);

        await Assert.ThrowsAsync<DeviceUnresponsiveException>(
            () => KeyboardCommands.For(kb).SendRgbAsync(new RgbConfig()));

        Assert.Equal(0, stream.ControlWrites(0x02));   // failed session must not SAVE
    }

    [Fact]
    public async Task SendRgbAsync_Cancellation_Propagates_NotDeviceFailure()
    {
        var stream = new FakeHidStream { AutoRespond = _ => Ack() };
        var kb = new Ak980(stream);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => KeyboardCommands.For(kb).SendRgbAsync(new RgbConfig(), cts.Token));
    }

    [Fact]
    public async Task SendKeyRemapAsync_SavesOnce()
    {
        var stream = new FakeHidStream { AutoRespond = _ => Ack() };
        var kb = new Ak980(stream);
        var table = new KeyRemapTable();
        table.Set(1, 0x04);

        await KeyboardCommands.For(kb).SendKeyRemapAsync(table);

        Assert.Equal(1, stream.ControlWrites(0x02));   // was twice before the dispose fix
        Assert.Equal(1, stream.ControlWrites(0xF0));   // FINISH once
    }

    [Fact]
    public async Task SendKeyRemapAsync_SilenceMidSession_Fails_AndNeverCommits()
    {
        // Only the BEGIN is acknowledged; the command ack after it times out.
        var stream = new FakeHidStream { AutoRespond = _ => Ack(), AckBudget = 1 };
        var kb = new Ak980(stream);

        await Assert.ThrowsAsync<DeviceUnresponsiveException>(
            () => KeyboardCommands.For(kb).SendKeyRemapAsync(new KeyRemapTable()));

        Assert.Equal(0, stream.ControlWrites(0x02));
        Assert.Equal(0, stream.ControlWrites(0xF0));
    }

    [Fact]
    public async Task SendMacrosAsync_Wired_MissingBeginAck_Throws()
    {
        var stream = new FakeHidStream();   // no ack for MACRO_BEGIN
        var kb = new Ak980(stream);
        var macros = new KeyboardMacro?[10];

        await Assert.ThrowsAsync<DeviceUnresponsiveException>(
            () => KeyboardCommands.For(kb).SendMacrosAsync(macros));

        // Begin erases the stored macros — never pretend that succeeded.
        Assert.Equal(0, stream.ControlWrites(0x02));
    }

    [Fact]
    public async Task SendMacrosAsync_Wired_HappyPath_Saves()
    {
        var stream = new FakeHidStream { AutoRespond = _ => Ack() };
        var kb = new Ak980(stream);

        await KeyboardCommands.For(kb).SendMacrosAsync([new KeyboardMacro("m", [])]);

        Assert.Equal(1, stream.ControlWrites(0x19));   // begin
        Assert.Equal(1, stream.ControlWrites(0x15));   // page count
        Assert.Equal(1, stream.ControlWrites(0x02));   // save
    }

    [Fact]
    public async Task SendGifAsync_ChunkWithoutReply_FailsLoud()
    {
        // begin + image-cfg + chunk 1 acknowledged; chunk 2 goes unanswered.
        var stream = new FakeHidStream { AutoRespond = _ => Ack(), AckBudget = 3 };
        var kb = new Ak980(stream);
        var screen = kb.Screen!;
        var frames = new List<(byte[] Pixels, int DelayMs)>
        {
            (new byte[screen.Width * screen.Height * 2], 100),
        };

        var ex = await Assert.ThrowsAsync<DeviceUnresponsiveException>(
            () => KeyboardCommands.For(kb).SendGifAsync(frames));

        Assert.Contains("chunk 2", ex.Message);
        Assert.Equal(0, stream.ControlWrites(0x02));   // no SAVE after a dropped chunk
    }

    [Fact]
    public async Task SendGifAsync_AllChunksAcked_Succeeds()
    {
        var stream = new FakeHidStream { AutoRespond = _ => Ack() };
        var kb = new Ak980(stream);
        var screen = kb.Screen!;
        var frames = new List<(byte[] Pixels, int DelayMs)>
        {
            (new byte[screen.Width * screen.Height * 2], 100),
        };
        double progress = 0;

        await KeyboardCommands.For(kb).SendGifAsync(frames, default,
            new Progress<double>(p => progress = p));

        Assert.Equal(1, stream.ControlWrites(0x02));
        Assert.Equal(1.0, progress, precision: 3);
    }

    // Wired system payload (0x17 DATA): vendor FUN_00414020 fills report
    // bytes[2..5] with the System-page checkboxes + fn switch before the
    // level/sleep pair. Zeros must stay zero for callers that don't pass them.
    [Fact]
    public void ResponseLevelPayload_DefaultsKeepTogglesOff()
    {
        var p = Reports.ResponseLevelCommand.BuildPayload(ResponseLevel.Level3, SleepTime.ThirtyMinutes);

        Assert.Equal(0x01, p[2]);
        for (int i = 3; i <= 6; i++) Assert.Equal(0, p[i]);
        Assert.Equal((byte)ResponseLevel.Level3, p[7]);
        Assert.Equal((byte)SleepTime.ThirtyMinutes, p[9]);
        Assert.Equal(0xAA, p[63]); Assert.Equal(0x55, p[64]);
    }

    [Fact]
    public void ResponseLevelPayload_TogglesAndFn_RideBeforeLevelAndSleep()
    {
        var p = Reports.ResponseLevelCommand.BuildPayload(
            ResponseLevel.Level1, SleepTime.OneMinute,
            disableAltTab: false, disableAltF4: true,
            disableWin: true, fnToggle: true);

        Assert.Equal(0, p[3]);    // Alt+Tab normal
        Assert.Equal(1, p[4]);    // Alt+F4 disabled
        Assert.Equal(1, p[5]);    // Win disabled
        Assert.Equal(1, p[6]);    // fn toggle
        Assert.Equal((byte)ResponseLevel.Level1, p[7]);
        Assert.Equal((byte)SleepTime.OneMinute, p[9]);
    }

    // Standard RGB DATA (FUN_0042b0a0): the vendor's `colorful` column —
    // the "RGB colour" behind the vendor's rainbow (Rolling + colourful).
    [Fact]
    public void RgbPayload_Standard_RainbowSetsColorfulByte()
    {
        var rgb = new RgbConfig { Effect = Effect.Rolling, Color = Color.Rainbow };
        var p = Reports.RgbCommand.BuildPayload(rgb);

        Assert.Equal(0x01, p[9]);                 // colourful flag
        Assert.Equal(11, p[1]);                   // effect still Rolling
        Assert.Equal(0xAA, p[15]); Assert.Equal(0x55, p[16]);
    }

    [Fact]
    public void RgbPayload_Standard_PlainColor_LeavesColorfulClear()
    {
        var rgb = new RgbConfig { Effect = Effect.Rolling, Color = Color.Parse("#3366cc") };
        var p = Reports.RgbCommand.BuildPayload(rgb);

        Assert.Equal(0, p[9]);
        Assert.Equal(0x33, p[2]); Assert.Equal(0x66, p[3]); Assert.Equal(0xcc, p[4]);
    }
}
