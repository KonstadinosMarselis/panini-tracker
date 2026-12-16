using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using PaniniTracker.Core.Services;
using PaniniTracker.Web;
using PaniniTracker.Web.Services;
using Blazor.DownloadFileFast;

var builder = WebAssemblyHostBuilder.CreateDefault(args);

builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddTransient<CollectionService>();
builder.Services.AddScoped<BrowserStorageService>();
builder.Services.AddScoped<AlbumStorageService>();

await builder.Build().RunAsync();
