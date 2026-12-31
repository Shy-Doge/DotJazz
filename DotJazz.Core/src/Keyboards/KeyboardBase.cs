using DotJazz.Core.Enums;
using DotJazz.Core.Hid;
using DotJazz.Core.Interfaces;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Keyboards;

/// <summary>
/// Identifies a keyboard type by its concrete C# type.
/// </summary>
public readonly struct KeyboardKind : IEquatable<KeyboardKind>
{
    public Type Type { get; }
    public KeyboardKind(Type t) => Type = t;
    public bool Equals(KeyboardKind other) => Type == other.Type;
    public override bool Equals(object? obj) => obj is KeyboardKind k && Equals(k);
    public override int GetHashCode() => Type.GetHashCode();
    public static bool operator ==(KeyboardKind a, KeyboardKind b) => a.Equals(b);
    public static bool operator !=(KeyboardKind a, KeyboardKind b) => !a.Equals(b);
}

public enum CommunicationFormat { Direct, Standard, SinoWealth }

/// <summary>Outcome of the optional wire-level identity probe
/// (AjazzKeyboard.ProbeModelAsync) used to disambiguate models that share
/// a USB id — see KeyboardRegistry.TryOpenAsync.</summary>
public enum ModelProbeResult
{
    /// <summary>This model family has no model command (unique USB ids).</summary>
    NotSupported,
    /// <summary>The board confirmed this exact model.</summary>
    Matched,
    /// <summary>The board answered — with a different model's identity.</summary>
    Mismatched,
    /// <summary>The board answered nothing (asleep, or the cable owns it).</summary>
    Silent,
}

/// <summary>
/// Base class for all supported keyboards.
/// </summary>
public abstract class AjazzKeyboard : IAjazzKeyboard
{
    protected IHidStream Stream { get; }
    public IHidStream? StreamAux { get; private set; }
    public abstract ushort VendorId { get; }
    public abstract ushort ProductId { get; }
    public abstract ushort UsagePage { get; }
    public virtual ushort AuxUsagePage { get; } = 0;
    public abstract KeyboardFeatures Features { get; }
    public abstract CommunicationFormat CommunicationFormat { get; }
    public abstract string Manufacturer { get; }
    public abstract string Name { get; }

    /// <summary>Substring the HID product string is matched against (case
    /// insensitive) — display Name by default, but devices often report
    /// something else entirely over the radio (the AK980 2.4 G dongle says
    /// "AJAZZ AK980 PRO 2.4G", not our "AK980 Pro (Wireless)").</summary>
    public virtual string? ProductNameMatch => null;

    public abstract int KeyboardSize { get; }
    public KeyboardKind Kind => new(GetType());

    /// <summary>
    /// Wire-level identity probe for models that SHARE a USB id (the SinoWealth
    /// line): read the model command so the registry can pick the right class
    /// instead of relying on enumeration order. Families with unique ids
    /// return NotSupported and are selected exactly as before, traffic-free.
    /// Implementations must not throw on a silent board — return Silent.
    /// </summary>
    public virtual Task<ModelProbeResult> ProbeModelAsync(CancellationToken ct = default)
        => Task.FromResult(ModelProbeResult.NotSupported);

    /// <summary>Read a HID report into buf.</summary>
    public virtual Task<int> ReadAsync(byte[] buf, CancellationToken ct = default) => Stream.ReadAsync(buf, ct);

    /// <summary>Write delay needed by the keyboard.</summary>
    protected virtual int WriteDelay { get; } = 0; // default delay, milliseconds

    /// <summary>Write raw bytes directly via interrupt OUT (no feature report wrapping).</summary>
    public virtual Task WriteRawAsync(byte[] buf, CancellationToken ct = default) => (StreamAux ?? Stream).WriteAsync(buf, ct);

    public virtual Task<int> ReadInterruptAsync(byte[] buf, CancellationToken ct = default) => (StreamAux ?? Stream).ReadAsync(buf, ct);

    /// <summary>Screen resolution, or null if this keyboard has no screen.</summary>
    public virtual ScreenInfo? Screen => null;

    /// <summary>
    /// Query the battery level (1..100 %), or null when the model has no
    /// battery or doesn't answer. Only meaningful wireless; wired boards
    /// charge, so the vendor app doesn't even ask.
    /// </summary>
    public virtual Task<int?> ReadBatteryAsync(CancellationToken ct = default)
        => Task.FromResult<int?>(null);

    /// <summary>
    /// True when this connection must use the vendor's 2.4 G "category"
    /// frames for settings (RGB, time sync, system) instead of the wired
    /// 04-protocol — see CategoryCommand. KeyboardCommands routes there.
    /// </summary>
    public virtual bool UseCategoryProtocol => false;

