using Microsoft.AspNetCore.Components;
namespace DotJazz.Blazor.Shared;

/// <summary>
/// Modal chrome: click-outside closes, the panel swallows its own clicks,
/// the header carries the title and the close button. Content goes in
/// ChildContent.
/// </summary>
public partial class Modal
{
    [Parameter, EditorRequired] public string Title { get; set; } = "";
    [Parameter] public bool Wide { get; set; }
    [Parameter] public EventCallback OnClose { get; set; }
    [Parameter] public RenderFragment? ChildContent { get; set; }
}
