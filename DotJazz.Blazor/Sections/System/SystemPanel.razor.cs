using DotJazz.Blazor.Services;
using DotJazz.Core.Enums;
using Microsoft.AspNetCore.Components;

namespace DotJazz.Blazor.Sections;

/// <summary>
/// System panel: polling response level and sleep timer. Extracted from
/// Home; the handlers are the page's, with ScheduleSave replaced by the
/// OnChanged callback so the page keeps ownership of the save debounce.
/// </summary>
public partial class SystemPanel : IDisposable
{
    /// <summary>Raised after a settings-relevant change; Home wires ScheduleSave.</summary>
    [Parameter] public Action? OnChanged { get; set; }

    protected override void OnInitialized() => Session.Changed += OnSessionChanged;

    public void Dispose() => Session.Changed -= OnSessionChanged;

    private void OnSessionChanged() => InvokeAsync(StateHasChanged);

    private void OnResponseLevelChanged(int v)
    {
        Session.ResponseLevel = (ResponseLevel)v;
        OnChanged?.Invoke();
        _ = Session.ApplyResponseLevelAsync();
    }

    private static readonly SleepTime[] SleepSteps = [SleepTime.Never, SleepTime.OneMinute, SleepTime.FiveMinutes, SleepTime.ThirtyMinutes];

    private void OnSleepChanged(int v)
    {
        Session.SleepTime = SleepSteps[Math.Clamp(v, 0, SleepSteps.Length - 1)];
        OnChanged?.Invoke();
        _ = Session.ApplyResponseLevelAsync();
    }

    private static int SleepTimeIndex(SleepTime t) => Array.IndexOf(SleepSteps, t) is var i and >= 0 ? i : 0;
    private static string SleepTimeLabel(SleepTime t) => t switch
    {
        SleepTime.Never => "Never",
        SleepTime.OneMinute => "1 min",
        SleepTime.FiveMinutes => "5 min",
        SleepTime.ThirtyMinutes => "30 min",
        _ => "Never",
    };

    private static string ResponseLevelHint(int level) => level switch
    {
        1 => "Fastest (2-3ms)",
        2 => "Fast (5-6ms)",
        3 => "Medium (10-12ms)",
        4 => "Slow (13-14ms)",
        5 => "Slowest (17-18ms)",
        _ => "",
    };
}
