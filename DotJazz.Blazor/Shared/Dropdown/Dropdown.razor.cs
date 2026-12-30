using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace DotJazz.Blazor.Shared;

/// <summary>
/// A themed, keyboard-reachable option picker (see the markup comment for
/// why not &lt;select&gt;). Generic over the option value type.
/// </summary>
/// <typeparam name="TValue">The option's session value (enum, int…).</typeparam>
public partial class Dropdown<TValue>
{
    [Inject] private IJSRuntime JS { get; set; } = default!;

    [Parameter, EditorRequired] public IEnumerable<(string Label, TValue Value)> Items { get; set; } = [];
    [Parameter] public TValue Selected { get; set; } = default!;
    [Parameter] public EventCallback<TValue> SelectedChanged { get; set; }
    /// <summary>Text on the closed toggle. The caller owns it — the selected
    /// value may not be in Items (protocol-filtered effect, device truth).</summary>
    [Parameter, EditorRequired] public string ToggleLabel { get; set; } = "";
    [Parameter] public bool Open { get; set; }
    [Parameter] public EventCallback<bool> OpenChanged { get; set; }

    // Materialised for indexed navigation (the parameter is IEnumerable).
    private List<(string Label, TValue Value)> Options { get; } = [];

    // Highlighted option while open (-1 = none until an arrow moves it).
    private int Active = -1;
    private bool _scrollPending;

    // Ids for aria-activedescendant (and scroll-into-view); per-instance so
    // simultaneous dropdowns can't collide.
    private readonly string _domId = Guid.NewGuid().ToString("n");
    private string OptionId(int index) => $"dd-{_domId}-{index}";

    protected override void OnParametersSet()
    {
        Options.Clear();
        Options.AddRange(Items);

        // Opening (by any route — click, keyboard, parent state) re-centres
        // the highlight on the current selection.
        if (Open && !_wasOpen) Active = IndexOfSelected();
        _wasOpen = Open;
    }

    private bool _wasOpen;

    private int IndexOfSelected()
    {
        for (int i = 0; i < Options.Count; i++)
            if (EqualityComparer<TValue>.Default.Equals(Options[i].Value, Selected)) return i;
        return 0;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // Keep the keyboard-highlighted option visible in the scrolling menu
        // (options carry deterministic ids — no element refs needed).
        if (_scrollPending && Open && Active >= 0 && Active < Options.Count)
        {
            _scrollPending = false;
            try { await JS.InvokeVoidAsync("DotJazzA11y.scrollIntoView", OptionId(Active)); }
            catch { /* interop gone (navigation) */ }
        }
    }

    private async Task PickAsync(TValue v)
    {
        await OpenChanged.InvokeAsync(false);
        await SelectedChanged.InvokeAsync(v);
    }

    private async Task OnToggleKey(KeyboardEventArgs e)
    {
        switch (e.Key)
        {
            case "Escape":
                await OpenChanged.InvokeAsync(false);
                break;
            case "ArrowDown" when !Open:
                await OpenChanged.InvokeAsync(true);
                break;
            case "ArrowUp" when !Open:
                Active = Math.Max(0, Options.Count - 1);
                _scrollPending = true;
                await OpenChanged.InvokeAsync(true);
                break;
            case "ArrowDown" when Open:
                Move(1);
                break;
            case "ArrowUp" when Open:
                Move(-1);
                break;
            case "Home" when Open:
                Active = 0;
                _scrollPending = true;
                StateHasChanged();
                break;
            case "End" when Open:
                Active = Math.Max(0, Options.Count - 1);
                _scrollPending = true;
                StateHasChanged();
                break;
            case "Enter" or " " when Open && Active >= 0:
                await PickAsync(Options[Active].Value);
                break;
        }
    }

    private void Move(int delta)
    {
        if (Options.Count == 0) return;
        Active = Active < 0
            ? IndexOfSelected()
            : (Active + delta + Options.Count) % Options.Count;   // wrap like the vendor pickers
        _scrollPending = true;
        StateHasChanged();
    }
}
