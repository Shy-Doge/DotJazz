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

public enum CommunicationFormat { Direct, Standard }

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
    public abstract int KeyboardSize { get; }
    public KeyboardKind Kind => new(GetType());

    /// <summary>Read a HID report into buf.</summary>
    public virtual Task<int> ReadAsync(byte[] buf, CancellationToken ct = default) => Stream.ReadAsync(buf, ct);

    /// <summary>Write delay needed by the keyboard.</summary>
    protected virtual int WriteDelay { get; } = 0; // default delay, milliseconds

    /// <summary>Write raw bytes directly via interrupt OUT (no feature report wrapping).</summary>
    public virtual Task WriteRawAsync(byte[] buf, CancellationToken ct = default) => (StreamAux ?? Stream).WriteAsync(buf, ct);

    public virtual Task<int> ReadInterruptAsync(byte[] buf, CancellationToken ct = default) => (StreamAux ?? Stream).ReadAsync(buf, ct);

    /// <summary>Screen resolution, or null if this keyboard has no screen.</summary>
    public virtual ScreenInfo? Screen => null;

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