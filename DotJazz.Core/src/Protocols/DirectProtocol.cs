using DotJazz.Core.Enums;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Reports;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Protocols;

/// <summary>
/// Direct protocol — used by keyboards that manage their own framing
/// without the standard BEGIN/ACK/CMD/ACK/DATA/END sequence.
/// Probably used by all that are Non-LCD.
/// </summary>
internal sealed class DirectProtocol
{
    private readonly AjazzKeyboard _keyboard;

    private DirectProtocol(AjazzKeyboard keyboard) => _keyboard = keyboard;

    internal static DirectProtocol For(AjazzKeyboard keyboard) => new(keyboard);

    internal Task SendRgbAsync(RgbConfig rgb, CancellationToken ct = default)
        => _keyboard.WriteAsync(RgbCommand.BuildDirectPayload(rgb), ct);

    // Stub — implement when Direct protocol for these is confirmed from captures
    internal Task SendResponseLevelAsync(ResponseLevel level, CancellationToken ct = default) =>
        throw new NotImplementedException("Direct ResponseLevel not yet confirmed.");

    internal Task SendTimeSyncAsync(DateTime localTime, CancellationToken ct = default) =>
        throw new NotImplementedException("Direct TimeSync not yet confirmed.");

    internal Task SendSleepTimerAsync(SleepTime sleep, CancellationToken ct = default) =>
        throw new NotImplementedException("Direct SleepTimer not yet confirmed.");

    internal Task SendKeyRemapAsync(KeyRemapTable table, CancellationToken ct = default) =>
        throw new NotImplementedException("Direct KeyRemap not yet confirmed.");
}