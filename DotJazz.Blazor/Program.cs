using DotJazz.Blazor;
using DotJazz.Blazor.Services;
using DotJazz.Core.Utils;
using DotJazz.WebHid;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

// Register all supported keyboards and mice — same calls the console app makes.
KeyboardRegistry.AutoRegister();
MouseRegistry.AutoRegister();

var builder = WebAssemblyHostBuilder.CreateDefault(args);

builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped<WebHidDeviceEnumerator>();
builder.Services.AddScoped<StudioSession>();
builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<SectionState>();
builder.Services.AddScoped<BuildWatchService>();

await builder.Build().RunAsync();
