using DotJazz.Core.Enums;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Protocols;
using DotJazz.Core.Reports;

namespace DotJazz.Core.Utils;

public sealed class KeyboardCommands
{
    private readonly AjazzKeyboard _keyboard;

    private KeyboardCommands(AjazzKeyboard keyboard) => _keyboard = keyboard;

    public static KeyboardCommands For(AjazzKeyboard keyboard) => new(keyboard);

    public async Task SendRgbAsync(RgbConfig rgb, CancellationToken ct = default)
    {
        if (!_keyboard.Features.HasFlag(KeyboardFeatures.Rgb))
            throw new NotSupportedException($"No RGB implementation for {_keyboard.Kind.Type.Name}");

        // The SinoWealth family has no session at all — read-modify-write
        // whole config/palette blocks, each block committed on arrival.
        if (_keyboard.CommunicationFormat == CommunicationFormat.SinoWealth)
        {
            await _keyboard.SendSinoRgbAsync(rgb, ct);
            return;
        }

        // On the 2.4 G dongle every setting rides the vendor category
        // protocol instead — one echo-synchronized frame, exactly what the
        // driver's per-page pushers send. (The driver's bare 0F "save"
        // frame belongs to a separate global-apply dispatch, not to these
        // actions; sending it per-action reboots the board.)
        if (_keyboard.UseCategoryProtocol)
        {
            await _keyboard.SendCategoryRgbAsync(rgb, ct);
            return;
        }

        if (_keyboard.CommunicationFormat == CommunicationFormat.Direct)
        {
            await _keyboard.WriteAsync(RgbCommand.BuildDirectPayload(rgb), ct);
            return;
        }

        var proto = await StandardProtocol.BeginAsync(_keyboard, ct);
        await proto.CmdAsync(RgbCommand.PreHeader, byte9: 0x01, ct: ct);
        await proto.WriteAsync(RgbCommand.BuildPayload(rgb), ct);
        await proto.SaveAsync(ct);
    }

    public async Task SendResponseLevelAsync(
        ResponseLevel level, SleepTime sleep,
        bool disableAltTab = false, bool disableAltF4 = false,
        bool disableWin = false, bool fnToggle = false,
        CancellationToken ct = default)
    {
        if (!_keyboard.Features.HasFlag(KeyboardFeatures.ResponseLevel))
            throw new NotSupportedException($"No ResponseLevel implementation for {_keyboard.Kind.Type.Name}");

        if (_keyboard.UseCategoryProtocol)
        {
            await _keyboard.SendCategorySystemAsync(
                level, sleep, disableAltTab, disableAltF4, disableWin, fnToggle, ct);
            return;
        }

        // Sleep and ResponseLevel share command 0x17 and the same payload register,
        // so they're always sent together in one packet — see ResponseLevelCommand.
        var proto = await StandardProtocol.BeginAsync(_keyboard, ct);
        await proto.CmdAsync(ResponseLevelCommand.CmdByte,
            byte9: ResponseLevelCommand.CmdByte9,
            byte3: ResponseLevelCommand.CmdByte3,
            ct: ct);
        await proto.WriteAsync(ResponseLevelCommand.BuildPayload(
            level, sleep, disableAltTab, disableAltF4, disableWin, fnToggle), ct);
        await proto.SaveAsync(ct);
    }

    public async Task SendTimeSyncAsync(DateTime localTime, CancellationToken ct = default)
    {
        if (!_keyboard.Features.HasFlag(KeyboardFeatures.TimeSync))
            throw new NotSupportedException($"Time sync not supported for {_keyboard.Kind.Type.Name}");

        if (_keyboard.UseCategoryProtocol)
        {
            await _keyboard.SendCategoryTimeSyncAsync(localTime, ct);
            return;
        }

        var proto = await StandardProtocol.BeginAsync(_keyboard, ct);
        await proto.CmdAsync(TimeSyncCommand.PreHeader, byte9: 0x01, ct: ct);
        await proto.WriteAsync(TimeSyncCommand.BuildPayload(localTime), ct);
        await proto.SaveAsync(ct);
    }

    public async Task SendKeyRemapAsync(KeyRemapTable table, CancellationToken ct = default)
        => await SendKeyRemapAsync(table, null, ct);

