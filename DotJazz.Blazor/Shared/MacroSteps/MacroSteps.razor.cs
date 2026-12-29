using DotJazz.Blazor.Models;
using Microsoft.AspNetCore.Components;
namespace DotJazz.Blazor.Shared;

/// <summary>
/// The macro-step list both macro editors share. Rows arrive normalised
/// as MacroStepRow; delay edits and removals come back by index.
/// </summary>
public partial class MacroSteps
{
    [Parameter, EditorRequired] public IReadOnlyList<MacroStepRow> Steps { get; set; } = [];
    [Parameter] public bool Recording { get; set; }
    [Parameter] public EventCallback<(int Index, int DelayMs)> OnSetDelay { get; set; }
    [Parameter] public EventCallback<int> OnRemove { get; set; }

    private Task SetDelayAsync(int idx, ChangeEventArgs e)
        => OnSetDelay.InvokeAsync((idx, Convert.ToInt32(e.Value ?? 0)));
}
