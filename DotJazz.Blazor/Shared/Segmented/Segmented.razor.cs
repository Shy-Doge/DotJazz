using Microsoft.AspNetCore.Components;
namespace DotJazz.Blazor.Shared;

/// <summary>
/// Row of mutually-exclusive buttons. Unmatched attributes (style, class…)
/// land on the wrapper. Selecting raises SelectedChanged — pair it with
/// <c>@bind-Selected</c> or a handler.
/// </summary>
/// <typeparam name="TValue">The option's wire/session value (int, enum, bool…).</typeparam>
public partial class Segmented<TValue>
{
    [Parameter, EditorRequired] public IEnumerable<(string Label, TValue Value)> Items { get; set; } = [];
    [Parameter] public TValue Selected { get; set; } = default!;
    [Parameter] public EventCallback<TValue> SelectedChanged { get; set; }
    [Parameter] public bool Disabled { get; set; }
    /// <summary>Optional per-value icon (direction chevrons…). The label
    /// then only serves as the button's tooltip and accessible name.</summary>
    [Parameter] public Func<TValue, RenderFragment>? Glyph { get; set; }
    [Parameter(CaptureUnmatchedValues = true)] public Dictionary<string, object>? Attributes { get; set; }
}
