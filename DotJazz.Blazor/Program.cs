using DotJazz.Blazor;
using DotJazz.Blazor.Services;
using DotJazz.Core.Utils;
using DotJazz.WebHid;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

// Register all supported keyboards — same call the console app makes.
KeyboardRegistry.AutoRegister();

var builder = WebAssemblyHostBuilder.CreateDefault(args);

builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped<WebHidDeviceEnumerator>();
builder.Services.AddScoped<KeyboardSessionService>();
builder.Services.AddScoped<SettingsService>();

await builder.Build().RunAsync();
