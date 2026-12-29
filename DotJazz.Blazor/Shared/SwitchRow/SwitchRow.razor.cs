using Microsoft.AspNetCore.Components;
namespace DotJazz.Blazor.Shared;

/// <summary>Toggle switch with its label.</summary>
public partial class SwitchRow
{
    [Parameter, EditorRequired] public string Label { get; set; } = "";
    [Parameter] public bool Checked { get; set; }
    [Parameter] public EventCallback OnToggle { get; set; }
}
