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
    // RGB writes go out as raw Direct frames (WriteAsync above) and are the
    // only feature implemented on this framing. Time sync and GIF upload are
    // built on the Standard 04-session and have NOT been confirmed on an
    // AK820 — on a Direct board they would open a session the firmware may
    // ignore or stall. Until verified on hardware, do not advertise them:
    // both would otherwise run implicitly (time sync on every connect, and
    // the studio/CLI offering a screen upload). Re-add with hardware proof.
    public override KeyboardFeatures    Features => KeyboardFeatures.Rgb;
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