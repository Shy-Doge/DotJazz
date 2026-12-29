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

        await using var proto = await StandardProtocol.BeginAsync(_keyboard, ct);
        await proto.CmdAsync(RgbCommand.PreHeader, byte9: 0x01, ct: ct);
        await proto.WriteAsync(RgbCommand.BuildPayload(rgb), ct);
    }

    public async Task SendResponseLevelAsync(ResponseLevel level, SleepTime sleep, CancellationToken ct = default)
    {
        if (!_keyboard.Features.HasFlag(KeyboardFeatures.ResponseLevel))
            throw new NotSupportedException($"No ResponseLevel implementation for {_keyboard.Kind.Type.Name}");

        if (_keyboard.UseCategoryProtocol)
        {
            await _keyboard.SendCategorySystemAsync(level, sleep, ct);
            return;
        }

        // Sleep and ResponseLevel share command 0x17 and the same payload register,
        // so they're always sent together in one packet — see ResponseLevelCommand.
        await using var proto = await StandardProtocol.BeginAsync(_keyboard, ct);
        await proto.CmdAsync(ResponseLevelCommand.CmdByte,
            byte9: ResponseLevelCommand.CmdByte9,
            byte3: ResponseLevelCommand.CmdByte3,
            ct: ct);
        await proto.WriteAsync(ResponseLevelCommand.BuildPayload(level, sleep), ct);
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

        await using var proto = await StandardProtocol.BeginAsync(_keyboard, ct);
        await proto.CmdAsync(TimeSyncCommand.PreHeader, byte9: 0x01, ct: ct);
        await proto.WriteAsync(TimeSyncCommand.BuildPayload(localTime), ct);
    }

    public async Task SendKeyRemapAsync(KeyRemapTable table, CancellationToken ct = default)
        => await SendKeyRemapAsync(table, null, ct);

    /// <param name="cleared">Keys restored to default since the last push,
    /// with each key's OWN hid code (the radio restores by re-assigning the
    /// key to itself). Ignored on the wired full-table dump, where the
    /// table says everything.</param>
    public async Task SendKeyRemapAsync(KeyRemapTable table,
        IReadOnlyCollection<(int KeyIndex, byte OwnCode)>? cleared, CancellationToken ct = default)
    {
        if (!_keyboard.Features.HasFlag(KeyboardFeatures.KeyRemap))
            throw new NotSupportedException($"No KeyRemap implementation for {_keyboard.Kind.Type.Name}");

        if (_keyboard.UseCategoryProtocol)
        {
            foreach (var (keyIndex, code) in table.Remapped())
                await _keyboard.SendCategoryKeyRemapAsync(keyIndex, 0, code, ct);
            foreach (var (keyIndex, ownCode) in cleared ?? Array.Empty<(int, byte)>())
                await _keyboard.SendCategoryKeyRemapAsync(keyIndex, 0, ownCode, ct);
            return;
        }

        await using var proto = await StandardProtocol.BeginAsync(_keyboard, ct);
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

    public async Task SendGifAsync(List<(byte[] Pixels, int DelayMs)> frames, CancellationToken ct = default, IProgress<double>? progress = null)
    {
        var screen = _keyboard.Screen
                     ?? throw new NotSupportedException($"{_keyboard.Name} has no screen.");

        if (!_keyboard.Features.HasFlag(KeyboardFeatures.GifUpload))
            throw new NotSupportedException($"GIF upload not supported for {_keyboard.Kind.Type.Name}");

        var (payload, chunkCount) = GifUploadCommand.BuildPayload(frames, screen);

        await using var proto = await StandardProtocol.BeginAsync(_keyboard, ct);

        // IMAGE_CFG — unique framing, doesn't fit standard Cmd()
        await _keyboard.WriteAsync(GifUploadCommand.BuildImageCfgCmd(chunkCount), ct);
        try { await _keyboard.ReadAsync(new byte[65], ct); } catch { }

        // Data chunks use WriteRaw/ReadInterrupt, not the standard Write/Read
        for (int p = 0; p < chunkCount && !ct.IsCancellationRequested; p++)
        {
            var chunk = new byte[GifUploadCommand.ChunkSize];
            Buffer.BlockCopy(payload, p * GifUploadCommand.ChunkSize, chunk, 0, GifUploadCommand.ChunkSize);
            await _keyboard.WriteRawAsync(chunk, ct);
            try { await _keyboard.ReadInterruptAsync(new byte[64], ct); } catch { }
            progress?.Report((p + 1) / (double)chunkCount);
        }

        await proto.SaveAsync(ct);
        // No Finish — do NOT send 04 F0, breaks persistence
    }
}