namespace DotJazz.Blazor.Services;

/// <summary>
/// Which sidebar sections are collapsed. Open/closed is page state — it
/// persists with the studio settings — and every section reads it, the
/// page's own and the extracted modules alike, so it lives here rather
/// than in Home. Changed notifies the renderers (and, on the page, the
/// debounced settings save).
/// </summary>
public sealed class SectionState
{
    private readonly HashSet<string> _collapsed = new();

    public event Action? Changed;

    public bool IsOpen(string id) => !_collapsed.Contains(id);

    public void Toggle(string id)
    {
        if (!_collapsed.Remove(id)) _collapsed.Add(id);
        Changed?.Invoke();
    }

    public List<string> Collapsed => [.. _collapsed];

    /// <summary>Replaces the whole set from a settings snapshot (restore/import).</summary>
    public void Replace(IEnumerable<string> ids)
    {
        _collapsed.Clear();
        foreach (var id in ids) _collapsed.Add(id);
        Changed?.Invoke();
    }
}
