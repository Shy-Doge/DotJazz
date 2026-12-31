using DotJazz.Blazor.Services;
using DotJazz.Core.Enums;
using DotJazz.Core.Keyboards;
using Microsoft.AspNetCore.Components;

namespace DotJazz.Blazor.Sections;

/// <summary>
/// System panel: the per-family system settings the connected keyboard
/// declares. AK980: response level, sleep, Fn behaviour and the three
/// OS-shortcut guards — all one system frame (vendor FUN_00414020 /
/// FUN_00414290). SinoWealth (AULA F99): sleep and debounce (verified
/// config bytes) plus the host-system picker, Win lock and factory reset
/// (binary-derived, unconfirmed on hardware), all one config write.
/// The handlers are the page's, with ScheduleSave replaced by the
/// OnChanged callback so the page keeps ownership of the save debounce.
/// </summary>
public partial class SystemPanel : IDisposable
{
    /// <summary>Raised after a settings-relevant change; Home wires ScheduleSave.</summary>
    [Parameter] public Action? OnChanged { get; set; }

    protected override void OnInitialized() => Session.Changed += OnSessionChanged;

    public void Dispose() => _disposed = true;

    private bool _disposed;
    private void OnSessionChanged() => InvokeAsync(StateHasChanged);

    private bool Has(KeyboardFeatures f) => Session.Keyboard?.Features.HasFlag(f) ?? false;

    private void Apply()
    {
        OnChanged?.Invoke();
        _ = Session.ApplySystemAsync();
    }

    private void OnResponseLevelChanged(int v)
    {
        Session.ResponseLevel = (ResponseLevel)v;
        Apply();
    }

    private static readonly SleepTime[] SleepSteps = [SleepTime.Never, SleepTime.OneMinute, SleepTime.FiveMinutes, SleepTime.ThirtyMinutes];

    private void OnSleepChanged(int v)
    {
        Session.SleepTime = SleepSteps[Math.Clamp(v, 0, SleepSteps.Length - 1)];
        Apply();
    }

    private void OnDebounceChanged(int v)
    {
        Session.DebounceStep = Math.Clamp(v, 0, 4);   // wire step → 1–5 ms
        Apply();
    }

    // Segmented option tables. Labels mirror the vendor's own words
    // (Momentary/Toggle, the OS list from KB.ini's system byte).
    private static readonly (string, bool)[] FnModes = [("Momentary", false), ("Toggle", true)];
    private static readonly (string, bool)[] NormalDisabled = [("Normal", false), ("Disabled", true)];
    private static readonly (string, bool)[] UnlockModes = [("Unlocked", false), ("Locked", true)];
    private static readonly (string, SystemMode)[] SystemModes =
        [("Windows", SystemMode.Windows), ("Android", SystemMode.Android),
         ("macOS", SystemMode.Mac), ("iOS", SystemMode.IOS)];

    private void OnFnChanged(bool v) { Session.FnToggle = v; Apply(); }
    private void OnDisableWinChanged(bool v) { Session.DisableWin = v; Apply(); }
    private void OnDisableAltTabChanged(bool v) { Session.DisableAltTab = v; Apply(); }
    private void OnDisableAltF4Changed(bool v) { Session.DisableAltF4 = v; Apply(); }
    private void OnSystemModeChanged(SystemMode m) { Session.SystemMode = m; Apply(); }
    private void OnWinLockChanged(bool v) { Session.WinLock = v; Apply(); }

    // Two-step destructive confirm, no dialog: the first click arms the
    // button (louder, "click again"), and it disarms itself after 4 s.
    private bool _confirmReset;

    private async Task OnFactoryResetAsync()
    {
        if (!_confirmReset)
        {
            _confirmReset = true;
            StateHasChanged();
            try
            {
                await Task.Delay(4000);
                if (!_disposed && _confirmReset) { _confirmReset = false; StateHasChanged(); }
            }
            catch (TaskCanceledException) { }
            return;
        }
        _confirmReset = false;
        await Session.FactoryResetAsync();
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
