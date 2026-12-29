using DotJazz.Core.Mice;
using Microsoft.AspNetCore.Components;

namespace DotJazz.Blazor.Shared;

/// <summary>
/// The mouse deck preview: shell art plus the DPI stage strip. Live device
/// state comes through Mouse; highlight animation classes and the per-stage
/// label stay with the caller, which owns the in-flight drag values.
/// </summary>
public partial class MousePreview
{
    [Parameter, EditorRequired] public AjazzMouse Mouse { get; set; } = default!;
    /// <summary>DPI-LED animation class (dpi-solid / dpi-breath), computed
    /// by the caller from the light's mode and speed.</summary>
    [Parameter] public string FxClass { get; set; } = "";
    /// <summary>--dpi-color/--dpi-dur custom properties.</summary>
    [Parameter] public string FxStyle { get; set; } = "";
    /// <summary>Hover text per button index (factory or "X → remapped").</summary>
    [Parameter, EditorRequired] public Func<int, string> Tip { get; set; } = default!;
    /// <summary>Display value for a stage pill (index, saved DPI) — the
    /// caller overlays its in-flight drag value.</summary>
    [Parameter, EditorRequired] public Func<int, int, string> StageLabel { get; set; } = default!;
    [Parameter] public EventCallback<int> OnButtonClick { get; set; }
    [Parameter] public EventCallback<int> OnStageActivate { get; set; }
}