    /// <summary>
    /// One category transaction, mirroring FUN_0044f5f0: write the frame
    /// once, then read reports until the firmware echoes the command bytes
    /// back (reply[0..2] == frame[1..3]). The vendor NEVER sends the next
    /// command before this echo arrives — the firmware serializes its
    /// command queue on it, and a burst of unsynchronized frames trips a
    /// watchdog reset (board reboots to factory). Bounded so a sleeping
    /// keyboard can't stall the UI.
    ///
    /// A missing echo throws DeviceUnresponsiveException: the echo is the
    /// only confirmation the dongle took the frame, and swallowing it let
    /// callers report success while the keyboard (asleep) had applied
    /// nothing. Cancellation of the caller's token propagates.
    /// </summary>
    protected async Task SendCategoryAsync(byte[] frame, CancellationToken ct = default)
    {
        await WriteAsync(frame, ct);
        using var echo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        echo.CancelAfter(300);
        var reply = new byte[65];
        try
        {
            while (true)
            {
                int n = await ReadAsync(reply, echo.Token);
                if (n <= 0)
                    throw new DeviceUnresponsiveException(
                        $"{Name} did not echo the command (no reply).");
                if (reply[0] == frame[1] && reply[1] == frame[2] && reply[2] == frame[3])
                    break;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DeviceUnresponsiveException(
                $"{Name} did not echo the command within 300 ms (keyboard asleep or dongle gone).");
        }
    }

    public virtual Task SendCategoryRgbAsync(RgbConfig rgb, CancellationToken ct = default)
        => SendCategoryAsync(Reports.CategoryCommand.BuildRgb(rgb), ct);

    public virtual Task SendCategoryTimeSyncAsync(DateTime now, CancellationToken ct = default)
        => SendCategoryAsync(Reports.CategoryCommand.BuildTimeSync(now), ct);

    public virtual Task SendCategorySystemAsync(
        ResponseLevel level, SleepTime sleep,
        bool disableAltTab = false, bool disableAltF4 = false,
        bool disableWin = false, bool fnToggle = false,
        CancellationToken ct = default)
        => SendCategoryAsync(Reports.CategoryCommand.BuildSystem(
            level, sleep, disableAltTab, disableAltF4, disableWin, fnToggle), ct);

    /// <summary>Per-key assignment record (keymap table entry) for one
    /// light_index: type 02 key [mods, code] or 06 macro [slot, mode,
    /// count] — see CategoryCommand.BuildKeyAssign.</summary>
    public virtual Task SendCategoryKeyAssignAsync(int lightIndex, byte type, byte b5, byte b6, byte b7, CancellationToken ct = default)
        => SendCategoryAsync(Reports.CategoryCommand.BuildKeyAssign(lightIndex, type, b5, b6, b7), ct);

    /// <summary>One 28-byte chunk of the macro flash image (the whole
    /// table is re-streamed on every change; dataBytes < 28 only on the
    /// final chunk).</summary>
    public virtual Task SendCategoryMacroChunkAsync(int chunkIndex, int dataBytes, byte[] data, CancellationToken ct = default)
        => SendCategoryAsync(Reports.CategoryCommand.BuildMacroChunk(chunkIndex, dataBytes, data), ct);

    /// <summary>Global "save to flash" (category 0x0F): the driver sends it
    /// from its apply-all dispatch after a batch of settings pages, never
    /// after a single page push. Per-action sends reboot the board, so the
    /// studio currently does not use this.</summary>
    public virtual Task SendCategoryCommitAsync(CancellationToken ct = default)
        => SendCategoryAsync(Reports.CategoryCommand.BuildCommit(), ct);

    // ── SinoWealth ("010C" family) block commands ─────────────────────────
    // These bypass the 04-session entirely (there is no session in that
    // family): the implementations in SinoWealthKeyboard read-modify-write
    // whole blocks (config + palette, matrix, macro image) — see there.

    public virtual Task SendSinoRgbAsync(RgbConfig rgb, CancellationToken ct = default)
        => throw new NotSupportedException($"No SinoWealth RGB implementation for {Kind.Type.Name}");

    public virtual Task SendSinoKeyRemapAsync(KeyRemapTable table,
        IReadOnlyCollection<(int KeyIndex, byte OwnCode)>? cleared, CancellationToken ct = default)
        => throw new NotSupportedException($"No SinoWealth KeyRemap implementation for {Kind.Type.Name}");

    public virtual Task SendSinoMacrosAsync(IReadOnlyList<KeyboardMacro?> macros, CancellationToken ct = default)
        => throw new NotSupportedException($"No SinoWealth macro implementation for {Kind.Type.Name}");

    protected AjazzKeyboard(IHidStream stream)
    {
        Stream = stream;
    }

    public void SetAuxStream(IHidStream aux) => StreamAux = aux;

    /// <summary>
    /// Override to find and open an auxiliary HID stream for this keyboard.
    /// Called by KeyboardRegistry after the main stream is opened.
    /// </summary>
    public virtual Task<IHidStream?> OpenAuxStreamAsync(IEnumerable<IHidDevice> candidates, CancellationToken ct = default)
        => Task.FromResult<IHidStream?>(null);

    /// <summary>Write a raw HID report (65 bytes, first byte is report ID / padding).</summary>
    public virtual async Task WriteAsync(byte[] buf, CancellationToken ct = default)
    {
        await Stream.WriteAsync(buf, ct);
        if (WriteDelay > 0)
            await Task.Delay(WriteDelay, ct);
    }

    public async ValueTask DisposeAsync()
    {
        await Stream.DisposeAsync();
        if (StreamAux is not null)
            await StreamAux.DisposeAsync();
    }
}