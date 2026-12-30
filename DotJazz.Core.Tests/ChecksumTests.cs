using DotJazz.Core.Protocols;
using Xunit;

namespace DotJazz.Core.Tests;

/// <summary>
/// Checksum rules both wire families rely on: the ControlHub packet sum
/// (report_id + sum(b0..b15) == 0x55) and the per-record flash sums
/// (sum(record) == 85). A wrong checksum means the firmware silently drops
/// the frame, so these must never drift.
/// </summary>
public class ChecksumTests
{
    [Fact]
    public void PacketChecksum_SatisfiesReportIdPlusSumInvariant()
    {
        var packet = new byte[ControlHubProtocol.PacketLength];
        packet[0] = (byte)ControlHubProtocol.Cmd.BatteryLevel;
        packet[2] = 0x12;
        packet[3] = 0x34;
        packet[15] = ControlHubProtocol.Checksum(packet);

        int sum = ControlHubProtocol.ReportId;
        for (int i = 0; i < ControlHubProtocol.PacketLength; i++) sum += packet[i];
        Assert.Equal(85, sum & 0xFF);
    }

    [Fact]
    public void PacketChecksum_OfAllZeros_IsEightyFiveMinusReportId()
        => Assert.Equal(85 - ControlHubProtocol.ReportId,
                        ControlHubProtocol.Checksum(new byte[ControlHubProtocol.PacketLength]));

    [Fact]
    public void RecordChecksum_ComplementsTo85()
    {
        Assert.Equal(85 - 0x10, ControlHubProtocol.RecordChecksum([0x10]));
        Assert.Equal(85 - 1, ControlHubProtocol.RecordChecksum([1]));
        // Multi-byte records ([r,g,b] → csum) wrap like the firmware's byte math.
        Assert.Equal((byte)((85 - (200 + 200 + 200)) & 0xFF),
                     ControlHubProtocol.RecordChecksum([200, 200, 200]));
    }

    [Fact]
    public void FieldValid_ChecksTheTwoByteFieldOnly()
    {
        var flash = new byte[8];
        flash[2] = 40;
        flash[3] = 45;
        Assert.True(ControlHubProtocol.FieldValid(flash, 2));
        flash[3] = 44;
        Assert.False(ControlHubProtocol.FieldValid(flash, 2));
        Assert.False(ControlHubProtocol.FieldValid(flash, 7));   // would run past the end
    }
}
