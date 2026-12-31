using DotJazz.Core.Enums;
using DotJazz.Core.Hid;
using DotJazz.Core.Protocols;

namespace DotJazz.Core.Keyboards;

/// <summary>
/// AULA F99 over USB cable — SinoWealth BYK916 family (see
/// SinoWealthKeyboard). Wired identity 258A:010C, vendor collection on
/// usage page 0xFF00; settings travel as 520-byte feature reports
/// (SinoWiredProtocol).
///
/// Several AULA boards (F65–F108) share this exact VID:PID and usage page,
/// so the product string is not matched — the wire-level model check in
/// SinoWealthKeyboard is what tells them apart (the KB.ini "Psd" answer
/// 03 00 00 00 00 A4 identifies the F99).
///
/// Sleep timer lives in the config block (byte 0x18) but is intentionally
/// not advertised: the repo's SleepTime enum (0/1/5/30 min) and the family's
/// 30-second units with a vendor UI range of 1–20 min don't map 1:1, and a
/// wrong unit here sleeps the board at an unexpected time.
/// </summary>
public sealed class AulaF99 : SinoWealthKeyboard
{
    private readonly SinoWiredProtocol _proto;

    // ── Identity ────────────────────────────────────────────────────────────
    public override ushort VendorId     => 0x258A;
    public override ushort ProductId    => 0x010C;
    public override ushort UsagePage    => 0xFF00;
    public override string Manufacturer => "AULA";
    public override string Name         => "AULA F99";
    // Empty = skip the product-name gate: several AULA boards (F65–F108)
    // share this exact VID:PID and usage page, so the wire-level model
    // check (SinoWealthKeyboard) is what tells them apart, not the string.
    public override string? ProductNameMatch => "";
    public override int KeyboardSize    => 99;

    // ── Capabilities ────────────────────────────────────────────────────────
    public override KeyboardFeatures Features =>
        KeyboardFeatures.Rgb | KeyboardFeatures.KeyRemap | KeyboardFeatures.Macros |
        KeyboardFeatures.SleepTimer | KeyboardFeatures.Debounce |
        KeyboardFeatures.SystemMode | KeyboardFeatures.WinLock |
        KeyboardFeatures.FactoryReset;

    // ── Model identity ─────────────────────────────────────────────────────
    // KB.ini lists a Psd PER TRANSPORT (marcoslor's table, cross-checked
    // against a real F87 Pro): the F99 answers ...00 A4 over the dongle but
    // ...00 9A on the cable. Expecting A4 here would refuse a wired F99.
    protected override byte[] ExpectedPsd => [0x03, 0x00, 0x00, 0x00, 0x00, 0x9A];

    public AulaF99(IHidStream stream) : base(stream) => _proto = new SinoWiredProtocol(stream);

    // ── Block commands (wired numbering: writes 0x03..0x0A, reads | 0x80) ──
    protected override byte ReadConfigCmd   => 0x84;
    protected override byte WriteConfigCmd  => 0x04;
    protected override byte ReadPaletteCmd  => 0x8A;
    protected override byte WritePaletteCmd => 0x0A;
    protected override byte ReadMatrixCmd   => 0x83;
    protected override byte WriteMatrixCmd  => 0x03;
    protected override byte ReadPerKeyCmd   => 0x86;
    protected override byte WritePerKeyCmd  => 0x06;

    protected override Task<byte[]> ReadBlockAsync(byte readCmd, int arg, int size, CancellationToken ct)
        => _proto.ReadBlockAsync(readCmd, (byte)arg, size, ct);

    protected override Task WriteBlockAsync(byte writeCmd, int arg, byte[] data, CancellationToken ct)
        => _proto.WriteBlockAsync(writeCmd, (byte)arg, data, ct);

    protected override Task<byte[]> ReadModelAsync(CancellationToken ct)
        => _proto.ReadBlockAsync(0x82, 1, 6, ct);    // the 6-byte Psd answer (see PROTOCOL doc)

    protected override Task WriteMacrosAsync(byte[] image, CancellationToken ct)
        => _proto.WriteBlockAsync(0x05, 0, image, ct);
}
