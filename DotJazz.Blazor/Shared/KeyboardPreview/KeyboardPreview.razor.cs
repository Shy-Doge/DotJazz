using DotJazz.Blazor.Models;
using Microsoft.AspNetCore.Components;

namespace DotJazz.Blazor.Shared;

/// <summary>
/// The keyboard deck preview: renders KeyboardLayout with per-key RGB fx.
/// Presentation classes/custom properties are computed by the caller;
/// the fx-* per-key properties are emitted here (see KeyFxStyle).
/// </summary>
public partial class KeyboardPreview
{
    /// <summary>fx-* animation classes (joined, may be empty).</summary>
    [Parameter] public string Class { get; set; } = "";
    /// <summary>--key-color/--key-glow/--fx-speed custom properties.</summary>
    [Parameter] public string Style { get; set; } = "";
    /// <summary>True when a click can open the remap modal.</summary>
    [Parameter] public bool Remappable { get; set; }
    /// <summary>Key carries a remap or macro binding (highlight).</summary>
    [Parameter, EditorRequired] public Func<KeyDef, bool> IsRemapped { get; set; } = default!;
    /// <summary>Hover text ("Key" / "Key → target").</summary>
    [Parameter, EditorRequired] public Func<KeyDef, string> Tip { get; set; } = default!;
    [Parameter] public EventCallback<KeyDef> OnKeyClick { get; set; }
    /// <summary>The deck to render — defaults to the generic full-size
    /// layout; the F99 passes its true geometry and numbering.</summary>
    [Parameter] public List<List<KeyDef>>? Rows { get; set; }
    /// <summary>Extra inline style per key (self-define paints its colours
    /// this way), appended to the fx custom properties.</summary>
    [Parameter] public Func<KeyDef, string?>? KeyStyle { get; set; }

    private List<List<KeyDef>> ActiveRows => Rows ?? KeyboardLayout.Rows;

    // Per-key hue offset so the spectrum reads as ONE rainbow across the
    // board instead of an identical rainbow on every key. Based on the key's
    // physical x position (cumulative width units in the row) plus a small
    // per-row shift.
    private static double WidthUnits(KeyDef k)
    {
        if (k.Class is { } cls)
            foreach (var tok in cls.Split(' '))
                if (tok.StartsWith("w-") && double.TryParse(tok[2..].Replace('_', '.'), out var u))
                    return u;
        return 1;
    }

    // Widest row, in key units — used to place the board's centre. Cached:
    // stable for the lifetime of the deck a caller shows.
    private double? _boardWidthUnits;
    private List<List<KeyDef>>? _boardWidthSource;
    private double BoardWidthUnits
    {
        get
        {
            // Cached per deck — but the deck can change when a different
            // model connects on the same component instance.
            if (_boardWidthUnits is null || !ReferenceEquals(_boardWidthSource, Rows))
            {
                _boardWidthSource = Rows;
                _boardWidthUnits = ActiveRows.Select(r => r.Sum(WidthUnits)).DefaultIfEmpty(1).Max();
            }
            return _boardWidthUnits.Value;
        }
    }

    // Stable per-key 0…1. Rain and glitter need randomness that survives a
    // re-render, otherwise every colour change re-shuffles the board.
    private static double KeyJitter(int row, int col)
    {
        int h = (row * 73856093) ^ (col * 19349663);
        h = (h ^ (h >> 13)) * 1274126177;
        return ((h ^ (h >> 16)) & 0xFFFF) / (double)0xFFFF;
    }

    // Per-key animation inputs, emitted once as custom properties so CSS can
    // place an effect anywhere on the board.
    //
    // Position cannot be derived in CSS: .krow's children mix .kgap divs, hidden
    // nav spacers, .key-slot wrappers and bare .key divs, so an element's child
    // index has no relation to its column — and a tall key inside .key-slot is
    // only ever that slot's first child, so it never matched at all.
    //
    //   --fx-hue  phase for a rainbow spread, from x plus a small per-row shift.
    //             Spectrum deliberately ignores it — there the whole board is one
    //             colour at a time. Kept for the spread-colour effects (Colourful)
    //             still to come.
    //   --fx-x    cumulative width units from the left edge. Ripples uses this and
    //             --fx-y directly as its ring's coordinate space: JS copies the
    //             pressed key's own pair onto #keyboard, so the distance is
    //             consistent no matter what the units mean.
    //   --fx-y    row index. One row is unit+gap of travel and one --fx-x step is
    //             too (widths plus their gaps), so the two axes are the same scale
    //             and the ring comes out round.
    //   --fx-d    distance from the board centre, in units. Nothing reads it, and a
    //             radial effect is exactly where this space breaks: gaps are not
    //             counted, so a 4-key numpad row accumulates four widths while the
    //             20-key row above it accumulates twenty, and the same --fx-d lands at
    //             very different physical distances. Outward measures real geometry.
    //   --fx-r    stable 0…1 jitter
    //
    // All unitless except the hue; CSS multiplies them into delays. Note these are
    // width units with no gaps counted, so they are a consistent space for measuring
    // *between* keys, but not a physical x: rows with different key counts put the
    // same --fx-x at different places on the deck. Falling needs the real thing and
    // measures it with getBoundingClientRect.
    private string KeyFxStyle(List<KeyDef> row, int col, int rowIdx)
    {
        double x = 0;
        for (int j = 0; j < col; j++) x += WidthUnits(row[j]);

        double dx = x + WidthUnits(row[col]) / 2 - BoardWidthUnits / 2;
        double dy = rowIdx - (ActiveRows.Count - 1) / 2.0;
        double hue = -(x * 24 + rowIdx * 12);   // ~20 units wide → ~1.3 spectra across the board

        return FormattableString.Invariant(
            $"--fx-hue:{hue:F0}deg;--fx-x:{x:F2};--fx-y:{rowIdx};--fx-d:{Math.Sqrt(dx * dx + dy * dy):F2};--fx-r:{KeyJitter(rowIdx, col):F3}");
    }
}
