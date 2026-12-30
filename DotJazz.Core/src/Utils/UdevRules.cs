namespace DotJazz.Core.Utils;

/// <summary>
/// The Linux udev permission rule the browser (WebHID) and the console app
/// need to talk to our devices — one hidraw line per vendor id, generated
/// from what the registries actually hold, so adding a keyboard class needs
/// no hand-edited vendor list anywhere.
///
/// The grant is TAG+="uaccess" (logind puts an ACL on the node for the
/// active local session) rather than MODE="0666": the latter opens the
/// device to every user and every daemon on the machine. Save the rule as
/// 70-dotjazz.rules — udev processes rules files in name order and
/// 73-seat-late.rules is where seat handling consumes the tag, so a file
/// named later (99-…) would apply its tags too late to take effect.
/// </summary>
public static class UdevRules
{
    /// <summary>The file name the rule is meant for (sorts before 73-seat-late.rules).</summary>
    public const string FileName = "70-dotjazz.rules";

    public static IEnumerable<ushort> SupportedVendorIds() =>
        KeyboardRegistry.VendorIds().Concat(MouseRegistry.VendorIds()).Distinct().Order();

    public static string Text() => string.Join(
        '\n', SupportedVendorIds().Select(v =>
            "SUBSYSTEM==\"hidraw\", ATTRS{idVendor}==\"" + v.ToString("x4") + "\", TAG+=\"uaccess\""));

    /// <summary>
    /// Drift guard for the one copy that cannot be generated: the pre-paint
    /// Linux hint in <c>DotJazz.Blazor/wwwroot/index.html</c> ships inside
    /// static HTML, before WASM (and the registries) exist. Returns null
    /// when the banner's vendor list matches the registries — or when the
    /// file isn't where the sources are (published app: nothing to check).
    /// </summary>
    public static string? CheckStaticBanner(string? indexPath = null)
    {
        indexPath ??= FindIndexHtml();
        if (indexPath is null) return null;

        var inBanner = false;
        var htmlVendors = new List<ushort>();
        foreach (var line in File.ReadLines(indexPath))
        {
            if (!inBanner)
            {
                if (line.Contains("id=\"compat-linux\"")) inBanner = true;
                continue;
            }
            if (line.Contains("class=\"compat-close\"")) break;
            const string marker = "ATTRS{idVendor}==\"";
            int at = line.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) continue;
            int start = at + marker.Length;
            if (line.Length >= start + 6 &&
                ushort.TryParse(line.AsSpan(start, 4),
                    System.Globalization.NumberStyles.HexNumber, null, out var v))
                htmlVendors.Add(v);
        }

        var expected = SupportedVendorIds().ToList();
        if (htmlVendors.Order().SequenceEqual(expected)) return null;
        return $"{indexPath}: compat banner lists vendors " +
               $"{string.Join(" ", htmlVendors.Distinct().Order().Select(v => v.ToString("x4")))}" +
               $" but the registries need {string.Join(" ", expected.Select(v => v.ToString("x4")))}";
    }

    private static string? FindIndexHtml()
    {
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
             dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName,
                "DotJazz.Blazor", "wwwroot", "index.html");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
