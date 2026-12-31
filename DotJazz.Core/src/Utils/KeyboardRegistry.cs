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

    /// <summary>
    /// Try to match a HID device and open it as a supported keyboard.
    ///
    /// Candidates are filtered by VID/PID, product name and usage page as
    /// always. When more than one registered class survives — the SinoWealth
    /// line shares one USB id across every model — enumeration order alone
    /// would be a coin flip, so each candidate PROBEs the model command:
    /// the class the board confirms wins, one that answers with a different
    /// Psd steps aside, and if nobody answers at all (sleeping board) the
    /// first candidate opens UNVERIFIED — the write-side model check then
    /// still refuses destructive writes until it wakes. Families with
    /// unique ids never probe: same behavior, same traffic as before.
    /// </summary>
    public static async Task<AjazzKeyboard?> TryOpenAsync(IHidDevice device, IDeviceEnumerator enumerator, CancellationToken ct = default)
    {
        var candidates = new List<KeyboardDescriptor>();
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

            // ANY collection page counts: multi-collection devices (the AULA
            // 2.4G dongle ships FF04 + FF02 + consumer) do not order the
            // protocol collection first.
            if (!device.UsagePages.Contains(desc.UsagePage))
            {
                Console.WriteLine($"[KeyboardRegistry] Skip '{device.ProductName}' ({device.DevicePath}): UsagePages [{string.Join(", ", device.UsagePages.Select(p => p.ToString("X4")))}] contain no {desc.UsagePage:X4}");
                continue;
            }

            candidates.Add(desc);
        }

        AjazzKeyboard? fallback = null;          // first opened: unverified but visible
        KeyboardDescriptor? fallbackDesc = null;

        foreach (var desc in candidates)
        {
            AjazzKeyboard keyboard;
            try
            {
                var stream = await device.OpenAsync(ct);
                stream.ReadTimeout = 500;
                keyboard = desc.Factory(stream);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[KeyboardRegistry] Could not open {device.DevicePath}: {ex.GetType().Name}: {ex.Message}");
                continue;
            }

            // A probe only makes sense when several classes compete for this
            // device — a lone candidate is opened exactly as before (its
            // first write runs the model check just like before).
            var probe = candidates.Count == 1
                ? ModelProbeResult.NotSupported
                : await keyboard.ProbeModelAsync(ct);
            if (probe is ModelProbeResult.NotSupported or ModelProbeResult.Matched)
            {
                await AttachAuxAsync(keyboard, desc, enumerator, ct);
                return keyboard;
            }

            fallback ??= keyboard;   // keep the first; the later ones stay
            fallbackDesc ??= desc;   // UNDISPOSED on purpose: every probe
            if (probe == ModelProbeResult.Silent)
                break;               // same transport for every candidate — re-probing just burns timeouts
            // stream here was opened on this SAME device, and disposing
            // one closes the shared transport (webhid close() calls
            // device.close()) — deafening whichever keyboard we keep.
            // The unreferenced wrappers just go idle; their input queues
            // are capped and harmless.
        }

        if (fallback is not null)
        {
            // Unverified by choice, not by oversight: CheckModelAsync still
            // refuses destructive writes (and names both Psds when the board
            // finally answers "wrong") until the identity confirms.
            await AttachAuxAsync(fallback, fallbackDesc!, enumerator, ct);
            return fallback;
        }
        return null;
    }

    private static async Task AttachAuxAsync(
        AjazzKeyboard keyboard, KeyboardDescriptor desc, IDeviceEnumerator enumerator, CancellationToken ct)
    {
        try
        {
            var candidates = await enumerator.GetDevicesAsync(desc.VendorId, desc.ProductId, ct);
            var aux = await keyboard.OpenAuxStreamAsync(candidates, ct);
            if (aux is not null)
                keyboard.SetAuxStream(aux);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[KeyboardRegistry] Could not open aux stream: {ex.GetType().Name}: {ex.Message}");
        }
    }
}