    /// <param name="cleared">Keys restored to default since the last push,
    /// with each key's OWN hid code (the radio restores by re-assigning the
    /// key to itself, and so does the SinoWealth matrix — all-zero there
    /// DISABLES a key). Ignored on the wired full-table dump, where the
    /// table says everything.</param>
    public async Task SendKeyRemapAsync(KeyRemapTable table,
        IReadOnlyCollection<(int KeyIndex, byte OwnCode)>? cleared, CancellationToken ct = default)
    {
        if (!_keyboard.Features.HasFlag(KeyboardFeatures.KeyRemap))
            throw new NotSupportedException($"No KeyRemap implementation for {_keyboard.Kind.Type.Name}");

        if (_keyboard.CommunicationFormat == CommunicationFormat.SinoWealth)
        {
            // Read-modify-write of the layer-0 matrix: the table's records
            // are re-encoded into the family's 4-byte records, cleared keys
            // get their identity record back (zeros would DISABLE a key here).
            await _keyboard.SendSinoKeyRemapAsync(table, cleared, ct);
            return;
        }

        if (_keyboard.UseCategoryProtocol)
        {
            foreach (var (keyIndex, page, b1, b2, b3) in table.Entries())
                await _keyboard.SendCategoryKeyAssignAsync(keyIndex, page, b1, b2, b3, ct);
            foreach (var (keyIndex, ownCode) in cleared ?? Array.Empty<(int, byte)>())
                await _keyboard.SendCategoryKeyAssignAsync(keyIndex, 0x02, 0, ownCode, 0, ct);
            return;
        }

        var proto = await StandardProtocol.BeginAsync(_keyboard, ct);
        await proto.CmdAsync(RemapKeyCommand.CmdByte, byte9: RemapKeyCommand.CmdByte9, ct: ct);

        foreach (var pkt in table.BuildPackets())
        {
            var buf = new byte[65];
            Buffer.BlockCopy(pkt, 0, buf, 1, 64);
            await proto.WriteAsync(buf, ct);
        }

        await proto.WriteAsync(RemapKeyCommand.BuildTerminator(), ct);
        await proto.SaveAsync(ct);
        await proto.FinishAsync(ct);
    }

    /// <summary>
    /// Replace the keyboard's ENTIRE macro table (the firmware can't read
    /// macros back — the studio shadows what it wrote, and every save
    /// re-streams the whole image). Wired and radio send the same flash
    /// image, framed differently: the cable wraps 64-byte pages in a
    /// 04 19 begin + 04 15 page-count session closed by 04 02 (no 04 18,
    /// no 04 F0 — exactly the vendor's sequence, its begin step is what
    /// erases the stored macros), the radio slices it into echo-synchronized
    /// 09 1C chunk frames.
    /// </summary>
    public async Task SendMacrosAsync(IReadOnlyList<KeyboardMacro?> macros, CancellationToken ct = default)
    {
        if (!_keyboard.Features.HasFlag(KeyboardFeatures.Macros))
            throw new NotSupportedException($"No macro implementation for {_keyboard.Kind.Type.Name}");

        // SinoWealth: its own image format (names included), whole block —
        // the concrete transport chunks it (radio) or not (wired).
        if (_keyboard.CommunicationFormat == CommunicationFormat.SinoWealth)
        {
            await _keyboard.SendSinoMacrosAsync(macros, ct);
            return;
        }

        if (_keyboard.UseCategoryProtocol)
        {
            var (image, dataLen) = MacroImageCommand.Build(macros, MacroImageCommand.RadioBlockSize);
            int block = MacroImageCommand.RadioBlockSize;
            int chunks = image.Length / block;
            var slice = new byte[block];
            for (int i = 0; i < chunks; i++)
            {
                Buffer.BlockCopy(image, i * block, slice, 0, block);
                // The final chunk declares only the real data bytes it
                // holds (0 when the data ended exactly on a boundary).
                int declared = i == chunks - 1 ? dataLen % block : block;
                await _keyboard.SendCategoryMacroChunkAsync(i, declared, slice, ct);
            }
            return;
        }

        var img = MacroImageCommand.Build(macros, MacroImageCommand.WiredBlockSize);
        int pages = img.Bytes.Length / MacroImageCommand.WiredBlockSize;

        await _keyboard.WriteAsync(StandardProtocol.ControlMsg(0x19), ct);   // MACRO_BEGIN (erases)
        await MacroAckAsync("begin", ct);
        var hdr = StandardProtocol.ControlMsg(0x15);                          // MACRO_DATA + count
        hdr[9]  = (byte)pages;
        hdr[10] = (byte)(pages >> 8);
        await _keyboard.WriteAsync(hdr, ct);
        await MacroAckAsync("page count", ct);

        await Task.Delay(30, ct);           // vendor pacing around the pages
        var buf = new byte[65];
        for (int p = 0; p < pages; p++)
        {
            Buffer.BlockCopy(img.Bytes, p * 64, buf, 1, 64);
            await _keyboard.WriteAsync(buf, ct);
        }
        await Task.Delay(30, ct);

        await _keyboard.WriteAsync(StandardProtocol.ControlMsg(0x02), ct);    // SAVE
        await MacroAckAsync("save", ct);
    }

