namespace DotJazz.Core.Utils;

/// <summary>
/// Shared lifetime for the two event sources KeyboardTask and MouseTask both
/// run: a debounced FileSystemWatcher on config.toml (rename-aware, so
/// sed -i style writes fire) and a 1 s USB re-scan tick. Both were previously
/// duplicated per task with the watcher kept as a local the GC could collect
/// while it was still registered — here they're owned fields, disposed with
/// the task.
/// </summary>
internal sealed class TaskEventSources : IDisposable
{
    private readonly FileSystemWatcher _watcher;
    private readonly Thread _poller;
    private System.Threading.Timer? _debounce;
    private volatile bool _disposed;

    /// <param name="pollerName">Thread name for diagnostics ("usb-poller", "mouse-poller").</param>
    /// <param name="configChanged">Fired ~50 ms after config.toml settles (coalescing bursts).</param>
    /// <param name="usbTick">Fired once per second while alive.</param>
    public TaskEventSources(string pollerName, Action configChanged, Action usbTick)
    {
        _watcher = new FileSystemWatcher(".", "config.toml")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };

        FileSystemEventHandler OnFile = (_, _) =>
        {
            _debounce?.Dispose();
            _debounce = new System.Threading.Timer(_ => configChanged(), null, 50, Timeout.Infinite);
        };
        _watcher.Changed += OnFile;
        _watcher.Created += OnFile;   // sed -i style: replace-by-rename
        _watcher.Renamed += (_, _) => OnFile(null!, default!);

        _poller = new Thread(() =>
        {
            while (!_disposed)
            {
                usbTick();
                Thread.Sleep(1000);
            }
        })
        {
            IsBackground = true,
            Name = pollerName,
        };
        _poller.Start();
    }

    public void Dispose()
    {
        _disposed = true;
        _watcher.Dispose();
        _debounce?.Dispose();
    }
}
