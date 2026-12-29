using Microsoft.AspNetCore.Components;
namespace DotJazz.Blazor.Shared;

/// <summary>
/// Range input with the themed --fill track. Values leave as parsed ints;
/// OnInput fires while dragging (live label/preview), OnCommit on release
/// (the device write) — either can be left unwired.
/// </summary>
public partial class RangeSlider
{
    [Parameter, EditorRequired] public int Min { get; set; }
    [Parameter, EditorRequired] public int Max { get; set; }
    [Parameter] public int Value { get; set; }
    [Parameter] public bool Disabled { get; set; }
    [Parameter] public EventCallback<int> OnInput { get; set; }
    [Parameter] public EventCallback<int> OnCommit { get; set; }

    private int Fill => Max == Min ? 0 : (int)(100.0 * (Value - Min) / (Max - Min));

    private Task HandleInput(ChangeEventArgs e) => Raise(OnInput, e);
    private Task HandleCommit(ChangeEventArgs e) => Raise(OnCommit, e);

    private static Task Raise(EventCallback<int> cb, ChangeEventArgs e)
        => cb.HasDelegate && int.TryParse(e.Value?.ToString(), out var v)
            ? cb.InvokeAsync(v) : Task.CompletedTask;
}