    /// <summary>
    /// Wait for the macro session's per-step acknowledgement. A missing reply
    /// throws — the flash image is erased before the pages arrive, so writing
    /// on without confirmation could leave the board with a truncated table
    /// that every caller still believes was saved. Cancellation propagates.
    /// </summary>
    private async Task MacroAckAsync(string what, CancellationToken ct)
    {
        var ack = new byte[65];
        int n;
        try
        {
            n = await _keyboard.ReadAsync(ack, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            n = 0;   // read timeout — treated as "no reply" below
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new DeviceUnresponsiveException(
                $"{_keyboard.Name} did not answer the macro {what} acknowledgement.", ex);
        }
        if (n <= 0)
            throw new DeviceUnresponsiveException(
                $"{_keyboard.Name} did not acknowledge the macro {what} (no reply).");
    }

    public async Task SendGifAsync(List<(byte[] Pixels, int DelayMs)> frames, CancellationToken ct = default, IProgress<double>? progress = null)
    {
        var screen = _keyboard.Screen
                     ?? throw new NotSupportedException($"{_keyboard.Name} has no screen.");

        if (!_keyboard.Features.HasFlag(KeyboardFeatures.GifUpload))
            throw new NotSupportedException($"GIF upload not supported for {_keyboard.Kind.Type.Name}");

        var (payload, chunkCount) = GifUploadCommand.BuildPayload(frames, screen);

        var proto = await StandardProtocol.BeginAsync(_keyboard, ct);

        // IMAGE_CFG — unique framing, doesn't fit standard Cmd()
        await _keyboard.WriteAsync(GifUploadCommand.BuildImageCfgCmd(chunkCount), ct);
        await RequireReplyAsync("image configuration", ct);

        // Data chunks use WriteRaw/ReadInterrupt, not the standard Write/Read.
        // Each chunk must be answered before the next is sent (the firmware's
        // flow control); a dropped reply aborts the upload rather than letting
        // it "succeed" with frames the board never stored.
        for (int p = 0; p < chunkCount && !ct.IsCancellationRequested; p++)
        {
            var chunk = new byte[GifUploadCommand.ChunkSize];
            Buffer.BlockCopy(payload, p * GifUploadCommand.ChunkSize, chunk, 0, GifUploadCommand.ChunkSize);
            await _keyboard.WriteRawAsync(chunk, ct);
            await RequireReplyAsync($"chunk {p + 1}/{chunkCount}", ct, interrupt: true);
            progress?.Report((p + 1) / (double)chunkCount);
        }

        // The chunk loop exits early on cancel — do not SAVE a half-written
        // image then (the old code did, committing garbage frames).
        ct.ThrowIfCancellationRequested();
        await proto.SaveAsync(ct);
        // No Finish — do NOT send 04 F0, breaks persistence
    }

    /// <summary>
    /// Read one report on the channel the GIF session answers with; a timeout
    /// or stream error becomes DeviceUnresponsiveException (cancellation
    /// propagates). See MacroAckAsync for why missing replies must fail loud.
    /// </summary>
    private async Task RequireReplyAsync(string what, CancellationToken ct, bool interrupt = false)
    {
        // Buffer length must match the channel's report size (64 interrupt,
        // 65 feature — first byte is the report ID).
        var buf = new byte[interrupt ? 64 : 65];
        // Two windows before declaring the board dead: a flash write can
        // answer after the first ReadTimeout elapses (the old lenient loop
        // tolerated exactly that by swallowing the timeout and reading the
        // late reply on the next chunk).
        for (int attempt = 0; attempt < 2; attempt++)
        {
            int n;
            try
            {
                n = interrupt ? await _keyboard.ReadInterruptAsync(buf, ct)
                              : await _keyboard.ReadAsync(buf, ct);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                n = 0;   // read timeout — maybe just a slow flash write
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new DeviceUnresponsiveException(
                    $"{_keyboard.Name} did not answer the {what} (GIF upload).", ex);
            }
            if (n > 0) return;
        }
        throw new DeviceUnresponsiveException(
            $"{_keyboard.Name} did not acknowledge the {what} (GIF upload, no reply).");
    }
}