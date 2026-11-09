using DotJazz.Core.Enums;
using DotJazz.Core.Hid;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Keyboards;

public sealed class Ak35i : AjazzKeyboard
{
    // ── Identity ──────────────────────────────────────────────────────────
    public override ushort VendorId     => 0x0C45;
    public override ushort ProductId    => 0x8009;
    public override ushort UsagePage    => 0xFF13;
    public override string Manufacturer => "AJAZZ";
    public override string Name         => "AK35I";
    public override int KeyboardSize    => 100;

    // ── Capabilities ──────────────────────────────────────────────────────
    public override CommunicationFormat CommunicationFormat => CommunicationFormat.Standard;
    public override KeyboardFeatures    Features => KeyboardFeatures.Rgb | KeyboardFeatures.TimeSync;
    public override ScreenInfo?         Screen   => null;

    // ── Constructor ───────────────────────────────────────────────────────
    public Ak35i(IHidStream stream) : base(stream) { }

    // ── Overrides (uses feature reports instead of interrupt writes) ───────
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

    public override Task WriteRawAsync(byte[] buf, CancellationToken ct = default)      => Stream.WriteAsync(buf, ct);
    public override Task<int> ReadInterruptAsync(byte[] buf, CancellationToken ct = default) => Stream.ReadAsync(buf, ct);
}