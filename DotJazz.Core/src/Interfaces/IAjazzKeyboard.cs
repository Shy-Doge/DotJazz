using DotJazz.Core.Enums;
using DotJazz.Core.Hid;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Utils;

namespace DotJazz.Core.Interfaces;

public interface IAjazzKeyboard : IAsyncDisposable
{
    // Identity
    ushort VendorId { get; }
    ushort ProductId { get; }
    ushort UsagePage { get; }
    ushort AuxUsagePage { get; }
    string Manufacturer { get; }
    string Name { get; }
    KeyboardKind Kind { get; }

    // Capabilities
    KeyboardFeatures Features { get; }
    CommunicationFormat CommunicationFormat { get; }
    ScreenInfo? Screen { get; }

    // Streams
    IHidStream? StreamAux { get; }
    void SetAuxStream(IHidStream aux);
    Task<IHidStream?> OpenAuxStreamAsync(IEnumerable<IHidDevice> candidates, CancellationToken ct = default);

    // IO
    Task WriteAsync(byte[] buf, CancellationToken ct = default);
    Task<int> ReadAsync(byte[] buf, CancellationToken ct = default);
    Task WriteRawAsync(byte[] buf, CancellationToken ct = default);
    Task<int> ReadInterruptAsync(byte[] buf, CancellationToken ct = default);
}