using Microsoft.AspNetCore.Components;
namespace DotJazz.Blazor.Shared;

/// <summary>
/// One collapsible sidebar panel: title bar with chevron, animated body.
/// The page owns the (persisted) open state; this only renders.
/// </summary>
public partial class Section
{
    [Parameter, EditorRequired] public string Title { get; set; } = "";
    [Parameter] public bool Open { get; set; } = true;
    [Parameter] public EventCallback OnToggle { get; set; }
    [Parameter] public string? ExtraClass { get; set; }
    [Parameter] public RenderFragment? ChildContent { get; set; }
}
