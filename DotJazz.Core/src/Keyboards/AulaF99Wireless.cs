using DotJazz.Core.Enums;
using DotJazz.Core.Hid;
using DotJazz.Core.Protocols;

namespace DotJazz.Core.Keyboards;

/// <summary>
/// AULA F99 over its 2.4 GHz dongle (3554:FA09, usage page 0xFF02) — the
/// same SinoWealth family blocks as the wired AulaF99, delivered as echoed
/// 20-byte radio frames (SinoRadioProtocol).
///
/// The dongle id is shared by the whole AULA wireless line (F75/F87/F99
/// answer on it), so identity is the wire-level model check again; the F99
/// answers 0x05 with `03 00 00 00 00 A4`.
///
/// The dongle is silent while the cable is plugged in (the keyboard talks
/// over USB), and a sleeping keyboard answers nothing at all — every
/// transaction has a bounded retry, and the battery read returns null when
/// nobody is home, like on the AK980 Pro radio.
/// </summary>
public sealed class AulaF99Wireless : SinoWealthKeyboard
{
    private readonly SinoRadioProtocol _proto;

    // ── Identity ────────────────────────────────────────────────────────────
    public override ushort VendorId     => 0x3554;
    public override ushort ProductId    => 0xFA09;
    public override ushort UsagePage    => 0xFF02;
    public override string Manufacturer => "AULA";
    public override string Name         => "AULA F99 (Wireless)";
    // Empty = skip the product-name gate: the dongle id is shared by the
    // whole AULA wireless line — the wire-level model check decides.
    public override string? ProductNameMatch => "";
    public override int KeyboardSize    => 99;

    // ── Capabilities ────────────────────────────────────────────────────────
    public override KeyboardFeatures Features =>
        KeyboardFeatures.Rgb | KeyboardFeatures.KeyRemap |
        KeyboardFeatures.Macros | KeyboardFeatures.Battery |
        KeyboardFeatures.SleepTimer | KeyboardFeatures.Debounce |
        KeyboardFeatures.SystemMode | KeyboardFeatures.WinLock |
        KeyboardFeatures.FactoryReset;

    // ── Model identity (KB.ini Psd, wireless answer; cable variant is 00 9A
    // — see AulaF99) ────────────────────────────────────────────────────────
    protected override byte[] ExpectedPsd => [0x03, 0x00, 0x00, 0x00, 0x00, 0xA4];

    public AulaF99Wireless(IHidStream stream) : base(stream) => _proto = new SinoRadioProtocol(stream);

    // ── Block commands (radio numbering: reads = writes | 0x40, matrix is 0x01) ──
    protected override byte ReadConfigCmd   => 0x44;
    protected override byte WriteConfigCmd  => 0x04;
    protected override byte ReadPaletteCmd  => 0x49;
    protected override byte WritePaletteCmd => 0x09;
    protected override byte ReadMatrixCmd   => 0x41;
    protected override byte WriteMatrixCmd  => 0x01;
    protected override byte ReadPerKeyCmd   => 0x42;
    protected override byte WritePerKeyCmd  => 0x02;

    protected override Task<byte[]> ReadBlockAsync(byte readCmd, int arg, int size, CancellationToken ct)
        => _proto.ReadBlockAsync(readCmd, arg, size, ct);

    protected override Task WriteBlockAsync(byte writeCmd, int arg, byte[] data, CancellationToken ct)
        => _proto.WriteBlockAsync(writeCmd, arg, data, ct);

    protected override Task<byte[]> ReadModelAsync(CancellationToken ct)
        => _proto.ReadBlockAsync(0x05, 0, 14, ct: ct);   // 6-byte Psd (+ 4 more bytes boards append)

    /// <summary>Macros stream in 512-byte blocks, block number as argument.</summary>
    protected override async Task WriteMacrosAsync(byte[] image, CancellationToken ct)
    {
        int blocks = (image.Length + RadioMacroBlock - 1) / RadioMacroBlock;
        var slice = new byte[RadioMacroBlock];
        for (int b = 0; b < blocks; b++)
        {
            int off = b * RadioMacroBlock;
            int len = Math.Min(RadioMacroBlock, image.Length - off);
            Array.Clear(slice);
            Buffer.BlockCopy(image, off, slice, 0, len);
            await _proto.WriteBlockAsync(0x03, b, slice, ct);
        }
    }

    private const int RadioMacroBlock = 512;

    /// <summary>
    /// Battery via cmd 0x4A — the OEM driver reads it for the onboard
    /// profile, this family answers with the battery instead (percent in
    /// byte 0). Null when the board is asleep or the cable owns it.
    /// </summary>
    public override Task<int?> ReadBatteryAsync(CancellationToken ct = default)
        => _proto.ReadBatteryAsync(ct);
}
