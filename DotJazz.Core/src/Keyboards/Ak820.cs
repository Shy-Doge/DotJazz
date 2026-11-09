using DotJazz.Core.Enums;
using DotJazz.Core.Hid;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Keyboards;

public sealed class Ak820 : AjazzKeyboard
{
    // ── Identity ──────────────────────────────────────────────────────────
    // TODO: probably wrong — mix of LCD and non-LCD versions.
    // CommunicationFormat is likely Direct on non-LCD and Standard on LCD.
    public override ushort VendorId     => 0x320F;
    public override ushort ProductId    => 0x505B;
    public override ushort UsagePage    => 0xFF1C;
    public override string Manufacturer => "AJAZZ";
    public override string Name         => "AK820";
    public override int KeyboardSize    => 100;

    // ── Capabilities ──────────────────────────────────────────────────────
    public override CommunicationFormat CommunicationFormat => CommunicationFormat.Direct;
    public override KeyboardFeatures    Features =>
        KeyboardFeatures.Rgb | KeyboardFeatures.TimeSync | KeyboardFeatures.GifUpload;
    public override ScreenInfo?         Screen => new(320, 240);

    // ── Constructor ───────────────────────────────────────────────────────
    public Ak820(IHidStream stream) : base(stream) { }

    // ── Overrides ─────────────────────────────────────────────────────────
    public override async Task WriteAsync(byte[] buf, CancellationToken ct = default)
    {
        await Stream.SetFeatureAsync(buf, ct);
        if (WriteDelay > 0)
            await Task.Delay(WriteDelay, ct);
    }

    public override async Task<int> ReadAsync(byte[] buf, CancellationToken ct = default)
    {
        await Stream.GetFeatureAsync(buf, ct);
        return buf.Length;
    }
}