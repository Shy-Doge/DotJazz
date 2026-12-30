using Microsoft.AspNetCore.Components;

namespace DotJazz.Blazor.Services;

/// <summary>
/// Watches the server's build stamp (wwwroot/version.txt, rewritten by the
/// csproj on every build/publish) so a tab left open across a rebuild stops
/// silently running yesterday's app. Dev-loop pain this exists for: the
/// browser boots the app once and never refetches index.html — every asset
/// change (and, historically, a stale compressed dotnet.js) stayed invisible
/// until someone hard-refreshed and chased ghosts.
///
/// Checks once at startup (that stamp is "mine") and every 60 s after; on
/// mismatch the layout shows a reload banner. Never auto-reloads — a page
/// must not yank itself out from under an in-flight GIF upload.
/// </summary>
public sealed class BuildWatchService : IDisposable
{
    private readonly NavigationManager _nav;
    private readonly HttpClient _http = new();
    private Timer? _timer;
    private string? _bootStamp;

    public bool NewBuildAvailable { get; private set; }
    public event Action? Changed;

    public BuildWatchService(NavigationManager nav) => _nav = nav;

    /// <summary>Read the boot stamp and start polling. Silent no-op when the
    /// server has no version.txt (older deploy) — nothing to compare against.</summary>
    public async Task StartAsync()
    {
        try { _bootStamp = await FetchStampAsync(); }
        catch { return; }
        if (_bootStamp is null) return;
        _timer = new Timer(_ => _ = CheckAsync(), null,
            TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));
    }

    private async Task<string?> FetchStampAsync()
    {
        // Unique query string defeats the browser cache; no-store defeats
        // proxies and the CDN in front of Pages.
        var url = _nav.ToAbsoluteUri($"version.txt?t={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoStore = true };
        using var res = await _http.SendAsync(req);
        if (!res.IsSuccessStatusCode) return null;
        var body = await res.Content.ReadAsStringAsync();
        return string.IsNullOrWhiteSpace(body) ? null : body.Trim();
    }

    private async Task CheckAsync()
    {
        if (NewBuildAvailable || _bootStamp is null) return;
        try
        {
            if (await FetchStampAsync() is { } stamp && stamp != _bootStamp)
            {
                NewBuildAvailable = true;
                Changed?.Invoke();
            }
        }
        catch
        {
            // Server briefly gone, or an old deploy without the stamp —
            // the next tick tries again; the app itself still works.
        }
    }

    public void Dispose() => _timer?.Dispose();
}
