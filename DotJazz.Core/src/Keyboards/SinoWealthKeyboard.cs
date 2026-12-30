using DotJazz.Core.Hid;
using DotJazz.Core.Reports;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Keyboards;

/// <summary>
/// Shared logic for the SinoWealth "010C" family (AULA F65–F108, LEOBOG,
/// some Redragon/Kreo/Portronics — all BYK916-class SH68F MCUs). Same
/// blocks on every connection (config, palette, matrix, macros), so the
/// feature implementations live here; the concrete models supply the
/// transport (wired 520-byte feature reports vs 20-byte radio frames) and
/// the identity.
///
/// This family has no session: no START/SAVE/FINISH, no commit — the
/// firmware stores each block the moment it fully arrives. The vendor
/// applies changes in the order matrix → macros → config → palette, and
/// re-reads the config right before writing it (never write a stale one).
///
/// Unlike the Ajazz models, several keyboards share one VID:PID — the
/// family tells models apart by the 6-byte answer to the model command
/// (KB.ini's "Psd"). We mirror that: the first write of a session reads
/// the model and loudly warns when the device answers something else.
/// </summary>
public abstract class SinoWealthKeyboard : AjazzKeyboard
{
    public override CommunicationFormat CommunicationFormat => CommunicationFormat.SinoWealth;

    /// <summary>The 6 bytes the model command must answer (KB.ini "Psd").</summary>
    protected abstract byte[] ExpectedPsd { get; }

    protected SinoWealthKeyboard(IHidStream stream) : base(stream) { }

    // ── Transport (implemented per connection) ─────────────────────────────
    protected abstract Task<byte[]> ReadBlockAsync(byte readCmd, int arg, int size, CancellationToken ct);
    protected abstract Task WriteBlockAsync(byte writeCmd, int arg, byte[] data, CancellationToken ct);

    // ── Model identity ─────────────────────────────────────────────────────
    private bool _modelChecked;

    /// <summary>Read the model bytes before the first write. Wired: 0x82
    /// arg 1; radio: 0x05. The 6-byte answer is the KB.ini Psd (fw bytes +
    /// the two model id bytes).
    ///
    /// A MISMATCH REFUSES WRITES: several AULA models share one VID:PID and
    /// differ only here, so writing F99 blocks to an F87 that answered with
    /// its own Psd could corrupt settings the block layouts disagree on.
    /// Only success is cached — a failed or inconclusive check runs again
    /// before the next write attempt. A check that merely could not talk to
    /// the board (timeout) still proceeds: the board answered nothing that
    /// contradicts us, and the per-write replies catch a deaf device.</summary>
    protected async Task CheckModelAsync(CancellationToken ct)
    {
        if (_modelChecked) return;
        try
        {
            var psd = await ReadModelAsync(ct);
            if (psd.Length < 6 || !psd.AsSpan(0, 6).SequenceEqual(ExpectedPsd))
                throw new InvalidOperationException(
                    $"Model check: the device answered {Convert.ToHexString(psd)} " +
                    $"but {Name} expects {Convert.ToHexString(ExpectedPsd)} — refusing to write " +
                    "(this USB id is shared by several AULA models; add the real Psd " +
                    "to the registry if this board is a new variant).");
            _modelChecked = true;
        }
        catch (InvalidOperationException) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.WriteLine($"[{GetType().Name}] Model check failed ({ex.Message}) — proceeding anyway.");
        }
    }

    protected abstract Task<byte[]> ReadModelAsync(CancellationToken ct);

    // ── Block helpers (same numbers everywhere the families agree) ─────────
    protected Task<byte[]> ReadConfigAsync(CancellationToken ct)
        => ReadBlockAsync(ReadConfigCmd, 0, SinoWealthCommand.ConfigSize, ct);
    protected Task WriteConfigAsync(byte[] cfg, CancellationToken ct)
        => WriteBlockAsync(WriteConfigCmd, 0, cfg, ct);

    protected Task<byte[]> ReadPaletteAsync(CancellationToken ct)
        => ReadBlockAsync(ReadPaletteCmd, 0, SinoWealthCommand.PaletteSize, ct);
    protected Task WritePaletteAsync(byte[] palette, CancellationToken ct)
        => WriteBlockAsync(WritePaletteCmd, 0, palette, ct);

    protected Task<byte[]> ReadMatrixLayerAsync(int layer, CancellationToken ct)
        => ReadBlockAsync(ReadMatrixCmd, layer, SinoWealthCommand.MatrixSize, ct);
    protected Task WriteMatrixLayerAsync(int layer, byte[] matrix, CancellationToken ct)
        => WriteBlockAsync(WriteMatrixCmd, layer, matrix, ct);

    // Wired and radio number the block commands differently (wired reads set
    // bit 7, radio reads set bit 6; matrix write is 0x03 wired but 0x01
    // radio) — the concrete transport maps them.
    protected abstract byte ReadConfigCmd  { get; }
    protected abstract byte WriteConfigCmd { get; }
    protected abstract byte ReadPaletteCmd { get; }
    protected abstract byte WritePaletteCmd{ get; }
    protected abstract byte ReadMatrixCmd  { get; }
    protected abstract byte WriteMatrixCmd { get; }

    // ── Features ────────────────────────────────────────────────────────────
    public override async Task SendSinoRgbAsync(RgbConfig rgb, CancellationToken ct = default)
    {
        await CheckModelAsync(ct);

        var cfg = await ReadConfigAsync(ct);
        if (!SinoWealthCommand.ConfigLooksValid(cfg))
            throw new IOException("Keyboard returned an invalid config block — refusing to write it back.");
        var palette = await ReadPaletteAsync(ct);

        SinoWealthCommand.ApplyRgb(cfg, palette, rgb);
        SinoWealthCommand.SealConfig(cfg);
        SinoWealthCommand.SealPalette(palette);

        await WriteConfigAsync(cfg, ct);
        await WritePaletteAsync(palette, ct);
    }

    public override async Task SendSinoKeyRemapAsync(
        KeyRemapTable table,
        IReadOnlyCollection<(int KeyIndex, byte OwnCode)>? cleared,
        CancellationToken ct = default)
    {
        await CheckModelAsync(ct);
        var layer = await ReadMatrixLayerAsync(0, ct);
        SinoWealthCommand.ApplyRemaps(layer, table, cleared);
        await WriteMatrixLayerAsync(0, layer, ct);
    }

    public override async Task SendSinoMacrosAsync(
        IReadOnlyList<KeyboardMacro?> macros,
        CancellationToken ct = default)
    {
        await CheckModelAsync(ct);
        await WriteMacrosAsync(SinoWealthCommand.BuildMacroImage(macros), ct);
    }

    /// <summary>Wired sends the image in one block; the radio streams it in
    /// 512-byte blocks with the block number as argument.</summary>
    protected abstract Task WriteMacrosAsync(byte[] image, CancellationToken ct);
}
