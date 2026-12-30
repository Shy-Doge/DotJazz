using System.Reflection;
using DotJazz.Core.Hid;
using DotJazz.Core.Mice;

namespace DotJazz.Core.Utils;

/// <summary>Metadata for matching HID devices to a supported mouse model.</summary>
public record MouseDescriptor(
    ushort VendorId,
    IReadOnlyList<ushort> ProductIds,
    ushort UsagePage,
    Func<IHidStream, AjazzMouse> Factory,
    string? ProductNameContains = null
);

/// <summary>
/// Mouse counterpart of KeyboardRegistry — match, open, instantiate.
/// </summary>
public static class MouseRegistry
{
    private static readonly List<MouseDescriptor> _descriptors = [];

    public static void Register(MouseDescriptor descriptor) => _descriptors.Add(descriptor);

    /// <summary>Vendor ids of everything registered (see KeyboardRegistry.VendorIds).</summary>
    public static IEnumerable<ushort> VendorIds() =>
        _descriptors.Select(d => d.VendorId).Distinct().Order();

    public static void AutoRegister()
    {
        var mouseTypes = Assembly.GetExecutingAssembly()
            .GetTypes()
            .Where(t => t.IsSubclassOf(typeof(AjazzMouse)) && !t.IsAbstract);

        foreach (var type in mouseTypes)
        {
            var ctor = type.GetConstructor([typeof(IHidStream)]);
            if (ctor is null) continue;

            var dummy = (AjazzMouse)ctor.Invoke([NullHidStream.Instance]);

            Register(new(
                dummy.VendorId,
                dummy.ProductIds,
                dummy.UsagePage,
                s => (AjazzMouse)ctor.Invoke([s]),
                ProductNameContains: "ATTACK SHARK"
            ));
        }
    }

    /// <summary>Try to match a HID device and open it as a supported mouse.</summary>
    public static async Task<AjazzMouse?> TryOpenAsync(IHidDevice device, CancellationToken ct = default)
    {
        foreach (var desc in _descriptors)
        {
            if (device.VendorId != desc.VendorId || !desc.ProductIds.Contains(device.ProductId))
                continue;

            if (desc.ProductNameContains is not null &&
                !device.ProductName.Contains(desc.ProductNameContains, StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine($"[MouseRegistry] Skip '{device.ProductName}' ({device.DevicePath}): name doesn't contain '{desc.ProductNameContains}'");
                continue;
            }

            if (!device.UsagePages.Contains(desc.UsagePage))
            {
                Console.WriteLine($"[MouseRegistry] Skip '{device.ProductName}' ({device.DevicePath}): UsagePages [{string.Join(", ", device.UsagePages.Select(p => p.ToString("X4")))}] contain no {desc.UsagePage:X4}");
                continue;
            }

            try
            {
                var stream = await device.OpenAsync(ct);
                stream.ReadTimeout = 500;
                return desc.Factory(stream);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MouseRegistry] Could not open {device.DevicePath}: {ex.GetType().Name}: {ex.Message}");
            }
        }
        return null;
    }
}
