using DotJazz.Core.Enums;

namespace DotJazz.Core.Reports;

internal static class ResponseLevelCommand
{
    internal const byte CmdByte  = 0x17;
    internal const byte CmdByte3 = 0x01;
    internal const byte CmdByte9 = 0x01;
        
    /// <summary>
    /// Sets the key response level (debounce / input latency) and sleep timer
    /// together on supported keyboards. Both settings share command 0x17 and
    /// the same payload register, so they're always written in the same packet.
    ///
    /// Protocol confirmed from USB captures (level 1→2 and ?→3; sleep 1m→5m→30m→never):
    ///   1. START    [04 18 00 ×63]                          + ACK
    ///   2. CMD      [04 17 01 00 00 00 00 00 01 00 ×55]     + ACK
    ///              (byte[8] of the 64-byte report = 0x01, fixed regardless of target level/sleep)
    ///   3. DATA     [00 01 00 00 00 00 LEVEL 00 SLEEP 00 ×52 AA 55]  (no ACK)
    ///              byte[6] of the report carries the target response level.
    ///              byte[8] of the report carries the target sleep timer value.
    ///              Note: byte[6] may be the previous level on the device; setting it to
    ///              the same target value is safe per both captures we have.
    ///   4. SAVE     [04 02 00 ×63]                          + ACK
    /// </summary>
    internal static byte[] BuildPayload(ResponseLevel level, SleepTime sleep)
    {
        byte lvl = (byte)level;
        byte slp = (byte)sleep;
        var buf = new byte[65];
        buf[2]  = 0x01;
        buf[7]  = lvl;   // report byte[6] — response level
        buf[9]  = slp;   // report byte[8] — sleep timer
        buf[63] = 0xAA;
        buf[64] = 0x55;
        return buf;
    }
}