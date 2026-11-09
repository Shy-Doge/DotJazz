using DotJazz.Core.Enums;
using DotJazz.Core.Hid;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Keyboards;

public sealed class Ak980Wireless : AjazzKeyboard
{
    public override ushort VendorId     => 0x0C45;
    public override ushort ProductId    => 0xFEFE;
    public override ushort UsagePage    => 0xFF60;
    public override ushort AuxUsagePage => 0xFF60; // was missing 'override' — CS0114 warning

    protected override int WriteDelay { get; } = 36;

    public override CommunicationFormat CommunicationFormat => CommunicationFormat.Standard;

    public override KeyboardFeatures Features =>
        KeyboardFeatures.Rgb | KeyboardFeatures.TimeSync | /*KeyboardFeatures.GifUpload |*/ KeyboardFeatures.ResponseLevel;

    public override string Manufacturer => "AJAZZ";
    public override string Name         => "AK980 Pro (Wireless)";
    public override int KeyboardSize    => 100;
    public override ScreenInfo? Screen  => new(240, 135, 140);

    public Ak980Wireless(IHidStream stream) : base(stream) { }

    public override async Task<IHidStream?> OpenAuxStreamAsync(IEnumerable<IHidDevice> candidates, CancellationToken ct = default)
    {
        // Pick the other 0xFF60 interface — smaller packet size (33-byte)
        var aux = candidates.FirstOrDefault(d =>
            d.UsagePage == AuxUsagePage
            && d.DevicePath != Stream.DevicePath);  // exclude self
        if (aux is null) return null;
        var stream = await aux.OpenAsync(ct);
        stream.ReadTimeout = 500;
        return stream;
    }

    public override Task WriteAsync(byte[] buf, CancellationToken ct = default)         => Stream.WriteAsync(buf, ct);
    public override Task<int> ReadAsync(byte[] buf, CancellationToken ct = default)     => Stream.ReadAsync(buf, ct);
    public override Task WriteRawAsync(byte[] buf, CancellationToken ct = default)      => (StreamAux ?? Stream).WriteAsync(buf, ct);
    public override Task<int> ReadInterruptAsync(byte[] buf, CancellationToken ct = default) => (StreamAux ?? Stream).ReadAsync(buf, ct);
}