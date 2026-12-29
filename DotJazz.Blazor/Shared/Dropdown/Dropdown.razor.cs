using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
namespace DotJazz.Blazor.Shared;

/// <summary>
/// A themed, keyboard-reachable option picker (see the markup comment for
/// why not &lt;select&gt;). Generic over the option value type.
/// </summary>
/// <typeparam name="TValue">The option's session value (enum, int…).</typeparam>
public partial class Dropdown<TValue>
{
    [Parameter, EditorRequired] public IEnumerable<(string Label, TValue Value)> Items { get; set; } = [];
    [Parameter] public TValue Selected { get; set; } = default!;
    [Parameter] public EventCallback<TValue> SelectedChanged { get; set; }
    /// <summary>Text on the closed toggle. The caller owns it — the selected
    /// value may not be in Items (protocol-filtered effect, device truth).</summary>
    [Parameter, EditorRequired] public string ToggleLabel { get; set; } = "";
    [Parameter] public bool Open { get; set; }
    [Parameter] public EventCallback<bool> OpenChanged { get; set; }

    private async Task PickAsync(TValue v)
    {
        await OpenChanged.InvokeAsync(false);
        await SelectedChanged.InvokeAsync(v);
    }

    private void OnToggleKey(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") OpenChanged.InvokeAsync(false);
    }
}
