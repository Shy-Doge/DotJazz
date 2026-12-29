using Microsoft.AspNetCore.Components;
namespace DotJazz.Blazor.Shared;

/// <summary>
/// One sidebar row: name, current target, chevron. Used by the button
/// remap, macro-slot and keyboard-macro panels. A null Tip omits the
/// hover attribute entirely.
/// </summary>
public partial class MapRow
{
    [Parameter, EditorRequired] public string Name { get; set; } = "";
    [Parameter, EditorRequired] public string Target { get; set; } = "";
    [Parameter] public bool Remapped { get; set; }
    [Parameter] public string? Tip { get; set; }
    [Parameter] public EventCallback OnClick { get; set; }
}
