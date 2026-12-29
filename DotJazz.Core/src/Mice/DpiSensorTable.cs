namespace DotJazz.Core.Mice;

/// <summary>
/// DPI value ↔ flash encoding for one sensor family (mirrors the vendor app's
/// ns()/n2() pair driven by its sensor.json range tables).
///
/// Per stage the mouse stores two 10-bit raw values (X and Y) plus a DPIex
/// extension bit each:  dpi = (raw + 1) * step, doubled when DPIex bit0 is set
/// (and again for bit1 on sensors with a second extension).
/// </summary>
public sealed record DpiRange(int Min, int Max, int Step, byte DpiEx);

public sealed class DpiSensorTable
{
    public required IReadOnlyList<DpiRange> Ranges { get; init; }

    /// <summary>PAW3395 — Attack Shark's flagship sensor (cid 124 "R11 Ultra" class).</summary>
    public static DpiSensorTable Paw3395 { get; } = new()
    {
        Ranges =
        [
            new DpiRange(50,    30000, 50,  0),
            new DpiRange(30100, 60000, 100, 17),
        ],
    };

    public int MinDpi => Ranges[0].Min;
    public int MaxEncodableDpi => Ranges[^1].Max;

    /// <summary>
    /// Every DPI value this sensor can encode up to maxDpi, ascending. The web
    /// UI uses it as a slider position ↔ DPI table (vendor pickers walk the
    /// same per-range steps).
    /// </summary>
    public IReadOnlyList<int> BuildStepTable(int maxDpi)
    {
        var list = new List<int>();
        foreach (var r in Ranges)
            for (int dpi = r.Min; dpi <= Math.Min(r.Max, maxDpi); dpi += r.Step)
                list.Add(dpi);
        return list;
    }

    /// <summary>
    /// Encode a DPI value into (raw10, dpiEx). Picks the range the value falls
    /// into; the range's multiplier (1, 2 or 4) and step bring it down to the
    /// raw register value — exactly the vendor's ns() algorithm.
    /// </summary>
    public (int Raw, byte DpiEx) Encode(int dpi)
    {
        int r = Ranges.Count - 1;
        while (r > 0 && dpi < Ranges[r].Min) r--;
        var range = Ranges[r];

        int mult = r switch { 3 => 4, 1 or 2 => 2, _ => 1 };
        int raw = dpi / mult / Ranges[0].Step - 1;
        return (raw, range.DpiEx);
    }

    /// <summary>Decode one axis: (raw10, dpiEx) → DPI.</summary>
    public int Decode(int raw, byte dpiEx)
    {
        int dpi = (raw + 1) * Ranges[0].Step;
        if ((dpiEx & 1) != 0) dpi *= 2;
        if ((dpiEx & 2) != 0) dpi *= 2;
        return dpi;
    }
}
