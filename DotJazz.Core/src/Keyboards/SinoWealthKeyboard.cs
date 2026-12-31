using DotJazz.Core.Enums;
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
/// the model and refuses when the device answers something else, and the
/// registry probes the same command to pick the right class among same-id
/// siblings (see KeyboardRegistry.TryOpenAsync).
/// </summary>
public abstract class SinoWealthKeyboard : AjazzKeyboard
{
    public override CommunicationFormat CommunicationFormat => CommunicationFormat.SinoWealth;

    /// <summary>The 6 bytes the model command must answer (KB.ini "Psd").
    /// Known values (KB.ini via marcoslor/aula-keyboard-software, last two
    /// bytes discriminate the model; wireless unless noted): F87 Pro 01 0B
    /// (cable 00 A9), F87 00 8F, F75 00 CD (cable 00 E1), F99 00 A4 (cable
    /// 00 9A), F99 Pro 01 58, F108 01 BA, F65 01 AA, F65 Pro 03 15.</summary>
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
    /// the board (timeout) still proceeds — the board answered nothing that
    /// contradicts us — unless <paramref name="requireVerified"/> is set for
    /// the destructive matrix rewrite, which refuses to remap keys on a
    /// board whose model nobody confirmed.</summary>
    protected Task CheckModelAsync(CancellationToken ct) => CheckModelAsync(false, ct);

