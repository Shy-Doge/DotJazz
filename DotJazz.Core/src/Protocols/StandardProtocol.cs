using DotJazz.Core.Keyboards;

namespace DotJazz.Core.Protocols;

internal sealed class StandardProtocol
{
    /// <summary>
    /// Wraps the F75 communication protocol:
    /// (This is also used on the Ak980, etc.)
    ///   1. Send BeginCommunication (0x18) control message
    ///   2. Read acknowledgement
    ///   3. Send a pre-data header with the message type byte
    ///   4. Read acknowledgement
    ///   5. Send the actual data payload
    ///   6. On success: SaveAsync sends EndCommunication (0x02) + read ack,
    ///      which is what makes the firmware persist the session's writes
    ///
    /// The commit is explicit: every command path ends with a SaveAsync call
    /// on its success path. Dispose must not commit — when an exception or a
    /// cancellation interrupts a multi-step write, saving would persist the
    /// half-written state and report it as done.
    /// </summary>

    private readonly AjazzKeyboard _keyboard;
    private readonly byte[] _temp = new byte[65];

    private StandardProtocol(AjazzKeyboard keyboard) => _keyboard = keyboard;

    public static async Task<StandardProtocol> BeginAsync(AjazzKeyboard keyboard, CancellationToken ct = default)
    {
        var proto = new StandardProtocol(keyboard);
        await keyboard.WriteAsync(ControlMsg(0x18), ct);         // START
        await proto.ReadAckAsync("session start", ct);
        return proto;
    }

    public async Task CmdAsync(byte kind, byte byte9 = 0x00, byte byte3 = 0x00, CancellationToken ct = default)
    {
        var buf = ControlMsg(kind);
        buf[3] = byte3;
        buf[9] = byte9;
        await _keyboard.WriteAsync(buf, ct);
        await ReadAckAsync($"command 0x{kind:x2}", ct);
    }

    public Task WriteAsync(byte[] payload, CancellationToken ct = default) => _keyboard.WriteAsync(payload, ct);

    public async Task SaveAsync(CancellationToken ct = default)
    {
        await _keyboard.WriteAsync(ControlMsg(0x02), ct);
        await ReadAckAsync("save", ct);
    }

    public Task FinishAsync(CancellationToken ct = default) => _keyboard.WriteAsync(ControlMsg(0xF0), ct); // no ACK

    /// <summary>
    /// Reads an acknowledgement into a CLEARED buffer. The clear matters:
    /// GetFeature takes the report ID from buf[0], and the device's response
    /// starts with 0x04 — reusing the buffer made every ACK after the first
    /// request GET_REPORT(4). HidSharp/kernel rejects that locally (invisible
    /// to the device), but Chrome forwards it over USB, where the Ajazz
    /// firmware stalls its control endpoint and stops honouring SET_REPORT —
    /// which is why effects froze after a few commands in the browser.
    ///
    /// A missing reply is a failure: it is the only confirmation the firmware
    /// accepted the command, so callers must not report success without it.
    /// Read timeouts and stream errors become DeviceUnresponsiveException;
    /// cancellation of the caller's token propagates untouched.
    /// </summary>
    private async Task ReadAckAsync(string what, CancellationToken ct)
    {
        Array.Clear(_temp);
        int n;
        try
        {
            n = await _keyboard.ReadAsync(_temp, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            n = 0;   // read timeout — treated as "no reply" below
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new DeviceUnresponsiveException(
                $"{_keyboard.Name} did not answer the {what} acknowledgement.", ex);
        }
        if (n <= 0)
            throw new DeviceUnresponsiveException(
                $"{_keyboard.Name} did not acknowledge the {what} (no reply).");
    }

    internal static byte[] ControlMsg(byte kind)
    {
        var buf = new byte[65];
        buf[1] = 0x04;
        buf[2] = kind;
        return buf;
    }
}
