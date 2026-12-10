using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using SmartX.Client.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<SmartX.Client.App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// The gateway API base address. Override at publish time by editing
// wwwroot/appsettings.json, or via the SMARTX_API_BASE build setting.
var apiBaseAddress = builder.Configuration["ApiBaseAddress"] ?? "http://localhost:5080";

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(apiBaseAddress) });
builder.Services.AddScoped<SmartXApiClient>();

// keeps page state alive while you move between pillars
builder.Services.AddScoped<SessionState>();

await builder.Build().RunAsync();
