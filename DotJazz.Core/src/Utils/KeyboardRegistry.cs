using System.Reflection;
using DotJazz.Core.Hid;
using DotJazz.Core.Keyboards;

namespace DotJazz.Core.Utils;

/// <summary>
/// Holds metadata about a supported keyboard model so we can match HID devices.
/// </summary>
public record KeyboardDescriptor(
    ushort VendorId,
    ushort ProductId,
    ushort UsagePage,
    Func<IHidStream, AjazzKeyboard> Factory,
    string? ProductNameContains = null
);

public static class KeyboardRegistry
{
    private static readonly List<KeyboardDescriptor> _descriptors = [];

    public static void Register(KeyboardDescriptor descriptor) => _descriptors.Add(descriptor);

    /// <summary>Vendor ids of everything registered (deduplicated, sorted) —
    /// the udev permission rule is generated from this, not a hand-kept list.</summary>
    public static IEnumerable<ushort> VendorIds() =>
        _descriptors.Select(d => d.VendorId).Distinct().Order();

    public static void AutoRegister()
    {
        var keyboardTypes = Assembly.GetExecutingAssembly()
            .GetTypes()
            .Where(t => t.IsSubclassOf(typeof(AjazzKeyboard)) && !t.IsAbstract);

        foreach (var type in keyboardTypes)
        {
            var ctor = type.GetConstructor([typeof(IHidStream)]);
            if (ctor is null) continue;

            var dummy = (AjazzKeyboard)ctor.Invoke([NullHidStream.Instance]);

            Register(new(
                dummy.VendorId,
                dummy.ProductId,
                dummy.UsagePage,
                s => (AjazzKeyboard)ctor.Invoke([s]),
                ProductNameContains: dummy.ProductNameMatch ?? dummy.Name
            ));
        }
    }

    /// <summary>Try to match a HID device and open it as a supported keyboard.</summary>
    public static async Task<AjazzKeyboard?> TryOpenAsync(IHidDevice device, IDeviceEnumerator enumerator, CancellationToken ct = default)
    {
        foreach (var desc in _descriptors)
        {
            if (device.VendorId != desc.VendorId || device.ProductId != desc.ProductId)
            {
                Console.WriteLine($"[KeyboardRegistry] Skip '{device.ProductName}' ({device.DevicePath}): VID/PID {device.VendorId:X4}/{device.ProductId:X4} != expected {desc.VendorId:X4}/{desc.ProductId:X4}");
                continue;
            }

            if (desc.ProductNameContains is not null &&
                !device.ProductName.Contains(desc.ProductNameContains, StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine($"[KeyboardRegistry] Skip '{device.ProductName}' ({device.DevicePath}): name doesn't contain '{desc.ProductNameContains}'");
                continue;
            }

            if (device.UsagePage != desc.UsagePage)
            {
                Console.WriteLine($"[KeyboardRegistry] Skip '{device.ProductName}' ({device.DevicePath}): UsagePage {device.UsagePage:X4} != expected {desc.UsagePage:X4}");
                continue;
            }

            try
            {
                var stream = await device.OpenAsync(ct);
                stream.ReadTimeout = 500;
                var keyboard = desc.Factory(stream);

                var candidates = await enumerator.GetDevicesAsync(desc.VendorId, desc.ProductId, ct);
                try
                {
                    var aux = await keyboard.OpenAuxStreamAsync(candidates, ct);
                    if (aux is not null)
                        keyboard.SetAuxStream(aux);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[KeyboardRegistry] Could not open aux stream: {ex.GetType().Name}: {ex.Message}");
                }

                return keyboard;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[KeyboardRegistry] Could not open {device.DevicePath}: {ex.GetType().Name}: {ex.Message}");
            }
        }
        return null;
    }
}