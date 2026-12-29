using DotJazz.Core.Enums;
using DotJazz.Core.Hid;

namespace DotJazz.Core.Mice;

/// <summary>
/// Attack Shark R11 Ultra — PAW3395 sensor, Nordic nRF52 MCU, up to 8 kHz over
/// the 2.4 GHz dongle. Vendor database profile: cid 124 (mid 1–12/18 variants;
/// ours is mid 3), 5 remappable buttons, DPI 50..42000.
///
/// All Attack Shark mice enumerate as 3554:xxxx with the same ControlHub
/// protocol; this class carries the cid-124 device profile. The Cid read during
/// ConnectAsync identifies the actual variant — mismatch is logged, not fatal.
/// </summary>
public sealed class AttackSharkR11Ultra : AjazzMouse
{
    /// <summary>PIDs the vendor hub lists for Attack Shark mice (wireless + wired).</summary>
    public static readonly IReadOnlyList<ushort> AllProductIds =
        [0xFB43, 0xFB44, 0xF517, 0xF50D, 0xF510, 0xF5F6, 0xF515, 0xF50E, 0xF516];

    public const ushort ExpectedCid = 124;

    public override ushort VendorId => 0x3554;
    public override IReadOnlyList<ushort> ProductIds => AllProductIds;
    public override string Manufacturer => "Attack Shark";
    public override string Name => "R11 Ultra";

    public override MouseFeatures Features =>
        MouseFeatures.Battery    | MouseFeatures.Version   | MouseFeatures.Dpi |
        MouseFeatures.ReportRate | MouseFeatures.Light     | MouseFeatures.Profiles |
        MouseFeatures.DongleInfo | MouseFeatures.Remap     | MouseFeatures.SensorTuning |
        MouseFeatures.DongleRgb  | MouseFeatures.LongRange;

    public override int MaxDpi => 42000;
    public override int MaxDpiStages => 6;

    public override IReadOnlyList<int> SupportedReportRates => [125, 250, 500, 1000, 2000, 4000, 8000];

    public AttackSharkR11Ultra(IHidStream stream) : base(stream) { }
}
