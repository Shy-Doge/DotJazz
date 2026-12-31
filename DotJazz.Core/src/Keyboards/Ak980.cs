using DotJazz.Core.Enums;
using DotJazz.Core.Hid;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Keyboards;

public sealed class Ak980 : AjazzKeyboard
{
    // ── Identity ──────────────────────────────────────────────────────────
    public override ushort VendorId     => 0x0C45;
    public override ushort ProductId    => 0x8009;
    public override ushort UsagePage    => 0xFF13;
    public override ushort AuxUsagePage => 0xFF68;
    public override string Manufacturer => "AJAZZ";
    public override string Name         => "AK980 Pro";
    public override int KeyboardSize    => 98;


    // ── Capabilities ──────────────────────────────────────────────────────
    public override CommunicationFormat CommunicationFormat => CommunicationFormat.Standard;
    public override KeyboardFeatures    Features =>
        KeyboardFeatures.Rgb            | KeyboardFeatures.TimeSync    |
        KeyboardFeatures.GifUpload      | KeyboardFeatures.ResponseLevel |
        KeyboardFeatures.SleepTimer     | KeyboardFeatures.KeyRemap    |
        KeyboardFeatures.Macros         | KeyboardFeatures.SystemToggles |
        KeyboardFeatures.FnSwitch;
    public override ScreenInfo?         Screen => new(240, 135, 140);

    // ── IO ────────────────────────────────────────────────────────────────
    protected override int WriteDelay { get; } = 35;

    // ── Constructor ───────────────────────────────────────────────────────
    public Ak980(IHidStream stream) : base(stream) { }

    // ── Overrides ─────────────────────────────────────────────────────────
    public override async Task<IHidStream?> OpenAuxStreamAsync(IEnumerable<IHidDevice> candidates, CancellationToken ct = default)
    {
        var aux = candidates.FirstOrDefault(d => d.UsagePage == AuxUsagePage);
        if (aux is null) return null;
        var stream = await aux.OpenAsync(ct);
        stream.ReadTimeout = 500;
        return stream;
    }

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