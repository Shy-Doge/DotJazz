using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace DotJazz.Blazor.Shared;

/// <summary>
/// Modal chrome: click-outside closes, the panel swallows its own clicks,
/// the header carries the title and the close button. Content goes in
/// ChildContent. Dialog semantics (role, Escape, focus trap) are in the
/// markup + DotJazzA11y.trapFocus.
/// </summary>
public partial class Modal : IAsyncDisposable
{
    [Inject] private IJSRuntime JS { get; set; } = default!;

    [Parameter, EditorRequired] public string Title { get; set; } = "";
    [Parameter] public bool Wide { get; set; }
    [Parameter] public EventCallback OnClose { get; set; }
    [Parameter] public RenderFragment? ChildContent { get; set; }

    /// <summary>Per-instance id for aria-labelledby (several modals can be
    /// mounted; the id must not collide).</summary>
    private string TitleId { get; } = "modal-title-" + Guid.NewGuid().ToString("n");

    private ElementReference _panel;
    private IJSObjectReference? _trap;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender || _trap is not null) return;
        try
        {
            // Takes focus (so Escape reaches the handler above) and installs
            // the Tab-cycling listener; the returned handle removes it again.
            _trap = await JS.InvokeAsync<IJSObjectReference>("DotJazzA11y.trapFocus", _panel);
        }
        catch (Exception ex)
        {
            // JS interop unavailable (prerender/tests) — dialog still works,
            // it just doesn't trap focus.
            Console.WriteLine($"[Modal] focus trap unavailable: {ex.Message}");
        }
    }

    private async Task OnPanelKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") await OnClose.InvokeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_trap is not null)
        {
            try
            {
                await _trap.InvokeVoidAsync("dispose");
                await _trap.DisposeAsync();
            }
            catch { /* JS runtime gone (navigation / hot reload) */ }
            _trap = null;
        }
        GC.SuppressFinalize(this);
    }
}