    protected async Task CheckModelAsync(bool requireVerified, CancellationToken ct)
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
            if (requireVerified)
                throw new IOException(
                    $"{Name} did not answer the model command, so its identity is unconfirmed — " +
                    "refusing to rewrite its key matrix (RGB and macros still go through).", ex);
            Console.WriteLine($"[{GetType().Name}] Model check failed ({ex.Message}) — proceeding anyway.");
        }
    }

    protected abstract Task<byte[]> ReadModelAsync(CancellationToken ct);

    /// <summary>Ask the model command so the registry can tell same-id
    /// siblings apart. A match marks the identity as verified, so the first
    /// write does not read it again; anything else leaves the check pending
    /// for CheckModelAsync's refusal logic at write time.</summary>
    public override async Task<ModelProbeResult> ProbeModelAsync(CancellationToken ct = default)
    {
        if (_modelChecked) return ModelProbeResult.Matched;
        byte[] psd;
        try
        {
            psd = await ReadModelAsync(ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Console.WriteLine($"[{GetType().Name}] Model probe: no answer ({ex.Message}) — identity unconfirmed.");
            return ModelProbeResult.Silent;
        }
        if (psd.Length >= 6 && psd.AsSpan(0, 6).SequenceEqual(ExpectedPsd))
        {
            _modelChecked = true;
            return ModelProbeResult.Matched;
        }
        Console.WriteLine($"[{GetType().Name}] Model probe: device answered " +
            $"{Convert.ToHexString(psd)} — not this model (expected {Convert.ToHexString(ExpectedPsd)}).");
        return ModelProbeResult.Mismatched;
    }

    // ── Block helpers (same numbers everywhere the families agree) ─────────
    protected Task<byte[]> ReadConfigAsync(CancellationToken ct)
        => ReadBlockAsync(ReadConfigCmd, 0, SinoWealthCommand.ConfigSize, ct: ct);
    protected Task WriteConfigAsync(byte[] cfg, CancellationToken ct)
        => WriteBlockAsync(WriteConfigCmd, 0, cfg, ct);

    protected Task<byte[]> ReadPaletteAsync(CancellationToken ct)
        => ReadBlockAsync(ReadPaletteCmd, 0, SinoWealthCommand.PaletteSize, ct: ct);
    protected Task WritePaletteAsync(byte[] palette, CancellationToken ct)
        => WriteBlockAsync(WritePaletteCmd, 0, palette, ct);

    // The matrix may arrive short — real boards declare 36 of 37 packets and
    // leave out the unused slot 126 plus the 5A A5 trailer (hardware-verified
    // on an F87 Pro). ApplyRemaps restores the trailer before write-back.
    protected Task<byte[]> ReadMatrixLayerAsync(int layer, CancellationToken ct)
        => ReadBlockAsync(ReadMatrixCmd, layer, SinoWealthCommand.MatrixSize, ct);
    protected Task WriteMatrixLayerAsync(int layer, byte[] matrix, CancellationToken ct)
        => WriteBlockAsync(WriteMatrixCmd, layer, matrix, ct);

    // Per-key colour block (colour group 0). Reads may arrive short of the
    // 5A A5 trailer on real boards (docs/sino-protocol.md).
    protected Task<byte[]> ReadPerKeyColorsAsync(int group, CancellationToken ct)
        => ReadBlockAsync(ReadPerKeyCmd, group, SinoWealthCommand.PerKeySize, ct);
    protected Task WritePerKeyColorsAsync(int group, byte[] block, CancellationToken ct)
        => WriteBlockAsync(WritePerKeyCmd, group, block, ct);

    // Wired and radio number the block commands differently (wired reads set
    // bit 7, radio reads set bit 6; matrix write is 0x03 wired but 0x01
    // radio) — the concrete transport maps them.
    protected abstract byte ReadConfigCmd  { get; }
    protected abstract byte WriteConfigCmd { get; }
    protected abstract byte ReadPaletteCmd { get; }
    protected abstract byte WritePaletteCmd{ get; }
    protected abstract byte ReadMatrixCmd  { get; }
    protected abstract byte WriteMatrixCmd { get; }
    protected abstract byte ReadPerKeyCmd  { get; }
    protected abstract byte WritePerKeyCmd { get; }

    // ── Features ────────────────────────────────────────────────────────────

    /// <summary>
    /// Read → validate → patch → seal → write the config block: the single
    /// path every system setting takes, mirroring the vendor (which also
    /// re-reads the config immediately before writing it). The model gate
    /// runs first: same shared USB id, same block layout guess.
    /// </summary>
    private async Task UpdateConfigAsync(Action<byte[]> patch, CancellationToken ct)
    {
        await CheckModelAsync(ct);
        var cfg = await ReadConfigAsync(ct);
        if (!SinoWealthCommand.ConfigLooksValid(cfg))
            throw new IOException("Keyboard returned an invalid config block — refusing to write it back.");
        patch(cfg);
        SinoWealthCommand.SealConfig(cfg);
        await WriteConfigAsync(cfg, ct);
    }

    /// <summary>System settings as the board currently has them.</summary>
    public readonly record struct SystemState(SleepTime Sleep, int Debounce, SystemMode Mode, bool WinLocked);

    /// <summary>
    /// Read the live system settings from the config block — the board is
    /// the source of truth here (Fn shortcuts change these behind any
    /// app's back). Unreadable fields keep the provided default.
    /// </summary>
    public async Task<SystemState> ReadSystemStateAsync(CancellationToken ct = default)
    {
        var cfg = await ReadConfigAsync(ct);
        if (!SinoWealthCommand.ConfigLooksValid(cfg))
            throw new IOException("Keyboard returned an invalid config block.");

        var units = cfg[SinoWealthCommand.CfgSleep];
        // 30-second units → the four studio steps, nearest first: the exact
        // values are 0/2/10/60, but Fn-shortcut or vendor-set values between
        // them must still render sensibly.
        var sleep = units switch
        {
            0 => SleepTime.Never,
            <= 6 => SleepTime.OneMinute,
            <= 35 => SleepTime.FiveMinutes,
            _ => SleepTime.ThirtyMinutes,
        };
        return new SystemState(
            sleep,
            Math.Min((int)cfg[SinoWealthCommand.CfgDebounce], 4),
            Enum.IsDefined((SystemMode)cfg[SinoWealthCommand.CfgSystemMode])
                ? (SystemMode)cfg[SinoWealthCommand.CfgSystemMode] : SystemMode.Windows,
            cfg[SinoWealthCommand.CfgWinLock] != 0);
    }

    /// <summary>Write every system field the studio owns in ONE
    /// read-modify-write of the config block.</summary>
    public Task WriteSystemSettingsAsync(
        SleepTime sleep, int debounce, SystemMode mode, bool winLocked,
        CancellationToken ct = default)
    {
        if (debounce is < 0 or > 4) throw new ArgumentOutOfRangeException(nameof(debounce));
        byte units = sleep switch
        {
            SleepTime.Never         => 0,
            SleepTime.OneMinute     => 2,
            SleepTime.FiveMinutes   => 10,
            SleepTime.ThirtyMinutes => 60,
            _ => 0,
        };
        return UpdateConfigAsync(cfg =>
        {
            cfg[SinoWealthCommand.CfgSleep] = units;
            cfg[SinoWealthCommand.CfgDebounce] = (byte)debounce;
            cfg[SinoWealthCommand.CfgSystemMode] = (byte)mode;
            cfg[SinoWealthCommand.CfgWinLock] = (byte)(winLocked ? 1 : 0);
        }, ct);
    }

    /// <summary>
    /// Factory reset (‡ unverified): the OEM app's reset button ends up
    /// writing FF FF over config bytes 0x38/0x39 (marcoslor's binary notes;
    /// a real board additionally showed 80 FF there). Destructive — UI must
    /// confirm first.
    /// </summary>
    public Task FactoryResetAsync(CancellationToken ct = default)
        => UpdateConfigAsync(cfg =>
        {
            cfg[SinoWealthCommand.CfgResetFlag] = 0xFF;
            cfg[SinoWealthCommand.CfgResetFlag + 1] = 0xFF;
        }, ct);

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

        // The vendor's apply order ends with the per-key planes (self-define
        // mode replaces the palette as the colour source).
        if (rgb.Effect == Effect.SelfDefine && rgb.PerKey is { } plane)
            await WritePerKeyColorsAsync(0, plane, ct);
    }

    // ── Self-define (per-key colours) ──────────────────────────────────────

    /// <summary>led index → packed 0xRRGGBB into the family's 384-byte
    /// three-plane block (public surface over SinoWealthCommand).</summary>
    public static byte[] BuildSelfDefinePlane(IReadOnlyDictionary<int, int> colors)
        => SinoWealthCommand.BuildPerKeyPlane(colors);

    /// <summary>The colours the board currently holds (black keys absent).
    /// A sleeping board throws; the paint state then stays as persisted.</summary>
    public async Task<Dictionary<int, int>> ReadSelfDefineColorsAsync(CancellationToken ct = default)
    {
        await CheckModelAsync(ct);
        var block = await ReadPerKeyColorsAsync(0, ct);
        return SinoWealthCommand.ParsePerKeyPlane(block);
    }

    public override async Task SendSinoKeyRemapAsync(
        KeyRemapTable table,
        IReadOnlyCollection<(int KeyIndex, byte OwnCode)>? cleared,
        CancellationToken ct = default)
    {
        // The remap rewrite is the destructive one (zeros = disabled keys):
        // it demands a VERIFIED model, not merely a contradicted one.
        await CheckModelAsync(requireVerified: true, ct);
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
