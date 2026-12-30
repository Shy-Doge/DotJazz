using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using DotJazz.Core;
using DotJazz.Core.HidSharp;
using DotJazz.Core.Keyboards;
using DotJazz.Core.Reports;
using DotJazz.Core.Utils;

// Register all supported keyboards
KeyboardRegistry.AutoRegister();
// Register all supported mice
MouseRegistry.AutoRegister();

// The udev rule shown by the studio is generated from these registries; the
// pre-paint Linux hint in the Blazor app's static index.html carries its own
// copy (it renders before WASM). Cheap drift guard — silent when the sources
// aren't around (installed app) and non-fatal either way.
if (UdevRules.CheckStaticBanner() is { } drift)
    Console.Error.WriteLine($"[DotJazz] WARNING: {drift}");

var enumerator = new HidDeviceEnumerator();

// Quick GIF test: ./DotJazz gif <path-to-gif>
if (args.Length == 2 && args[0] == "gif")
{
    var gifPath = args[1];
    if (!File.Exists(gifPath))
    {
        Console.Error.WriteLine($"File not found: {gifPath}");
        return 1;
    }

    AjazzKeyboard? keyboard = null;
    foreach (var device in await enumerator.GetDevicesAsync())
    {
        keyboard = await KeyboardRegistry.TryOpenAsync(device, enumerator);
        if (keyboard is not null) break;
    }

    if (keyboard is null)
    {
        Console.Error.WriteLine("No supported keyboard found.");
        return 1;
    }

    if (keyboard.Screen is null)
    {
        Console.Error.WriteLine($"{keyboard.Name} does not have a screen.");
        await keyboard.DisposeAsync();
        return 1;
    }

    Console.WriteLine($"Found: {keyboard.Manufacturer} {keyboard.Name} ({keyboard.Screen.Width}x{keyboard.Screen.Height}) MaxFrames:{keyboard.Screen.MaxGifFrames}!");
    Console.WriteLine("Converting GIF...");

    var frames = FrameConversion.ConvertToFrames(gifPath, keyboard.Screen);
    Console.WriteLine($"Converted {frames.Count} frames, sending to keyboard...");
    Console.WriteLine("Uploading GIF, Ctrl+C to stop...");

    var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

    try
    {
        await KeyboardCommands.For(keyboard).SendGifAsync(frames, cts.Token);
    }
    catch (OperationCanceledException) { }

    await keyboard.DisposeAsync();
    return 0;
}

// Locate config.toml: next to the binary takes priority, then current directory.
static string? FindConfig()
{
    var candidates = new[]
    {
        Path.Combine(AppContext.BaseDirectory, "config.toml"),
        Path.Combine(Directory.GetCurrentDirectory(), "config.toml"),
        FindInParents(AppContext.BaseDirectory, "config.toml"),
    };
    return candidates.FirstOrDefault(p => p is not null && File.Exists(p));
}

static string? FindInParents(string start, string filename)
{
    var dir = new DirectoryInfo(start);
    while (dir is not null)
    {
        var candidate = Path.Combine(dir.FullName, filename);
        if (File.Exists(candidate)) return candidate;
        dir = dir.Parent;
    }
    return null;
}

var configPath = FindConfig();

string configText;
try
{
    if (configPath is null)
        throw new FileNotFoundException(
            "config.toml not found next to the binary or in the current directory.");

    Directory.SetCurrentDirectory(Path.GetDirectoryName(configPath)!);
    configText = File.ReadAllText(configPath);
}
catch (Exception ex)
{
    using var bootstrap = LoggerFactory.Create(b => b.AddConsole().SetMinimumLevel(LogLevel.Debug));
    bootstrap.CreateLogger("DotJazz").LogError("Failed to read config.toml: {Error}", ex.Message);
    return 1;
}

AppConfig config;
try
{
    config = AppConfig.ParseToml(configText);
}
catch (Exception ex)
{
    using var bootstrap = LoggerFactory.Create(b => b.AddConsole().SetMinimumLevel(LogLevel.Debug));
    bootstrap.CreateLogger("DotJazz").LogError("Failed to parse config.toml: {Error}", ex.Message);
    return 1;
}

var logLevel = config.Debug.LogLevel.ToLowerInvariant() switch
{
    "trace"                  => LogLevel.Trace,
    "debug"                  => LogLevel.Debug,
    "info" or "information"  => LogLevel.Information,
    "warn" or "warning"      => LogLevel.Warning,
    "error"                  => LogLevel.Error,
    _                        => LogLevel.Debug,
};

using var loggerFactory = LoggerFactory.Create(b =>
    b.AddConsole().SetMinimumLevel(logLevel));

var log = loggerFactory.CreateLogger<KeyboardTask>();
log.LogInformation("Starting DotJazz...");

await using var task = new KeyboardTask(config, enumerator, log);
var mouseLog = loggerFactory.CreateLogger("DotJazz.Mouse");
await using var mouseTask = new MouseTask(config, enumerator, mouseLog);

// Ctrl+C cancels the loops; the devices are NOT disposed here. Disposing
// under a running poll/refresh would yank streams out from under the task
// loops mid-command. The cancellation unwinds RunAsync (its awaits observe
// the token), WhenAll waits for both loops to actually finish, and the
// await-using disposals at the end of this scope then close the devices
// exactly once, with nothing else touching them.
using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    log.LogInformation("Shutting down...");
    shutdown.Cancel();
};

try
{
    await Task.WhenAll(task.RunAsync(shutdown.Token), mouseTask.RunAsync(shutdown.Token));
}
catch (OperationCanceledException) { }   // normal Ctrl+C exit
return 0;