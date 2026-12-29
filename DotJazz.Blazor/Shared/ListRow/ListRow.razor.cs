using Microsoft.AspNetCore.Components;
namespace DotJazz.Blazor.Shared;

/// <summary>
/// One selectable row in a modal picker list: label plus the right-aligned
/// code/note column. Used by the keycode, macro-bind, mouse-action and
/// DPI-lock lists.
/// </summary>
public partial class ListRow
{
    [Parameter, EditorRequired] public string Label { get; set; } = "";
    [Parameter] public string? Code { get; set; }
    [Parameter] public bool Selected { get; set; }
    [Parameter] public EventCallback OnClick { get; set; }
}
